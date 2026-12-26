#nullable enable
using System.IO;
using System.Text.Json;
using InfiniteEnergy.Camera;

namespace WpfApp1;

internal enum StoryEase { Smooth, Linear, Hold }
internal sealed record StoryKey(int Track, int Milliseconds, float Value, StoryEase Ease);
internal sealed record StoryClip(Guid Id, string Name, int Length, CameraRigCapture? Start, StoryKey[] Keys, int AutoMask = 511)
{
    internal static readonly string[] Titles = ["位置 X", "位置 Y", "位置 Z", "水平角 °", "俯仰角 °", "旋转角 °", "变焦", "模糊", "亮度"];
    internal static StoryClip Empty(int number) => new(Guid.NewGuid(), $"镜头 {number}", 5000, null, []);
    public override string ToString() => $"{Name}  ·  {Length/1000d:0.##} s";
    const float Degree = 180f / MathF.PI;
    internal static float[] Values(CameraRigPose p) => [p.X,p.Y,p.Z, MathF.Atan2(p.ForwardX,p.ForwardZ)*Degree,
        MathF.Asin(Math.Clamp(p.ForwardY,-1,1))*Degree,p.Roll*Degree,p.Zoom,p.Blur,p.Brightness];
    internal void Validate()
    {
        CameraShot.ValidName(Name);
        if (Id == Guid.Empty || Length is < 200 or > 600000 || AutoMask is < 0 or > 511 || Keys.Length>4096 ||
            Keys.DistinctBy(k=>(k.Track,k.Milliseconds)).Count()!=Keys.Length || (Start==null && Keys.Length!=0))
            throw new InvalidDataException("分镜时长须在 0.2–600 秒之间，且关键帧不能重复。");
        if(Start!=null) new CameraRoutePoint(Id,Name,Start.Map,Start.Pose).Validate();
        foreach(var k in Keys)
        {
            if(k.Milliseconds<0 || k.Milliseconds>Length || k.Track is <0 or >8 || !Enum.IsDefined(k.Ease) || !float.IsFinite(k.Value))
                throw new InvalidDataException("请检查关键帧时间；不能截掉已有关键帧。");
            if(k.Track switch { 4=>Math.Abs(k.Value)>90, 3 or 5=>Math.Abs(k.Value)>180, >=6=>k.Value is <0 or >1, _=>Math.Abs(k.Value)>1000000 })
                throw new InvalidDataException("角度范围 ±180°，俯仰 ±90°，镜头参数 0–1。");
        }
    }
    internal StoryClip Record(int ms, CameraRigCapture capture)
    {
        if(Start!=null && Start.Map!=capture.Map) throw new InvalidOperationException("已切换地图，请新建分镜后再记录。");
        var values=Values(capture.Pose);
        var keys=Keys.Where(k=>k.Milliseconds!=ms || (AutoMask & (1<<k.Track))==0).ToList();
        for(int i=0;i<9;i++) if(Start==null || (AutoMask & (1<<i))!=0)
            keys.Add(new(i,ms,values[i],Keys.FirstOrDefault(k=>k.Track==i&&k.Milliseconds==ms)?.Ease??StoryEase.Smooth));
        return this with { Start=Start??capture, Keys=keys.ToArray() };
    }
    internal CameraRigPose Sample(int ms)
    {
        if(Start==null) throw new InvalidOperationException($"{Name} 为空，请先记录当前机位。");
        var v=Values(Start.Pose);
        foreach(var track in Keys.GroupBy(k=>k.Track))
        {
            var a=track.Where(k=>k.Milliseconds<=ms).MaxBy(k=>k.Milliseconds);
            var b=track.Where(k=>k.Milliseconds>ms).MinBy(k=>k.Milliseconds);
            if(a==null || b==null || a.Ease==StoryEase.Hold) { v[track.Key]=(a??b!).Value; continue; }
            float t=(float)(ms-a.Milliseconds)/(b.Milliseconds-a.Milliseconds);
            if(a.Ease==StoryEase.Smooth)t=t*t*(3-2*t);
            float d=b.Value-a.Value;
            if(track.Key is 3 or 5) d=MathF.IEEERemainder(d,360);
            v[track.Key]=a.Value+d*t;
        }
        float yaw=v[3]/Degree, pitch=v[4]/Degree;
        return new(v[0],v[1],v[2],MathF.Sin(yaw)*MathF.Cos(pitch),MathF.Sin(pitch),MathF.Cos(yaw)*MathF.Cos(pitch),
            Math.Clamp(MathF.IEEERemainder(v[5],360)/Degree,-MathF.PI,MathF.PI),v[6],v[7],v[8],Start.Pose.FieldOfView);
    }
}

internal sealed record StoryBoard(StoryClip[] Clips,int Index)
{
    internal static StoryBoard Create()=>new([StoryClip.Empty(1)],0);
    internal StoryClip Current=>Clips[Index];
    internal int Offset=>Clips.Take(Index).Sum(c=>c.Length);
    internal StoryBoard Replace(StoryClip clip)=>this with {Clips=Clips.Select((c,i)=>i==Index?clip:c).ToArray()};
    internal StoryBoard Arrange(string action)
    {
        var list=Clips.ToList(); int i=Index;
        switch(action)
        {
            case "new": list.Insert(++i,StoryClip.Empty(list.Count+1)); break;
            case "copy": list.Insert(++i,Current with { Id=Guid.NewGuid(), Name=Current.Name.Length<=37?Current.Name+" 副本":Current.Name, Keys=[..Current.Keys] }); break;
            case "delete": list.RemoveAt(i); if(list.Count==0)return Create(); i=Math.Min(i,list.Count-1); break;
            case "left": case "right":
                int j=i+(action=="left"?-1:1); if(j<0||j>=list.Count)return this;
                (list[i],list[j])=(list[j],list[i]); i=j; break;
            default: throw new ArgumentException(nameof(action));
        }
        return new(list.ToArray(),i);
    }
    internal void Validate()
    {
        if(Clips.Length is <1 or >100 || Index<0 || Index>=Clips.Length || Clips.DistinctBy(c=>c.Id).Count()!=Clips.Length)
            throw new InvalidDataException("分镜工程无效，最多保存 100 个镜头。");
        foreach(var c in Clips)c.Validate();
    }
    internal (int Index,int Local) Locate(int ms)
    {
        for(int i=0;i<Clips.Length;i++){
            if(ms<Clips[i].Length||i==Clips.Length-1)return (i,Math.Clamp(ms,0,Clips[i].Length));
            ms-=Clips[i].Length;
        }
        throw new InvalidDataException();
    }
    // 每个镜头从自己的 0 秒取样。原生硬切至少占 200ms，预留在本镜尾部，不能累计到下一镜。
    internal CameraRoute Bake(bool all,string map)
    {
        StoryClip[] clips=all?Clips:[Current];
        var points=new List<CameraRoutePoint>();
        foreach(var c in clips)
        {
            if(c.Start==null)throw new InvalidOperationException($"{c.Name} 为空，请先记录机位。");
            if(c.Start.Map!=map)throw new InvalidOperationException("分镜与当前地图不一致，请单独试飞同图镜头。");
            bool cut=c!=clips[^1];
            var times=c.Keys.Select(k=>k.Milliseconds).Append(0).Distinct().Order().ToList();
            int end=c.Length-(cut?200:0);
            if(cut && times[^1]>end) times[^1]=end;
            if(times.Count>CameraRoute.MaximumPoints)throw new InvalidOperationException("单次试飞最多使用 24 个机位，请减少关键帧时间点。");
            if(!cut && times[^1]!=end) times.Add(end);
            // 同一段若各属性缓动不同，按各自曲线补采样。保持键在终点之前不参与渐变。
            var hardCuts=new HashSet<int>();
            var refined=new List<int>();
            for(int i=0;i+1<times.Count;i++)
            {
                int left=times[i],right=times[i+1];refined.Add(left);
                var modes=new HashSet<StoryEase>();bool jump=false;
                foreach(var track in c.Keys.GroupBy(k=>k.Track)){
                    var a=track.Where(k=>k.Milliseconds<=left).MaxBy(k=>k.Milliseconds);
                    var b=track.Where(k=>k.Milliseconds>left).MinBy(k=>k.Milliseconds);
                    if(a==null||b==null||a.Value==b.Value)continue;
                    modes.Add(a.Ease);
                    jump|=a.Ease==StoryEase.Hold&&(b.Milliseconds==right||cut&&right==end&&b.Milliseconds==c.Length);
                }
                if(jump){
                    if(modes.Count==1)hardCuts.Add(left);
                    else {
                        if(right-left<400)throw new InvalidOperationException("保持与移动混合时，请为切换预留至少 0.4 秒。");
                        right-=200;hardCuts.Add(right);
                    }
                }
                if(modes.Count>1&&right-left>=800)for(int n=1;n<4;n++)refined.Add(left+(right-left)*n/4);
                if(jump&&modes.Count>1)refined.Add(right);
            }
            refined.Add(times[^1]);times=refined;
            for(int i=0;i<times.Count;i++)
            {
                int t=times[i], next=i+1<times.Count?times[i+1]:c.Length;
                bool last=i==times.Count-1;
                if((!last||cut)&&next-t<200)throw new InvalidOperationException($"{c.Name} 的相邻关键帧至少间隔 0.2 秒；连续试飞请为硬切预留 0.2 秒。");
                var active=c.Keys.Where(k=>k.Milliseconds<=t).GroupBy(k=>k.Track).Select(g=>g.MaxBy(k=>k.Milliseconds)!).ToArray();
                bool hold=hardCuts.Contains(t);
                var path=(last&&cut)||hold?CameraRoutePath.Cut:CameraRoutePath.Straight;
                points.Add(new(Guid.NewGuid(),c.Name,map,c.Sample(last&&cut?c.Length:t),Math.Max(.2f,(next-t)/1000f),0,path,
                    active.Any(k=>k.Ease==StoryEase.Linear)?CameraRouteEase.Linear:CameraRouteEase.Smooth));
            }
        }
        var route=new CameraRoute(points.ToArray()); route.Validate(true); return route;
    }
}

internal sealed class StoryStore(string path)
{
    const int Limit=4*1024*1024;
    internal StoryBoard Load(bool create=true)
    {
        if(create&&!File.Exists(path))return StoryBoard.Create();
        if(new FileInfo(path).Length>Limit)throw new InvalidDataException("分镜文件过大。");
        var board=JsonSerializer.Deserialize<StoryBoard>(File.ReadAllBytes(path))??throw new InvalidDataException("分镜文件为空。");
        board.Validate(); return board;
    }
    internal void Save(StoryBoard board)
    {
        board.Validate(); var bytes=JsonSerializer.SerializeToUtf8Bytes(board);
        if(bytes.Length>Limit)throw new InvalidDataException("分镜文件过大。");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {File.WriteAllBytes(temp,bytes); File.Move(temp,path,true);} finally {File.Delete(temp);}
    }
}

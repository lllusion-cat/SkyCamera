using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InfiniteEnergy.Camera;

internal enum CameraRoutePath { Straight, Curve, Cut }
internal enum CameraRouteEase { Linear, Smooth }
internal enum CameraRouteAim { Recorded, Strict, Soft }
internal enum CameraRouteLook { None, Fixed, Player }
internal sealed record CameraRouteTarget(string Map, float X, float Y, float Z)
{
    internal Vector3 Position => new(X,Y,Z);
    internal void Validate() { if(string.IsNullOrWhiteSpace(Map) || Map.Length>100 || Map.Any(char.IsControl)
        || !float.IsFinite(X)||!float.IsFinite(Y)||!float.IsFinite(Z)||Position.LengthSquared()>1e12f)
        throw new InvalidDataException("巡航目标无效"); }
}
internal sealed record CameraRoutePoint(Guid Id, string Name, string Map, CameraRigPose Pose,
    float Duration=5, float Hold=0, CameraRoutePath Path=CameraRoutePath.Curve,
    CameraRouteEase Ease=CameraRouteEase.Smooth, CameraRouteAim Aim=CameraRouteAim.Recorded,
    CameraRouteLook? Look=null, [property:JsonIgnore] string PlayerIdentity=null,
    CameraPlayerBody PlayerBody=CameraPlayerBody.Upper,float PlayerHeight=1.2f)
{
    // 本地路线仅保存经验证的 UID；旧会话键和分享脚本不携带人物身份。
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string PlayerUid { get=>ScenePlayerUid.Normalize(PlayerIdentity); init {
        if(value!=null&&ScenePlayerUid.Normalize(value)==null)throw new InvalidDataException("关键帧玩家 UID 无效");
        PlayerIdentity=ScenePlayerUid.Normalize(value);
    } }
    [JsonIgnore] public CameraRouteLook TargetKind=>Look??(Aim==CameraRouteAim.Recorded?CameraRouteLook.None:CameraRouteLook.Fixed);
    internal int NativeAim=>TargetKind==CameraRouteLook.None?0:TargetKind==CameraRouteLook.Player?(Aim==CameraRouteAim.Soft?4:3):(Aim==CameraRouteAim.Soft?2:1);
    public override string ToString()=>Name;
    internal void Validate()
    {
        CameraShot.ValidName(Name);
        if(Id==Guid.Empty || string.IsNullOrWhiteSpace(Map)||Map.Length>100||Map.Any(char.IsControl)||Pose==null
            || !(Duration>=.2f&&Duration<=600)||!(Hold>=0&&Hold<=120)
            || !Enum.IsDefined(Path)||!Enum.IsDefined(Ease)||!Enum.IsDefined(Aim)||Look.HasValue&&!Enum.IsDefined(Look.Value)
            ||!Enum.IsDefined(PlayerBody)||!CameraPlayerGeometry.ValidHeight(PlayerHeight)
            ||PlayerIdentity?.Length>128)throw new InvalidDataException("巡航关键帧无效");
        Pose.Validate();
    }
}
internal sealed partial record CameraRoute(CameraRoutePoint[] Points, CameraRouteTarget Target=null)
{
    // Runtime-only visualization metadata; never part of a saved/shared route.
    internal bool IsOrbitPreview { get; init; }
    internal System.Collections.Generic.IEnumerable<int> CameraMarkerIndices => IsOrbitPreview
        ? new[]{0,4,8,12} : Enumerable.Range(0,Points.Length);
    internal const int MaximumPoints=24;
    internal static CameraRoute Empty => new(Array.Empty<CameraRoutePoint>());
    internal double TotalSeconds => Points.Sum(p=>(double)p.Hold)+Points.Take(Math.Max(0,Points.Length-1)).Sum(p=>(double)p.Duration);
    internal void Validate(bool playback=false)
    {
        if(Points==null||Points.Length>MaximumPoints||Points.Any(p=>p==null)||Points.Select(p=>p.Id).Distinct().Count()!=Points.Length)
            throw new InvalidDataException("巡航最多记录 24 个不同关键帧");
        foreach(var p in Points)p.Validate();
        if(Points.Select(p=>p.Map).Distinct().Count()>1)throw new InvalidDataException("一条路线中的关键帧必须属于同一地图");
        Target?.Validate();
        if(Target!=null&&Points.Length>0&&Target.Map!=Points[0].Map)throw new InvalidDataException("目标与路线必须属于同一地图");
        if(playback&&(Points.Length<2||Points.Any(p=>p.TargetKind==CameraRouteLook.Fixed)&&Target==null))
            throw new InvalidDataException("请至少记录两个关键帧；固定目标段还需设置空间目标");
        if(playback&&Points.Any(p=>p.TargetKind==CameraRouteLook.Player&&string.IsNullOrWhiteSpace(p.PlayerIdentity)))
            throw new InvalidDataException("请为人物追踪关键帧选择玩家 UID；目标须在当前场景才能播放。");
    }
    internal Vector3 Position(int i,float t)
    {
        if(Points[i].Path==CameraRoutePath.Cut)return V(Points[t>=1?i+1:i].Pose);
        if(Points[i].Ease==CameraRouteEase.Smooth)return SmoothPosition(i,t);
        var a=V(Points[i].Pose);var b=V(Points[i+1].Pose);
        if(Points[i].Path==CameraRoutePath.Straight)return Vector3.Lerp(a,b,t);
        // Cubic Hermite tangents are shared at joins. Repeated points use a
        // zero tangent, allowing an optical-only keyframe without a loop.
        var m0=Tangent(i);var m1=Tangent(i+1);float t2=t*t,t3=t2*t;
        return a+(-2*t3+3*t2)*(b-a)+(t3-2*t2+t)*m0+(t3-t2)*m1;
    }
    private Vector3 Tangent(int i)
    {
        if(Points[i].Path==CameraRoutePath.Cut||i>0&&Points[i-1].Path==CameraRoutePath.Cut)return Vector3.Zero;
        var p=V(Points[i].Pose);var before=V(Points[Math.Max(0,i-1)].Pose);var after=V(Points[Math.Min(Points.Length-1,i+1)].Pose);
        if(i==0)return after-p;if(i==Points.Length-1)return p-before;
        float limit=MathF.Min(Vector3.Distance(before,p),Vector3.Distance(p,after));
        var tangent=(after-before)*.5f;float length=tangent.Length();
        return length>limit&&length>0?tangent*(limit/length):tangent;
    }
    internal float[] Arc(int i)
    {
        if(Points[i].Path==CameraRoutePath.Cut)return new float[9];
        var arc=new float[9];var previous=Position(i,0);
        // Eight distance bins, integrated at 64 subdivisions for stable speed.
        float length=0;
        for(int n=1;n<=64;n++){var next=Position(i,n/64f);length+=Vector3.Distance(previous,next);previous=next;if(n%8==0)arc[n/8]=length;}
        return arc;
    }
    internal static Vector3 V(CameraRigPose p)=>new(p.X,p.Y,p.Z);
}
internal sealed class CameraRouteStore
{
    private readonly string _path;
    internal string StoryPath => Path.ChangeExtension(_path,"story.json");
    private sealed record Document(int Version,string ImageVersion,CameraRoute Route=null,CameraRouteLibrary Library=null);
    internal CameraRouteStore(GameProcessIdentity target,string root=null)
    {
        string key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(target.ImagePath.ToUpperInvariant()+"|"+target.ProcessId+"|"+target.CreatedFileTime)));
        _path=System.IO.Path.Combine(root??System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SkySaki","SkyCamera","routes"),key+".json");
    }
    internal CameraRoute Load()=>LoadLibrary().Current.Route;
    internal CameraRouteLibrary LoadLibrary()
    {
        if(!File.Exists(_path))return CameraRouteLibrary.Create();
        if(new FileInfo(_path).Length>2*1024*1024)throw new InvalidDataException("路线文件过大");
        var d=JsonSerializer.Deserialize<Document>(File.ReadAllText(_path));
        if(d==null||d.ImageVersion!=CameraGameLayout.Create().ImageSha256)throw new InvalidDataException("路线文件版本无效");
        if(d.Version==1&&d.Route!=null){d.Route.Validate();return CameraRouteLibrary.Create(d.Route);}
        if(d.Version!=2||d.Library==null)throw new InvalidDataException("路线文件版本无效");
        d.Library.Validate();return d.Library;
    }
    internal void Save(CameraRoute route)
    {
        route.Validate();var library=LoadLibrary();
        SaveLibrary(library with{Tracks=library.Tracks.Select(t=>t.Id==library.Selected?t with{Route=route,SelectedPoint=null}:t).ToArray()});
    }
    internal void SaveLibrary(CameraRouteLibrary library)
    {
        library.Validate();
        if(File.Exists(_path)){
            // Refuse to overwrite damaged or mismatched data. Keep a recoverable
            // copy of the original one-route document on the first v2 write.
            LoadLibrary();
            var old=JsonSerializer.Deserialize<Document>(File.ReadAllText(_path));
            if(old.Version==1&&!File.Exists(_path+".v1.bak"))File.Copy(_path,_path+".v1.bak");
        }
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path));string temp=_path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,JsonSerializer.Serialize(new Document(2,CameraGameLayout.Create().ImageSha256,Library:library),new JsonSerializerOptions{WriteIndented=true}),new UTF8Encoding(false));File.Move(temp,_path,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}

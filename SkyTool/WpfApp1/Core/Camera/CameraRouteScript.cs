using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace InfiniteEnergy.Camera;

// Portable data only: never carries process identities, addresses or executable code.
// Keep readers/migrations for older schemas when adding future script formats.
internal sealed record CameraRouteScript(
    [property:JsonRequired] string Format,
    [property:JsonRequired] int SchemaVersion,
    [property:JsonRequired] string CreatedWithVersion,
    [property:JsonRequired] string MinimumReaderVersion,
    [property:JsonRequired] CameraRouteTrack Track,
    bool ShowTargetMarker=false,bool TargetSeeThrough=false,float TargetDistance=50)
{
    internal const string FormatName="SkyCamera.Route";
    internal const int CurrentSchema=1;
    private const int RelativeSchema=2;
    private const string RelativeMap="@relative";
    internal bool IsRelative=>SchemaVersion==RelativeSchema;
    internal const int MaximumBytes=2*1024*1024;
    internal const string SharingWarning="本地人物目标按 UID 保存，不随脚本导出或导入。导入后请为所有人物追踪关键帧重新选择当前场景人物，否则无法播放。记录地图的轨迹仅限原地图播放。旧脚本可由新版读取，新版导出的脚本不能由旧版读取。";
    private static readonly JsonSerializerOptions Options=new(){WriteIndented=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=32};
    internal static CameraRouteScript Create(CameraRouteTrack track,string version,bool marker,bool through,float distance)
    {
        var portable=track with{Route=track.Route with{Points=track.Route.Points.Select(p=>p with{PlayerIdentity=null}).ToArray()}};
        var script=new CameraRouteScript(FormatName,CurrentSchema,version,version,portable,marker,through,distance);
        script.Validate(version);return script;
    }
    internal CameraRouteScript Relative()
    {
        if(IsRelative || Track.Route.Points.Length==0)throw new InvalidDataException("相对轨迹至少需要一个原始关键帧。");
        return Translate(-CameraRoute.V(Track.Route.Points[0].Pose),RelativeMap,RelativeSchema);
    }
    internal CameraRouteScript Place(CameraRigCapture anchor)
    {
        if(!IsRelative)throw new InvalidDataException("仅相对轨迹允许重新定位。");
        return Translate(CameraRoute.V(anchor.Pose),anchor.Map,CurrentSchema);
    }
    private CameraRouteScript Translate(System.Numerics.Vector3 delta,string map,int schema)
    {
        var route=Track.Route;
        var points=route.Points.Select(p=>p with{Map=map,Pose=p.Pose with{
            X=p.Pose.X+delta.X,Y=p.Pose.Y+delta.Y,Z=p.Pose.Z+delta.Z}}).ToArray();
        var target=route.Target is {} t?t with{Map=map,X=t.X+delta.X,Y=t.Y+delta.Y,Z=t.Z+delta.Z}:null;
        var moved=Track with{Route=route with{Points=points,Target=target}};
        moved.Validate();
        return this with{SchemaVersion=schema,Track=moved};
    }
    // 相对文件不写地图字段。仅在内部恢复占位，沿用普通轨迹的完整校验。
    private static void Maps(JsonNode root,bool reading)
    {
        if(root["Track"]?["Route"] is not JsonObject route || route["Points"] is not JsonArray points)
            throw new InvalidDataException("相对轨迹结构无效。");
        void Visit(JsonNode node){
            if(node is not JsonObject item || reading && item.ContainsKey("Map"))throw new InvalidDataException("相对轨迹不能携带地图。");
            if(reading)item["Map"]=RelativeMap;else item.Remove("Map");
        }
        foreach(var point in points)Visit(point);
        if(route["Target"] is {} target)Visit(target);
    }
    internal void Validate(string readerVersion)
    {
        if(Format!=FormatName||SchemaVersion!=CurrentSchema&&!IsRelative)
            throw new InvalidDataException("无法识别此运镜脚本格式，请使用支持该格式的新版 SkyCamera。");
        if(!Version.TryParse(readerVersion,out var reader)||!Version.TryParse(CreatedWithVersion,out var producer)
            ||!Version.TryParse(MinimumReaderVersion,out var minimum)||minimum<producer||reader<minimum)
            throw new InvalidDataException("此脚本由较新版本创建，请更新 SkyCamera 后再导入。");
        if(Track==null||!float.IsFinite(TargetDistance)||TargetDistance is <.1f or >200)
            throw new InvalidDataException("脚本轨迹或目标距离无效。");
        Track.Validate();
        if(IsRelative && (Track.Route.Points.Length==0 || CameraRoute.V(Track.Route.Points[0].Pose)!=System.Numerics.Vector3.Zero
            || Track.Route.Points.Any(p=>p.Map!=RelativeMap) || Track.Route.Target is {} t && t.Map!=RelativeMap))
            throw new InvalidDataException("相对轨迹必须以第一帧为原点。");
    }
    internal static CameraRouteScript Read(string path,string readerVersion)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length>MaximumBytes)throw new InvalidDataException("运镜脚本超过 2 MB 限制。");
        var root=JsonNode.Parse(stream,documentOptions:new JsonDocumentOptions{MaxDepth=32})??throw new InvalidDataException("运镜脚本为空。");
        if(root["SchemaVersion"]?.GetValue<int>()==RelativeSchema)Maps(root,true);
        var script=root.Deserialize<CameraRouteScript>(Options)??throw new InvalidDataException("运镜脚本为空。");
        script.Validate(readerVersion);
        // JsonIgnore on PlayerIdentity is deliberate; never bind somebody else's
        // session identity, even when a hand-edited document attempts to include it.
        return script with{Track=script.Track with{Route=script.Track.Route with{
            Points=script.Track.Route.Points.Select(p=>p with{PlayerIdentity=null}).ToArray()}}};
    }
    internal string Write(string directory,string readerVersion)
    {
        Validate(readerVersion);
        if(!Path.IsPathFullyQualified(directory))throw new InvalidDataException("请选择完整的导出文件夹路径。");
        Directory.CreateDirectory(directory);
        var invalid=Path.GetInvalidFileNameChars();
        string stem=new string(Track.Name.Select(c=>invalid.Contains(c)?'_':c).ToArray()).Trim().TrimEnd('.');
        if(string.IsNullOrWhiteSpace(stem))stem="运镜轨迹";
        if(new[]{"CON","PRN","AUX","NUL","COM1","COM2","COM3","COM4","COM5","COM6","COM7","COM8","COM9","LPT1","LPT2","LPT3","LPT4","LPT5","LPT6","LPT7","LPT8","LPT9"}.Contains(stem.Split('.')[0].ToUpperInvariant()))stem="_"+stem;
        var root=JsonSerializer.SerializeToNode(this,Options);
        if(IsRelative)Maps(root,false);
        string json=root.ToJsonString(Options);
        if(Encoding.UTF8.GetByteCount(json)>MaximumBytes)throw new InvalidDataException("运镜脚本超过 2 MB 限制。");
        string temporary=Path.Combine(directory,".route-"+Guid.NewGuid().ToString("N")+".tmp");
        try{
            File.WriteAllText(temporary,json,new UTF8Encoding(false));
            for(int n=1;;n++){
                string path=Path.Combine(directory,stem+(n==1?"":"（"+n+"）")+".skyroute");
                try{File.Move(temporary,path,false);return path;}
                catch(IOException)when(File.Exists(path)){ }
            }
        }finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
}

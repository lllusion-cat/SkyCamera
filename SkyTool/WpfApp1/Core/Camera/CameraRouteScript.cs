using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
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
    internal const int MaximumBytes=2*1024*1024;
    internal const string SharingWarning="人物追踪目标仅在当前游戏会话中有效，不随脚本导出或导入。导入后请为所有人物追踪关键帧重新选择当前场景人物，否则无法播放。地图不同也不能播放。旧脚本可由新版读取，新版导出的脚本不能由旧版读取。";
    private static readonly JsonSerializerOptions Options=new(){WriteIndented=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=32};
    internal static CameraRouteScript Create(CameraRouteTrack track,string version,bool marker,bool through,float distance)
    {
        var portable=track with{Route=track.Route with{Points=track.Route.Points.Select(p=>p with{PlayerIdentity=null}).ToArray()}};
        var script=new CameraRouteScript(FormatName,CurrentSchema,version,version,portable,marker,through,distance);
        script.Validate(version);return script;
    }
    internal void Validate(string readerVersion)
    {
        if(Format!=FormatName||SchemaVersion!=CurrentSchema)
            throw new InvalidDataException("无法识别此运镜脚本格式，请使用支持该格式的新版 SkyCamera。");
        if(!Version.TryParse(readerVersion,out var reader)||!Version.TryParse(CreatedWithVersion,out var producer)
            ||!Version.TryParse(MinimumReaderVersion,out var minimum)||minimum<producer||reader<minimum)
            throw new InvalidDataException("此脚本由较新版本创建，请更新 SkyCamera 后再导入。");
        if(Track==null||!float.IsFinite(TargetDistance)||TargetDistance is <.1f or >200)
            throw new InvalidDataException("脚本轨迹或目标距离无效。");
        Track.Validate();
    }
    internal static CameraRouteScript Read(string path,string readerVersion)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length>MaximumBytes)throw new InvalidDataException("运镜脚本超过 2 MB 限制。");
        var script=JsonSerializer.Deserialize<CameraRouteScript>(stream,Options)??throw new InvalidDataException("运镜脚本为空。");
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
        string json=JsonSerializer.Serialize(this,Options);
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

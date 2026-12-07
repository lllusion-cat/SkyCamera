using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace InfiniteEnergy.Camera;

internal sealed record CameraActorProfile(string Name,bool Starred=false,bool RouteVisible=false,bool ManualVisible=false);
internal sealed record CameraActorItem(string Uid,string Name,bool Starred,bool RouteVisible,bool ManualVisible,ScenePlayerEntry Entry)
{
    public bool Present=>Entry!=null;
    public string Position=>Entry==null?"—":$"{Entry.X:0.00}, {Entry.Y:0.00}, {Entry.Z:0.00}";
}

// 每个本地账号一份演员资料。只保存 UID 与用户设置，绝不保存可用于操纵旧实例的地址。
internal sealed class CameraActorRoster(string root=null)
{
    private sealed record Document(int Version,string Owner,Dictionary<string,CameraActorProfile> Players);
    private sealed record Legacy(int Version,string Owner,Dictionary<string,string> Players);
    private readonly string _root=root??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SkySaki","SkyCamera","player-whitelists");
    private Dictionary<string,CameraActorProfile> _profiles=new(StringComparer.Ordinal);
    private string _owner,_path;
    private bool _loaded;
    private CameraPlayerRow[] _route=[],_manual=[];
    internal CameraPlayerRow[] Rows {get;private set;}=[];
    internal CameraActorItem[] Items {get;private set;}=[];
    internal bool Ready=>_loaded;
    internal string Notice {get;private set;}="开启注入后自动读取当前场景演员。";
    private static bool ValidName(string name)=>!string.IsNullOrWhiteSpace(name)&&name.Length<=40&&!name.Any(char.IsControl);
    internal void Apply(ScenePlayerSnapshot snapshot)
    {
        string owner=snapshot.Available?ScenePlayerUid.Normalize(snapshot.Players.SingleOrDefault(p=>p.IsLocal)?.Uid):null;
        if(owner==null){_loaded=false;Rows=snapshot.Available?snapshot.Players.Select(p=>new CameraPlayerRow(p,p.DisplayName)).ToArray():[];Rebuild();return;}
        if(_owner!=owner||!_loaded){
            if(_owner!=owner){_profiles=new(StringComparer.Ordinal);_owner=owner;}
            _path=Path.Combine(_root,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(owner)))+".json");
            try{_profiles=Read();_loaded=true;Notice="自动同步场景 · 昵称、星标与两套显示设置按账号保存";}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException){
                _loaded=false;_profiles=new(StringComparer.Ordinal);Notice="演员资料读取失败，原文件已保留："+ex.Message;
            }
        }
        Rows=snapshot.Players.Select(p=>{
            var profile=_loaded?_profiles.GetValueOrDefault(p.Uid??""):null;
            return new CameraPlayerRow(p,profile?.Name??p.DisplayName){Starred=profile?.Starred==true};
        }).ToArray();
        Rebuild();
    }
    internal void ClearPresence(){_loaded=false;Rows=[];Rebuild();}
    private Dictionary<string,CameraActorProfile> Read()
    {
        if(!File.Exists(_path))return new(StringComparer.Ordinal);
        if(new FileInfo(_path).Length>1024*1024)throw new InvalidDataException("演员资料文件过大");
        string json=File.ReadAllText(_path);
        using var parsed=JsonDocument.Parse(json);
        if(parsed.RootElement.ValueKind!=JsonValueKind.Object||!parsed.RootElement.TryGetProperty("Version",out var versionValue)
            ||versionValue.ValueKind!=JsonValueKind.Number||!versionValue.TryGetInt32(out int version))throw new InvalidDataException("演员资料版本无效");
        Document doc;
        if(version==1){
            var legacy=JsonSerializer.Deserialize<Legacy>(json);
            if(legacy?.Players==null)throw new InvalidDataException("旧白名单格式无效");
            // 旧白名单成员迁移为星标并同时显示，保留原有离场留存与显示选择。
            doc=new(2,legacy.Owner,legacy.Players.ToDictionary(p=>p.Key,p=>new CameraActorProfile(p.Value,true,true,true),StringComparer.Ordinal));
        }else doc=JsonSerializer.Deserialize<Document>(json);
        if(doc?.Version!=2||doc.Owner!=_owner||doc.Players==null||doc.Players.Count>2048
            ||doc.Players.Any(p=>ScenePlayerUid.Normalize(p.Key)!=p.Key||p.Value==null||!ValidName(p.Value.Name)))
            throw new InvalidDataException("演员资料格式或账号不匹配");
        return new(doc.Players,StringComparer.Ordinal);
    }
    private void Rebuild()
    {
        var present=Rows.Where(r=>ScenePlayerUid.Normalize(r.Entry.Uid)!=null).ToDictionary(r=>r.Entry.Uid,StringComparer.Ordinal);
        Items=present.Select(p=>{
            var profile=_profiles.GetValueOrDefault(p.Key)??new(p.Value.Name);
            return new CameraActorItem(p.Key,p.Value.Name,profile.Starred,profile.RouteVisible,profile.ManualVisible,p.Value.Entry);
        }).Concat(_profiles.Where(p=>p.Value.Starred&&!present.ContainsKey(p.Key))
            .Select(p=>new CameraActorItem(p.Key,p.Value.Name,true,p.Value.RouteVisible,p.Value.ManualVisible,null))).ToArray();
        _route=Ready?Rows.Where(r=>_profiles.GetValueOrDefault(r.Entry.Uid??"")?.RouteVisible==true).ToArray():[];
        _manual=Ready?Rows.Where(r=>_profiles.GetValueOrDefault(r.Entry.Uid??"")?.ManualVisible==true).ToArray():[];
    }
    internal CameraPlayerRow[] Filter(bool route)=>route?_route:_manual;
    internal bool Update(string uid,string name=null,bool? starred=null,bool? routeVisible=null,bool? manualVisible=null)
    {
        uid=ScenePlayerUid.Normalize(uid);
        var item=Items.FirstOrDefault(p=>p.Uid==uid);
        // 新条目只能来自经过校验的在场名单；离场星标可以取消或改名。
        if(!Ready||uid==null||item==null){Notice="请等待当前账号的有效演员列表。";return false;}
        var profile=_profiles.GetValueOrDefault(uid)??new(item.Name);
        var value=profile with{Name=(name??profile.Name).Trim(),Starred=starred??profile.Starred,
            RouteVisible=routeVisible??profile.RouteVisible,ManualVisible=manualVisible??profile.ManualVisible};
        if(!ValidName(value.Name)){Notice="昵称需为 1～40 个字符，不能含控制字符。";return false;}
        if(value==profile)return true;
        var next=new Dictionary<string,CameraActorProfile>(_profiles,StringComparer.Ordinal){[uid]=value};
        if(next.Count>2048){Notice="最多保存 2048 位演员资料。";return false;}
        string temporary=_path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            Read();Directory.CreateDirectory(_root);
            File.WriteAllText(temporary,JsonSerializer.Serialize(new Document(2,_owner,next),new JsonSerializerOptions{WriteIndented=true}),new UTF8Encoding(false));
            File.Move(temporary,_path,true);_profiles=next;
            Rows=Rows.Select(r=>r.Entry.Uid==uid?r with{Name=value.Name,Starred=value.Starred}:r).ToArray();Rebuild();
            Notice="演员资料已自动保存";return true;
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException){
            Notice="演员资料未保存："+ex.Message;return false;
        }finally{try{if(File.Exists(temporary))File.Delete(temporary);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
}

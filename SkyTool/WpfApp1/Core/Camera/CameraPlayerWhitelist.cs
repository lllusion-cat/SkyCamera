using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace InfiniteEnergy.Camera;

internal sealed record CameraPlayerWhitelistItem(string Uid,string Name,bool Present,bool Selected)
{
    public string Label => Name+(Present?"":" · 不在当前场景");
}

// 每个本地账号独立保存。仅控制两套 WPF 三维预览，不改变完整名单或原生追踪。
internal sealed class CameraPlayerWhitelist(string root=null)
{
    private sealed record Document(int Version,string Owner,Dictionary<string,string> Players);
    private readonly string _root=root??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SkySaki","SkyCamera","player-whitelists");
    private Dictionary<string,string> _selected=new(StringComparer.Ordinal);
    private string _owner,_path;
    private bool _loaded;
    private CameraPlayerRow[] _lastRows,_filtered=Array.Empty<CameraPlayerRow>();
    internal string Notice { get; private set; }="先获取当前场景人物；仅勾选白名单中的人物会显示，自动保存。";
    internal bool Ready=>_loaded&&_owner!=null;
    internal void Apply(ScenePlayerSnapshot snapshot)
    {
        string owner=snapshot.Available?ScenePlayerUid.Normalize(snapshot.Players.SingleOrDefault(p=>p.IsLocal)?.Uid):null;
        if(owner==null) { _loaded=false;_lastRows=null;return; }
        if(_owner==owner&&_loaded)return;
        if(_owner!=owner){_selected=new(StringComparer.Ordinal);_owner=owner;}
        _loaded=false;
        _lastRows=null;
        _path=Path.Combine(_root,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(owner)))+".json");
        try {
            _selected=Read();_loaded=true;
            Notice="仅显示白名单人物 · 两套三维预览共用 · 按账号自动保存";
        } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) {
            _selected=new(StringComparer.Ordinal);Notice="白名单读取失败，原文件已保留："+ex.Message;
        }
    }
    private Dictionary<string,string> Read()
    {
        if(!File.Exists(_path))return new(StringComparer.Ordinal);
        if(new FileInfo(_path).Length>256*1024)throw new InvalidDataException("白名单文件过大");
        var doc=JsonSerializer.Deserialize<Document>(File.ReadAllText(_path));
        if(doc?.Version!=1||doc.Owner!=_owner||doc.Players==null||doc.Players.Count>2048
            ||doc.Players.Any(p=>ScenePlayerUid.Normalize(p.Key)!=p.Key||string.IsNullOrWhiteSpace(p.Value)||p.Value.Length>40||p.Value.Any(char.IsControl)))
            throw new InvalidDataException("白名单格式或账号不匹配");
        return new(doc.Players,StringComparer.Ordinal);
    }
    internal bool Contains(string uid)=>Ready&&uid!=null&&_selected.ContainsKey(uid);
    internal CameraPlayerRow[] Filter(CameraPlayerRow[] rows)
    {
        if(!Ready)return Array.Empty<CameraPlayerRow>();
        if(!ReferenceEquals(rows,_lastRows)){_lastRows=rows;_filtered=rows.Where(r=>Contains(r.Entry.Uid)).ToArray();}
        return _filtered;
    }
    internal CameraPlayerWhitelistItem[] Items(CameraPlayerRow[] rows)
    {
        if(!Ready)return Array.Empty<CameraPlayerWhitelistItem>();
        var present=rows.Where(r=>ScenePlayerUid.Normalize(r.Entry.Uid)!=null).ToDictionary(r=>r.Entry.Uid,StringComparer.Ordinal);
        return present.Select(p=>new CameraPlayerWhitelistItem(p.Key,p.Value.Name,true,Contains(p.Key)))
            .Concat(_selected.Where(p=>!present.ContainsKey(p.Key)).Select(p=>new CameraPlayerWhitelistItem(p.Key,p.Value,false,true))).ToArray();
    }
    internal bool Set(string uid,string name,bool enabled)
    {
        uid=ScenePlayerUid.Normalize(uid);
        if(!Ready||uid==null) {Notice="请先获取有效的本地账号 UID 和场景人物。";return false;}
        var next=new Dictionary<string,string>(_selected,StringComparer.Ordinal);
        name=(name??"玩家").Trim();
        if(name.Length is <1 or >40||name.Any(char.IsControl)){Notice="白名单名称无效。";return false;}
        if(enabled)next[uid]=name;else next.Remove(uid);
        if(next.Count>2048){Notice="白名单最多保存 2048 人。";return false;}
        string temporary=_path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            // 再验证现有文件；损坏文件不可被一次勾选静默覆盖。
            Read();Directory.CreateDirectory(_root);
            File.WriteAllText(temporary,JsonSerializer.Serialize(new Document(1,_owner,next),new JsonSerializerOptions{WriteIndented=true}),new UTF8Encoding(false));
            File.Move(temporary,_path,true);_selected=next;_lastRows=null;
            Notice="白名单已自动保存 · 两套三维预览共用";return true;
        } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) {
            Notice="白名单未保存："+ex.Message;return false;
        } finally {try{if(File.Exists(temporary))File.Delete(temporary);}catch(IOException){}catch(UnauthorizedAccessException){} }
    }
}

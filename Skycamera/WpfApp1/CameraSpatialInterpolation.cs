#nullable enable
using System.Numerics;
using InfiniteEnergy.Camera;

namespace WpfApp1;

internal sealed class CameraSpatialInterpolation
{
    internal sealed record Glyph(string Identity,string Name,bool Local,Vector3 Position);
    private sealed record Motion(Glyph Glyph,Vector3 From,Vector3 To,double Start,double Duration);
    private readonly Dictionary<string,Motion> _items=new(StringComparer.Ordinal);
    private string? _scope;
    private double _sampleTime;
    internal int Count=>_items.Count;
    internal bool Moving(double now)=>_items.Values.Any(m=>now<m.Start+m.Duration&&m.From!=m.To);
    internal void Update(string scope,CameraPlayerRow[] rows,double now)
    {
        if(scope!=_scope){_items.Clear();_scope=scope;_sampleTime=now;}
        double duration=Math.Clamp(now-_sampleTime,.06,.25);_sampleTime=now;
        var keep=new HashSet<string>(StringComparer.Ordinal);
        foreach(var row in rows)
        {
            var e=row.Entry;string id=e.SessionIdentity;
            var position=new Vector3(e.X,e.Y,e.Z);
            if(string.IsNullOrEmpty(id)||!float.IsFinite(e.X)||!float.IsFinite(e.Y)||!float.IsFinite(e.Z)||!keep.Add(id))continue;
            Vector3 from=position;
            if(_items.TryGetValue(id,out var old))
            {
                from=At(old,now);
                // A portal/teleport must not animate an avatar through the map.
                if(Vector3.DistanceSquared(from,position)>25*25)from=position;
            }
            var glyph=new Glyph(id,row.Name,e.IsLocal,position);
            _items[id]=new(glyph,from,position,now,duration);
        }
        foreach(string departed in _items.Keys.Where(id=>!keep.Contains(id)).ToArray())_items.Remove(departed);
    }
    private static Vector3 At(Motion m,double now)
    {
        float t=(float)Math.Clamp((now-m.Start)/m.Duration,0,1);
        return Vector3.Lerp(m.From,m.To,t*t*(3-2*t));
    }
    internal Glyph[] Sample(double now)=>_items.Values.Select(m=>m.Glyph with{Position=At(m,now)}).ToArray();
}

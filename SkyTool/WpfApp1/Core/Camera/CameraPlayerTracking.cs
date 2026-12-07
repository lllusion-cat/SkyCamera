using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace InfiniteEnergy.Camera;

internal enum CameraPlayerTrackOwner { None, Motion, Route }
internal enum CameraPlayerBody { Upper, Lower }
// The actor position is at the chest. Keep stored heights as offsets from
// that position for compatibility; only the UI uses a feet-relative scale.
internal static class CameraPlayerGeometry
{
    internal const float FeetOffset = -1.05f;
    internal const float MaximumHeight = 3f;
    internal static Vector3 Feet(Vector3 position) => position + Vector3.UnitY * FeetOffset;
    internal static double HeightFromFeet(float height) => Math.Round((double)height - FeetOffset, 4);
    internal static float HeightFromActor(double height) => (float)Math.Round(height + FeetOffset, 4);
    internal static bool ValidHeight(float height) => float.IsFinite(height) && height >= FeetOffset && height <= MaximumHeight;
}
internal sealed record CameraPlayerTrackChoice(string Identity = null, CameraPlayerBody Body = CameraPlayerBody.Upper,
    float Height = 1.2f, bool Soft = false);
internal sealed record CameraPlayerTrackRequest(CameraPlayerTrackOwner Owner = CameraPlayerTrackOwner.None,
    ScenePlayerEntry Player = null, float Height = 1.2f, bool Soft = false);
internal sealed record CameraPlayerRow(ScenePlayerEntry Entry, string Name)
{
    public bool Starred {get;init;}
    public string Display => $"{Name} · {Entry.Distance:0.0} m";
}
internal interface ICameraPlayerTrackingController
{
    ScenePlayerSnapshot ReadScenePlayers(CancellationToken token);
    void SetPlayerTracking(CameraPlayerTrackRequest request);
    string PlayerTrackingNotice { get; }
    bool PlayerTrackingActive { get; }
}

// UI-thread owned, per-account and intentionally never serialized. A departing
// identity loses its alias and selection even when another player reuses its slot.
internal sealed class CameraPlayerTrackingSession
{
    internal CameraPlayerRow[] Rows { get; private set; } = Array.Empty<CameraPlayerRow>();
    internal CameraPlayerTrackChoice Motion { get; private set; } = new();
    internal CameraPlayerTrackChoice Route { get; private set; } = new();
    internal CameraPlayerTrackOwner Owner { get; private set; }
    private string _scene;
    internal string SceneKey => _scene;
    internal CameraPlayerTrackChoice Choice(CameraPlayerTrackOwner owner) => owner == CameraPlayerTrackOwner.Route ? Route : Motion;
    internal void Clear()
    { Rows=Array.Empty<CameraPlayerRow>(); Motion=new(); Route=new(); Owner=CameraPlayerTrackOwner.None; _scene=null; }
    internal void Apply(ScenePlayerSnapshot snapshot,CameraPlayerRow[] actors=null)
    {
        if (!snapshot.Available) { Clear(); return; }
        string scene=$"{snapshot.ProcessId}:{snapshot.MapKey}:{snapshot.Players.FirstOrDefault()?.Target?.Context}:{snapshot.Players.FirstOrDefault()?.Target?.Manager}";
        if (_scene!=scene) Clear();
        _scene=scene;
        var names=Rows.ToDictionary(r=>r.Entry.SessionIdentity,r=>r.Name,StringComparer.Ordinal);
        Rows=actors??snapshot.Players.Select(p=>new CameraPlayerRow(p,names.GetValueOrDefault(p.SessionIdentity,p.DisplayName))).ToArray();
        if (!Rows.Any(r=>r.Entry.SessionIdentity==Motion.Identity)) Motion=Motion with { Identity=null };
        if (!Rows.Any(r=>r.Entry.SessionIdentity==Route.Identity)) Route=Route with { Identity=null };
        if (Owner!=CameraPlayerTrackOwner.None && Choice(Owner).Identity==null) Owner=CameraPlayerTrackOwner.None;
    }
    internal void Select(CameraPlayerTrackOwner owner,string identity)
    {
        if (!Rows.Any(r=>r.Entry.SessionIdentity==identity)) identity=null;
        Set(owner,Choice(owner) with {Identity=identity});
        // A different selection is reviewable before it takes over the camera.
        if(Owner==owner) Owner=CameraPlayerTrackOwner.None;
    }
    private void Set(CameraPlayerTrackOwner owner,CameraPlayerTrackChoice choice)
    { if(owner==CameraPlayerTrackOwner.Route)Route=choice;else Motion=choice; }
    internal void Configure(CameraPlayerTrackOwner owner,CameraPlayerBody body,float height,bool soft)
    {
        if(!Enum.IsDefined(body)||!CameraPlayerGeometry.ValidHeight(height)) throw new ArgumentOutOfRangeException(nameof(height));
        Set(owner,Choice(owner) with {Body=body,Height=height,Soft=soft});
    }
    internal bool Enable(CameraPlayerTrackOwner owner,bool enabled)
    {
        if(owner is not (CameraPlayerTrackOwner.Motion or CameraPlayerTrackOwner.Route))return false;
        if(!enabled){if(Owner==owner)Owner=CameraPlayerTrackOwner.None;return true;}
        if(!Rows.Any(r=>r.Entry.SessionIdentity==Choice(owner).Identity))return false;
        Owner=owner;return true;
    }
    internal void Rename(string identity,string name)
    {
        name=(name??"").Trim();if(name.Length is <1 or >40)throw new InvalidDataException("临时名称需为 1～40 个字符。");
        Rows=Rows.Select(r=>r.Entry.SessionIdentity==identity?r with{Name=name}:r).ToArray();
    }
    internal void UseActorRows(CameraPlayerRow[] rows)=>Rows=rows;
    internal CameraPlayerTrackRequest Request => Owner==CameraPlayerTrackOwner.None ? new() : new(Owner,
        Rows.FirstOrDefault(r=>r.Entry.SessionIdentity==Choice(Owner).Identity)?.Entry,Choice(Owner).Height,Choice(Owner).Soft);
}

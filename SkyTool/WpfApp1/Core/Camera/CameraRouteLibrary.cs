using System;
using System.IO;
using System.Linq;

namespace InfiniteEnergy.Camera;

internal sealed record CameraRouteTrack(Guid Id,string Name,CameraRoute Route,Guid? SelectedPoint=null)
{
    public override string ToString()=>Name;
    internal void Validate()
    {
        if(Id==Guid.Empty||Route==null)throw new InvalidDataException("轨迹记录无效");
        CameraShot.ValidName(Name);Route.Validate();
        if(SelectedPoint.HasValue&&!Route.Points.Any(p=>p.Id==SelectedPoint))throw new InvalidDataException("轨迹选中的关键帧无效");
    }
}
internal sealed record CameraRouteLibrary(CameraRouteTrack[] Tracks,Guid Selected)
{
    internal const int MaximumTracks=32;
    internal CameraRouteTrack Current=>Tracks.First(t=>t.Id==Selected);
    internal static CameraRouteLibrary Create(CameraRoute route=null)
    {
        var track=new CameraRouteTrack(Guid.NewGuid(),"轨迹 1",route??CameraRoute.Empty);
        return new(new[]{track},track.Id);
    }
    internal void Validate()
    {
        if(Tracks==null||Tracks.Length<1||Tracks.Length>MaximumTracks||Tracks.Any(t=>t==null)
            ||Tracks.Select(t=>t.Id).Distinct().Count()!=Tracks.Length||!Tracks.Any(t=>t.Id==Selected))
            throw new InvalidDataException("轨迹列表无效，最多保存 32 条轨迹");
        foreach(var track in Tracks)track.Validate();
        if(Tracks.Select(t=>t.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Tracks.Length)
            throw new InvalidDataException("轨迹名称不能重复");
    }
    internal string AvailableName(string stem)
    {
        if(stem.Length>32)stem=stem[..32];
        var used=Tracks.Select(t=>t.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(!used.Contains(stem))return stem;
        for(int n=2;;n++){string name=stem+" "+n;if(!used.Contains(name))return name;}
    }
}

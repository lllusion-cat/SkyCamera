using System;

namespace InfiniteEnergy.Camera;

internal sealed partial class CameraSceneController
{
    private CameraRoute _publishedVisualRoute;
    private bool _publishedVisualPath, _publishedVisualCameras;
    private int _visualSlot;
    private uint _visualSequence;
    internal void PublishVisuals(CameraRoute route, bool path, bool cameras)
    {
        if(_cave==0)return;
        if(route==null||!path&&!cameras) { memory.Write(State+CameraSceneLayout.VisualShared,BitConverter.GetBytes(0L)); _publishedVisualRoute=null; return; }
        if(ReferenceEquals(route,_publishedVisualRoute)&&path==_publishedVisualPath&&cameras==_publishedVisualCameras)return;
        var lines=CameraRouteVisuals.Build(route,path,cameras); _visualSequence+=2;
        long address=State+CameraSceneLayout.VisualSnapshots+_visualSlot*CameraRouteVisuals.SnapshotBytes;
        var bytes=CameraRouteVisuals.Encode(lines,_visualSequence-1);
        memory.Write(address,bytes); memory.Write(address,BitConverter.GetBytes(_visualSequence));
        memory.Write(State+CameraSceneLayout.VisualShared,BitConverter.GetBytes(address));
        _visualSlot=1-_visualSlot; _publishedVisualRoute=route; _publishedVisualPath=path; _publishedVisualCameras=cameras;
    }
}

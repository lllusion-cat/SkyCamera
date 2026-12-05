namespace InfiniteEnergy.Camera;

internal enum CameraFocusStatus { Off, Waiting, Active, NearTarget, NeedsReset, Paused }
internal interface ICameraFocusTargetController
{
    CameraRouteTarget ReadFocusTarget(System.Threading.CancellationToken token);
}

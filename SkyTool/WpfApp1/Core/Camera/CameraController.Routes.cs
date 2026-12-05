using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace InfiniteEnergy.Camera;
internal sealed partial class CameraController : ICameraRouteController
{
    private CameraRouteProtocol _routes;
    public CameraRouteProgress ReadRoute()=>_routes?.Read()??new();
    public void StartRoute(CameraRoute route,CancellationToken token)
    {
        route.Validate(true);token.ThrowIfCancellationRequested();
        if(ReadOrbit().Active)throw new InvalidOperationException("请先停止定距环绕。");
        var s=RequireShotSession();
        PrepareRoutePlayers(route,s.Actor.Context,s.Actor.Player,s.Actor.Position,token);
        if(_zoomClock==0){_zoomClock=_memory.ResolvePerformanceCounter();_memory.Write(_cave+4160,BitConverter.GetBytes(_zoomClock));_memory.Write(_cave+4224,BitConverter.GetBytes(Stopwatch.Frequency));}
        _routes.Start(route,s.Actor.Context,s.Actor.Player,s.Actor.Position,s.Camera,s.Node,s.Map,token);
        try{RequireSame(s);}catch{_routes.Disarm();throw;}
    }
    public void RouteCommand(int command,CancellationToken token)
    {
        if(_routes==null)throw new InvalidDataException("请先开启相机注入");
        if(command!=4)RequireShotSession();
        _routes.Command(command,token);
    }
}

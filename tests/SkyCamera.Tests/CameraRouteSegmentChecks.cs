using System.Numerics;
using System.Text.Json;
using InfiniteEnergy.Camera;

internal static class CameraRouteSegmentChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var original=CameraRouteChecks.Line();
        var point=original.Points[0];
        check(point.TargetKind==CameraRouteLook.None&&(point with{Aim=CameraRouteAim.Strict}).TargetKind==CameraRouteLook.Fixed
            &&(point with{Aim=CameraRouteAim.Soft}).NativeAim==2,"legacy recorded and fixed aim settings retain their meaning");
        check((point with{Look=CameraRouteLook.None,Aim=CameraRouteAim.Soft}).NativeAim==0
            &&(point with{Look=CameraRouteLook.Player,Aim=CameraRouteAim.Strict}).NativeAim==3
            &&(point with{Look=CameraRouteLook.Player,Aim=CameraRouteAim.Soft}).NativeAim==4,"per-segment target kind and strict or soft follow encode independently");
        var player=point with{Look=CameraRouteLook.Player,PlayerIdentity="session-player",PlayerBody=CameraPlayerBody.Lower,PlayerHeight=.65f,Aim=CameraRouteAim.Soft};
        var loaded=JsonSerializer.Deserialize<CameraRoutePoint>(JsonSerializer.Serialize(player));
        check(loaded.TargetKind==CameraRouteLook.Player&&loaded.PlayerIdentity==null&&loaded.PlayerBody==CameraPlayerBody.Lower
            &&loaded.PlayerHeight==.65f&&loaded.Aim==CameraRouteAim.Soft,"serialized keyframes keep player mode and body settings without persisting session identities");
        bool rejected=false;try{(original with{Points=[loaded,original.Points[1]]}).Validate(true);}catch(System.IO.InvalidDataException){rejected=true;}
        check(rejected,"reloaded character segments require selecting a live scene player before playback");
        var cut=original with{Points=[point with{Path=CameraRoutePath.Cut},original.Points[1] with{Pose=original.Points[1].Pose with{Zoom=.9f,Roll=1.5f,Blur=.8f,Brightness=.2f}}]};
        foreach(float t in new[]{0f,.25f,.5f,.999999f})
            check(cut.SamplePosition(0,t)==CameraRoute.V(point.Pose)&&Enumerable.Range(0,6).All(c=>cut.SampleChannel(0,c,t)==cut.SampleChannel(0,c,0)),"cut holds position and every optical channel before its deadline: "+t);
        check(cut.SamplePosition(0,1)==CameraRoute.V(cut.Points[1].Pose)&&cut.SampleChannel(0,2,1)==1.5f&&cut.SampleChannel(0,3,1)==.9f
            &&cut.Arc(0).All(x=>x==0),"cut switches to exact next keyframe parameters at the deadline without a travel arc");
        var smooth=original with{Points=[point with{Ease=CameraRouteEase.Smooth},original.Points[1] with{Path=CameraRoutePath.Cut,Pose=original.Points[1].Pose with{Zoom=.7f}},
            original.Points[1] with{Id=Guid.NewGuid(),Pose=original.Points[1].Pose with{X=1000,Zoom=.1f}}]};
        check(Vector3.Distance(smooth.SamplePosition(0,.999f),smooth.SamplePosition(0,1))<.0001f
            &&Math.Abs(smooth.SampleChannel(0,3,.999f)-.7f)<.0001f,"smooth segments stop at an adjacent cut without inheriting teleport velocity");
        var curve=smooth with{Points=smooth.Points.Select(p=>p with{Ease=CameraRouteEase.Linear,Path=p.Path==CameraRoutePath.Cut?p.Path:CameraRoutePath.Curve}).ToArray()};
        var differentCut=curve with{Points=curve.Points.Select((p,i)=>i==2?p with{Pose=p.Pose with{X=-1000,Z=500}}:p).ToArray()};
        check(curve.Position(0,.5f)==differentCut.Position(0,.5f),"a later teleport destination cannot distort the preceding curve tangent");
    }

    internal static void Native(Action<bool,string> check,Action<CameraRoute> start,Action<long> step,
        Func<Vector3> position,Func<Vector3> direction,Func<int,float> channel,Action stop)
    {
        var original=CameraRouteChecks.Line(.5f);
        var cut=original with{Points=[original.Points[0] with{Path=CameraRoutePath.Cut,Hold=.25f},original.Points[1] with{Hold=.5f,
            Pose=original.Points[1].Pose with{ForwardX=1,ForwardZ=0,Roll=1.2f,Zoom=.9f,Blur=.8f,Brightness=.2f}}]};
        start(cut);step(250000);step(250000);step(249999);
        check(position()==Vector3.Zero&&direction()==Vector3.UnitZ&&channel(0x134)==.4f&&channel(0x128)==0,
            "compiled cut holds its source pose and optics for the full hold plus segment duration");
        step(2);
        check(position()==new Vector3(10,0,0)&&Vector3.Distance(direction(),Vector3.UnitX)<.0001f&&Math.Abs(channel(0x128)-1.2f)<.0001f
            &&channel(0x134)==.9f&&channel(0x154)==.8f&&channel(0x164)==.2f,"compiled cut switches position, orientation, roll and optics together at the boundary");stop();
        var mixed=original with{Points=[original.Points[0] with{Look=CameraRouteLook.Fixed,Aim=CameraRouteAim.Strict},original.Points[1] with{Hold=.5f,Look=CameraRouteLook.None,Aim=CameraRouteAim.Soft}]};
        start(mixed);step(250000);
        var targetDirection=Vector3.Normalize(mixed.Target.Position-position());
        check(Vector3.Distance(direction(),targetDirection)>.01f&&Vector3.Distance(direction(),Vector3.UnitZ)>.01f,
            "unlocking blends the strict target and recorded view during the segment");
        step(240000);var approaching=direction();
        check(Vector3.Distance(approaching,Vector3.UnitZ)<.0001f,"unlocking approaches the destination before its boundary");
        step(10001);check(Vector3.Distance(direction(),Vector3.UnitZ)<.0001f,"no-target segment uses recorded direction despite a stored soft-follow preference");stop();
        mixed=mixed with{Points=[mixed.Points[0] with{Look=CameraRouteLook.None,Aim=CameraRouteAim.Strict},mixed.Points[1] with{Look=CameraRouteLook.Fixed,Aim=CameraRouteAim.Strict}]};
        start(mixed);step(250000);
        check(Vector3.Distance(direction(),Vector3.UnitZ)>.01f&&Vector3.Distance(direction(),Vector3.Normalize(mixed.Target.Position-position()))>.01f,
            "enabling a lock blends toward the destination during the segment");
        step(249999);var before=direction();step(2);
        check(Vector3.Distance(before,direction())<.0001f,"enabling a strict lock has no angular jump at its boundary");stop();
        foreach(int fps in CameraRecordingRates.Values){
            start(mixed);long elapsed=0;
            for(int n=1;n<=fps;n++){long next=(long)Math.Round(n*500000.0/fps);step(next-elapsed);elapsed=next;}
            check(Vector3.Distance(direction(),Vector3.Normalize(mixed.Target.Position-position()))<.0001f,
                "lock blend reaches the same final orientation at recording rate "+fps);stop();
        }
        var final=mixed with{Points=[mixed.Points[0],mixed.Points[1] with{Hold=0}]};
        start(final);step(499999);before=direction();step(2);
        check(Vector3.Distance(before,direction())<.0001f,"zero-hold final keyframe completes its lock blend before playback ends");stop();
        var seam=original with{Target=new("CandleSpace",-.349f,0,-20),Points=[
            original.Points[0] with{Pose=original.Points[0].Pose with{ForwardX=.0174524f,ForwardZ=-.9998477f}},
            original.Points[1] with{Pose=original.Points[1].Pose with{X=0},Look=CameraRouteLook.Fixed,Aim=CameraRouteAim.Strict,Hold=.5f}]};
        start(seam);step(250000);check(direction().Z<-.999f,"lock blending takes the short angular path across the 180 degree seam");stop();
        start(mixed);step(250000);var middle=direction();
        step(0);check(Vector3.Distance(middle,direction())<.0001f,"zero elapsed route time cannot advance the lock transition");stop();
    }
}

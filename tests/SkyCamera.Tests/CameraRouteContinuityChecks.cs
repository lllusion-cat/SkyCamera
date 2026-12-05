using System.Numerics;
using InfiniteEnergy.Camera;

internal static class CameraRouteContinuityChecks
{
    private static CameraRigPose Pose(float x,float y,float z,float yaw,float zoom,float roll=0)=>
        new(x,y,z,MathF.Sin(yaw),0,MathF.Cos(yaw),roll,zoom,zoom,1-zoom,1);
    private static CameraRoute Uneven()=>new(new[]{
        new CameraRoutePoint(Guid.NewGuid(),"开场","CandleSpace",Pose(0,0,0,2.9f,.1f,3),Duration:1.1f),
        new CameraRoutePoint(Guid.NewGuid(),"连续过点","CandleSpace",Pose(10,4,0,-3.1f,.45f,-3),Duration:2.7f),
        new CameraRoutePoint(Guid.NewGuid(),"收尾","CandleSpace",Pose(70,-3,30,-2.7f,.9f,-2.8f))});
    private static float Wrap(float value){if(value>MathF.PI)value-=2*MathF.PI;if(value< -MathF.PI)value+=2*MathF.PI;return value;}
    internal static void Run(Action<bool,string> check)
    {
        var route=Uneven();float h=.002f;
        var p=CameraRoute.V(route.Points[1].Pose);
        var before=route.SamplePosition(0,1-h/route.Points[0].Duration);var after=route.SamplePosition(1,h/route.Points[1].Duration);
        var incoming=(p-before)/h;var outgoing=(after-p)/h;
        check(incoming.Length()>1&&Vector3.Distance(incoming,outgoing)<.005f,"unequal lengths and durations share physical velocity at a smooth spatial knot");
        // The old per-segment 1x distance slopes would jump from ~10 to ~25
        // units/s at this knot, despite matching geometric tangent directions.
        for(int channel=0;channel<6;channel++){
            float a=route.SampleChannel(0,channel,1-h/1.1f),b=route.SampleChannel(0,channel,1),c=route.SampleChannel(1,channel,h/2.7f);
            float left=channel is 0 or 2?Wrap(b-a):b-a,right=channel is 0 or 2?Wrap(c-b):c-b;
            check(Math.Abs((left-right)/h)<.001,"recorded angle or optical rate remains continuous across a nonuniform smooth knot: "+channel);
        }
        var held=route with{Points=route.Points.Select((x,i)=>i==1?x with{Hold=.4f}:x).ToArray()};
        check(Vector3.Distance(held.SamplePosition(0,.999f),p)<.0001f&&Vector3.Distance(held.SamplePosition(1,.001f),p)<.0001f,
            "an explicit hold eases both arrival and departure to rest without deleting the hold");
        var repeated=route with{Points=route.Points.Select((x,i)=>i==1?x with{Pose=x.Pose with{X=0,Y=0,Z=0}}:x).ToArray()};
        check(repeated.SamplePosition(0,.3f)==Vector3.Zero&&float.IsFinite(repeated.SampleChannel(0,3,.9f)),"repeated positions preserve stationary optical transitions and finite tangents");
        var reverse=route with{Points=route.Points.Select((x,i)=>x with{Pose=x.Pose with{X=i==1?10:0,Y=0,Z=0}}).ToArray()};
        check(Enumerable.Range(0,201).All(n=>{float x=reverse.SamplePosition(n<=100?0:1,(n%101)/100f).X;return x>=-.00001&&x<=10.00001;}),"a reversing path eases to a turn without overshooting either end");
        bool bounded=true;
        var extreme=route with{Points=route.Points.Select((x,i)=>x with{Duration=i==0?.2f:600,Pose=x.Pose with{Zoom=i==1?1:0,Blur=i==1?0:1,Brightness=i==1?1:0}}).ToArray()};
        for(int i=0;i<2;i++)for(int n=0;n<=1000;n++)for(int channel=3;channel<6;channel++){float value=extreme.SampleChannel(i,channel,n/1000f);bounded&=value>=0&&value<=1;}
        check(bounded,"extreme duration differences and optical reversals stay within native optical bounds");
        var straight=route with{Points=route.Points.Select(x=>x with{Path=CameraRoutePath.Straight}).ToArray()};
        check(Vector3.Distance(straight.SamplePosition(0,.5f),p*.5f)<.0001f,"an explicit straight corner retains its exact path and slows smoothly before turning");
        var offset=route with{Points=route.Points.Select(x=>x with{Pose=x.Pose with{X=x.Pose.X+10000,Y=x.Pose.Y+10000,Z=x.Pose.Z+10000}}).ToArray()};
        check(Vector3.Distance(offset.SamplePosition(0,.99999f),p+new Vector3(10000))<.002,"large world coordinates do not amplify polynomial cancellation near a keyframe");
    }
    internal static void Native(Action<bool,string> check,Action<CameraRoute> start,Action<long> step,Func<Vector3> position,Func<int,float> read,Action stop)
    {
        foreach(int fps in CameraRecordingRates.Values){
            var route=Uneven();start(route);long elapsed=0;
            void To(long target){while(elapsed<target){long dt=Math.Min(target-elapsed,100000);step(dt);elapsed+=dt;}}
            long h=(long)Math.Round(1000000.0/fps),join=1100000;
            To(join-h);var left=position();float[] a={read(0x100),read(0x108),read(0x130),read(0x150),read(0x160)};
            To(join);var center=position();float[] b={read(0x100),read(0x108),read(0x130),read(0x150),read(0x160)};
            To(join+h);var right=position();float[] c={read(0x100),read(0x108),read(0x130),read(0x150),read(0x160)};
            float seconds=h/1000000f;var v0=(center-left)/seconds;var v1=(right-center)/seconds;
            check(Vector3.Distance(center,CameraRoute.V(route.Points[1].Pose))<.0001&&v0.Length()>1&&Vector3.Distance(v0,v1)<.06,
                "production native playback crosses a nonuniform smooth keyframe without a speed step or stop: "+fps+" FPS");
            bool continuous=true;for(int channel=0;channel<a.Length;channel++){
                float x=channel<2?Wrap(b[channel]-a[channel]):b[channel]-a[channel],y=channel<2?Wrap(c[channel]-b[channel]):c[channel]-b[channel];
                continuous&=Math.Abs((x-y)/seconds)<.008;
            }
            check(continuous,"production yaw seam, roll, zoom, blur and brightness share smooth rates at a keyframe: "+fps+" FPS");
            check(Vector3.Distance(right,route.SamplePosition(1,seconds/2.7f))<.001,"3D preview and native continuous interpolation agree after a keyframe: "+fps+" FPS");
            stop();
        }
        var hold=Uneven();hold=hold with{Points=hold.Points.Select((p,i)=>i==1?p with{Hold=.4f}:p).ToArray()};start(hold);
        for(int i=0;i<13;i++)step(100000);
        check(Vector3.Distance(position(),CameraRoute.V(hold.Points[1].Pose))<.0001,"continuous native interpolation retains explicit intermediate keyframe holds");stop();
        var range=Uneven();range=range with{Points=range.Points.Select((p,i)=>p with{Duration=.2f,Pose=p.Pose with{Zoom=i==1?1:0,Blur=i==1?0:1}}).ToArray()};start(range);
        bool valid=true;for(int i=0;i<40;i++){step(10000);valid&=read(0x130)>=0&&read(0x130)<=1&&read(0x150)>=0&&read(0x150)<=1;}
        check(valid,"native optical extrema never overshoot their valid ranges near a short segment boundary");stop();
    }
}

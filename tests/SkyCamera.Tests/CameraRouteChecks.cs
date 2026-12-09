using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraRouteChecks
{
    private static CameraRigPose Pose(float x,float y=0,float z=0)=>new(x,y,z,0,0,1,0,.4f,.3f,.8f,1);
    internal static CameraRoute Line(float duration=1,CameraRouteAim aim=CameraRouteAim.Recorded)=>new(new[]{
        new CameraRoutePoint(Guid.NewGuid(),"起点","CandleSpace",Pose(0),duration,Path:CameraRoutePath.Straight,Ease:CameraRouteEase.Linear,Aim:aim),
        new CameraRoutePoint(Guid.NewGuid(),"终点","CandleSpace",Pose(10),Hold:0,Aim:aim)},new("CandleSpace",5,2,20));
    internal static void Run(Action<bool,string> check)
    {
        var route=Line();route.Validate(true);
        check(route.TotalSeconds==1&&CameraRouteProtocol.Offset+CameraRouteProtocol.Bytes<=4096,"route table is bounded to one existing data page");
        bool Bad(Action action){try{action();return false;}catch(Exception ex)when(ex is InvalidDataException or System.Text.Json.JsonException){return true;}}
        check(Bad(()=>CameraRoute.Empty.Validate(true))&&Bad(()=>(route with{Target=null,Points=route.Points.Select(p=>p with{Aim=CameraRouteAim.Strict}).ToArray()}).Validate(true)),"playback rejects insufficient frames and fixed target segments with no target");
        check(Bad(()=>(route with{Target=null,Points=new[]{route.Points[0],route.Points[1] with{Aim=CameraRouteAim.Soft}}}).Validate(true)),"final keyframe target requirement is validated before interpolation into it");
        foreach(var p in new[]{route.Points[0] with{Duration=float.NaN},route.Points[0] with{Hold=-1},route.Points[0] with{Duration=.1f},route.Points[0] with{Aim=(CameraRouteAim)5}})
            check(Bad(()=>p.Validate()),"invalid route segment settings rejected before publication");
        check(Bad(()=>(route with{Points=new[]{route.Points[0],route.Points[0]}}).Validate())&&Bad(()=>(route with{Points=new[]{route.Points[0],route.Points[1] with{Map="Prairie"}}}).Validate()),"duplicate IDs and cross-map routes rejected");
        var curve=new CameraRoute(new[]{route.Points[0] with{Path=CameraRoutePath.Curve,Ease=CameraRouteEase.Smooth},route.Points[1] with{Pose=Pose(10,5,20)},new CameraRoutePoint(Guid.NewGuid(),"第三帧","CandleSpace",Pose(20,2,0))});
        check(curve.Position(0,0)==Vector3.Zero&&curve.Position(0,1)==new Vector3(10,5,20)&&curve.Position(1,0)==curve.Position(0,1),"curve joins share exact keyframe positions");
        var left=(curve.Position(0,1)-curve.Position(0,.999f))/(.001f*curve.Points[0].Duration);var right=(curve.Position(1,.001f)-curve.Position(1,0))/(.001f*curve.Points[1].Duration);
        check(Vector3.Distance(left,right)<.2f,"curve tangents agree across continuous keyframe joins");
        check(Math.Abs(route.Arc(0)[8]-10)<.0001&&curve.Arc(0).Zip(curve.Arc(0).Skip(1),(a,b)=>b>=a).All(x=>x),"arc length bins are monotonic and preserve straight segment distances");
        CameraRouteContinuityChecks.Run(check);
        CameraRouteSegmentChecks.Run(check);
        string root=Path.Combine(Path.GetTempPath(),"camera-route-"+Guid.NewGuid().ToString("N"));var target=new GameProcessIdentity(99,888,"Sky","C:/game/Sky.exe","");
        try{
            var store=new CameraRouteStore(target,root);store.Save(curve with{Target=route.Target});var loaded=store.Load();
            check(loaded.Points.SequenceEqual(curve.Points)&&loaded.Target==route.Target,"route library round-trips ordered segment settings, optics and fixed target");
            check(new CameraRouteStore(target with{CreatedFileTime=889},root).Load().Points.Length==0&&new CameraRouteStore(target with{ProcessId=100},root).Load().Points.Length==0,"route libraries are isolated by process identity and game session");
            check(Bad(()=>store.Save(new(Enumerable.Repeat(curve.Points[0],25).ToArray())))&&store.Load().Points.Length==3,"invalid route cannot overwrite saved library");
            string file=Directory.GetFiles(root,"*.json").Single();File.WriteAllText(file,"{broken");check(Bad(()=>store.Load())&&File.ReadAllText(file)=="{broken","corrupt route file is preserved for recovery");
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    internal static void Native(Action<bool,string> check,long data,long context,long player,long scene,long camera,long node,long map,long module,
        Func<long,int,byte[]> read,Action<long,byte[]> write,Action<long> frame)
    {
        void I(long at,int v)=>write(at,BitConverter.GetBytes(v));void Q(long at,long v)=>write(at,BitConverter.GetBytes(v));void F(long at,float v)=>write(at,BitConverter.GetBytes(v));
        float R(long at)=>BitConverter.ToSingle(read(at,4));int RI(long at)=>BitConverter.ToInt32(read(at,4));
        void Raw(){F(node+0x130,1);F(node+0x134,2);F(node+0x138,3);F(node+0x140,0);F(node+0x144,0);F(node+0x148,1);}
        void Step(long elapsed=10000){Raw();I(data,120);frame(elapsed);}
        Vector3 Position()=>new(R(node+0x130),R(node+0x134),R(node+0x138));Vector3 Direction()=>new(R(node+0x140),R(node+0x144),R(node+0x148));
        bool auto=true;var protocol=new CameraRouteProtocol(read,(at,bytes)=>{write(at,bytes);if(auto&&at==data+928&&bytes.Length==4&&BitConverter.ToInt32(bytes) is >=1 and <=4)Step();},data,module);
        void Start(CameraRoute r)=>protocol.Start(r,context,player,scene,camera,node,"CandleSpace",CancellationToken.None);
        write(map,Encoding.UTF8.GetBytes("CurrentLevel=CandleSpace\n\0"));write(camera+0x38,new byte[]{4});
        I(data+392,0);I(data+264,0);I(data+136,0);I(data+144,0);I(data+56,0);F(data+4,0);
        foreach(int fps in CameraRecordingRates.Values){
            Start(Line());check(protocol.Read().Status==1&&Position()==Vector3.Zero,"native route start applies first keyframe with frame acknowledgement: "+fps);
            long sum=0;for(int i=1;i<=fps;i++){long next=(long)Math.Round(i*1000000.0/fps);Step(next-sum);sum=next;}
            Step(1);
            check(protocol.Read().Status==3&&Vector3.Distance(Position(),new(10,0,0))<.0001,"route reaches the same endpoint and duration at "+fps+" FPS");
            Step();check(Vector3.Distance(Position(),new(10,0,0))<.0001&&RI(data+816)==1,"completion returns native flight with final virtual position retained");
        }
        Start(Line(4));Step(200000);protocol.Command(2,CancellationToken.None);var paused=Position();double seconds=protocol.Read().Seconds;
        for(int i=0;i<30;i++)Step();
        check(protocol.Read().Status==2&&Position()==paused&&protocol.Read().Seconds==seconds,"pause holds displayed pose without advancing the route clock");
        protocol.Command(3,CancellationToken.None);Step(100000);check(protocol.Read().Status==1&&Position().X>paused.X,"resume advances from paused time without skipping elapsed pause");
        var before=Position();protocol.Command(4,CancellationToken.None);Step();check(!protocol.Active&&Vector3.Distance(before,Position())<.0001,"stop preserves the last view instead of snapping back to native position");
        check(Math.Abs(R(camera+0x120)-MathF.Atan2(Direction().X,Direction().Z))<.0001,"stop keeps native angular targets aligned with the displayed camera");
        var hold=Line() with{Points=Line().Points.Select((p,i)=>p with{Hold=i==0?.2f:.3f}).ToArray()};Start(hold);Step(100000);check(Position()==Vector3.Zero,"initial keyframe hold precedes segment travel");
        for(int i=0;i<12;i++)Step(100000);check(protocol.Active&&Position()==new Vector3(10,0,0),"final keyframe hold retains the ending pose before completion");
        for(int i=0;i<3;i++)Step(100000);check(protocol.Read().Status==3,"route completes after final keyframe hold");
        Start(Line(4,CameraRouteAim.Strict));for(int i=0;i<20;i++){Step();var desired=Vector3.Normalize(new Vector3(5,2,20)-Position());check(Vector3.Distance(Direction(),desired)<.0001,"strict route aim keeps immutable world target centered");}
        protocol.Command(4,CancellationToken.None);Start(Line(4,CameraRouteAim.Soft));var target=Line().Target;
        for(int i=0;i<120;i++)Step();
        check(protocol.Active&&RI(data+928+4)==1&&Direction().LengthSquared()>.999f,"soft route aim stays active across movement and keeps a unit direction");
        check(R(data+928+192+64)==target.X&&R(data+928+192+68)==target.Y&&R(data+928+192+72)==target.Z,"soft following never rewrites the stored fixed target");protocol.Command(4,CancellationToken.None);
        var route=Line(2);var p1=route.Points[0] with{Pose=Pose(0) with{ForwardX=.0174524f,ForwardZ=-.9998477f,Roll=3.1f}};var p2=route.Points[1] with{Pose=Pose(10) with{ForwardX=-.0174524f,ForwardZ=-.9998477f,Roll=-3.1f,Zoom=.8f,Blur=.9f,Brightness=.2f}};
        Start(route with{Points=new[]{p1,p2}});Step(500000);Step(500000);
        check(Math.Abs(R(node+0x154)+R(camera+0x128))<.00001f&&Math.Abs(R(node+0x154))>3.1f,"route roll interpolation reaches the actual photo-node compositor, including the 180-degree seam");
        check(Direction().Z<-.999f&&Math.Abs(R(camera+0x128))>3.1&&Math.Abs(R(camera+0x134)-.6f)<.0001&&Math.Abs(R(camera+0x154)-.6f)<.0001&&Math.Abs(R(camera+0x164)-.5f)<.0001,"native playback interpolates optics and takes shortest angular seams");protocol.Command(4,CancellationToken.None);
        Start(Line(4));Step(600000);check(protocol.Read().Status==2,"long frame stalls pause route instead of making a large spatial jump");protocol.Command(4,CancellationToken.None);
        foreach(int guard in Enumerable.Range(0,6)){
            Start(Line(4));
            if(guard==0)write(camera+0x38,new byte[]{1});
            if(guard==1)Q(player+0x38,scene-player-0x38+16);
            if(guard==2)write(map,Encoding.UTF8.GetBytes("CurrentLevel=Prairie\n\0"));
            if(guard==3)Q(data+16,context+16);
            if(guard==4){Raw();I(data,0);frame(10000);}else if(guard==5)I(data+928+8,25);
            if(guard!=4)Step();
            check(!protocol.Active&&RI(data+816)==0,"native route releases on mode, scene, map, owner, heartbeat or invalid count: "+guard);
            write(camera+0x38,new byte[]{4});Q(player+0x38,scene-player-0x38);Q(data+16,context);write(map,Encoding.UTF8.GetBytes("CurrentLevel=CandleSpace\n\0"));
        }
        Start(Line(4));F(data+928+192+24,float.PositiveInfinity);Step();check(protocol.Read().Status==4,"invalid native roll is rejected before angle wrapping can loop");
        I(data+816,0);
        using var cancel=new CancellationTokenSource(30);auto=false;bool cancelled=false;
        try{protocol.Start(Line(),context,player,scene,camera,node,"CandleSpace",cancel.Token);}catch(OperationCanceledException){cancelled=true;}
        Step();check(cancelled&&!protocol.Active&&Position()==new Vector3(1,2,3),"cancelled pending route cannot start on a later frame");auto=true;
        var curveBase=Line(2);var curve=new CameraRoute(new[]{curveBase.Points[0] with{Path=CameraRoutePath.Curve},curveBase.Points[1] with{Pose=Pose(10,5,20),Duration=2,Path=CameraRoutePath.Curve,Ease=CameraRouteEase.Linear},
            new CameraRoutePoint(Guid.NewGuid(),"收尾","CandleSpace",Pose(20,0,0),Ease:CameraRouteEase.Linear)});
        Start(curve);double expectedSeconds=0;
        for(int i=0;i<19;i++){
            Step(100000);expectedSeconds+=.1;
            check(Vector3.Distance(Position(),curve.SamplePosition(0,(float)(expectedSeconds/2)))<.001,"native curve samples match the editor preview and arc-distance parameterization");
        }
        Step(100000);check(Vector3.Distance(Position(),CameraRoute.V(curve.Points[1].Pose))<.001,"native curve passes the intermediate keyframe exactly without stopping");
        protocol.Command(4,CancellationToken.None);
        var smooth=Line(2) with{Points=Line(2).Points.Select(p=>p with{Ease=CameraRouteEase.Smooth}).ToArray()};
        Start(smooth);Step(200000);check(Math.Abs(Position().X-.0856f)<.001,"native smooth route starts with zero velocity and acceleration");protocol.Command(4,CancellationToken.None);
        var neutral=Pose(0);var optical=new CameraRoute(new[]{new CameraRoutePoint(Guid.NewGuid(),"原地拉焦","CandleSpace",neutral,Duration:1),new CameraRoutePoint(Guid.NewGuid(),"原地特写","CandleSpace",neutral with{Zoom=.8f})});
        Start(optical);Step(500000);check(Position()==Vector3.Zero&&Math.Abs(R(camera+0x134)-.6f)<.001,"zero-length route segment supports stationary optical transitions without division by zero");protocol.Command(4,CancellationToken.None);
        var crossing=Line(2,CameraRouteAim.Strict) with{Target=new("CandleSpace",5,0,0)};
        Start(crossing);Step(490000);Step(490000);var approach=Direction();Step(20000);
        check(Position()==new Vector3(5,0,0)&&Vector3.Distance(Direction(),approach)<.0001,"passing exactly through the fixed target holds the last direction instead of reverting to recorded aim");protocol.Command(4,CancellationToken.None);
        var mixed=Line(.4f,CameraRouteAim.Soft);mixed=mixed with{Points=new[]{mixed.Points[0],mixed.Points[1] with{Aim=CameraRouteAim.Strict,Duration=1,Hold=.3f},new CameraRoutePoint(Guid.NewGuid(),"严格锁定尾帧","CandleSpace",Pose(20),Aim:CameraRouteAim.Strict)}};
        Start(mixed);for(int i=0;i<40;i++)Step(10000);Step(1);
        check(Vector3.Distance(Direction(),Vector3.Normalize(mixed.Target.Position-Position()))<.0001,"soft-to-strict target transition reaches exact strict aim at the shared keyframe");protocol.Command(4,CancellationToken.None);
        CameraRouteContinuityChecks.Native(check,Start,elapsed=>Step(elapsed),Position,offset=>R(camera+offset),()=>protocol.Command(4,CancellationToken.None));
        CameraRouteSegmentChecks.Native(check,Start,elapsed=>Step(elapsed),Position,Direction,offset=>R(camera+offset),()=>protocol.Command(4,CancellationToken.None));
        var blendPause=Line(1) with{Points=[Line().Points[0],Line().Points[1] with{Aim=CameraRouteAim.Strict,Hold=.5f}]};
        Start(blendPause);Step(400000);protocol.Command(2,CancellationToken.None);var pausedAim=Direction();var pausedTime=protocol.Read().Seconds;
        for(int n=0;n<12;n++)Step();
        check(Vector3.Distance(pausedAim,Direction())<.0001&&protocol.Read().Seconds==pausedTime,
            "pause freezes an in-progress lock blend and its timeline");
        protocol.Command(3,CancellationToken.None);Step(100000);
        check(Vector3.Distance(pausedAim,Direction())>.001&&protocol.Read().Seconds>pausedTime,
            "resume continues the lock blend from its paused progress");protocol.Command(4,CancellationToken.None);
        var cutPause=Line(1) with{Points=Line(1).Points.Select((p,n)=>p with{Path=CameraRoutePath.Cut,Hold=n==1?1:0}).ToArray()};
        Start(cutPause);Step(250000);protocol.Command(2,CancellationToken.None);double cutTime=protocol.Read().Seconds;
        for(int n=0;n<20;n++)Step(100000);
        check(Position()==Vector3.Zero&&protocol.Read().Seconds==cutTime,"pausing a cut holds the source keyframe without consuming its wait duration");
        protocol.Command(3,CancellationToken.None);for(int n=0;n<70;n++)Step(10000);
        check(Position()==Vector3.Zero,"resuming a cut does not count paused wall time toward the teleport");
        for(int n=0;n<10;n++)Step(10000);
        check(Position()==new Vector3(10,0,0),"resumed cut switches exactly after the remaining active segment duration");protocol.Command(4,CancellationToken.None);
        I(data+816,0);
    }
}

using System.Numerics;
using System.Text;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraPlayerTrackingChecks
{
    internal static void Run(Action<bool,string> check)
    {
        ScenePlayerEntry Row(int slot,string id)=>new(slot,slot==0,1,2,3,slot){SessionIdentity=id,
            Target=new(55,"map",100,200,slot,slot==0,"fingerprint"+id)};
        ScenePlayerSnapshot Snapshot(params ScenePlayerEntry[] rows)=>new(){Available=true,ProcessId=55,MapKey="map",Players=rows};
        var self=Row(0,"self");var a=Row(1,"a");var b=Row(2,"b");var session=new CameraPlayerTrackingSession();
        check(CameraPlayerGeometry.HeightFromActor(0)==-1.05f&&CameraPlayerGeometry.HeightFromFeet(0)==1.05
            &&CameraPlayerGeometry.HeightFromFeet(1.2f)==2.25,"feet-relative slider preserves legacy chest-relative heights and exposes a feet zero");
        check(CameraPlayerGeometry.ValidHeight(-1.05f)&&CameraPlayerGeometry.ValidHeight(3)
            &&!CameraPlayerGeometry.ValidHeight(-1.051f)&&!CameraPlayerGeometry.ValidHeight(3.001f)
            &&!CameraPlayerGeometry.ValidHeight(float.NaN),"tracking height range includes feet and still rejects invalid offsets");
        session.Configure(CameraPlayerTrackOwner.Motion,CameraPlayerBody.Upper,-1.05f,false);
        check(session.Motion.Height==-1.05f,"manual tracking accepts the foot height without replacing legacy body metadata");
        var feetRoute=CameraRouteChecks.Line();
        feetRoute=feetRoute with{Points=feetRoute.Points.Select(p=>p with{Look=CameraRouteLook.Player,PlayerHeight=-1.05f}).ToArray()};
        feetRoute.Validate();
        var restored=System.Text.Json.JsonSerializer.Deserialize<CameraRoute>(System.Text.Json.JsonSerializer.Serialize(feetRoute));restored.Validate();
        check(restored.Points.All(p=>p.PlayerHeight==-1.05f),"route persistence round-trips the feet offset without rebasing stored heights");
        session.Apply(Snapshot(self,a,b));session.Select(CameraPlayerTrackOwner.Motion,"a");session.Select(CameraPlayerTrackOwner.Route,"b");
        check(session.Motion.Identity=="a"&&session.Route.Identity=="b"&&session.Owner==CameraPlayerTrackOwner.None,"player panels keep independent selections and start disabled");
        session.Configure(CameraPlayerTrackOwner.Motion,CameraPlayerBody.Upper,1.2f,true);
        session.Configure(CameraPlayerTrackOwner.Route,CameraPlayerBody.Lower,.45f,false);
        session.Enable(CameraPlayerTrackOwner.Motion,true);session.Enable(CameraPlayerTrackOwner.Route,true);
        check(session.Owner==CameraPlayerTrackOwner.Route&&session.Request.Player==b&&session.Request.Height==.45f
            &&session.Motion.Soft&&session.Motion.Height==1.2f,"enabling route tracking replaces manual ownership without losing its independent settings");
        session.Rename("a","演员甲");session.Apply(Snapshot(self,a with{X=9},b));
        check(session.Rows[1].Name=="演员甲"&&session.Motion.Identity=="a","movement refresh preserves the shared temporary player name");
        session.Apply(Snapshot(self,a with{Slot=3,Target=a.Target with{Slot=3}},b));
        check(session.Rows[1].Name=="演员甲"&&session.Motion.Identity=="a","decoded player identity preserves selection and alias across verified slot migration");
        session.Apply(Snapshot(self,a));
        check(session.Owner==CameraPlayerTrackOwner.None&&session.Route.Identity==null&&session.Rows.Length==2,"departure removes a player and disables the panel that owned tracking");
        session.Apply(Snapshot(self,b with{SessionIdentity="replacement"}));
        check(session.Motion.Identity==null&&session.Rows[1].Name==b.DisplayName,"slot replacement cannot inherit the departing player's name or selection");
        session.Apply(Snapshot(self,a));
        check(session.Rows[1].Name==a.DisplayName,"rejoining player starts without a previous temporary name");
        session.Select(CameraPlayerTrackOwner.Motion,"a");session.Enable(CameraPlayerTrackOwner.Motion,true);
        session.Apply(Snapshot(self with{Target=self.Target with{Manager=999}},a));
        check(session.Owner==CameraPlayerTrackOwner.None&&session.Motion.Identity==null,"manager handover clears old scene tracking and selections");
        session.Apply(ScenePlayerSnapshot.Unavailable("transition"));
        check(session.Rows.Length==0&&!session.Enable(CameraPlayerTrackOwner.Motion,true),"unavailable scene never retains selectable stale rows");
        check(new CameraPlayerTrackingSession().Rows.Length==0,"new account starts with its own empty player list");
    }

    internal static void Native(Action<bool,string> check,long data,long context,long player,long manager,long camera,long node,
        Func<int,long> alloc,Action<long,long> q,Action<long,int> i,Action<long,float> f,Action<long,byte> b,
        Action<long,byte[]> put,Func<long,int> r,Func<long,float> rf,Func<Vector3,long,Vector3?,Vector3> step)
    {
        long track=alloc(8192),target=player+0x10D60,position=alloc(4096),targetNode=alloc(4096),map=alloc(4096),scene=alloc(4096);
        const long vtable=0x12350000;
        q(data+520,track);q(player+0x38,scene-player-0x38);q(target,vtable);q(target+0x78,targetNode);
        q(targetNode,target);q(targetNode+0x658,target);q(target+0x38,position-target-0x38);b(target+0xB930,0);
        put(target+0x10AE0,new byte[]{8,0,1,0});
        var identity=new[]{11,22,33,44};for(int n=0;n<4;n++)i(target+0xB934+n*4,identity[n]);
        byte[] mapBytes=Encoding.UTF8.GetBytes("CurrentLevel=CandleSpace\n\0");put(map,mapBytes);
        uint hash=2166136261;foreach(byte v in mapBytes.TakeWhile(v=>v!=10))hash=unchecked((hash^v)*16777619);
        q(track+16,context);q(track+24,player);q(track+32,scene);q(track+40,manager);q(track+48,target);q(track+56,position);
        q(track+64,targetNode);q(track+72,vtable);q(track+80,map);i(track+88,unchecked((int)hash));i(track+92,1);i(track+96,0);
        for(int n=0;n<4;n++)i(track+100+n*4,identity[n]);
        i(data+392,0);i(data+136,0);i(data+144,0);i(data+264,0);i(data+56,0);i(data+816,0);i(data+928,0);i(data+932,0);
        b(camera+0x38,4);long micros=100000000;int generation=0;
        void Configure(int owner=1,bool soft=false,float height=1.2f){i(track,0);f(track+116,height);i(track+120,soft?1:0);i(track+4,++generation);i(track,owner);}
        Vector3 Step(Vector3? cameraPosition=null){micros+=10000;return step(Vector3.UnitZ,micros,cameraPosition??Vector3.Zero);}
        void Target(float x,float y,float z){f(position,x);f(position+4,y);f(position+8,z);}
        // 使用独立的非本地演员，验证只平移、换人重新取偏移和同槽替换保护。
        long follow=data+3968,binding=track+CameraController.FollowBindingOffset;
        for(int at=16;at<116;at+=4)i(binding+at,r(track+at));
        i(binding+4,1);i(binding,3);q(follow+8,binding);i(follow,33);
        Vector3 Position()=>new(rf(node+0x130),rf(node+0x134),rf(node+0x138));
        Target(4,2,10);Step(new(1,2,3));Target(7,0,11);
        check(Step()==Vector3.UnitZ && Position().X is >1 and <4,"hard follow buffers remote position updates");
        for(int n=0;n<120;n++)Step();
        check(Step()==Vector3.UnitZ && Position()==new Vector3(4,0,4),"remote actor follow translates all axes without aiming at the actor");
        i(binding+4,2);i(follow,65);Target(200,80,15);Step(new(5,6,7));
        check(Position()==new Vector3(5,6,7),"a fresh binding captures the current pose without jumping");
        i(follow,66);Target(210,80,15);Step();
        check(Position().X is >5 and <15,"soft follow uses the new actor's displacement");
        i(target+0xB934,999);Step(new(7,8,9));
        check(Position()==new Vector3(7,8,9) && r(follow+52)==0,"a different UID occupying the same slot immediately stops follow");
        i(target+0xB934,11);i(follow,0);
        Target(4,2,10);Configure();var output=Step();
        check(Vector3.Distance(output,Vector3.Normalize(new Vector3(4,3.2f,10)))<.0001&&r(track+8)==1,"compiled hook tracks the selected player's upper-body height each native frame");
        check(Math.Abs(rf(camera+0x120)-MathF.Atan2(output.X,output.Z))<.0001,"player tracking synchronizes native flight angles for clean handover");
        Target(-5,4,12);output=Step(new Vector3(2,1,0));
        check(Vector3.Distance(output,Vector3.Normalize(new Vector3(-7,4.2f,12)))<.0001,"moving player and moving drone use current world positions without rewriting the target");
        Configure(height:.45f);output=Step();
        check(Vector3.Distance(output,Vector3.Normalize(new Vector3(-5,4.45f,12)))<.0001,"lower-body preset changes only the target's vertical offset");
        Configure(height:-1.05f);output=Step();
        check(Vector3.Distance(output,Vector3.Normalize(new Vector3(-5,2.95f,12)))<.0001&&r(track+8)==1,
            "compiled tracking aims below the chest at the shared foot anchor");
        foreach(float bad in new[]{-1.051f,3.001f,float.NaN}){Configure(height:bad);Step();
            check(r(track+8)==2,"compiled tracking rejects out-of-range and non-finite foot offsets: "+bad);}
        Target(0,0,10);Configure(soft:true);Step();Target(10,0,0);output=Step();
        check(output.X>0&&output.Z>0&&Math.Abs(output.Length()-1)<.0001&&rf(track+172)==10&&rf(track+180)==0,"soft player tracking eases direction while recording the actual current target coordinates");
        var displayed=output;i(track,0);output=Step();
        check(Vector3.Distance(displayed,output)<.0001&&Math.Abs(rf(camera+0x120)-MathF.Atan2(displayed.X,displayed.Z))<.0001,"disabling player tracking hands the displayed direction back without snapping");
        check(Vector3.Distance(Step(),Vector3.UnitZ)<.0001,"player tracking release is consumed once and native direction regains control");
        foreach(int guard in Enumerable.Range(0,8))
        {
            Configure();Step();
            if(guard==0)put(target+0x10AE0,new byte[]{0,0,1,0});
            if(guard==1)i(target+0xB934,999);
            if(guard==2)q(target+0x38,position-target-0x38+16);
            if(guard==3)q(targetNode+0x658,target+16);
            if(guard==4)q(track+40,manager+16);
            if(guard==5)q(player+0x38,scene-player-0x38+16);
            if(guard==6)f(position,float.NaN);
            if(guard==7)put(map,Encoding.UTF8.GetBytes("CurrentLevel=Prairie\n\0"));
            Step();check(r(track+8)==2,"compiled player tracking rejects departure, identity, pose, node, pool, scene, NaN or map changes: "+guard);
            put(target+0x10AE0,new byte[]{8,0,1,0});i(target+0xB934,11);q(target+0x38,position-target-0x38);
            q(targetNode+0x658,target);q(track+40,manager);q(player+0x38,scene-player-0x38);Target(10,0,0);put(map,mapBytes);
        }
        Configure();Step();q(data+16,context+16);Step();
        check(r(track+8)==2&&r(track+132)==0,"outer camera ownership rejection invalidates player tracking before resuming the hook");
        q(data+16,context);Step();
        check(r(track+8)==2,"restoring ownership alone cannot revive an expired player target without a new selection generation");
        Configure(2);output=Step();
        check(output==Vector3.UnitZ,"route-owned player tracking does not steer a manually flown drone outside route playback");
        var route=CameraRouteChecks.Line(4);route=route with{Points=route.Points.Select(p=>p with{Look=CameraRouteLook.Player,PlayerIdentity="a"}).ToArray()};long routeState=data+928;
        long segment=track+256;
        void Bind(int index,bool soft=false,float height=1.2f){
            Configure(2,soft,height);var config=new byte[128];System.Runtime.InteropServices.Marshal.Copy((IntPtr)track,config,0,config.Length);
            Array.Clear(config,8,8); // Production publication starts each segment with fresh runtime status.
            put(track+256+index*192,new byte[192]);put(track+256+index*192,config);i(track+192,route.Points.Length);
        }
        void Start(){
            var protocol=new CameraRouteProtocol((at,n)=>{var bytes=new byte[n];System.Runtime.InteropServices.Marshal.Copy((IntPtr)at,bytes,0,n);return bytes;},
                (at,bytes)=>{put(at,bytes);if(at==routeState&&BitConverter.ToInt32(bytes)==1)Step();},data,map-0x4867000);
            protocol.Start(route,context,player,scene,camera,node,"CandleSpace",CancellationToken.None);
        }
        Bind(0);Bind(1);Target(4,2,10);Start();
        for(int n=0;n<20;n++)Step();
        var p=new Vector3(rf(node+0x130),rf(node+0x134),rf(node+0x138));output=new(rf(node+0x140),rf(node+0x144),rf(node+0x148));
        check(p.X>0&&p.X<10&&p.Y==0&&p.Z==0&&Vector3.Distance(output,Vector3.Normalize(new Vector3(4,3.2f,10)-p))<.0001,"compiled route preserves its keyframe path while tracking a moving player instead of its recorded orientation");
        Target(-10,5,20);Step();p=new(rf(node+0x130),rf(node+0x134),rf(node+0x138));output=new(rf(node+0x140),rf(node+0x144),rf(node+0x148));
        check(Vector3.Distance(output,Vector3.Normalize(new Vector3(-10,6.2f,20)-p))<.0001,"route player tracking samples updated player position during playback");
        put(target+0x10AE0,new byte[]{0,0,1,0});Step();
        check(r(routeState+4)==2&&r(segment+8)==2,"route pauses on its own keyframe target departure instead of continuing an untracked shot");
        var lostView=new Vector3(rf(node+0x140),rf(node+0x144),rf(node+0x148));i(segment,0);Step();
        check(Vector3.Distance(lostView,new(rf(node+0x140),rf(node+0x144),rf(node+0x148)))<.0001,
            "paused route holds its last view after the departing player is removed from the shared list");
        i(routeState+4,0);put(target+0x10AE0,new byte[]{8,0,1,0});
        route=route with{Target=new("CandleSpace",0,10,20),Points=new[]{
            route.Points[0] with{Duration=.2f,Look=CameraRouteLook.Player,Aim=CameraRouteAim.Strict},
            route.Points[1] with{Duration=.2f,Look=CameraRouteLook.None,Aim=CameraRouteAim.Soft},
            route.Points[1] with{Id=Guid.NewGuid(),Look=CameraRouteLook.Fixed,Aim=CameraRouteAim.Strict,Hold=1}}};
        Bind(0);Target(-20,2,10);Start();for(int n=0;n<20;n++)Step();micros++;step(Vector3.UnitZ,micros,Vector3.Zero);
        output=new(rf(node+0x140),rf(node+0x144),rf(node+0x148));
        check(r(routeState+12)==1&&Vector3.Distance(output,Vector3.UnitZ)<.0001,"player release reaches recorded orientation continuously at the shared keyframe");
        for(int n=0;n<20;n++)Step();p=new(rf(node+0x130),rf(node+0x134),rf(node+0x138));output=new(rf(node+0x140),rf(node+0x144),rf(node+0x148));
        check(r(routeState+12)==2&&Vector3.Distance(output,Vector3.Normalize(route.Target.Position-p))<.0001,"fixed segment independently takes over after a no-target segment");
        i(routeState+4,0);
        route=route with{Points=[route.Points[0] with{Duration=.25f,Look=CameraRouteLook.Player,Aim=CameraRouteAim.Strict,PlayerHeight=1.2f},
            route.Points[1] with{Look=CameraRouteLook.Player,Aim=CameraRouteAim.Soft,Hold=1,PlayerHeight=.45f}]};
        Bind(0);Bind(1,true,.45f);Target(4,2,10);Start();for(int n=0;n<27;n++)Step();
        int firstApplied=r(segment+132);p=new(rf(node+0x130),rf(node+0x134),rf(node+0x138));
        output=new(rf(node+0x140),rf(node+0x144),rf(node+0x148));
        check(r(routeState+12)==1&&r(segment+192+8)==1&&Math.Abs(rf(segment+192+176)-2.45f)<.0001
            &&Vector3.Distance(output,new(rf(segment+192+160),rf(segment+192+164),rf(segment+192+168)))<.0001f,
            "next player segment uses its own lower-body binding and continuous soft history instead of the previous segment height");
        Target(-20,10,0);Step();p=new(rf(node+0x130),rf(node+0x134),rf(node+0x138));
        var softOutput=new Vector3(rf(node+0x140),rf(node+0x144),rf(node+0x148));
        check(Vector3.Distance(softOutput,output)>.0001&&Vector3.Distance(softOutput,Vector3.Normalize(new Vector3(-20,10.45f,0)-p))>.01
            &&r(segment+132)==firstApplied,"per-keyframe soft follow eases only the active player slot and leaves the earlier strict slot untouched");
        i(routeState+4,0);route=route with{Target=new("CandleSpace",0,0,100),Points=[
            route.Points[0] with{Look=CameraRouteLook.Fixed,Aim=CameraRouteAim.Strict},route.Points[1]]};
        Bind(1,true,.45f);Start();for(int n=0;n<25;n++)Step();
        var beforeSoft=new Vector3(rf(node+0x140),rf(node+0x144),rf(node+0x148));micros++;step(Vector3.UnitZ,micros,Vector3.Zero);
        var enteringSoft=new Vector3(rf(node+0x140),rf(node+0x144),rf(node+0x148));
        check(r(routeState+12)==1&&Vector3.Distance(beforeSoft,enteringSoft)<.0001,
            "soft player segment inherits its already blended endpoint without an abrupt target-change snap");
        Target(-15,10,0);Step();check(Vector3.Distance(enteringSoft,new(rf(node+0x140),rf(node+0x144),rf(node+0x148)))>.0001,
            "soft segment continues easing toward its moving player target after the transition");
        i(routeState+4,0);Target(-20,10,0);route=route with{Points=[route.Points[0] with{Path=CameraRoutePath.Cut},route.Points[1]]};
        Bind(1,true,.45f);Start();for(int n=0;n<27;n++)Step();p=new(rf(node+0x130),rf(node+0x134),rf(node+0x138));
        check(Vector3.Distance(new(rf(node+0x140),rf(node+0x144),rf(node+0x148)),Vector3.Normalize(new Vector3(-20,10.45f,0)-p))<.0001,
            "a cut into soft tracking snaps to the destination target instead of carrying the previous view across the teleport");
        i(routeState+4,0);route=route with{Target=new("CandleSpace",30,10,100)};
        Bind(1,true,.45f);Start();var beforeLostCut=new Vector3(rf(node+0x140),rf(node+0x144),rf(node+0x148));
        put(target+0x10AE0,new byte[]{0,0,1,0});for(int n=0;n<27;n++)Step();
        check(r(routeState+4)==2&&Vector3.Distance(beforeLostCut,new(rf(node+0x140),rf(node+0x144),rf(node+0x148)))<.0001,
            "a target lost at a cut boundary pauses with the last displayed direction instead of falling back to recorded aim");
        i(routeState+4,0);i(data+816,0);put(target+0x10AE0,new byte[]{8,0,1,0});
        // Two independently validated UIDs, not two aliases for one actor.
        long second=player+2*0x10D60,secondPosition=alloc(4096),secondNode=alloc(4096);
        q(second,vtable);q(second+0x78,secondNode);q(secondNode,second);q(secondNode+0x658,second);
        q(second+0x38,secondPosition-second-0x38);b(second+0xB930,0);put(second+0x10AE0,new byte[]{8,0,2,0});
        for(int n=0;n<4;n++)i(second+0xB934+4*n,identity[n]+100);
        f(secondPosition,20);f(secondPosition+4,2);f(secondPosition+8,10);Target(-20,2,10);
        route=route with{Points=[route.Points[0] with{Duration=.4f,Path=CameraRoutePath.Straight,Look=CameraRouteLook.Player,Aim=CameraRouteAim.Strict,PlayerIdentity="a"},
            route.Points[1] with{Duration=.4f,Look=CameraRouteLook.Player,Aim=CameraRouteAim.Strict,PlayerIdentity="b",PlayerHeight=1.2f,Hold=0},
            route.Points[1] with{Id=Guid.NewGuid(),Look=CameraRouteLook.None,Hold=.2f}]};
        void BindPair(){
            Bind(0);Bind(1);long next=segment+192;
            q(next+48,second);q(next+56,secondPosition);q(next+64,secondNode);i(next+92,2);
            for(int n=0;n<4;n++)i(next+100+4*n,identity[n]+100);
        }
        Vector3 View()=>new(rf(node+0x140),rf(node+0x144),rf(node+0x148));
        foreach(int fps in new[]{30,60,120,240}){
            BindPair();Start();var last=View();long elapsed=0;
            for(int n=1;n<=fps;n++){
                long next=(long)Math.Round(n*800000.0/fps);micros+=next-elapsed;elapsed=next;
                step(Vector3.UnitZ,micros,Vector3.Zero);var current=View();
                check(Vector3.Distance(last,current)<.3f&&Math.Abs(current.Length()-1)<.0001,
                    "UID A to UID B to recorded aim remains bounded and normalized at "+fps+" FPS frame "+n);last=current;
            }
            Step();check(r(routeState+12)==2&&Vector3.Distance(View(),Vector3.UnitZ)<.0001,
                "different-player transition and unlock reach recorded final view at "+fps+" FPS");i(routeState+4,0);
        }
        BindPair();Start();for(int n=0;n<10;n++)Step();var beforeLoss=View();
        put(second+0x10AE0,new byte[]{0,0,2,0});Step();
        check(r(routeState+4)==2&&Vector3.Distance(View(),beforeLoss)<.0001,
            "losing a destination UID during its blend pauses and holds the displayed view");
        var pausedSeconds=System.Runtime.InteropServices.Marshal.ReadInt64((IntPtr)(routeState+16));
        for(int n=0;n<5;n++)Step();
        check(System.Runtime.InteropServices.Marshal.ReadInt64((IntPtr)(routeState+16))==pausedSeconds&&Vector3.Distance(View(),beforeLoss)<.0001,
            "a lost participating UID cannot advance the route clock or replace the held direction");
        i(routeState+4,0);i(data+816,0);
        long orbit=track+CameraController.OrbitOffset;
        void OrbitStart(bool soft=false,float height=1.2f){
            Configure(1,soft,height);Step();put(orbit,new byte[192]);
            q(orbit+16,context);q(orbit+24,player);q(orbit+32,scene);q(orbit+40,camera);q(orbit+48,node);q(orbit+56,map);
            i(orbit+64,unchecked((int)hash));i(orbit+68,1);i(orbit+72,soft?1:0);i(orbit+100,generation);
            f(orbit+76,12);f(orbit+80,.5f);f(orbit+84,0);i(orbit,1);Step();
        }
        Target(10,2,20);OrbitStart();
        for(int n=0;n<200;n++){Target(10+n*.01f,2+n*.005f,20);Step();}
        var eye=new Vector3(rf(node+0x130),rf(node+0x134),rf(node+0x138));
        var center=new Vector3(rf(position),rf(position+4)+1.2f,rf(position+8));
        check(r(orbit+4)==1&&Vector3.Distance(new(rf(orbit+88),rf(orbit+92),rf(orbit+96)),center)<.0001
            &&Math.Abs(Vector3.Distance(eye,center)-12)<.001,"orbit samples the exact moving player's upper-body center every native frame at constant radius");
        check(Vector3.Distance(new(rf(node+0x140),rf(node+0x144),rf(node+0x148)),Vector3.Normalize(center-eye))<.0001,
            "player orbit strict aim remains centered while the player moves");
        i(orbit,2);Step();OrbitStart(true,.45f);for(int n=0;n<200;n++)Step();
        check(r(orbit+4)==1&&Math.Abs(rf(orbit+92)-(rf(position+4)+.45f))<.0001,
            "soft player orbit uses the locked lower-body height without changing the player identity");
        put(target+0x10AE0,new byte[]{0,0,1,0});Step();
        check(r(orbit+4)==3,"player orbit terminates immediately on verified departure instead of following a reused slot");
        i(track,0);q(data+520,0);i(data+816,0);i(routeState,0);i(routeState+4,0);
    }
}

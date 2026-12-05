using System.Numerics;
using System.Text;
using InfiniteEnergy.Camera;

internal static class CameraOrbitChecks
{
    internal static void Native(Action<bool,string> check,long data,long context,long player,long camera,long node,
        Func<int,long> alloc,Action<long,long> q,Action<long,int> i,Action<long,float> f,Action<long,byte> b,
        Action<long,byte[]> put,Func<long,int> r,Func<long,float> rf,Func<Vector3,long,Vector3?,Vector3> frame)
    {
        var config=new CameraOrbit(12,30,60);config.Validate();
        foreach(float phase in new[]{0f,.5f,1f,2f,3f,4f,5f,6f})
            check(Math.Abs(config.Offset(phase).Length()-12)<.00001,"inclined preview keeps a constant spherical radius");
        var preview=config.Preview(new("CandleSpace",0,3,20));preview.Validate();
        var visuals=CameraRouteVisuals.Build(preview,true,true);
        check(preview.Points.Length==17&&visuals.Length<=CameraRouteVisuals.MaximumLines,"complete orbit path and camera models fit the existing native visualization budget");
        check(preview.CameraMarkerIndices.SequenceEqual(new[]{0,4,8,12})&&visuals.Count(l=>l.Kind==CameraStationModel.ModelKind)==4,
            "orbit shows exactly four evenly spaced camera models without duplicating the closing position");
        check(visuals.Count(l=>l.Kind==0)==48,"reducing orbit camera markers retains every curved path segment");
        foreach(var bad in new[]{new CameraOrbit(Radius:float.NaN),new CameraOrbit(Radius:0),new CameraOrbit(Speed:181),new CameraOrbit(Tilt:61)}){
            bool rejected=false;try{bad.Validate();}catch(System.IO.InvalidDataException){rejected=true;}
            check(rejected,"invalid orbit configuration rejected before injection");
        }
        long pool=alloc(8192),orbit=pool+CameraController.OrbitOffset,map=alloc(4096),scene=alloc(4096);
        q(data+520,pool);q(player+0x38,scene-player-0x38);
        byte[] bytes=Encoding.UTF8.GetBytes("CurrentLevel=CandleSpace\n\0");put(map,bytes);
        uint hash=2166136261;foreach(byte value in bytes.TakeWhile(v=>v!=10))hash=unchecked((hash^value)*16777619);
        long now=10000000;
        void Step(long dt=10000){now+=dt;frame(Vector3.UnitZ,now,Vector3.Zero);}
        Vector3 Position()=>new(rf(node+0x130),rf(node+0x134),rf(node+0x138));
        Vector3 Direction()=>new(rf(node+0x140),rf(node+0x144),rf(node+0x148));
        var target=new Vector3(0,3,20);
        void Start(int fps=120,float tilt=60,bool reverse=false,bool soft=false){
            put(orbit,new byte[192]);i(data+816,0);f(data+864,1500);f(data+868,-600);f(data+872,300);i(data+928,0);i(data+928+4,0);
            i(data+120,0);i(data+136,0);i(data+144,0);i(data+264,0);i(data+56,0);
            b(camera+0x38,4);b(camera+0x64,1);i(data+124,soft?1:0);
            i(data+392,1);f(data+396,50);i(data+400,7);i(data+404,1);
            q(data+408,scene);q(data+416,node);q(data+424,camera);q(data+432,context);q(data+440,player);q(data+448,scene);
            i(data+464,7);f(data+476,target.X);f(data+480,target.Y);f(data+484,target.Z);
            q(orbit+16,context);q(orbit+24,player);q(orbit+32,scene);q(orbit+40,camera);q(orbit+48,node);q(orbit+56,map);
            i(orbit+64,unchecked((int)hash));i(orbit+72,soft?1:0);f(orbit+76,12);f(orbit+80,(reverse?-1:1)*MathF.PI/6);f(orbit+84,tilt*MathF.PI/180);
            f(orbit+88,target.X);f(orbit+92,target.Y);f(orbit+96,target.Z);i(orbit+100,7);
            i(orbit,1);Step();
            check(r(orbit)==0&&r(orbit+4)==1&&Position()==Vector3.Zero,"orbit start acknowledges a native frame without an initial position jump");
        }
        foreach(int fps in new[]{30,60,120,240}){
            Start(fps);for(int n=0;n<fps*2;n++)Step((long)Math.Round(1000000.0/fps));
            var delta=Position()-target;float phase=rf(orbit+132);
            check(Math.Abs(delta.Length()-12)<.002&&Vector3.Distance(delta,config.Offset(phase))<.002,"native orbit matches preview radius and tilt at "+fps+" FPS");
            check(Vector3.Distance(Direction(),Vector3.Normalize(target-Position()))<.0001,"strict orbit points exactly at the fixed target at "+fps+" FPS");
            var before=Position();i(orbit,2);Step();check(r(orbit+4)==2&&r(data+816)==1&&Vector3.Distance(before,Position())<.0001,"orbit stop preserves position and native input handoff at "+fps+" FPS");
            check(Vector3.Distance(Direction(),Vector3.Normalize(target-Position()))<.0001,"stopping orbit preserves fixed-point aim at "+fps+" FPS");
        }
        Start(reverse:true,soft:true);float firstPhase=rf(orbit+132);for(int n=0;n<200;n++)Step();
        check(rf(orbit+132)<firstPhase&&Math.Abs(Direction().Length()-1)<.0001,"reverse orbit with soft follow remains normalized");
        float px=rf(data+476),py=rf(data+480),pz=rf(data+484);Step(1000000);
        check(rf(data+476)==px&&rf(data+480)==py&&rf(data+484)==pz,"long frame stalls do not move the fixed world target");
        Start();i(data+56,1);f(data+60,.5f);Step();
        f(data+96,.7f);f(data+100,0);Step();
        check(rf(node+0x150)>.7f&&rf(node+0x150)<.9f,"orbit preserves native zoom smoothing instead of resetting it each frame");
        now+=10000;frame(Vector3.UnitZ,now,new Vector3(100,0,0));
        check(r(orbit+4)==3,"orbit stops on a native spatial discontinuity instead of carrying a stale virtual offset");
        foreach(int guard in Enumerable.Range(0,6)){
            Start();
            if(guard==0)b(camera+0x38,1);
            if(guard==1)i(data+392,0);
            if(guard==2)i(data+400,8);
            if(guard==3)put(map,Encoding.UTF8.GetBytes("CurrentLevel=Prairie\n\0"));
            if(guard==4)q(orbit+24,player+8);
            if(guard==5)f(orbit+76,float.NaN);
            Step();check(r(orbit+4)==3,"orbit terminates on mode, target disable, generation, map, owner or invalid config: "+guard);
            put(map,bytes);
        }
        i(orbit,0);i(orbit+4,0);i(data+392,0);i(data+816,0);q(data+520,0);
    }
}

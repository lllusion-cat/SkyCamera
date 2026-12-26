using System.Numerics;
using System.Runtime.InteropServices;
using InfiniteEnergy.Camera;

internal static class CameraMotionChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void Invoke(long camera,long context,long node,float fov);
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr p,nuint size,uint type,uint protect);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(IntPtr p,nuint size,uint type);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(IntPtr p,nuint size,uint protect,out uint old);
    internal static void Run(Action<bool,string> check)
    {
        check(!CameraMotion.Default.Active && CameraMotion.Default.Smoothness==50 && CameraMotion.Default.BreathStrength==25
            && CameraMotion.Default.BreathsPerMinute==14 && !CameraMotion.Default.SmoothMovement && CameraMotion.Default.MovementStrength==50,
            "cinematic, breathing and movement start independently off with bounded default strengths");
        check(CameraMotion.Default.FocusMode==CameraFocusMode.Strict,
            "fixed-point mode defaults to the existing strict composition lock");
        check(CameraMotion.Default.FocusDistance==50,"both motion workflows start with a fifty-unit focus distance");
        bool invalidTarget=false;
        try{CameraMotion.Validate(new(FocusTarget:new("CandleSpace",float.NaN,0,0)));}catch(System.IO.InvalidDataException){invalidTarget=true;}
        check(invalidTarget,"invalid explicit world target is rejected before publication");
        check(CameraMotion.Default.CinematicRate==100 && CameraMotion.Default.MovementRate==100,
            "independent turn and movement rates default to original timing");
        foreach(var invalid in new[]{new CameraMotion(CinematicRate:9),new CameraMotion(CinematicRate:301),new CameraMotion(MovementRate:9),new CameraMotion(MovementRate:301)})
        {
            bool rejected=false;try { CameraMotion.Validate(invalid); }catch(ArgumentOutOfRangeException){rejected=true;}
            check(rejected,"out-of-range response rate is rejected before publication: "+invalid);
        }
        bool invalidFocusMode=false;
        try { CameraMotion.Validate(new(FocusMode:(CameraFocusMode)2)); } catch(ArgumentOutOfRangeException) { invalidFocusMode=true; }
        check(invalidFocusMode,"undefined focus mode is rejected before native configuration publication");
        foreach(var invalid in new[]{new CameraMotion(Smoothness:0),new CameraMotion(Smoothness:101),new CameraMotion(BreathStrength:101),new CameraMotion(BreathsPerMinute:5),new CameraMotion(BreathsPerMinute:31),new CameraMotion(MovementStrength:0),new CameraMotion(MovementStrength:101),new CameraMotion(FocusDistance:0),new CameraMotion(FocusDistance:201),new CameraMotion(FocusDistance:.09f),new CameraMotion(FocusDistance:float.NaN),new CameraMotion(FocusDistance:float.PositiveInfinity)})
        {
            bool rejected=false; try { CameraMotion.Validate(invalid); } catch(ArgumentOutOfRangeException) { rejected=true; }
            check(rejected,"invalid motion settings are rejected: "+invalid);
        }
        foreach(int strength in new[]{1,25,50,75,100})
            check(MathF.Abs(new CameraMotion(Smoothness:strength).SmoothSeconds-2*(0.07f+strength*0.0043f))<0.000001f
                && MathF.Abs(new CameraMotion(BreathStrength:strength).Amplitude-2*strength*(0.6f*MathF.PI/180/100))<0.000001f,
                "normalized motion strength doubles original turning time and breathing amplitude: "+strength);
        var allocations=new List<IntPtr>();
        long Alloc(int n=4096) { var p=VirtualAlloc(IntPtr.Zero,(nuint)n,0x3000,4); if(p==IntPtr.Zero) throw new Exception("motion alloc"); allocations.Add(p); return p.ToInt64(); }
        void Q(long at,long value)=>Marshal.WriteInt64((IntPtr)at,value);
        void I(long at,int value)=>Marshal.WriteInt32((IntPtr)at,value);
        void F(long at,float value)=>I(at,BitConverter.SingleToInt32Bits(value));
        void B(long at,byte value)=>Marshal.WriteByte((IntPtr)at,value);
        int R(long at)=>Marshal.ReadInt32((IntPtr)at);
        float RF(long at)=>BitConverter.Int32BitsToSingle(R(at));
        void Put(long at,byte[] bytes)=>Marshal.Copy(bytes,0,(IntPtr)at,bytes.Length);
        void Executable(long at,int n) { if(!VirtualProtect((IntPtr)at,(nuint)n,0x20,out _)) throw new Exception("motion protect"); }
        static Vector3 Direction(float yaw,float pitch=0)=>new(MathF.Sin(yaw)*MathF.Cos(pitch),-MathF.Sin(pitch),MathF.Cos(yaw)*MathF.Cos(pitch));
        static float Wrap(float x) { while(x>MathF.PI)x-=2*MathF.PI; while(x< -MathF.PI)x+=2*MathF.PI; return x; }
        static bool Near(Vector3 a,Vector3 b,float epsilon=0.00003f)=>Vector3.Distance(a,b)<epsilon;
        float Deg(float x)=>x*MathF.PI/180;
        try
        {
            long data=Alloc(),context=Alloc(),avatar=Alloc(0x33000),player=avatar+0x30,camera=Alloc(),manager=Alloc(),wrapper=Alloc(),node=Alloc(),global=Alloc(),code=Alloc(CameraHookCode.AllocationBytes),caller=Alloc(),clock=Alloc(),clockData=Alloc();
            const long ct=0x12340000,pt=0x12350000;
            Q(global,context);Q(context,ct);Q(context+0x330,avatar);Q(player,pt);B(player+0xB930,1);
            Q(context+0x878,manager);Q(manager+0x70,camera);Q(camera+0x48,player);B(camera+0x38,1);B(camera+0x64,1);
            Q(camera+0x88,wrapper);Q(wrapper+0x10,node);Q(data+16,context);Q(data+24,player);
            Q(data+64,clock);Q(data+128,1000000);F(data+60,CameraZoom.Default.SmoothSeconds);
            var clockCode=new List<byte>(Convert.FromHexString("48B8"));clockCode.AddRange(BitConverter.GetBytes(clockData));
            clockCode.AddRange(Convert.FromHexString("488B104889118B4008C5F877C3"));Put(clock,clockCode.ToArray());Executable(clock,4096);I(clockData+8,1);
            Put(code,CameraHookCode.Build(data,global,ct,pt,code+4000,code+8192+CameraZoomNativeCode.Smooth));
            Put(code+8192,CameraZoomNativeCode.Bytes);B(code+4000,0xC3);Executable(code,CameraHookCode.AllocationBytes);
            var call=new List<byte>(Convert.FromHexString("5641544889CE4989D44C89C00F28CB49BB"));call.AddRange(BitConverter.GetBytes(code));
            call.AddRange(Convert.FromHexString("41FFD3415C5EC3"));Put(caller,call.ToArray());Executable(caller,4096);
            var invoke=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)caller);
            void Configure(CameraMotion settings,bool reset=true)
            {
                CameraMotion.Validate(settings);
                I(data+136,settings.Cinematic?1:0);F(data+140,settings.SmoothSeconds);
                I(data+144,settings.Breathing?1:0);F(data+148,settings.Amplitude);F(data+152,settings.Frequency);
                I(data+264,settings.SmoothMovement?1:0);F(data+268,settings.MovementSeconds);
                I(data+392,settings.FixedPoint?settings.FocusTarget==null?1:2:0);F(data+396,settings.FocusDistance);Q(data+408,avatar);
                F(data+528,settings.FocusTarget?.X??0);F(data+532,settings.FocusTarget?.Y??0);F(data+536,settings.FocusTarget?.Z??0);
                I(data+124,(int)settings.FocusMode);
                // A fresh scenario starts without a displayed focus direction.
                // Keep it for reset=false edits so explicit retarget tests use
                // the same visible-view behavior as the production helper.
                if(reset) { I(data+404,0); I(data+400,R(data+400)+1); }
                if(reset) { I(data+188,0); I(data+156,R(data+156)+1); I(data+276,0); I(data+272,R(data+272)+1); }
            }
            Vector3 Output()=>new(RF(node+0x140),RF(node+0x144),RF(node+0x148));
            Vector3 Position()=>new(RF(node+0x130),RF(node+0x134),RF(node+0x138));
            Vector3 Step(Vector3 target,long micros,Vector3? position=null)
            {
                I(data,120);F(camera+0x134,0.5f);Q(clockData,micros);
                F(node+0x140,target.X);F(node+0x144,target.Y);F(node+0x148,target.Z);
                var p=position??new Vector3(12,34,56);
                F(node+0x130,p.X);F(node+0x134,p.Y);F(node+0x138,p.Z);I(node+0x13C,0x13572468);I(node+0x14C,0x12345678);
                invoke(camera,context,node,0.9f);return Output();
            }
            {
                long follow=data+3968,localPos=Alloc(),mapLine=Alloc(),binding=Alloc(),actorNode=Alloc();
                Q(player+0x38,localPos-player-0x38);Q(follow+8,binding);Q(player+0x78,actorNode);
                Q(actorNode,player);Q(actorNode+0x658,player);I(player+0x10AE0,8);
                byte[] name="current map: CandleSpace"u8.ToArray();Put(mapLine,name);
                uint hash=2166136261;foreach(byte v in name)hash=unchecked((hash^v)*16777619);
                I(binding,3);I(binding+4,1);Q(binding+16,context);Q(binding+24,player);Q(binding+32,localPos);
                Q(binding+40,avatar);Q(binding+48,player);Q(binding+56,localPos);Q(binding+64,actorNode);
                Q(binding+72,pt);Q(binding+80,mapLine);I(binding+88,unchecked((int)hash));I(binding+96,1);
                B(camera+0x38,4);I(follow,33);
                var dir=Direction(.5f,.25f);
                long time=1000000;
                void Next(Vector3 aim,Vector3? position=null)=>Step(aim,time+=16000,position);
                void Settle(Vector3 aim){for(int n=0;n<100;n++)Next(aim);}
                Next(dir);F(localPos,3);F(localPos+4,-5);F(localPos+8,7);
                Next(dir);
                check(Position().X is >12 and <15,"hard follow buffers start");
                Settle(dir);
                check(Near(Position(),new(15,29,63)) && Near(Output(),dir) && R(node+0x13C)==0x13572468,$"hard follow translates XYZ only, preserving orientation and fourth lane: {Position()} {Output()} ready {R(follow+52)} consumed {R(follow+4)} status {R(binding+8)} size {CameraZoomNativeCode.Bytes.Length}");
                Next(dir,new(1,1,1));check(Near(Position(),new(15,29,63)),"no camera integration drift");
                I(follow,34);F(localPos,13);Next(dir);
                check(Position().X>15 && Position().X<25,"soft follow eases the character movement");
                for(int i=1;i<=160;i++)Next(dir);
                check(Near(Position(),new(25,29,63)),"soft follow converges on the same world offset");
                long model=Alloc(0x6000),slot=player+0x40;
                Q(slot+((slot>>9)&0x18),model);Q(model+0x53F8,player);Q(follow+16,model);
                var both=new CameraMotion(Follow:true,RelativePosition:true,LockLens:true);
                I(follow,65|(int)both.FollowFlags);F(model+0xA8,2);
                var left=Direction(-.3f,.25f);var followStart=new Vector3(13,-3,2);
                Next(left,followStart);F(model+0xA8,0);F(model+0xA0,2);
                Settle(Vector3.UnitY);
                check(Near(Position(),new(8,-3,7)) && Near(Output(),Direction(MathF.PI/2-.3f,.25f)),"90 degree stationary turn preserves behind position and left framing");
                F(model+0xA8,-2);F(model+0xA0,0);Settle(Vector3.UnitY);
                check(Near(Position(),new(13,-3,12)) && Near(Output(),Direction(MathF.PI-.3f,.25f)),"180 degree turn preserves pitch and height");
                var world=Output();I(follow,65|(int)(both with{LensMode=FollowLensMode.Absolute}).FollowFlags);
                Next(world);F(model+0xA8,1);F(localPos,14);Settle(Vector3.UnitZ);
                check(Near(Position(),new(14,-3,2)) && Near(Output(),world),"absolute lens preserves a world direction through translation and rotation");
                I(follow,69);F(model+0xA8,0);F(model+0xA0,-1);Settle(dir);
                check(Near(Position(),new(19,-3,7)) && Near(Output(),dir),"position lock alone permits free look");
                I(follow,73);Next(left,Position());F(model+0xA8,1);F(model+0xA0,0);Settle(dir);
                check(Near(Position(),new(19,-3,7)) && Near(Output(),Direction(MathF.PI/2-.3f,.25f)),"lens alone turns independently from position");
                Q(model+0x53F8,0);Next(dir,followStart);
                check(Near(Position(),followStart) && Near(Output(),dir) && R(follow+52)==0 && R(follow+48)==1,"model ownership loss pauses relative locks");
                Q(model+0x53F8,player);F(model+0xA8,float.NaN);Next(dir,followStart);
                check(R(follow+52)==0 && Near(Output(),dir),"invalid model heading does not corrupt a pose");
                I(follow,81);Next(left,followStart);Next(dir);
                check(Near(Output(),left) && R(follow+52)==1,"absolute lens alone needs no valid model heading");
                int followGeneration=3;
                void Heading(float degrees){F(model+0xA0,MathF.Sin(Deg(degrees)));F(model+0xA8,MathF.Cos(Deg(degrees)));}
                void BeginTurn(int mode,int strength,float degrees=0,int flags=12)
                {
                    I(follow,(++followGeneration<<5)|mode|flags);I(follow+68,strength);
                    F(localPos,14);Heading(degrees);Next(Vector3.UnitZ,new(14,-3,2));
                    check(Near(Position(),new(14,-3,2)) && Near(Output(),Vector3.UnitZ),"rebind clears all previous inertia");
                }
                Vector3 Response(int mode,int strength,int fps)
                {
                    BeginTurn(mode,strength);Heading(90);F(localPos,18);
                    long origin=time;
                    for(int n=1;n<=fps/10;n++)Step(dir,time=origin+(long)Math.Round(n*1000000d/fps));
                    return new(Position().X+5*Output().X-14,Output().X,Output().Z);
                }
                foreach(int mode in new[]{1,2})
                {
                    var mid=Response(mode,50,60);
                    check(Near(mid,Response(mode,50,30),.0002f) && Near(mid,Response(mode,50,120),.0002f),"same turn and displacement at 30/60/120 fps");
                    var quickFollow=Response(mode,20,60);var slowFollow=Response(mode,80,60);
                    check(quickFollow.X>mid.X && mid.X>slowFollow.X && quickFollow.Y>mid.Y && mid.Y>slowFollow.Y,"strength controls both translation and heading");
                    BeginTurn(mode,50);Heading(90);Next(dir);
                    check(Output().X is >0 and <.15f,"90 degree turn starts gradually");
                    bool arc=true;float previousYaw=0;
                    for(int n=0;n<230;n++)
                    {
                        float angle=MathF.Atan2(Output().X,Output().Z);
                        arc &= Near(Position()+5*Output(),new(14,-3,7),.0003f) && angle>=previousYaw-.00005f && angle<=Deg(90)+.00005f;
                        previousYaw=angle;Next(dir);
                    }
                    check(arc && Near(Output(),Vector3.UnitX) && Near(Position(),new(9,-3,7)),"orbit and aim share an arc and settle without overshoot");
                    BeginTurn(mode,50,179);Heading(-179);Next(dir);
                    check(Output().X is >0 and <.035f,"179 to -179 takes the short path");
                    BeginTurn(mode,50,0,20);Heading(90);Next(dir);
                    check(Near(Output(),Vector3.UnitZ) && Position().X is >9 and <14,"absolute lens stays fixed during eased orbit");
                    BeginTurn(mode,50);
                    bool steady=true;var previousDir=Output();
                    for(int n=1;n<=150;n++)
                    {
                        Heading(6*n);Next(dir);
                        steady &= Vector3.Distance(Output(),previousDir)<.12f;
                        previousDir=Output();
                    }
                    check(steady,"multi-turn tracking has no heading discontinuities");
                }
                var hardResponse=Response(1,50,60);var softResponse=Response(2,50,60);
                check(hardResponse.X>softResponse.X && hardResponse.Y>softResponse.Y,"hard follow stays more responsive");
                B(mapLine+15,88);Next(dir,new(7,8,9));check(Near(Position(),new(7,8,9)),"map change stops follow");B(mapLine+15,name[15]);
                Q(player+0x38,0);Next(dir);check(Near(Position(),new(12,34,56)) && R(follow+52)==0,"stale character is not used");
                I(follow,0);Q(player+0x78,0);I(player+0x10AE0,0);B(camera+0x38,1);
            }
            foreach(int fps in CameraRecordingRates.Values)
            {
                var settings=new CameraMotion(Cinematic:true);Configure(settings);
                Step(Direction(0),1000000); Vector3 actual=default;
                for(int f=1;f<=fps/5;f++) actual=Step(Direction(Deg(100),Deg(30)),1000000+(long)Math.Round(f*1000000.0/fps));
                actual=Step(Direction(Deg(100),Deg(30)),1200000);
                double x=2*0.2/settings.SmoothSeconds;float factor=(float)(1-(1+x)*Math.Exp(-x));
                check(Near(actual,Direction(Deg(100)*factor,Deg(30)*factor),0.00006f),"cinematic angular damping agrees with continuous-time response at "+fps+" FPS");
                check(MathF.Abs(actual.Length()-1)<0.000001f && RF(node+0x130)==12 && RF(node+0x134)==34 && RF(node+0x138)==56
                    && R(node+0x14C)==0x12345678 && RF(node+0x150)==0.9f,"motion preserves unit direction, position, fourth lane and native FOV at "+fps+" FPS");
            }
            foreach(int fps in CameraRecordingRates.Values)
            foreach(int strength in new[]{1,100})
            {
                float previous=-1;
                foreach(int rate in new[]{10,100,300})
                {
                    var settings=new CameraMotion(Cinematic:true,Smoothness:strength,CinematicRate:rate);
                    Configure(settings);Step(Direction(0),1000000);Vector3 actual=default;
                    for(int f=1;f<=fps;f++)actual=Step(Direction(1,.3f),1000000+(long)Math.Round(f*1000000.0/fps));
                    double x=2.0/settings.SmoothSeconds;float factor=(float)(1-(1+x)*Math.Exp(-x));
                    float progress=MathF.Atan2(actual.X,actual.Z);
                    check(Near(actual,Direction(factor,.3f*factor),.00008f) && progress>=previous && R(data+188)==1,
                        $"turn rate {rate}% strength {strength} follows continuous timing at {fps} FPS");
                    previous=progress;
                }
            }
            Configure(new(Cinematic:true,CinematicRate:10));Step(Direction(0),1000000);Step(Direction(1),1100000);
            Configure(new(Cinematic:true,CinematicRate:300),false);var editedTurn=Step(Direction(1),1100000);
            check(editedTurn.X>0 && editedTurn.X<Direction(1).X && Step(Direction(1),1110000).X>editedTurn.X,
                "editing turn rate preserves the in-flight angle and immediately accelerates tracking");
            Configure(new(Cinematic:true,Smoothness:100,CinematicRate:10));Step(Direction(0),1000000);
            for(int f=1;f<=24000;f++)Step(Direction(1),1000000+(long)Math.Round(f*1000000.0/240));
            check(Output()==Direction(1),"slowest turn rate eventually settles to the exact native direction at 240 FPS");
            Configure(new(Cinematic:true));Vector3 start=Step(Direction(Deg(170)),1000000),next=Step(Direction(Deg(-170)),1100000);
            check(Wrap(MathF.Atan2(next.X,next.Z)-Deg(170))>0 && Wrap(MathF.Atan2(next.X,next.Z)-Deg(170))<Deg(20),"yaw crossing +/-180 degrees takes the short route");
            Configure(new(Cinematic:true));Step(Direction(Deg(30),Deg(80)),1000000);
            next=Step(new(0,-1,0),1010000);check(float.IsFinite(next.X) && MathF.Abs(next.Length()-1)<0.000001f,"looking straight up retains a finite normalized direction");
            for(int f=1;f<=1500;f++)next=Step(Direction(Deg(-35),Deg(-20)),1010000+f*4167);
            Vector3 settled=next;
            for(int f=1501;f<=2500;f++)
                if(Step(Direction(Deg(-35),Deg(-20)),1010000+f*4167)!=settled)throw new Exception("stationary cinematic jitter");
            check(settled==Direction(Deg(-35),Deg(-20)),"cinematic output settles to exact native vector for 1000 identical frames");
            Configure(new(Cinematic:true,Smoothness:1));Step(Direction(0),1000000);float fast=Step(Direction(1),1030000).X;
            Configure(new(Cinematic:true,Smoothness:100));Step(Direction(0),1000000);float slow=Step(Direction(1),1030000).X;
            check(fast>slow && slow>0,"cinematic strength changes start/stop response independently of zoom");
            for(int f=1;f<=2000;f++) // Allow twice the settling time at the doubled response strength.
            {
                var output=Step(Direction(f<30?1:-1),1030000+f*4167);
                if(!float.IsFinite(output.X)||MathF.Abs(output.Length()-1)>0.000001f)throw new Exception("reverse motion invalid");
            }
            check(Near(Output(),Direction(-1)),"reversed mouse turning remains normalized and settles without a continuous spin");
            bool maximalTurnStable=true;
            for(int f=2001;f<=3000;f++) maximalTurnStable &= Step(Direction(-1),1030000+f*4167)==Direction(-1);
            check(maximalTurnStable,"normalized maximal turning reaches exact native direction and stays still for 1000 frames");
            Vector3? breathReference=null;
            foreach(int fps in CameraRecordingRates.Values)
            {
                Configure(new(Breathing:true,BreathStrength:50));Step(Direction(0),1000000);
                for(int f=1;f<=fps*3;f++)next=Step(Direction(0),1000000+(long)Math.Round(f*1000000.0/fps));
                breathReference??=next;
                check(Near(next,breathReference.Value,0.000004f)&&Vector3.Distance(next,Direction(0))>0.0001f,"breathing alone has consistent rhythm at "+fps+" FPS without accumulating pose offsets");
            }
            Configure(new(Breathing:true,BreathStrength:50));Step(Direction(0),1000000);float maximum=0;
            for(int f=1;f<=144*45;f++)
            {
                next=Step(Direction(0),1000000+(long)Math.Round(f*1000000.0/144));maximum=MathF.Max(maximum,(next-Direction(0)).Length());
                if(MathF.Abs(next.Length()-1)>0.000001f || !float.IsFinite(next.X))throw new Exception("breathing drift");
            }
            check(maximum>0.008f && maximum<0.014f,"45 seconds of maximal breathing remain gentle and bounded across phase wraps");
            Configure(new(Breathing:true,BreathStrength:0));Step(Direction(0.8f,0.4f),1000000);
            check(Step(Direction(0.8f,0.4f),2000000)==Direction(0.8f,0.4f),"zero breathing strength preserves the exact native direction");
            foreach(int fps in CameraRecordingRates.Values)
            {
                var maximumTurn=new CameraMotion(Cinematic:true,Smoothness:100);Configure(maximumTurn);
                Step(Direction(0),1000000);
                for(int f=1;f<=fps;f++)next=Step(Direction(1,0.3f),1000000+(long)Math.Round(f*1000000.0/fps));
                double x=2.0/maximumTurn.SmoothSeconds;float factor=(float)(1-(1+x)*Math.Exp(-x));
                check(Near(next,Direction(factor,0.3f*factor),0.00006f),"normalized maximal cinematic turning remains time-consistent at "+fps+" FPS");
                Configure(new(Breathing:true,BreathStrength:100));Step(Direction(0),1000000);
                for(int f=1;f<=fps*3;f++)next=Step(Direction(0),1000000+(long)Math.Round(f*1000000.0/fps));
                var original=breathReference.Value;
                check(MathF.Abs(MathF.Atan2(next.X,next.Z)-2*MathF.Atan2(original.X,original.Z))<0.000004f
                    && MathF.Abs(MathF.Asin(-next.Y)-2*MathF.Asin(-original.Y))<0.000004f,
                    "normalized maximal breathing doubles former maximum yaw and pitch amplitude at "+fps+" FPS");
            }
            Configure(new(Breathing:true,BreathStrength:100));Step(Direction(0),1000000);maximum=0;
            for(int f=1;f<=144*45;f++)
            {
                next=Step(Direction(0),1000000+(long)Math.Round(f*1000000.0/144));maximum=MathF.Max(maximum,(next-Direction(0)).Length());
                if(MathF.Abs(next.Length()-1)>0.000001f || !float.IsFinite(next.X))throw new Exception("maximal breathing drift");
            }
            check(maximum>0.016f && maximum<0.028f,"normalized maximal breathing remains bounded for 45 seconds without phase resets");
            Configure(new(Cinematic:true,Breathing:true));Step(Direction(0),1000000);next=Step(Direction(1),1100000);
            check(next.X>0 && next.X<Direction(1).X && MathF.Abs(next.Y)>0.00001f,"breathing overlays cinematic yaw while native zoom remains independent");
            Configure(new(Breathing:true),false);next=Step(Direction(1),1110000);
            check(MathF.Abs(MathF.Atan2(next.X,next.Z)-1)<0.01f,"disabling cinematic damping leaves independently enabled breathing active");
            Configure(CameraMotion.Default,false);check(Step(Direction(-0.4f),1120000)==Direction(-0.4f) && R(data+188)==0,"disabling both effects immediately restores native camera direction");
            Configure(new(Cinematic:true));Step(Direction(0),1000000);Step(Direction(1),1010000);
            check(Step(Direction(1),2000000)==Direction(1),"long frame gap resets cinematic pose instead of replaying old rotation");
            Step(Direction(0),2010000);check(Step(Direction(0),1900000)==Direction(0),"backward motion clock safely resets the target pose");
            Step(Direction(1),1910000);B(camera+0x38,4);
            check(Step(Direction(1),1920000)==Direction(1),"switching handheld to drone resets the cinematic trajectory");
            foreach(byte mode in new byte[]{0,2,3,5})
            { B(camera+0x38,mode);check(Step(Direction(1),1930000)==Direction(1)&&R(data+188)==0,"unsupported camera mode stays native and clears motion state: "+mode); }
            B(camera+0x38,1);Step(Direction(0),2000000);Q(camera+0x48,player+8);
            check(Step(Direction(1),2010000)==Direction(1)&&R(data+188)==0,"another player's camera receives neither cinematic smoothing nor breathing");Q(camera+0x48,player);
            Step(Direction(0),2100000);I(clockData+8,0);
            check(Step(Direction(1),2110000)==Direction(1)&&R(data+188)==0,"failed motion clock leaves the original direction untouched");I(clockData+8,1);
            Configure(new(Cinematic:true));Step(Direction(0),1000000);F(data+204,float.NaN);
            check(Step(Direction(1),1010000)==Direction(1),"invalid cinematic angle resets to the native direction");
            check(Step(new(float.NaN,0,1),1020000).Z==1 && R(data+188)==0,"invalid native direction is rejected without inventing a camera pose");
            Configure(new(Cinematic:true));Step(Direction(0),1000000);I(data,0);
            F(node+0x140,1);F(node+0x144,0);F(node+0x148,0);invoke(camera,context,node,0.9f);
            check(Output()==new Vector3(1,0,0) && R(data+188)==0,"expired heartbeat immediately restores native rotation and clears inertia");

            // Exercise spatial smoothing through the same emitted hook as the
            // game, with a new native position supplied on every frame.
            Vector3 Move(Vector3 position,long micros) { Step(Direction(0),micros,position);return Position(); }
            var movement=new CameraMotion(SmoothMovement:true);
            foreach(int fps in CameraRecordingRates.Values)
            foreach(int strength in new[]{1,100})
            {
                float previous=-1;
                foreach(int rate in new[]{10,100,300})
                {
                    var settings=movement with { MovementStrength=strength,MovementRate=rate };
                    Configure(settings);Move(Vector3.Zero,1000000);Vector3 actual=default;
                    var target=new Vector3(10,4,-8);
                    for(int f=1;f<=fps;f++)actual=Move(target,1000000+(long)Math.Round(f*1000000.0/fps));
                    double x=2.0/settings.MovementSeconds;float factor=(float)(1-(1+x)*Math.Exp(-x));
                    check(Near(actual,target*factor,.0001f) && actual.X>=previous && R(data+276)==1,
                        $"movement rate {rate}% strength {strength} follows continuous timing at {fps} FPS");
                    previous=actual.X;
                }
            }
            Configure(movement with { MovementRate=10 });Move(Vector3.Zero,1000000);Move(new(10,0,0),1100000);
            Configure(movement with { MovementRate=300 },false);float editedMove=Move(new(10,0,0),1100000).X;
            check(editedMove>0 && editedMove<10 && Move(new(10,0,0),1110000).X>editedMove,
                "editing movement rate retains current position and immediately accelerates tracking");
            Configure(movement with { MovementStrength=100,MovementRate=10 });Move(Vector3.Zero,1000000);
            for(int f=1;f<=24000;f++)Move(new(10,0,0),1000000+(long)Math.Round(f*1000000.0/240));
            check(Position()==new Vector3(10,0,0),"slowest movement rate settles to the exact native position at 240 FPS");
            foreach(int fps in CameraRecordingRates.Values)
            {
                Configure(movement);Move(Vector3.Zero,1000000);Vector3 actual=default;
                var target=new Vector3(10,4,-8);
                for(int f=1;f<=fps;f++)actual=Move(target,1000000+(long)Math.Round(f*1000000.0/fps));
                double x=2.0/movement.MovementSeconds;float factor=(float)(1-(1+x)*Math.Exp(-x));
                check(Near(actual,target*factor,0.00005f),"spatial damping follows continuous-time response at "+fps+" FPS");
                check(Output()==Direction(0) && R(node+0x13C)==0x13572468 && R(node+0x14C)==0x12345678 && RF(node+0x150)==0.9f
                    && RF(data+368)==target.X && R(data+276)==1 && R(data+188)==0,
                    "movement alone preserves direction, both fourth lanes and FOV without feeding output into input at "+fps+" FPS");
            }
            Configure(movement);Move(Vector3.Zero,1000000);Vector3 moved=Move(new(10,0,0),1030000);
            check(moved.X>0 && moved.X<10,"movement gently starts from previous native position");
            check(Move(new(10,0,0),1030000)==moved,"same-timestamp spatial frames remain stable");
            check(Move(new(10,0,0),1030100).X>moved.X,"spatial movement advances on submillisecond frames");
            float prior=Position().X;
            for(int f=1;f<=1500;f++)
            {
                moved=Move(new(10,0,0),1030100+f*4167);
                if(moved.X<prior || moved.X>10 || !float.IsFinite(moved.X))throw new Exception("spatial overshoot");
                prior=moved.X;
            }
            bool stableMovement=true;
            for(int f=1501;f<=2500;f++)stableMovement&=Move(new(10,0,0),1030100+f*4167)==new Vector3(10,0,0);
            check(stableMovement,"movement settles to exact native position for 1000 stationary frames");
            Configure(movement);Move(new(1000,-1000,500),1000000);
            for(int f=1;f<=2400;f++)moved=Move(new(1010,-996,508),1000000+f*4167);
            check(moved==new Vector3(1010,-996,508),"movement settles exactly at larger world coordinates without residual float drift");
            Configure(movement with { MovementStrength=1 });Move(Vector3.Zero,1000000);float quick=Move(new(10,0,0),1030000).X;
            Configure(movement with { MovementStrength=100 });Move(Vector3.Zero,1000000);float gentle=Move(new(10,0,0),1030000).X;
            check(quick>gentle && gentle>0,"movement strength independently controls acceleration and stopping");
            Configure(movement,false);check(Move(new(10,0,0),1035000).X<10,"adjusting movement strength retains the current trajectory");
            for(int f=1;f<=1500;f++)
            {
                moved=Move(new(f<30?10:-10,0,0),1035000+f*4167);
                if(!float.IsFinite(moved.X)||moved.X< -10||moved.X>10)throw new Exception("reverse spatial overshoot");
            }
            check(moved==new Vector3(-10,0,0),"reversed spatial input remains bounded and settles at the new target");
            Configure(movement);Move(Vector3.Zero,1000000);Move(new(10,0,0),1010000);
            check(Move(new(100,50,-100),1020000)==new Vector3(100,50,-100),"teleport resets spatial inertia rather than flying across the scene");
            check(Move(new(101,50,-100),2000000)==new Vector3(101,50,-100),"long frame gap resets spatial trajectory");
            Move(new(102,50,-100),2010000);
            check(Move(new(103,50,-100),1900000)==new Vector3(103,50,-100),"backward counter resets spatial trajectory");
            foreach(byte mode in new byte[]{4,1})
            {
                B(camera+0x38,mode);check(Move(new(104,50,-100),1910000)==new Vector3(104,50,-100),"camera mode changes reset spatial trajectory: "+mode);
                Move(new(105,50,-100),1920000);
            }
            Configure(movement);Move(Vector3.Zero,1000000);I(data+272,R(data+272)+1);
            check(Move(new(10,0,0),1010000)==new Vector3(10,0,0),"movement generation change discards stale path");
            Move(Vector3.Zero,1020000);Q(wrapper+0x10,node+16);I(data,120);Q(clockData,1030000);
            F(node+16+0x130,10);F(node+16+0x134,0);F(node+16+0x138,0);
            invoke(camera,context,node+16,0.9f);
            check(RF(node+16+0x130)==10 && Marshal.ReadInt64((IntPtr)(data+288))==node+16,
                "new camera node begins at its own native world position");
            Q(wrapper+0x10,node);Configure(movement);Move(Vector3.Zero,1010000);
            Move(Vector3.Zero,1020000);Q(data+320,BitConverter.DoubleToInt64Bits(double.NaN));
            check(Move(new(10,0,0),1030000)==new Vector3(10,0,0),"corrupt spatial state resets to native position");
            check(float.IsNaN(Move(new(float.NaN,0,0),1040000).X)&&R(data+276)==0,"invalid native position remains untouched and clears movement state");
            Configure(movement);Move(Vector3.Zero,1000000);I(clockData+8,0);
            check(Move(new(10,0,0),1010000)==new Vector3(10,0,0)&&R(data+276)==0,"unavailable clock leaves native position intact");I(clockData+8,1);
            foreach(byte mode in new byte[]{0,2,3,5})
            { B(camera+0x38,mode);check(Move(new(10,0,0),1020000)==new Vector3(10,0,0)&&R(data+276)==0,"unsupported camera mode retains native position: "+mode); }
            B(camera+0x38,1);Configure(movement);Move(Vector3.Zero,1000000);Q(camera+0x48,player+8);
            check(Move(new(10,0,0),1010000)==new Vector3(10,0,0)&&R(data+276)==0,"another player's position is never smoothed");Q(camera+0x48,player);
            Configure(movement);Move(Vector3.Zero,1000000);I(data,0);F(node+0x130,10);invoke(camera,context,node,0.9f);
            check(Position()==new Vector3(10,0,0)&&R(data+276)==0,"expired heartbeat immediately restores native position");
            Configure(new(Cinematic:true,Smoothness:100,Breathing:true,BreathStrength:100,SmoothMovement:true));
            I(data+56,1);F(data+60,new CameraZoom(true,100).SmoothSeconds);I(data+108,0);
            Step(Direction(0),1000000,Vector3.Zero);next=Step(Direction(1),1100000,new(10,0,0));
            check(next.X>0 && next.X<Direction(1).X && MathF.Abs(next.Y)>0.00001f && Position().X>0 && Position().X<10
                && R(data+276)==1 && R(data+188)==1 && R(data+108)==1,
                "normalized maximal cinematic, breathing and zoom compose with spatial movement in one native hook");
            Configure(new(Cinematic:true,Smoothness:100,Breathing:true,BreathStrength:100),false);
            Step(Direction(1),1110000,new(10,0,0));
            check(Position()==new Vector3(10,0,0)&&R(data+276)==0&&R(data+188)==1,"disabling movement restores exact position while direction effects continue");
            Configure(movement,false);Step(Direction(1),1120000,new(10,0,0));
            check(Output()==Direction(1)&&R(data+188)==0&&R(data+276)==1,"disabling direction effects leaves independent movement enabled");
            I(data+56,0);B(camera+0x38,4);
            var focus=new CameraMotion(FixedPoint:true,FocusDistance:10);
            Vector3 FocusTarget()=>new(RF(data+476),RF(data+480),RF(data+484));
            foreach(float distance in new[]{.1f,12.5f,15f,50f,200f}){
                Configure(focus with{FocusDistance=distance});Step(Direction(0),1000000,Vector3.Zero);
                check(FocusTarget()==new Vector3(0,0,distance)&&R(data+404)==1,
                    "native drone focus accepts fractional world distance "+distance);
            }
            foreach(var mode in new[]{CameraFocusMode.Strict,CameraFocusMode.Soft}){
                var target=new CameraRouteTarget("CandleSpace",24,7,-32);
                Configure(focus with{FocusTarget=target,FocusMode=mode});
                var output=Step(Direction(0),1000000,Vector3.Zero);
                bool fixedWorld=FocusTarget()==target.Position&&Near(output,Vector3.Normalize(target.Position));
                for(int frame=1;frame<=180;frame++){
                    var position=new Vector3(frame*.02f,MathF.Sin(frame*.02f),0);
                    output=Step(Direction(.7f),1000000+frame*16667,position);
                    fixedWorld&=FocusTarget()==target.Position&&R(data+404)==1&&float.IsFinite(output.Length());
                    if(mode==CameraFocusMode.Strict)fixedWorld&=Near(output,Vector3.Normalize(target.Position-position));
                }
                check(fixedWorld,"explicit XYZ focus remains fixed during camera movement in "+mode);
                Configure(focus with{FocusTarget=target with{X=40},FocusMode=mode});
                Step(Direction(0),5000000,Vector3.Zero);
                check(FocusTarget()==new Vector3(40,7,-32),"editing XYZ replaces the native world point in "+mode);
            }
            Configure(focus with{FocusTarget=new("CandleSpace",1,2,3)});F(data+532,float.NaN);
            Step(Direction(0),1000000,Vector3.Zero);
            check(R(data+404)!=1,"native helper rejects corrupted explicit target coordinates");
            Configure(focus);Step(Direction(0),1000000,Vector3.Zero);
            check(FocusTarget()==new Vector3(0,0,10) && R(data+404)==1,"drone captures a world point in front of its current view");
            foreach(int fps in CameraRecordingRates.Values)
            {
                Configure(focus);Step(Direction(0),1000000,Vector3.Zero);bool exact=true;
                for(int f=1;f<=fps*4;f++)
                {
                    float a=f/(fps*4f)*MathF.PI*2;Vector3 p=new(MathF.Sin(a)*8,MathF.Sin(a*2)*3,10-MathF.Cos(a)*10);
                    next=Step(Direction(1.2f),1000000+(long)Math.Round(f*1000000.0/fps),p);
                    exact &= Near(next,Vector3.Normalize(new Vector3(0,0,10)-p),0.000002f) && FocusTarget()==new Vector3(0,0,10);
                }
                check(exact,"drone orbit preserves exact world target despite native turning at "+fps+" FPS");
            }
            var soft=focus with {FocusMode=CameraFocusMode.Soft};
            long otherCamera=Alloc(),otherWrapper=Alloc(),otherNode=Alloc(),otherContext=Alloc();
            Q(otherCamera+0x48,player);Q(otherCamera+0x88,otherWrapper);Q(otherWrapper+0x10,otherNode);
            B(otherCamera+0x38,4);B(otherCamera+0x64,1);F(otherCamera+0x134,0.5f);
            foreach(var setting in new[]{focus,soft})
            {
                Configure(setting);Step(Direction(0),1000000,Vector3.Zero);
                Vector3 original=FocusTarget();int generation=R(data+400),consumed=R(data+464),applied=R(data+472),heartbeat=R(data);
                for(int frame=0;frame<240;frame++)invoke(otherCamera,context,otherNode,0.9f);
                check(R(data+404)==1 && FocusTarget()==original && R(data+472)==applied && R(data)==heartbeat
                    && R(data+400)==generation && R(data+464)==consumed && RF(otherNode+0x150)==0.9f,
                    "unrelated camera updates cannot expire the local drone target or consume its heartbeat: "+setting.FocusMode);
                invoke(otherCamera,otherContext,otherNode,0.9f);
                check(R(data+404)==1 && R(data)==heartbeat,"unrelated context leaves current focus state intact: "+setting.FocusMode);
                next=Step(Direction(2),1010000,new(3,0,0));
                check(R(data+404)==1 && FocusTarget()==original && next!=Direction(2),
                    "local focus automatically continues after interleaved unrelated updates: "+setting.FocusMode);
                foreach(float invalid in new[]{float.NaN,-0.1f,1.1f,float.PositiveInfinity,-0.0f})
                {
                    F(node+0x140,Direction(2).X);F(node+0x144,0);F(node+0x148,Direction(2).Z);
                    F(camera+0x134,invalid);invoke(camera,context,node,0.9f);
                    check(R(data+404)==1 && FocusTarget()==original && RF(node+0x150)==0.9f && Output()!=Direction(2),
                        "invalid native zoom preserves world point while rejecting FOV extension: "+setting.FocusMode+" / "+invalid);
                    next=Step(Direction(2),1020000,new(3,0,0));
                    check(R(data+404)==1 && FocusTarget()==original && next!=Direction(2),
                        "valid zoom resumes the original target without toggling: "+setting.FocusMode+" / "+invalid);
                }
                foreach(float invalid in new[]{float.NaN,0.01f,4f})
                {
                    F(node+0x140,Direction(2).X);F(node+0x144,0);F(node+0x148,Direction(2).Z);
                    invoke(camera,context,node,invalid);
                    check(R(data+404)==1 && FocusTarget()==original && Output()!=Direction(2)
                        && R(node+0x150)==BitConverter.SingleToInt32Bits(invalid),
                        "single rejected native FOV cannot discard a fixed world point: "+setting.FocusMode+" / "+invalid);
                    next=Step(Direction(2),1030000,new(3,0,0));
                    check(R(data+404)==1 && FocusTarget()==original && next!=Direction(2),
                        "valid FOV resumes the same focus state: "+setting.FocusMode+" / "+invalid);
                }
                I(data+56,1);Step(Direction(2),1040000,new(3,0,0));
                F(camera+0x134,float.NaN);F(node+0x140,Direction(2).X);F(node+0x148,Direction(2).Z);
                invoke(camera,context,node,0.9f);
                check(R(data+404)==1 && FocusTarget()==original && Output()!=Direction(2)
                    && RF(node+0x150)==0.9f && R(data+108)==0,
                    "invalid zoom bypasses FOV damping while focus remains active: "+setting.FocusMode);
                next=Step(Direction(2),1050000,new(3,0,0));
                check(R(data+404)==1 && FocusTarget()==original && R(data+108)==1,
                    "zoom and focus recover independently from a rejected FOV input: "+setting.FocusMode);
                I(data+56,0);
            }
            foreach(int fps in CameraRecordingRates.Values)
            {
                Configure(soft);Step(Direction(0),1000000,Vector3.Zero);
                bool continuous=true;int generation=R(data+400),consumed=R(data+464);
                for(int frame=1;frame<=fps*30;frame++)
                {
                    float angle=frame*(MathF.PI*2/(fps*4));
                    Vector3 p=new(MathF.Sin(angle)*8,MathF.Sin(angle*2)*3,10-MathF.Cos(angle)*10);
                    next=Step(Direction(-2),1000000+(long)Math.Round(frame*1000000.0/fps),p);
                    for(int foreign=0;foreign<3;foreign++)invoke(otherCamera,context,otherNode,0.9f);
                    if(frame%113==0){F(camera+0x134,float.NaN);invoke(camera,context,node,0.9f);}
                    continuous &= R(data+404)==1 && FocusTarget()==new Vector3(0,0,10)
                        && R(data+400)==generation && R(data+464)==consumed && R(data+512)==0
                        && float.IsFinite(Output().X) && MathF.Abs(Output().Length()-1)<0.000001f;
                }
                check(continuous,"30 seconds of soft orbit with foreign cameras and rejected zoom frames retain one target at "+fps+" FPS");
            }
            foreach(int fps in CameraRecordingRates.Values)
            {
                Configure(soft);Step(Direction(0),1000000,Vector3.Zero);
                Vector3 original=FocusTarget();int generation=R(data+400),consumed=R(data+464);
                long frameMicros=(long)Math.Round(1000000.0/fps);
                Vector3 softPosition=new(-10,0,0),aim=Vector3.Normalize(original-softPosition);
                next=Step(Direction(-2),1000000+frameMicros,softPosition);
                float expectedAngle=MathF.PI/4*(1-MathF.Exp(-frameMicros/1000000f/0.18f));
                check(next.X>0 && next.X<aim.X && Near(next,Direction(expectedAngle),0.000035f)
                    && MathF.Abs(next.Length()-1)<0.000001f && R(data+404)==1,
                    "soft follow allows temporary composition lag with a time-based angular response at "+fps+" FPS");
                for(int frame=2;frame<=fps*3;frame++)
                    next=Step(Direction(-2),1000000+(long)Math.Round(frame*1000000.0/fps),softPosition);
                check(next==aim && FocusTarget()==original && R(data+400)==generation && R(data+464)==consumed,
                    "soft follow settles exactly on the same world point without drift or recapture at "+fps+" FPS");
                bool bounded=true;float maximumError=0;
                for(int frame=1;frame<=fps*4;frame++)
                {
                    float angle=frame*(MathF.PI*2/(fps*4));
                    Vector3 p=new(MathF.Sin(angle)*8,MathF.Sin(angle*2)*3,10-MathF.Cos(angle)*10);
                    next=Step(Direction(-2),4000000+(long)Math.Round(frame*1000000.0/fps),p);
                    maximumError=MathF.Max(maximumError,Vector3.Distance(next,Vector3.Normalize(original-p)));
                    bounded &= float.IsFinite(next.X) && MathF.Abs(next.Length()-1)<0.000001f
                        && FocusTarget()==original && R(data+404)==1 && R(data+188)==0;
                }
                check(bounded && maximumError>0.05f && maximumError<1,
                    "soft-follow drone orbit remains finite with bounded lag across angle seams and elevation at "+fps+" FPS");
                Vector3 displayed=next;
                Configure(focus,false);next=Step(Direction(-2),8010000,new(3,1,0));
                check(Near(next,Vector3.Normalize(original-new Vector3(3,1,0)),0.000002f)
                    && FocusTarget()==original && R(data+400)==generation,
                    "switching soft to strict immediately centers the existing point without reselecting at "+fps+" FPS");
                displayed=next;Configure(soft,false);
                next=Step(Direction(-2),8020000,new(4,1,0));
                check(Vector3.Distance(next,displayed)<Vector3.Distance(Vector3.Normalize(original-new Vector3(4,1,0)),displayed)
                    && FocusTarget()==original && R(data+400)==generation,
                    "switching strict to soft begins from the displayed orientation and preserves the point at "+fps+" FPS");
            }
            foreach(long gap in new[]{300000L,1600000L,6000000L,30000000L})
            {
                Configure(soft);Vector3 displayed=Step(Direction(0),1000000,Vector3.Zero);
                next=Step(Direction(2),1000000+gap,new(5,0,0));
                check(next==displayed && FocusTarget()==new Vector3(0,0,10) && R(data+404)==1,
                    "soft follow keeps displayed pose and world point through recording pauses without replaying elapsed inertia: "+gap);
                next=Step(Direction(2),1010000+gap,new(5,0,0));
                check(next.X<0 && next.X>Vector3.Normalize(new Vector3(-5,0,10)).X,
                    "soft follow automatically resumes after recorder pause: "+gap);
            }
            foreach(Vector3 p in new[]{new Vector3(0,0,20),new Vector3(0,-10,10),new Vector3(0,10,10)})
            {
                Configure(soft);Step(Direction(0),1000000,Vector3.Zero);
                next=Step(Direction(-2),1100000,p);
                check(float.IsFinite(next.X) && MathF.Abs(next.Length()-1)<0.000001f && next!=Direction(0),
                    "soft follow chooses a valid spherical arc for opposite and vertical directions: "+p);
                for(int frame=1;frame<=500;frame++)next=Step(Direction(-2),1100000+frame*10000,p);
                check(Near(next,Vector3.Normalize(FocusTarget()-p),0.000002f),
                    "opposite and vertical soft arcs settle on the unchanged target: "+p);
            }
            Configure(soft);Step(Direction(3.1f),1000000,Vector3.Zero);
            Vector3 seamPoint=FocusTarget()-Direction(-3.1f)*10;
            next=Step(Direction(0),1010000,seamPoint);
            check(MathF.Abs(Wrap(MathF.Atan2(next.X,next.Z)-3.1f))<0.01f,
                "soft follow crosses the yaw seam along the short arc rather than rotating around the world");
            Configure(soft);Step(Direction(0),1000000,Vector3.Zero);next=Step(Direction(2),1100000,new(5,0,0));
            Vector3 softDisplayed=next;Configure(CameraMotion.Default,false);
            next=Step(Direction(2),1110000,new(5,0,0));
            check(next==softDisplayed && Near(Direction(RF(camera+0x120),RF(camera+0x124)),softDisplayed,0.000025f),
                "disabling soft follow hands the actual eased view to native control rather than snapping to the ideal target");
            Configure(soft);Step(Direction(0),1000000,Vector3.Zero);
            next=Step(Direction(2),1100000,new(5,0,0));softDisplayed=next;
            I(data+400,R(data+400)+1);F(data+396,20);Step(Direction(-2),1110000,new(5,0,0));
            check(Near(FocusTarget(),new Vector3(5,0,0)+softDisplayed*20,0.000003f),
                "retargeting soft follow selects along the visible eased view rather than the hidden desired view");
            Configure(soft);Step(Direction(0),1000000,Vector3.Zero);I(data+124,2);
            next=Step(Direction(2),1010000,new(3,0,0));
            check(R(data+404)==2 && next==Direction(2),"invalid native focus mode fails closed without publishing a direction");
            Configure(focus with { Cinematic=true,Breathing=true,SmoothMovement=true });Step(Direction(0),1000000,Vector3.Zero);
            next=Step(Direction(1),1100000,new(10,4,0));
            check(Position().X>0 && Position().X<10 && Near(next,Vector3.Normalize(FocusTarget()-Position()),0.000002f)
                && R(data+188)==0 && R(data+276)==1,"fixed point uses smoothed displayed position and takes priority over cinematic and breathing");
            Vector3 kept=FocusTarget();Configure(focus with { Cinematic=true,Breathing=true,SmoothMovement=true },false);
            Step(Direction(-1),1110000,new(11,4,0));check(FocusTarget()==kept,"motion strength and unrelated option updates do not relocate target");
            Configure(focus);Step(Direction(0),1000000,Vector3.Zero);next=Step(Direction(1),1010000,new(3,0,0));
            kept=next;I(data+392,-1);Step(Direction(-1),1020000,new(3,0,0));
            check(Output()==kept && R(data+404)==1,"config publication preserves locked view while capture config is busy");
            I(data+392,1);F(data+396,20);I(data+400,R(data+400)+1);next=Step(Direction(-1),1030000,new(3,0,0));
            check(Near(FocusTarget(),new Vector3(3,0,0)+kept*20,0.000003f),"retarget selects along visible locked direction rather than hidden native direction");
            Configure(focus);Step(Direction(0),1000000,Vector3.Zero);Step(Direction(1),1010000,new(0,0,10));
            check(R(data+404)==3 && Output()==Direction(0),"arriving at target keeps last valid view without zero-vector normalization");
            next=Step(Direction(1),1020000,new(1,0,10));check(Near(next,new(-1,0,0))&&R(data+404)==1&&FocusTarget()==new Vector3(0,0,10),"flying away resumes the same fixed world target");
            foreach(byte mode in new byte[]{0,1,2,3,5})
            {
                Configure(focus);B(camera+0x38,4);Step(Direction(0),1000000,Vector3.Zero);
                B(camera+0x38,mode);next=Step(Direction(1),1010000,new(3,0,0));
                check(next==Direction(1)&&R(data+404)==2,"fixed point never changes other camera modes: "+mode);
                B(camera+0x38,4);next=Step(Direction(1),1020000,new(3,0,0));
                check(next==Direction(1)&&R(data+404)==2,"returning to drone requires explicit new capture after leaving mode: "+mode);
            }
            Configure(focus);Step(Direction(0),1000000,Vector3.Zero);Step(Direction(1),1010000,new(100,0,0));
            check(R(data+404)==2&&Output()==Direction(1),"teleport invalidates fixed target instead of looking into old scene");
            check(R(data+512)==9,"first native focus-loss reason identifies a spatial discontinuity");
            Step(Direction(1),1020000,new(101,0,0));check(R(data+404)==2,"invalid target stays disarmed until explicit reselect");
            check(R(data+512)==9,"subsequent rejected frames preserve the first focus-loss evidence");
            I(data+400,R(data+400)+1);Step(Direction(1),1030000,new(101,0,0));check(R(data+404)==1 && R(data+512)==0,"explicit reselect recovers after discontinuity and clears previous loss reason");
            Configure(focus);Step(Direction(0),1000000,Vector3.Zero);
            bool sustained=true;
            for(int frame=1;frame<=240*60*30;frame++)
            {
                float angle=frame*(MathF.PI*2/(240*8));
                Vector3 position=new(MathF.Sin(angle)*8,MathF.Sin(angle*2)*6,10-MathF.Cos(angle)*10);
                Vector3 output=Step(Direction(angle),1000000+(long)Math.Round(frame*1000000.0/240),position);
                sustained &= R(data+404)==1 && FocusTarget()==new Vector3(0,0,10)
                    && Near(output,Vector3.Normalize(FocusTarget()-position),0.000003f);
            }
            check(sustained,"actual native fixed-point helper completes thirty simulated minutes at 240 FPS without drift or invalid state");
            foreach(int fps in CameraRecordingRates.Values)
            foreach(long pause in new[]{300000L,1600000L,6000000L,30000000L})
            {
                Configure(focus with {SmoothMovement=true});Step(Direction(0),1000000,Vector3.Zero);
                Vector3 original=FocusTarget();int generation=R(data+400),consumed=R(data+464);
                long time=1000000+pause;
                next=Step(Direction(2.6f),time,new(2,1,0));
                check(R(data+404)==1 && FocusTarget()==original && R(data+400)==generation && R(data+464)==consumed
                    && Position()==new Vector3(2,1,0) && Near(next,Vector3.Normalize(original-Position()),0.000002f),
                    "recorder startup pause preserves world point while resetting movement damping at "+fps+" FPS / "+pause+" us");
                bool continuous=true;
                for(int frame=1;frame<=fps*2;frame++)
                {
                    Vector3 p=new(2+frame/(float)fps,1,0);
                    next=Step(Direction(-2.6f),time+(long)Math.Round(frame*1000000.0/fps),p);
                    continuous &= R(data+404)==1 && FocusTarget()==original && Near(next,Vector3.Normalize(original-Position()),0.000002f);
                }
                check(continuous,"fixed-point flight continues after recording pause at "+fps+" FPS / "+pause+" us");
                next=Step(Direction(-2),time+2000000+pause,new(5,1,0));
                check(R(data+404)==1 && FocusTarget()==original && Near(next,Vector3.Normalize(original-Position()),0.000002f),
                    "recorder stop pause also retains the same world target at "+fps+" FPS / "+pause+" us");
            }
            foreach(int reason in new[]{0,1,2,3})
            {
                Configure(focus);Step(Direction(0),1000000,Vector3.Zero);
                if(reason==0)Q(data+408,avatar+8);if(reason==1)Q(data+16,context+8);if(reason==2)Q(camera+0x48,player+8);
                next=Step(Direction(1),reason==3?999999:1010000,new(3,0,0));
                check(R(data+404)==2&&next==Direction(1),"fixed target invalidates on scene/owner/clock change: "+reason);
                Q(data+16,context);Q(camera+0x48,player);
            }
            Configure(focus);Step(Direction(0),1000000,Vector3.Zero);I(data,0);F(node+0x140,1);F(node+0x144,0);F(node+0x148,0);invoke(camera,context,node,0.9f);
            check(R(data+404)==2&&Output()==new Vector3(1,0,0),"heartbeat expiry disarms fixed target and preserves native direction");
            check(R(data+512)==2,"hook reports heartbeat expiry independently of pose validation failures");
            Configure(focus);Step(Direction(0),1000000,Vector3.Zero);Configure(new(Cinematic:true,Breathing:true),false);
            next=Step(Direction(0),1010000,new(3,0,0));
            check(next==Direction(0) && R(data+188)==0,"disabling fixed point first hands the displayed pose back to native controls");
            Step(Direction(RF(camera+0x120),RF(camera+0x124)),1020000,new(3,0,0));
            next=Step(Direction(1),1110000,new(3,0,0));
            check(R(data+188)==1 && next.X>0 && next.X<Direction(1).X && MathF.Abs(next.Y)>0.00001f,
                "disabling fixed point restores preserved cinematic and breathing controls");
            foreach(int fps in CameraRecordingRates.Values)
            foreach(float yaw in new[]{-3.1f,-1.5f,0f,1.5f,3.1f})
            {
                I(data+56,0);I(data+120,0);Configure(focus);
                Vector3 displayed=Step(Direction(yaw,0.45f),1000000,Vector3.Zero);
                F(camera+0x120,-yaw+0.8f);F(camera+0x124,-0.3f);
                F(camera+0x100,-yaw+0.8f);F(camera+0x104,-0.3f);
                F(camera+0x110,20);F(camera+0x114,-20);
                F(camera+0x108,0.2f);F(camera+0x118,0.3f);F(camera+0x128,0.4f);
                Configure(CameraMotion.Default,false);
                next=Step(Direction(-yaw+0.8f,-0.3f),1010000,Vector3.Zero);
                Vector3 native=Direction(RF(camera+0x120),RF(camera+0x124));
                check(next==displayed && Near(native,displayed,0.000025f) && R(data+404)==2
                    && RF(camera+0x100)==RF(camera+0x120) && RF(camera+0x104)==RF(camera+0x124)
                    && RF(camera+0x110)==0 && RF(camera+0x114)==0
                    && RF(camera+0x108)==0.2f && RF(camera+0x118)==0.3f && RF(camera+0x128)==0.4f,
                    "disabling the only control seeds native yaw/pitch from displayed view without roll writes at "+fps+" FPS / "+yaw);
                check(Near(Step(native,1010000+1000000/fps,Vector3.Zero),displayed,0.000025f),
                    "first fully native frame retains released view with no snap at "+fps+" FPS / "+yaw);
                Vector3 mouse=Direction(RF(camera+0x120)+0.05f,RF(camera+0x124));
                check(Step(mouse,1020000+1000000/fps,Vector3.Zero)==mouse,
                    "native mouse turning resumes immediately after release at "+fps+" FPS / "+yaw);
            }
            foreach(int reason in new[]{0,1,2,3,4,5})
            {
                Configure(focus);B(camera+0x38,4);Step(Direction(0),1000000,Vector3.Zero);
                F(camera+0x120,2);F(camera+0x124,0.3f);Configure(CameraMotion.Default,false);
                if(reason==0)Q(data+408,avatar+8);
                if(reason==1)Q(data+416,node+16);
                if(reason==2)Q(data+432,context+16);
                if(reason==3)B(camera+0x38,1);
                Step(Direction(2),reason==4?999999:1010000,reason==5?new(100,0,0):Vector3.Zero);
                check(RF(camera+0x120)==2 && RF(camera+0x124)==0.3f,
                    "release never transfers an old pose across scene, node, owner, mode, clock or teleport changes: "+reason);
            }
            B(camera+0x38,4);
            foreach(long pauseLength in new[]{100000L,2000000L,30000000L})
            {
                B(camera+0x38,4);I(data+120,0);I(data+56,1);
                Configure(focus with {Cinematic=true,Breathing=true,SmoothMovement=true});
                Step(Direction(0),1000000,Vector3.Zero);
                Vector3 original=FocusTarget();int generation=R(data+400),consumed=R(data+464);
                I(data+120,1);
                // Native pose updates can stop entirely during drone lock.
                // No helper runs until the first frame after releasing it.
                I(data+120,2);next=Step(Direction(1),1000000+pauseLength,new(2,0,0));
                check(R(data+120)==0 && R(data+404)==1 && FocusTarget()==original
                    && R(data+400)==generation && R(data+464)==consumed
                    && Near(next,Vector3.Normalize(original-Position()),0.000002f),
                    "unlock after "+pauseLength+" microseconds resumes the same world target without toggling or recapture");
                next=Step(Direction(-1),1000000+pauseLength+10000,new(3,0,0));
                check(R(data+404)==1 && Position().X>2 && Position().X<3 && R(data+276)==1 && R(data+108)==1,
                    "movement and zoom remain active on subsequent unlocked drone frames: "+pauseLength);
            }
            Configure(new(Cinematic:true,Breathing:true,SmoothMovement:true));I(data+120,0);
            Step(Direction(0),1000000,Vector3.Zero);I(data+120,1);
            next=Step(Direction(1),2000000,new(2,0,0));
            check(next==Direction(1) && Position()==new Vector3(2,0,0)
                && R(data+188)==0 && R(data+276)==0 && R(data+108)==0,
                "suspension bypasses angular, position and zoom damping without clearing enabled preferences");
            I(data+120,2);next=Step(Direction(0),31000000,new(2,0,0));
            check(next==Direction(0) && Position()==new Vector3(2,0,0),
                "first unlocked frame starts all damping from current native pose without a stale-trajectory jump");
            next=Step(Direction(1),31100000,new(4,0,0));
            check(next.X>0 && next.X<Direction(1).X && MathF.Abs(next.Y)>0.00001f
                && Position().X>2 && Position().X<4 && R(data+188)==1 && R(data+276)==1 && R(data+108)==1,
                "cinematic, breathing, spatial smoothing and zoom recover together without any switch edits");
            foreach(int reason in new[]{0,1,2,3,4,5,6})
            {
                I(data+120,0);Configure(focus);Step(Direction(0),1000000,Vector3.Zero);
                I(data+120,1);
                if(reason==0)Q(data+408,avatar+8);
                if(reason==1)Q(data+416,node+16);
                if(reason==4)Q(data+432,context+16);
                if(reason==5)Q(data+440,player+16);
                if(reason==6)I(data+404,2);
                I(data+120,2);Step(Direction(1),reason==2?999999:31000000,reason==3?new(100,0,0):new(2,0,0));
                check(R(data+404)==2,"resume cannot revive an invalid target or bypass scene, node, account, clock and teleport checks: "+reason);
            }
            I(data+56,0);I(data+120,0);
            CameraPlayerTrackingChecks.Native(check,data,context,player,avatar,camera,node,Alloc,Q,I,F,B,Put,R,RF,Step);
            CameraOrbitChecks.Native(check,data,context,player,camera,node,Alloc,Q,I,F,B,Put,R,RF,Step);
        }
        finally { foreach(var p in allocations)VirtualFree(p,0,0x8000); }
    }
}

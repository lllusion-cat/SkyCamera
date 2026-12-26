using System.Runtime.InteropServices;
using InfiniteEnergy.Camera;

internal static class CameraRotationChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Invoke(long camera,long renderer,long manager);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Clock(out long ticks);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long Foreground();
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate uint WindowProcess(long hwnd,out uint pid);
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr p,nuint bytes,uint type,uint protect);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(IntPtr p,nuint bytes,uint protect,out uint old);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(IntPtr p,nuint bytes,uint type);
    internal static void Run(Action<bool,string> check)
    {
        check(CameraRotation.Default==new CameraRotation() && !CameraRotation.Default.Enabled && !CameraRotation.Default.Smooth,"rotation and smoothing default off");
        foreach(int strength in new[]{-1,101}) {bool rejected=false;try {CameraRotation.Validate(new(){Strength=strength});}catch(System.IO.InvalidDataException){rejected=true;}check(rejected,"rotation rejects strength "+strength);}
        var blocks=new List<IntPtr>();
        long Alloc(int size=4096) {var p=VirtualAlloc(IntPtr.Zero,(nuint)size,0x3000,4);if(p==IntPtr.Zero)throw new Exception("rotation allocation");blocks.Add(p);return p.ToInt64();}
        void Q(long p,long v)=>Marshal.WriteInt64((IntPtr)p,v);
        void I(long p,int v)=>Marshal.WriteInt32((IntPtr)p,v);
        void F(long p,float v)=>I(p,BitConverter.SingleToInt32Bits(v));
        int R(long p)=>Marshal.ReadInt32((IntPtr)p);
        float RF(long p)=>BitConverter.Int32BitsToSingle(R(p));
        void Put(long p,byte[] v)=>Marshal.Copy(v,0,(IntPtr)p,v.Length);
        void Exec(long p,int size=4096) {if(!VirtualProtect((IntPtr)p,(nuint)size,0x20,out _))throw new Exception("rotation protect");}
        long now=1000000;uint foregroundPid=123;bool up=false,down=false,home=false;Action duringKey=null;
        var extraKeys=new HashSet<int>();
        float nativeRoll=0,nativeYaw=0,nativePitch=0;
        Clock clock=(out long ticks)=>{ticks=now;return 1;};Foreground foreground=()=>{duringKey?.Invoke();return 100;};
        WindowProcess process=(long hwnd,out uint pid)=>{pid=foregroundPid;return 1;};
        bool Down(int vk)=>vk==0x21 && up || vk==0x22 && down || vk==0x24 && home || extraKeys.Contains(vk);
        try
        {
            long data=Alloc(),camera=Alloc(),context=Alloc(),renderer=Alloc(),avatar=Alloc(0xC000),player=avatar+0x30,manager=Alloc(),global=Alloc(),code=Alloc(16384),caller=Alloc();
            const long ct=0x12340000,pt=0x12350000;
            Q(global,context);Q(context,ct);Q(context+0xA0,camera);Q(context+0x330,avatar);Q(player,pt);Marshal.WriteByte((IntPtr)(player+0xB930),1);
            Q(context+0x1C0,renderer);
            Q(manager+0x160,camera);Q(data+16,context);Q(data+24,player);Q(data+32,1000000);
            Q(data+40,Marshal.GetFunctionPointerForDelegate(clock).ToInt64());Q(data+48,Marshal.GetFunctionPointerForDelegate(foreground).ToInt64());
            Q(data+56,Marshal.GetFunctionPointerForDelegate(process).ToInt64());I(data+72,123);
            CameraRotationKeys currentKeys=CameraRotationKeys.Default;
            void Keys(CameraRotationKeys keys)=>currentKeys=keys;
            Keys(CameraRotationKeys.Default);
            Put(code,CameraRotationHookCode.Build(data,global,ct,pt,code+8192+CameraRotationNativeCode.Frame,code+4000));
            Put(code+8192,CameraRotationNativeCode.Bytes);Marshal.WriteByte((IntPtr)(code+4000),0xC3);Exec(code,16384);
            // A private wrapper supplies the real mid-function RSI/RDI/RDX and
            // enough stack for the original LEA; Win64 nonvolatile GPRs survive.
            var bytes=new List<byte>(Convert.FromHexString("56574883EC284C89C64889D74889CA48B8"));bytes.AddRange(BitConverter.GetBytes(code));
            bytes.AddRange(Convert.FromHexString("FFD04883C4285F5EC3"));Put(caller,bytes.ToArray());Exec(caller);
            var invoke=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)caller);
            int generation=1;
            void Arm(bool smooth=false,int strength=50,bool enabled=true) {Q(data,((long)strength<<32)|((long)generation<<16)|(enabled?1L:0)|(smooth?2L:0));Q(data+8,now);}
            void Raw()
            {
                for(int i=0;i<12;i++)F(camera+0xF0+i*4,0);
                F(camera+0xF0,1);F(camera+0x104,1);F(camera+0x118,1);
                if(nativeRoll!=0||nativeYaw!=0||nativePitch!=0){
                    var right=new System.Numerics.Vector3(MathF.Cos(nativeYaw),0,-MathF.Sin(nativeYaw));
                    var vertical=new System.Numerics.Vector3(-MathF.Sin(nativeYaw)*MathF.Sin(nativePitch),MathF.Cos(nativePitch),-MathF.Cos(nativeYaw)*MathF.Sin(nativePitch));
                    var forward=System.Numerics.Vector3.Cross(right,vertical);
                    var rolledRight=right*MathF.Cos(nativeRoll)+vertical*MathF.Sin(nativeRoll);
                    var rolledUp=vertical*MathF.Cos(nativeRoll)-right*MathF.Sin(nativeRoll);
                    for(int i=0;i<3;i++){F(camera+0xF0+4*i,rolledRight[i]);F(camera+0x100+4*i,rolledUp[i]);F(camera+0x110+4*i,forward[i]);}
                }
                I(camera+0xFC,0x12345678);I(camera+0x10C,0x23456789);I(camera+0x11C,0x34567890);
                F(camera+0x120,12);F(camera+0x124,34);F(camera+0x128,56);F(camera+4,.7f);
            }
            float Frame(long elapsed=10000,bool renew=true) {now+=elapsed;if(renew)Q(data+8,now);
                Q(data+64,CameraRotationInput.Command(now,CameraRotationInput.Resolve(currentKeys,Down)));
                Raw();invoke(camera,renderer,manager);return RF(data+100);}
            float Angle()=>MathF.Atan2(RF(camera+0xF4),RF(camera+0xF0));
            byte[] Read(long at,int length){var bytes=new byte[length];Marshal.Copy((IntPtr)at,bytes,0,length);return bytes;}
            bool Refused(Func<float> action){try{action();return false;}catch(System.IO.InvalidDataException){return true;}}
            void Reset(bool smooth=false,int strength=50) {generation++;up=down=home=false;Arm(smooth,strength);Frame();}
            Reset();up=true;down=true;Frame();check(Angle()==0,"opposite rotation keys cancel");down=false;
            extraKeys.Add(91);Frame();extraKeys.Clear();check(Angle()==0,"Windows shortcuts do not rotate the camera");
            Q(data+64,CameraRotationInput.Command(now-110000,1));Raw();invoke(camera,renderer,manager);
            check(Angle()==0,"stale rotation input expires even with a current camera heartbeat");
            Reset();up=true;for(int i=0;i<200;i++)Frame();up=false;
            check(R(data+120)>0 && R(data+124)>0 && R(data+108)>0 && R(data+116)==0,"native entry, ownership and application telemetry confirms execution with a distinct renderer");
            Raw();int accepted=R(data+124);invoke(camera,context,manager);
            check(R(data+124)==accepted && Angle()==0,"the game context is not accepted as the renderer register");Frame();
            check(Math.Abs(Angle()-MathF.PI/2)<.0001 && Math.Abs(RF(camera+0x100)+1)<.0001,"held PgUp rolls the actual final camera basis by 90 degrees in two seconds");
            var report=Read(data,184);report[116]=3;
            bool Live(long when,long owner,int gen)=>CameraRotationController.RecentFrame(report,context,owner,(ushort)gen,when,1000000);
            check(Live(now,player,generation) && !Live(now+600000,player,generation) && !Live(now,player+1,generation) && !Live(now,player,generation+1),
                "rotation status survives transient rejections but expires on timeout, different owner or generation");
            float captured=CameraRotationCapture.Read(Read,data,context,player,now);
            check(Math.Abs(captured-Angle())<.0001&&Math.Abs(CameraRotationCapture.Combine(.25f,captured)-(.25f+Angle()))<.0001,"rig capture combines native current roll with the actual rendered global rotation");
            check(Math.Abs(CameraRotationCapture.Combine(3.1f,.3f)-(3.4f-2*MathF.PI))<.0001&&Math.Abs(CameraRotationCapture.Combine(-3.1f,-.3f)-(-3.4f+2*MathF.PI))<.0001,"captured total roll wraps correctly through either 180-degree seam");
            check(Math.Abs(CameraRotationCapture.Combine(CameraRotationCapture.Combine(.25f,captured),-captured)-.25f)<.0001,"recalling a total roll compensates the active global offset exactly once");
            check(Refused(()=>CameraRotationCapture.Combine(float.NaN,0))&&Refused(()=>CameraRotationCapture.Combine(0,4)),"nonfinite and out-of-range captured rotation cannot be persisted");
            foreach(int offset in new[]{0,16,24,32,76,80,104,108,112,116,100}){
                var saved=Read(data,144);
                if(offset==104)I(data+offset,1);else if(offset==116)I(data+offset,3);else if(offset==100)F(data+offset,float.NaN);else if(offset==80)Q(data+offset,now-300001);else Q(data+offset,0);
                check(Refused(()=>CameraRotationCapture.Read(Read,data,context,player,now)),"capture refuses inactive, foreign, stale, torn or rejected rendered rotation: "+offset);Put(data,saved);
            }
            int reads=0;byte[] Changing(long at,int length){var bytes=Read(at,length);BitConverter.GetBytes(++reads*2).CopyTo(bytes,104);return bytes;}
            check(Refused(()=>CameraRotationCapture.Read(Changing,data,context,player,now))&&reads==32,"rotation snapshot retry is bounded when rendered frames keep changing");
            check(R(camera+0xFC)==0x12345678 && R(camera+0x10C)==0x23456789 && RF(camera+0x118)==1
                && RF(camera+0x120)==12 && RF(camera+0x124)==34 && RF(camera+0x128)==56 && RF(camera+4)==.7f,
                "roll preserves fourth lanes, forward, position and optics for native capture");
            float stable=Frame();for(int i=0;i<500;i++)if(Math.Abs(Frame()-stable)>.00001)throw new Exception("rotation accumulated on a stationary camera");
            check(Math.Abs(Angle()-MathF.PI/2)<.0001,"fresh native basis avoids accumulated roll and stationary flicker across 500 frames");
            long secondaryScope=Alloc();Q(data+144,secondaryScope);I(secondaryScope,1);
            byte[] beforeSecondary=Read(data,144);Raw();invoke(camera,renderer,manager);
            check(Angle()==0 && Read(data,144).SequenceEqual(beforeSecondary),"secondary owned rendering neither reapplies nor advances the main camera roll");
            I(secondaryScope,2);Frame();
            check(Math.Abs(Angle()-MathF.PI/2)<.0001,"native main-view recovery resumes the original main roll after the secondary scope");Q(data+144,0);
            down=true;for(int i=0;i<100;i++)Frame();down=false;check(Math.Abs(Angle()-MathF.PI/4)<.0001,"PgDn rolls in the opposite direction");
            home=true;Frame();home=false;check(Angle()==0,"Home levels the camera immediately when smoothing is off");
            Reset();Keys(new(new(75,1),new(76,2),new(77,4)));
            up=true;for(int i=0;i<100;i++)Frame();up=false;
            check(Angle()==0,"custom rotation key replaces PgUp instead of leaving both active");
            extraKeys.Add(75);for(int i=0;i<30;i++)Frame();
            check(Angle()==0,"custom rotation chord requires the exact modifier combination");
            extraKeys.Add(17);for(int i=0;i<100;i++)Frame();extraKeys.Clear();
            check(Math.Abs(Angle()-MathF.PI/4)<.0001,"holding custom Ctrl rotation continuously updates the native camera");
            down=home=true;for(int i=0;i<30;i++)Frame();down=home=false;
            check(Math.Abs(Angle()-MathF.PI/4)<.0001,"replaced PgDn and Home no longer affect rotation or level");
            extraKeys.UnionWith(new[]{18,76});for(int i=0;i<50;i++)Frame();extraKeys.Clear();
            check(Math.Abs(Angle()-MathF.PI/8)<.0001,"custom Alt reverse rotation keeps the original angular speed");
            extraKeys.UnionWith(new[]{16,77});Frame();extraKeys.Clear();
            check(Angle()==0,"custom Shift level key levels the actual camera");
            Keys(CameraRotationKeys.Default);up=true;for(int i=0;i<100;i++)Frame();up=false;
            check(Math.Abs(Angle()-MathF.PI/4)<.0001,"clearing custom bindings restores held default PgUp");
            home=true;Frame();home=false;check(Angle()==0,"clearing custom bindings restores default Home");
            foreach(float roll in new[]{-2.8f,-1.1f,.6f,2.9f}){
                nativeRoll=roll;nativeYaw=.7f;nativePitch=.55f;Reset();
                up=true;for(int i=0;i<80;i++)Frame();up=false;
                var forwardBefore=Read(camera+0x110,12);home=true;Frame();home=false;
                check(Math.Abs(RF(camera+0xF4))<.00005f&&RF(camera+0x104)>0
                    &&Read(camera+0x110,12).SequenceEqual(forwardBefore)
                    &&RF(camera+0x120)==12&&RF(camera+0x124)==34&&RF(camera+0x128)==56,
                    "Home removes both native recalled roll and global offset while preserving look direction and position: "+roll);
                Frame();check(Math.Abs(RF(camera+0xF4))<.00005f,"releasing Home retains the level image over a tilted native pose: "+roll);
            }
            nativeRoll=.9f;nativeYaw=-1.2f;nativePitch=-.7f;Reset(true,100);
            home=true;Frame();home=false;float beforeLevel=RF(camera+0xF4);
            check(Math.Abs(beforeLevel)>.2f,"smooth Home starts from the actual tilted native image");
            for(int i=0;i<1500;i++)Frame();
            check(Math.Abs(RF(camera+0xF4))<.00005f&&RF(camera+0x104)>0,"smooth Home converges to the world horizon with a nonzero native keyframe roll");
            nativePitch=MathF.PI/2;home=true;Frame();home=false;
            check(float.IsFinite(RF(data+100))&&Math.Abs(RF(data+100))<=MathF.PI,"Home remains finite when looking vertically and the horizon is undefined");
            nativeRoll=nativeYaw=nativePitch=0;Reset();
            up=true;down=true;Frame();up=down=false;check(Angle()==0,"opposite held keys cancel");
            up=true;foregroundPid=999;for(int i=0;i<100;i++)Frame();foregroundPid=123;up=false;
            check(Angle()==0,"another foreground account or tool cannot operate this account's rotation");
            up=true;for(int i=0;i<100;i++)Frame();up=false;home=true;foregroundPid=999;Frame();home=false;foregroundPid=123;
            check(Math.Abs(Angle()-MathF.PI/4)<.0001,"Home is also gated to the owning foreground game");
            Arm(enabled:false);Frame();check(Angle()==0 && R(data+76)==0,"disabling global rotation restores the next native basis");
            Reset();up=true;Frame();Frame(1600000,false);up=false;check(Angle()==0 && R(data+76)==0,"an expired controller lease restores native orientation without waiting for the tool");
            Reset();up=true;Frame();Q(global,context+8);Frame();check(Angle()==0,"rotation hook rejects another global context");Q(global,context);
            Q(context+0x1C0,renderer+8);Frame();check(Angle()==0,"rotation rejects a renderer outside the owning game context");Q(context+0x1C0,renderer);
            Q(context+0xA0,camera+8);Frame();check(Angle()==0,"rotation rejects a camera outside the context's final renderer camera");Q(context+0xA0,camera);
            Q(manager+0x160,camera+8);Frame();check(Angle()==0,"rotation rejects another composed camera manager");Q(manager+0x160,camera);
            Marshal.WriteByte((IntPtr)(player+0xB930),0);Frame();check(Angle()==0,"rotation rejects a nonlocal actor");Marshal.WriteByte((IntPtr)(player+0xB930),1);up=false;
            Reset(true,100);up=true;for(int i=0;i<100;i++)Frame();up=false;
            check(Angle()>0 && Angle()<RF(data+88)-.1f,"smooth rotation trails the requested angle instead of snapping");
            check(Math.Abs(CameraRotationCapture.Read(Read,data,context,player,now)-Angle())<.0001,"smooth roll keyframes record the displayed angle instead of the pending keyboard target");
            float soft=Angle();Arm(true,0);Frame();check(Angle()>soft,"changing strength retains and advances the current trajectory");
            home=true;Frame();home=false;check(Angle()>0,"Home uses smooth return when smooth rotation is enabled");
            for(int i=0;i<200;i++)Frame();check(Math.Abs(Angle())<.00001,"smooth Home converges exactly to level");
            Reset();up=true;for(int i=0;i<500;i++)Frame();up=false;check(Math.Abs(Angle()+3*MathF.PI/4)<.0002,"continuous rotation crosses the 180 degree boundary without a direction jump");
            generation++;Arm();Frame();check(Angle()==0,"re-enabling or replacing the owning actor resets an old roll session");
            foreach(int fps in CameraRecordingRates.Values)
            {
                Reset(true,50);up=true;long start=now;
                for(int f=1;f<=fps;f++) {long next=start+(long)Math.Round(f*1000000.0/fps);Frame(next-now);}
                up=false;float actual=Angle();
                // Analytic critically damped response to the constant-rate target.
                double omega=2/.53,t=1,rate=Math.PI/4;
                double expected=rate*(t-2/omega+(t+2/omega)*Math.Exp(-omega*t));
                check(Math.Abs(actual-expected)<.014,"rotation remains time-based at "+fps+" FPS");
            }
            Reset();up=true;Frame();F(data+92,float.NaN);Frame();up=false;check(float.IsFinite(Angle()) && Math.Abs(Angle())<.00001,"nonfinite native smoothing state resets safely");
            Reset();up=true;Frame();duringKey=()=>Q(data,0);Frame();duringKey=null;up=false;
            check(Angle()==0,"shutdown during a native foreground check cannot write an already-entered rotated frame");
            Reset();up=true;Frame();duringKey=()=>Q(data+24,player+8);Frame();duringKey=null;up=false;Q(data+24,player);
            check(Angle()==0,"a native callback cannot write across a concurrent owning-actor handoff");
            Reset();up=true;Frame();duringKey=()=>Q(context+0x1C0,renderer+8);Frame();duringKey=null;up=false;Q(context+0x1C0,renderer);
            check(Angle()==0 && R(data+116)==4,"renderer replacement during a foreground check prevents an old frame write");
            Reset();up=true;Frame();up=false;
            long sentinel=Alloc(),results=Alloc(),simdCaller=Alloc();
            for(int r=0;r<16;r++)for(int lane=0;lane<8;lane++)I(sentinel+r*32+lane*4,0x10000+r*32+lane);
            var simd=new List<byte>(Convert.FromHexString("56574881EC380400004C89C64889D74889CA"));
            void Hex(string hex)=>simd.AddRange(Convert.FromHexString(hex));
            void StackYmm(int r,bool load)=>Hex("C4"+(r<8?"E1":"61")+"7E"+(load?"6F":"7F")+(0x84|((r&7)<<3)).ToString("X2")+"24"+Convert.ToHexString(BitConverter.GetBytes(32+r*32)));
            void AtRax(int r,bool load)=>Hex("C5"+(r<8?"FE":"7E")+(load?"6F":"7F")+(0x80|((r&7)<<3)).ToString("X2")+Convert.ToHexString(BitConverter.GetBytes(r*32)));
            for(int r=0;r<16;r++)StackYmm(r,false);
            Hex("48B8");simd.AddRange(BitConverter.GetBytes(sentinel));for(int r=0;r<16;r++)AtRax(r,true);
            Hex("48B8");simd.AddRange(BitConverter.GetBytes(code));Hex("FFD048B8");simd.AddRange(BitConverter.GetBytes(results));
            for(int r=0;r<16;r++)AtRax(r,false);for(int r=0;r<16;r++)StackYmm(r,true);
            Hex("4881C4380400005F5EC3");Put(simdCaller,simd.ToArray());Exec(simdCaller);
            Raw();Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)simdCaller)(camera,renderer,manager);
            bool preserved=true;
            for(int r=0;r<16;r++)for(int lane=0;lane<8;lane++)preserved &= R(results+r*32+lane*4)==(lane<4?R(sentinel+r*32+lane*4):0);
            check(preserved,"rotation preserves all 16 native SIMD lower lanes and reproduces the original VZEROUPPER");
            Raw();F(camera+0xF0,float.NaN);int count=R(data+108);invoke(camera,renderer,manager);
            check(R(data+108)==count && R(data+116)==3,"invalid native basis is rejected before camera writes and reported");
            // 运行真实原生 helper，验证人物侧倾带动镜头及飞行退出的回正。
            long animation=Alloc(0x6000);
            Q(player+0x40+(((uint)(player+0x40)>>9)&0x18),animation);
            Q(animation+0x53F8,player);I(animation+0x3468,1);
            float bankAngle=.6f;
            F(animation+0x80,MathF.Cos(bankAngle));F(animation+0x84,MathF.Sin(bankAngle));
            F(animation+0x90,-MathF.Sin(bankAngle));F(animation+0x94,MathF.Cos(bankAngle));F(animation+0xA8,1);
            nativeRoll=nativeYaw=nativePitch=0;Reset();Q(data,Marshal.ReadInt64((IntPtr)data)|12);
            for(int i=0;i<100;i++)Frame();
            check(Math.Abs(Angle()-bankAngle)<.002f,"FPV follows evaluated local flying model bank using final native camera basis");
            for(int i=0;i<150;i++)Frame();float fpvStable=Angle();for(int i=0;i<200;i++)Frame();
            check(Math.Abs(Angle()-fpvStable)<.00001f,"FPV bank does not accumulate on successive frames");
            I(animation+0x3468,0);for(int i=0;i<150;i++)Frame();
            check(Math.Abs(Angle())<.0001f,"FPV lands smoothly back at native horizon outside flight state");
            I(animation+0x3468,1);F(animation+0x90,float.NaN);for(int i=0;i<60;i++)Frame();
            check(float.IsFinite(Angle())&&Math.Abs(Angle())<.001f,"FPV rejects malformed model axes without writing nonfinite camera values");
            F(animation+0x90,-MathF.Sin(bankAngle));Q(animation+0x53F8,player+8);for(int i=0;i<80;i++)Frame();
            check(Math.Abs(Angle())<.001f,"FPV ignores animation owned by another character");
            Q(animation+0x53F8,player);for(int i=0;i<100;i++)Frame();Arm(enabled:false);Raw();invoke(camera,renderer,manager);
            check(Angle()==0,"disabling FPV returns to untouched native camera on next frame");
            check(CameraRotationNativeCode.Bytes.Length<8192,"rotation code fits its isolated executable page");
        }
        finally {GC.KeepAlive(clock);GC.KeepAlive(foreground);GC.KeepAlive(process);foreach(var p in blocks)VirtualFree(p,0,0x8000);}
    }
}

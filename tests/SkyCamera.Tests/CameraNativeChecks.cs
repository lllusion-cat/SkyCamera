using System.Runtime.InteropServices;
using System.IO;
using InfiniteEnergy.Camera;

internal static class CameraNativeChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void Invoke(long state, long context, long node, float nativeFov);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr VirtualAlloc(IntPtr at, nuint size, uint type, uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(IntPtr at, nuint size, uint type);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(IntPtr at, nuint size, uint protection, out uint old);
    internal static void Run(Action<bool, string> check)
    {
        var blocks = new List<IntPtr>();
        long Alloc(int n) { var p = VirtualAlloc(IntPtr.Zero, (nuint)n, 0x3000, 4); if(p == IntPtr.Zero) throw new Exception("allocation"); blocks.Add(p); return p.ToInt64(); }
        void Q(long p,long v) => Marshal.WriteInt64((IntPtr)p,v);
        void I(long p,int v) => Marshal.WriteInt32((IntPtr)p,v);
        void B(long p,byte v) => Marshal.WriteByte((IntPtr)p,v);
        int R(long p) => Marshal.ReadInt32((IntPtr)p);
        void Put(long p,byte[] v) => Marshal.Copy(v,0,(IntPtr)p,v.Length);
        int Bits(float f) => BitConverter.SingleToInt32Bits(f);
        try
        {
            long data=Alloc(4096), context=Alloc(4096), avatar=Alloc(0xC000), player=avatar+0x30,
                state=Alloc(4096), manager=Alloc(4096), wrapper=Alloc(4096), node=Alloc(4096), global=Alloc(4096), code=Alloc(CameraHookCode.AllocationBytes), caller=Alloc(4096);
            const long contextType=0x12340000, playerType=0x12350000;
            Q(global,context); Q(context,contextType); Q(context+0x330,avatar); Q(player,playerType); B(player+0xB930,1);
            Q(context+0x878,manager); Q(manager+0x70,state); Q(state+0x48,player); B(state+0x38,1); B(state+0x64,1);
            Q(state+0x88,wrapper); Q(wrapper+0x10,node); Q(data+16,context); Q(data+24,player);
            Put(code+4000,new byte[]{0xC3});
            byte[] native=CameraHookCode.Build(data,global,contextType,playerType,code+4000,code+8192+CameraZoomNativeCode.Smooth); Put(code,native);
            Put(code+8192,CameraZoomNativeCode.Bytes);
            long clockData=Alloc(4096), clock=Alloc(4096);
            var clockBytes=new List<byte>(Convert.FromHexString("48B8")); clockBytes.AddRange(BitConverter.GetBytes(clockData));
            // vzeroupper is legal in a Win64 callee; the hook must still preserve
            // the game's upper SIMD lanes across this newly introduced call.
            clockBytes.AddRange(Convert.FromHexString("488B00488901C5F877B801000000C3")); Put(clock,clockBytes.ToArray());
            if(!VirtualProtect((IntPtr)clock,4096,0x20,out _)) throw new Exception("clock protect");
            Q(data+64,clock); Q(data+128,1000000);
            var bytes=new List<byte>(Convert.FromHexString("5641544889CE4989D44C89C00F28CB49BB"));
            bytes.AddRange(BitConverter.GetBytes(code)); bytes.AddRange(Convert.FromHexString("41FFD3415C5EC3")); Put(caller,bytes.ToArray());
            if(!VirtualProtect((IntPtr)code,CameraHookCode.AllocationBytes,0x20,out _) || !VirtualProtect((IntPtr)caller,4096,0x20,out _)) throw new Exception("protect");
            var invoke=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)caller);
            void Arm(float zoom=0.5f) { I(data,120); I(data+4,Bits(CameraController.WideExtensionRadians)); I(state+0x134,Bits(zoom)); I(node+0x150,0); }
            float Output() => BitConverter.Int32BitsToSingle(R(node+0x150));
            float Native(float zoom) => MathF.FusedMultiplyAdd(BitConverter.Int32BitsToSingle(unchecked((int)0xBfBcFf8b)), zoom, MathF.PI/2);
            Arm(); invoke(state,context,node,0.9f);
            check(MathF.Abs(Output()-CameraController.ExtendedFov(0.9f,0.5f))<0.00001f && R(data+12)==1,"native camera hook extends native zoom instead of fixing a selected FOV");
            check(R(data+40)==Bits(0.9f) && R(data)==119,"native hook records original output and consumes heartbeat");
            void Block(string name,Action change,Action restore)
            { Arm(); change(); invoke(state,context,node,0.9f); check(R(node+0x150)==Bits(0.9f),name); restore(); }
            Block("exiting camera restores native FOV on the next update",()=>B(state+0x38,0),()=>B(state+0x38,1));
            Block("other immersive mode does not receive photography FOV",()=>B(state+0x38,3),()=>B(state+0x38,1));
            Block("inactive camera state is ignored",()=>B(state+0x64,0),()=>B(state+0x64,1));
            Block("another player's camera is ignored",()=>Q(state+0x48,player+8),()=>Q(state+0x48,player));
            Block("remote player flag is rejected",()=>B(player+0xB930,0),()=>B(player+0xB930,1));
            Block("replaced local actor is rejected",()=>Q(context+0x330,avatar+8),()=>Q(context+0x330,avatar));
            Block("replaced context is rejected",()=>Q(global,context+8),()=>Q(global,context));
            Block("inactive manager entry is rejected",()=>Q(manager+0x70,state+8),()=>Q(manager+0x70,state));
            Block("wrong camera node is rejected",()=>Q(wrapper+0x10,node+8),()=>Q(wrapper+0x10,node));
            Block("expired helper heartbeat restores native output",()=>I(data,0),()=>{});
            foreach(float invalid in new[]{float.NaN, -0.1f, 1.1f})
                Block("invalid smoothed zoom is rejected "+invalid,()=>I(state+0x134,Bits(invalid)),()=>{});
            Arm(0); invoke(state,context,node,Native(0));
            check(MathF.Abs(Output()-130f*MathF.PI/180)<0.00001f,"native wide endpoint expands from 90 to 130 degrees");
            Arm(1); float tele=Native(1); invoke(state,context,node,tele);
            check(R(node+0x150)==Bits(tele),"native telephoto endpoint is unchanged");
            foreach (byte mode in new byte[] { 1, 4 })
            {
                B(state+0x38,mode);
                float previous=float.PositiveInfinity;
                for(int i=0;i<=100;i++)
                {
                    float zoom=i/100f; Arm(zoom); invoke(state,context,node,Native(zoom));
                    float output=Output();
                    if(!float.IsFinite(output) || output>previous || MathF.Abs(output-CameraController.ExtendedFov(Native(zoom),zoom))>0.00001f)
                        throw new Exception("non-continuous native zoom at "+zoom);
                    previous=output;
                }
                check(true,"101 native zoom positions follow a continuous monotonic curve in mode "+mode);
            }
            Arm(0); I(data,0); invoke(state,context,node,Native(0));
            check(R(node+0x150)==Bits(Native(0)) && Marshal.ReadByte((IntPtr)(state+0x38))==4,
                "disabling wide angle restores native drone FOV without exiting drone mode");
            B(state+0x38,1);
            check(CameraController.ReadbackMatches(0,CameraController.ZoomFov(0),0),"stationary wide readback matches its native zoom position");
            check(CameraController.ReadbackMatches(0.2f,CameraController.ZoomFov(0.25f),0.3f),"readback accepts a changing native zoom between two observations");
            check(!CameraController.ReadbackMatches(0,MathF.PI/2,0),"unextended native FOV cannot falsely confirm wide range extension");
            check(!CameraController.ReadbackMatches(float.NaN,1,0),"invalid native zoom cannot confirm output");
            Arm(0.25f); float stable=Native(0.25f); int firstOutput=0;
            for(int i=0;i<1000;i++)
            {
                if(i%6==0) I(data,120); // Renew directly, without an off interval.
                invoke(state,context,node,stable);
                if(i==0) firstOutput=R(node+0x150);
                if(R(node+0x150)!=firstOutput) throw new Exception("renewal reverted a frame to native FOV");
            }
            check(true,"1000 stationary frames and repeated renewal keep the same native zoom output");
            I(data,0); invoke(state,context,node,stable);
            check(R(node+0x150)==Bits(stable),"stopping extension immediately returns the native zoom output");
            check(native.Length<4000 && CameraZoomNativeCode.Bytes.Length<CameraHookCode.NativeCapacity,"camera hook and native smoother fit nonoverlapping executable regions");
            float Step(float zoom,long micros,bool wide=false)
            {
                Arm(zoom); if(!wide) I(data+4,0); Q(clockData,micros);
                invoke(state,context,node,Native(zoom)); return Output();
            }
            void Reset(int strength=50) { I(data+108,0); I(data+56,1); I(data+60,Bits(new CameraZoom(true,strength).SmoothSeconds)); }
            float Expected(float start,float target,double seconds,int strength)
            { double x=2*seconds/new CameraZoom(true,strength).SmoothSeconds; return target+(start-target)*(float)((1+x)*Math.Exp(-x)); }
            foreach(int strength in new[]{1,25,50,75,100})
                check(MathF.Abs(new CameraZoom(true,strength).SmoothSeconds-2*(0.06f+strength*0.0034f))<0.000001f,
                    "normalized zoom strength doubles original response time: "+strength);
            foreach(int invalid in new[]{0,101})
            {
                bool rejected=false;try { CameraZoom.Validate(new(true,invalid)); }catch(ArgumentOutOfRangeException){rejected=true;}
                check(rejected,"out-of-range zoom strength is rejected: "+invalid);
            }
            foreach(int fps in CameraRecordingRates.Values)
            {
                Reset(); float start=Step(0,1000000), actual=start, prior=start;
                for(int f=1;f<=fps;f++)
                {
                    actual=Step(1,1000000+(long)Math.Round(f*1000000.0/fps));
                    if(!float.IsFinite(actual) || actual>prior+0.00001f || actual<Native(1)-0.00001f) throw new Exception("nonmonotonic smoothing "+fps);
                    prior=actual;
                }
                check(MathF.Abs(actual-Expected(start,Native(1),1,50))<0.00003f,"time-based critically damped native zoom agrees at "+fps+" FPS without overshoot");
            }
            check(CameraZoom.Default.Rate==100,"zoom response rate defaults to the original timing");
            foreach(int rate in new[]{9,301})
            {
                bool rejected=false;try { CameraZoom.Validate(new(Rate:rate)); }catch(ArgumentOutOfRangeException){rejected=true;}
                check(rejected,"invalid zoom response rate is rejected: "+rate);
            }
            foreach(int fps in CameraRecordingRates.Values)
            foreach(int strength in new[]{1,100})
            {
                float previous=Native(0)+1;
                foreach(int rate in new[]{10,100,300})
                {
                    var settings=new CameraZoom(true,strength,rate);Reset(strength);I(data+60,Bits(settings.SmoothSeconds));
                    float start=Step(0,1000000),actual=start;
                    for(int f=1;f<=fps;f++)actual=Step(1,1000000+(long)Math.Round(f*1000000.0/fps));
                    double x=2.0/settings.SmoothSeconds;
                    float expected=Native(1)+(start-Native(1))*(float)((1+x)*Math.Exp(-x));
                    check(MathF.Abs(actual-expected)<.00004f && actual<=previous && R(data+108)==1,
                        $"zoom rate {rate}% strength {strength} follows continuous timing at {fps} FPS");
                    previous=actual;
                }
            }
            Reset();I(data+60,Bits(new CameraZoom(Rate:10).SmoothSeconds));Step(0,1000000);Step(1,1100000);
            I(data+60,Bits(new CameraZoom(Rate:300).SmoothSeconds));float editedZoom=Step(1,1100000);
            check(editedZoom>Native(1) && editedZoom<Native(0) && Step(1,1110000)<editedZoom,
                "editing zoom rate preserves the in-flight FOV and accelerates following");
            Reset(100);I(data+60,Bits(new CameraZoom(true,100,10).SmoothSeconds));Step(0,1000000);
            for(int f=1;f<=24000;f++)Step(1,1000000+(long)Math.Round(f*1000000.0/240));
            check(Output()==Native(1),"slowest zoom rate eventually settles to the exact native FOV at 240 FPS");
            Reset(); float initial=Step(0,1000000), smooth=Step(1,1010000);
            check(smooth<initial && smooth>Native(1) && MathF.Abs(smooth-Expected(initial,Native(1),0.01,50))<0.00001f,
                "mouse zoom smooths native FOV at the original store without enabling wide angle");
            foreach(int fps in CameraRecordingRates.Values)
            {
                Reset(100);float from=Step(0,1000000),output=from;
                for(int f=1;f<=fps;f++)output=Step(1,1000000+(long)Math.Round(f*1000000.0/fps));
                check(MathF.Abs(output-Expected(from,Native(1),1,100))<0.00003f,
                    "normalized maximal zoom executes and remains time-consistent at "+fps+" FPS");
            }
            Reset();initial=Step(0,1000000);smooth=Step(1,1010000);
            check(Step(1,1010000)==smooth,"same-timestamp frames keep stable zoom output");
            check(Step(1,1010100)<smooth,"submillisecond frame intervals advance smoothing without coarse-clock stutter");
            Reset(1); Step(0,1000000); float fast=Step(1,1030000);
            Reset(100); Step(0,1000000); float slow=Step(1,1030000);
            check(fast<slow && slow<Native(0),"strength controls transition time with valid endpoints");
            I(data+60,Bits(new CameraZoom(true,50).SmoothSeconds));
            check(Step(1,1035000)<slow,"changing strength retains the current trajectory instead of jumping to target");
            Reset(); Step(0,1000000,true); smooth=Step(1,1020000,true);
            check(smooth>Native(1) && smooth<CameraController.ZoomFov(0),"wide angle and smooth zoom share a single native output");
            I(data+56,0); Step(1,1021000,true);
            check(Output()==Native(1) && R(data+108)==0,"turning smoothing off immediately returns native wide mapping");
            Reset(); Step(0,1000000); Step(1,1020000); I(data+112,1);
            check(Step(1,1030000)==Native(1),"new configuration generation resets stale trajectory");
            Step(0,1040000); B(state+0x38,4);
            check(Step(0,1050000)==Native(0),"switching handheld to drone resets the mode trajectory");
            Step(1,1060000); Q(wrapper+0x10,node+16);
            I(data,120); I(state+0x134,Bits(1)); Q(clockData,1070000); invoke(state,context,node+16,Native(1));
            check(R(node+16+0x150)==Bits(Native(1)),"new camera node starts at its native FOV");
            Q(wrapper+0x10,node); Reset(); Step(0,1000000); Step(1,1020000);
            check(Step(1,2000000)==Native(1),"long frame gap resets without replaying stale zoom");
            Step(0,2010000); check(Step(0,1900000)==Native(0),"backward counter resets safely");
            Step(1,1910000); I(data,0); invoke(state,context,node,Native(1));
            check(Output()==Native(1) && R(data+108)==0,"heartbeat expiration restores exact native FOV and resets smoothing");
            Reset(); Step(0,1000000); B(state+0x64,0); Step(1,1020000);
            B(state+0x64,1); check(Step(1,1030000)==Native(1),"leaving and reentering native camera cannot inherit an old transition");
            Reset(); Step(0,1000000); I(data+96,Bits(float.NaN));
            check(Step(1,1010000)==Native(1),"invalid smoothing state resets to valid native target");
            Reset(); Step(0,1000000); Q(data+64,0);
            check(Step(1,1010000)==Native(1) && R(data+108)==0,"unavailable high resolution clock falls back to native output");
            Q(data+64,clock); Reset(); Step(0,1000000);
            for(int f=1;f<=1500;f++) Step(1,1000000+f*4167);
            int settled=R(node+0x150);
            for(int f=1501;f<=2500;f++)
                if(Bits(Step(1,1000000+f*4167))!=settled) throw new Exception("stationary zoom jitter");
            check(settled==Bits(Native(1)),"settled zoom reaches exact endpoint and stays identical for 1000 frames");
            Reset(); Step(0,1000000); float reverse=Step(1,1080000);
            for(int f=1;f<=1000;f++) // Response time is now twice the original at the same percentage.
            { reverse=Step(0,1080000+f*4167); if(!float.IsFinite(reverse) || reverse>Native(0)+0.00001f || reverse<Native(1)-0.00001f) throw new Exception("reverse overshoot"); }
            check(MathF.Abs(reverse-Native(0))<0.00001f,"reversed mouse input remains bounded and settles at native wide end");
            // A clock call can clobber all Win64 volatile registers. Observe the
            // original store's continuation to ensure the detour restores them.
            long probe=Alloc(4096), probeCaller=Alloc(4096);
            byte[] sentinel=Enumerable.Range(0,16).Select(i=>(byte)(i*7+1)).ToArray(); Put(probe+256,sentinel);
            byte[] upperSentinel=Enumerable.Range(0,16).Select(i=>(byte)(i*9+2)).ToArray(); Put(probe+272,upperSentinel);
            var probeCode=new List<byte>(Convert.FromHexString("564154534889CE4989D44C89C00F28CB48BB"));
            probeCode.AddRange(BitConverter.GetBytes(probe));
            for(int register=0;register<16;register++)
            {
                probeCode.AddRange(Convert.FromHexString("C4"+(register<8?"E3":"63")+((((~register)&15)<<3)|5).ToString("X2")+"18"+(0x83|((register&7)<<3)).ToString("X2")));
                probeCode.AddRange(BitConverter.GetBytes(272)); probeCode.Add(1);
            }
            probeCode.AddRange(Convert.FromHexString("F30F6F8300010000F30F6F9300010000F30F6F9B00010000F30F6FA300010000F30F6FAB0001000049B9"));
            probeCode.AddRange(BitConverter.GetBytes(0x1234567890L));
            probeCode.AddRange(Convert.FromHexString("49BA")); probeCode.AddRange(BitConverter.GetBytes(0x2345678901L));
            probeCode.AddRange(Convert.FromHexString("49BB")); probeCode.AddRange(BitConverter.GetBytes(code));
            probeCode.AddRange(Convert.FromHexString("F941FFD39C8F034889430848894B10488953184C8943204C894B284C8953304C895B38F30F7F4340F30F7F4B50F30F7F5360F30F7F5B70F30F7FA380000000F30F7FAB90000000"));
            for(int register=0;register<16;register++)
            {
                probeCode.AddRange(Convert.FromHexString("C4"+(register<8?"E3":"63")+"7D19"+(0x83|((register&7)<<3)).ToString("X2")));
                probeCode.AddRange(BitConverter.GetBytes(512+register*16)); probeCode.Add(1);
            }
            probeCode.AddRange(Convert.FromHexString("C5F8775B415C5EC3"));
            Put(probeCaller,probeCode.ToArray()); if(!VirtualProtect((IntPtr)probeCaller,4096,0x20,out _)) throw new Exception("probe protect");
            Reset(); Step(0,1000000); Q(clockData,1010000); Arm(1); I(data+4,0);
            Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)probeCaller)(state,context,node,Native(1));
            check((R(probe)&1)==1 && Marshal.ReadInt64((IntPtr)(probe+8))==node && Marshal.ReadInt64((IntPtr)(probe+16))==state
                && Marshal.ReadInt64((IntPtr)(probe+24))==context && Marshal.ReadInt64((IntPtr)(probe+32))==node
                && Marshal.ReadInt64((IntPtr)(probe+40))==0x1234567890L && Marshal.ReadInt64((IntPtr)(probe+48))==0x2345678901L
                && Marshal.ReadInt64((IntPtr)(probe+56))==code,"smoothing call restores original GPR values and carry flag at native continuation");
            bool simd=true;
            foreach(int offset in new[]{64,96,112,128,144})
            { byte[] observed=new byte[16]; Marshal.Copy((IntPtr)(probe+offset),observed,0,16); simd &= observed.SequenceEqual(sentinel); }
            check(simd && R(probe+80)==Bits(Native(1)),"smoothing preserves every lane of volatile XMM registers and native FOV input");
            bool upperPreserved=true;
            for(int register=0;register<16;register++)
            { byte[] observed=new byte[16]; Marshal.Copy((IntPtr)(probe+512+register*16),observed,0,16); upperPreserved &= observed.SequenceEqual(upperSentinel); }
            check(upperPreserved,"all sixteen YMM upper halves survive a clock callee that executes vzeroupper");
            File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory,"camera-hook-test.bin"),native);
        }
        finally { foreach(var block in blocks) VirtualFree(block,0,0x8000); }
    }
}


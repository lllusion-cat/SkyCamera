using System.IO;
using System.Runtime.InteropServices;
using InfiniteEnergy.Camera;

internal static class CameraRecordingChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Invoke(long context, long recorder, int value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate double InvokeRender(long window, double rate);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate float InvokeBitrate(long platform, int fps, float pixels);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int InvokeDuration(long context, long recorder, float elapsed);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate float InvokeProgress(long context, long recorder);
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr at, nuint size, uint type, uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(IntPtr at, nuint size, uint type);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(IntPtr at, nuint size, uint protection, out uint old);
    internal static void Run(Action<bool, string> check)
    {
        var blocks = new List<IntPtr>();
        long Alloc(int n) { IntPtr p = VirtualAlloc(IntPtr.Zero, (nuint)n, 0x3000, 4); if (p == IntPtr.Zero) throw new Exception("allocation"); blocks.Add(p); return p.ToInt64(); }
        void Q(long p, long v) => Marshal.WriteInt64((IntPtr)p, v);
        void I(long p, int v) => Marshal.WriteInt32((IntPtr)p, v);
        int R(long p) => Marshal.ReadInt32((IntPtr)p);
        void B(long p, byte v) => Marshal.WriteByte((IntPtr)p, v);
        void Put(long p, byte[] v) => Marshal.Copy(v, 0, (IntPtr)p, v.Length);
        static void Rebind(byte[] code, long old, long value)
        {
            for (int i = 0; i <= code.Length - 8; i++)
                if (BitConverter.ToInt64(code, i) == old) { BitConverter.GetBytes(value).CopyTo(code, i); i += 7; }
        }
        try
        {
            long data=Alloc(4096), context=Alloc(4096), avatar=Alloc(0xC000), player=avatar+0x30,
                recorder=Alloc(4096), renderer=Alloc(0x2000), game=Alloc(4096), window=Alloc(4096),
                global=Alloc(4096), code=Alloc(4096), caller=Alloc(4096), platform=Alloc(4096);
            const long contextType=0x12340000, playerType=0x12350000;
            const long module=0x180000000;
            Q(global,context); Q(context,contextType); Q(context+0x330,avatar); Q(player,playerType); B(player+0xB930,1);
            Q(context+0x1C0,renderer); Q(context+0x88,game); Q(game+0x190,window);
            Q(context+0x78,platform); I(data+128,BitConverter.SingleToInt32Bits(3.2f));
            Q(data+8,context); Q(data+16,player); Q(data+24,renderer); I(renderer+0x17C0,100);
            byte[] native=CameraRecordingHookCode.Build(data,module,contextType,playerType);
            Rebind(native,module+0x4728460,global);
            // Return ECX for FPS; return EDX with distinct markers for each
            // continuation. Execute the actual embedded hooks without the game.
            Put(code+3000,Convert.FromHexString("89C8C3"));
            Put(code+3020,Convert.FromHexString("89D0C3"));
            Put(code+3040,Convert.FromHexString("B8FFFFFFFFC3"));
            Put(code+3060,Convert.FromHexString("B8FEFFFFFFC3"));
            Put(code+3080,Convert.FromHexString("B8FDFFFFFFC3"));
            Put(code+3100,Convert.FromHexString("B8FCFFFFFFC3"));
            Rebind(native,module+CameraRecordingHookCode.FpsSite+CameraRecordingHookCode.FpsOriginal.Length,code+3000);
            Rebind(native,module+CameraRecordingHookCode.ExitSite,code+3020); Rebind(native,module+0x7CECB3,code+3040);
            Rebind(native,module+0x7CEDD5,code+3020); Rebind(native,module+0x7CEDE5,code+3060);
            Rebind(native,module+0x7CEDD3,code+3080);
            Put(code+3120,Convert.FromHexString("5B5F5EC3"));
            Rebind(native,module+CameraRecordingHookCode.ExitSite+CameraRecordingHookCode.ExitOriginal.Length,code+3120);
            Put(code+3140,Convert.FromHexString("C5F928C1C3"));
            Rebind(native,module+CameraRecordingHookCode.RenderSite+CameraRecordingHookCode.RenderOriginal.Length,code+3140);
            Rebind(native,module+0x23783E0,data+128);
            Put(code+3160,Convert.FromHexString("C5F259C0C3"));
            Rebind(native,module+CameraRecordingHookCode.BitrateSite+CameraRecordingHookCode.BitrateOriginal.Length,code+3160);
            Put(code+3180,Convert.FromHexString("89C8C3"));
            Rebind(native,module+CameraRecordingHookCode.ResultSite+CameraRecordingHookCode.ResultOriginal.Length,code+3180);
            I(data+132,BitConverter.SingleToInt32Bits(600f));
            Rebind(native,module+0x39BF918,data+132);
            Put(code+3200,Convert.FromHexString("0F93C00FB6C0C3"));
            Put(code+3220,Convert.FromHexString("C5F828C2C3"));
            Put(code+3240,Convert.FromHexString("C5F828C1C3"));
            Rebind(native,module+CameraRecordingHookCode.DurationSite+8,code+3200);
            Rebind(native,module+CameraRecordingHookCode.ProgressSite+8,code+3220);
            Rebind(native,module+CameraRecordingHookCode.SavingSite+8,code+3240);
            Put(code,native);
            byte[] Caller(long entry)
            {
                var c=new List<byte>(Convert.FromHexString("56574883EC284889CE4889D74489C049BB"));
                c.AddRange(BitConverter.GetBytes(entry)); c.AddRange(Convert.FromHexString("41FFD34883C4285F5EC3")); return c.ToArray();
            }
            Put(caller,Caller(code+CameraRecordingNativeCode.Fps));
            Put(caller+512,Caller(code+CameraRecordingNativeCode.Limit));
            Put(caller+1024,Caller(code+CameraRecordingNativeCode.Stop));
            var exitCaller=new List<byte>(Convert.FromHexString("5657534881EC880000004889CE4889D74489C349BB"));
            exitCaller.AddRange(BitConverter.GetBytes(code+CameraRecordingNativeCode.Exit));
            exitCaller.AddRange(Convert.FromHexString("41FFE3")); Put(caller+1536,exitCaller.ToArray());
            // Preserve the nonvolatile XMM6 modified by the original limiter.
            var renderCaller=new List<byte>(Convert.FromHexString("564883EC30C5FA7F7424204889CE49BB"));
            renderCaller.AddRange(BitConverter.GetBytes(code+CameraRecordingNativeCode.Render));
            renderCaller.AddRange(Convert.FromHexString("41FFD3C5FA6F7424204883C4305EC3")); Put(caller+2048,renderCaller.ToArray());
            var bitrateCaller=new List<byte>(Convert.FromHexString("5641574883EC284889CE4189D7C5FA10C249BB"));
            bitrateCaller.AddRange(BitConverter.GetBytes(code+CameraRecordingNativeCode.Bitrate));
            bitrateCaller.AddRange(Convert.FromHexString("41FFD34883C428415F5EC3")); Put(caller+2560,bitrateCaller.ToArray());
            var resultCaller=new List<byte>(Convert.FromHexString("534883EC2089D34489C049BB"));
            resultCaller.AddRange(BitConverter.GetBytes(code+CameraRecordingNativeCode.Result));
            resultCaller.AddRange(Convert.FromHexString("41FFD34883C4205BC3")); Put(caller+3072,resultCaller.ToArray());
            byte[] durationCaller=Caller(code+CameraRecordingNativeCode.Duration);
            // 第三个 Win64 参数位于 XMM2，原生比较点使用 XMM0。
            var durationShim=new List<byte>(Convert.FromHexString("C5F810C2")); durationShim.AddRange(durationCaller);
            Put(caller+3328,durationShim.ToArray());
            Put(caller+3456,Caller(code+CameraRecordingNativeCode.Progress));
            Put(caller+3584,Caller(code+CameraRecordingNativeCode.Saving));
            if(!VirtualProtect((IntPtr)code,4096,0x20,out _) || !VirtualProtect((IntPtr)caller,4096,0x20,out _)) throw new Exception("protect");
            var fps=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)caller);
            var limit=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)(caller+512));
            var stop=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)(caller+1024));
            var exit=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)(caller+1536));
            var render=Marshal.GetDelegateForFunctionPointer<InvokeRender>((IntPtr)(caller+2048));
            var bitrate=Marshal.GetDelegateForFunctionPointer<InvokeBitrate>((IntPtr)(caller+2560));
            var result=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)(caller+3072));
            var duration=Marshal.GetDelegateForFunctionPointer<InvokeDuration>((IntPtr)(caller+3328));
            var progress=Marshal.GetDelegateForFunctionPointer<InvokeProgress>((IntPtr)(caller+3456));
            var saving=Marshal.GetDelegateForFunctionPointer<InvokeProgress>((IntPtr)(caller+3584));
            void Reset(int selected=120,int cap=120)
            {
                I(data,selected); I(data+4,100); Q(data+32,0); I(data+40,0); I(data+44,0);
                I(window+0x4B4,cap); I(recorder+0x94,30); I(recorder+0x98,120);
                I(data+116,0); I(data+120,0);
            }
            check(CameraRecordingRates.Values.SequenceEqual(new[]{30,60,90,120,144,165,240}) && CameraRecordingRates.Default==120,
                "recording accepts 30, 60, 90, 120, 144, 165, 240 FPS with default 120");
            foreach(int value in new[]{-1,0,29,59,119,241,int.MaxValue})
            {
                bool rejected=false; try { CameraRecordingRates.Require(value); } catch(InvalidDataException) { rejected=true; }
                check(rejected,"unsupported recording rate rejected: "+value);
            }
            foreach(int selected in CameraRecordingRates.Values)
            {
                Reset(selected);
                check(fps(context,recorder,120)==selected && R(data+40)==selected && Marshal.ReadInt64((IntPtr)(data+32))==recorder,
                    "real native capture initialization selects "+selected+" FPS");
                I(recorder+0x94,selected);
                int cap=limit(context,recorder,0);
                check(cap==120 && R(data+44)==1,"optimized start skips native cap setter for "+selected);
                I(window+0x4B4,cap);
                check(render(window,60)==60 && render(window,300)==300,
                    "native refresh policy is independent of encoder rate for "+selected);
                check(Math.Abs(bitrate(platform,selected,100)-Math.Min(selected,120)*320f)<1,
                    "native bitrate preserves quality within validated 120 FPS budget for "+selected);
                I(data,selected==240?30:240);
                check(fps(context,recorder,120)==selected,"changing FPS during recording freezes current clip at "+selected);
                check(stop(context,recorder,0)==-2 && R(data+44)==0 && R(data+40)==0
                    && Marshal.ReadInt64((IntPtr)(data+32))==0,"native stop skips unchanged cap setter and releases clip after "+selected+" FPS");
            }
            Reset(0); check(fps(context,recorder,120)==30 && R(data+40)==0,"default-off retains native 30 FPS cap");
            check(limit(context,recorder,0)==-1 && stop(context,recorder,0)==-3 && render(window,60)==60,
                "inactive recording preserves original limit and stop branches");
            Reset(); fps(context,recorder,120);
            check(exit(context,recorder,0)==0 && R(data+40)==0 && Marshal.ReadInt64((IntPtr)(data+32))==0,
                "failed native capture clears its pending owner before returning");
            Reset(); fps(context,recorder,120);
            check(exit(context,recorder,1)==1 && R(data+40)==120,
                "successful native capture retains its pending owner");
            exit(context,recorder,0);
            Reset(240,165); fps(context,recorder,165); check(limit(context,recorder,0)==165 && R(window+0x4B4)==165,"240 FPS encoding never changes a native 165 FPS window cap");
            I(window+0x4B4,144); check(stop(context,recorder,0)==-2 && R(window+0x4B4)==144 && R(data+44)==0,
                "native stop preserves another writer's changed render cap");
            check(render(window,60)==60,"render policy stops overriding after native stop");
            Reset(240); fps(context,recorder,120); I(window+0x4B4,limit(context,recorder,0)); B(recorder+3,1);
            result(0,0,1); check(R(data+44)==1,"successful SDK acknowledgement preserves active recording");
            result(0,1,0); check(R(data+44)==1,"another failed SDK command cannot cancel recording");
            result(0,1,1);
            check(R(data+44)==0 && R(data+40)==0 && R(data+68)==1 && R(window+0x4B4)==120
                && Marshal.ReadByte((IntPtr)(recorder+3))==0 && Marshal.ReadInt64((IntPtr)(data+32))==0,
                "asynchronous capture failure cancels pending request and restores owned game cap");
            Reset(240); fps(context,recorder,120); I(window+0x4B4,limit(context,recorder,0)); I(window+0x4B4,165);
            result(0,1,1); check(R(window+0x4B4)==165 && R(data+44)==0,
                "asynchronous failure preserves externally changed cap and releases ownership");
            void Block(string name,Action change,Action restore)
            { Reset(); change(); check(fps(context,recorder,120)==30 && R(data+40)==0,name); restore(); }
            Block("wrong local context rejected",()=>Q(global,context+8),()=>Q(global,context));
            Block("another player's recording rejected",()=>Q(context+0x330,avatar+8),()=>Q(context+0x330,avatar));
            Block("remote actor flag rejected",()=>B(player+0xB930,0),()=>B(player+0xB930,1));
            Block("stale native frame lease rejected",()=>I(data+4,-141),()=>I(data+4,100));
            Block("foreign renderer rejected",()=>Q(data+24,renderer+8),()=>Q(data+24,renderer));
            Block("invalid limiter baseline rejected",()=>I(window+0x4B4,0),()=>I(window+0x4B4,120));
            Reset(240); fps(context,recorder,120); I(recorder+0x94,240); int frozen=limit(context,recorder,0); I(window+0x4B4,frozen);
            I(data,0); check(fps(context,recorder,120)==240 && stop(context,recorder,0)==-2,
                "disable during recording preserves current capture and restores at native stop");
            check(native.Length<3000,"recording hooks fit executable page with no source-site relocations");
            Reset(0); Q(data+104,window); I(data+100,100);
            foreach(int selected in CameraRecordingRates.Values)
            {
                I(data+96,selected);
                check(render(window,400)==selected,"independent game limiter applies literal "+selected+" FPS without recording");
            }
            I(data+96,0); check(render(window,180)==180,"disabling game FPS restores native render policy immediately");
            I(data+96,240); I(data+100,-141);
            check(render(window,180)==180,"expired game FPS lease restores native policy");
            I(data+100,100); Q(data+104,window+8);
            check(render(window,180)==180,"game FPS never changes a foreign window");
            Q(data+104,window); I(data+96,123);
            check(render(window,180)==180,"game FPS native entry rejects unsupported targets");
            I(data+96,90); Reset(120); fps(context,recorder,120); I(window+0x4B4,limit(context,recorder,0));
            check(render(window,400)==90,"explicit 90 FPS game target takes priority over 120 FPS recording");
            stop(context,recorder,0);
            check(render(window,400)==90,"native recording stop resumes independent game FPS target");
            I(data+96,240); Reset(60); fps(context,recorder,120); I(window+0x4B4,limit(context,recorder,0));
            check(render(window,180)==240,"lower recording target never lowers independent game FPS");
            stop(context,recorder,0);
            // Execute all 49 pairs through the generated machine code: the
            // recorder argument and render limiter must remain independent.
            Q(data+104,window); I(data+100,100);
            foreach(int gameRate in CameraRecordingRates.Values)
            foreach(int encoderRate in CameraRecordingRates.Values)
            {
                Reset(encoderRate,120); I(data+96,gameRate);
                B(recorder+0x79,1); B(recorder+3,0);
                check(fps(context,recorder,120)==encoderRate,
                    $"game {gameRate} / encoder {encoderRate}: output argument is selected encoder rate");
                check(limit(context,recorder,0)==120 && R(window+0x4B4)==120
                    && Marshal.ReadByte((IntPtr)(recorder+0x79))==1,
                    $"game {gameRate} / encoder {encoderRate}: start preserves native cap and capture availability");
                check(render(window,120)==gameRate,
                    $"game {gameRate} / encoder {encoderRate}: explicit game rate wins during recording");
                I(data+96,60); check(render(window,120)==60,
                    $"game {gameRate} / encoder {encoderRate}: game rate can change during recording");
                I(data+96,0); check(render(window,165)==165,
                    $"game {gameRate} / encoder {encoderRate}: disabling game rate resumes native policy");
                I(data,0); check(fps(context,recorder,120)==encoderRate && render(window,90)==90,
                    $"game {gameRate} / encoder {encoderRate}: disabling optimization finishes active clip without render override");
                check(stop(context,recorder,0)==-2 && R(window+0x4B4)==120 && R(data+44)==0,
                    $"game {gameRate} / encoder {encoderRate}: stop preserves native settings and releases owner");
            }
            Reset(240,60); I(data+96,0);
            check(render(window,59.94)==59.94 && fps(context,recorder,60)==240,
                "recording-only keeps fractional native render policy before starting");
            limit(context,recorder,0);
            check(render(window,59.94)==59.94 && R(window+0x4B4)==60,
                "recording-only preserves actual native policy instead of forcing 30 or encoder FPS");
            I(window+0x4B4,144);
            check(render(window,143.85)==143.85 && stop(context,recorder,0)==-2 && R(window+0x4B4)==144,
                "native policy changes during recording remain owned by the game");
            check(CameraRecordingDurations.Hours.SequenceEqual(new[]{1,2,3,6,12}),"exactly five recording duration choices");
            foreach(int hours in CameraRecordingDurations.Hours)
            {
                int seconds=CameraRecordingDurations.Seconds(hours);
                Reset(); I(data+116,seconds); fps(context,recorder,120); limit(context,recorder,0);
                check(R(data+120)==seconds && duration(context,recorder,seconds-1)==0 && duration(context,recorder,seconds)==1,
                    $"native stop comparison allows recording until {hours} hours and stops at boundary");
                check(progress(context,recorder)==seconds && saving(context,recorder)==seconds,
                    $"recording and saving progress use the same {hours}-hour limit");
                I(data+116,3600); I(data,0);
                check(progress(context,recorder)==seconds && duration(context,recorder,seconds-1)==0,
                    "changing duration and disabling optimization preserve the current clip");
                check(progress(context+8,recorder)==600 && duration(context,recorder+8,700)==1,
                    "foreign context and recorder retain native recording limits");
                stop(context,recorder,0);
                check(progress(context,recorder)==600,"stopping releases extended duration ownership");
            }
            Reset(); fps(context,recorder,120); limit(context,recorder,0); I(data+116,43200);
            check(progress(context,recorder)==600 && duration(context,recorder,600)==1,
                "enabling extension mid-recording waits until next clip");
            stop(context,recorder,0);
            foreach(int invalid in new[]{0,4,5,24,int.MaxValue})
            {
                bool rejected=false;try{CameraRecordingDurations.Seconds(invalid);}catch(InvalidDataException){rejected=true;}
                check(rejected,"unsupported recording duration rejected: "+invalid);
                Reset(); I(data+116,invalid); fps(context,recorder,120); limit(context,recorder,0);
                check(progress(context,recorder)==600,"corrupt duration mailbox falls back to native limit");
                stop(context,recorder,0);
            }
        }
        finally { foreach(var p in blocks) VirtualFree(p,0,0x8000); }
    }
}

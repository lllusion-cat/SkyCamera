using System.Runtime.InteropServices;
using InfiniteEnergy.Camera;
using InfiniteEnergy;

internal static class CameraSkatingChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long Invoke(long receiver, long source, long hook, long player);
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr p, nuint n, uint type, uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(IntPtr p, nuint n, uint protection, out uint old);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(IntPtr p, nuint n, uint type);
    internal static void Run(Action<bool, string> check)
    {
        var blocks = new List<IntPtr>();
        long Alloc(int n = 4096) { var p = VirtualAlloc(IntPtr.Zero, (nuint)n, 0x3000, 4); if (p == IntPtr.Zero) throw new Exception("skating alloc"); blocks.Add(p); return p.ToInt64(); }
        void Q(long p, long v) => Marshal.WriteInt64((IntPtr)p, v);
        void I(long p, int v) => Marshal.WriteInt32((IntPtr)p, v);
        void B(long p, byte v) => Marshal.WriteByte((IntPtr)p, v);
        long R(long p) => Marshal.ReadInt64((IntPtr)p);
        byte[] Read(long p, int n) { var b = new byte[n]; Marshal.Copy((IntPtr)p, b, 0, n); return b; }
        byte[] Join(params object[] parts) { var b = new List<byte>(); foreach (var p in parts) b.AddRange(p is string s ? Convert.FromHexString(s) : p is long l ? BitConverter.GetBytes(l) : (byte[])p); return b.ToArray(); }
        long Code(byte[] b, long p = 0) { if (p == 0) p = Alloc(); if (!VirtualProtect((IntPtr)p, (nuint)b.Length, 4, out _)) throw new Exception("skating writable fixture"); Marshal.Copy(b, 0, (IntPtr)p, b.Length); if (!VirtualProtect((IntPtr)p, (nuint)b.Length, 0x20, out _)) throw new Exception("skating executable"); return p; }
        try {
            check(CameraSkatingController.Sites.Single(s => s.Kind == CameraSkatingController.Kind.NodeCompletion).Rva == 0x1AF1043
                && CameraSkatingController.Sites.All(s => s.Rva != 0x1AD8D5C && s.Rva != 0x1AD92D9),
                "mode protection intercepts the observed completion reset without patching unrelated snapshot copies");
            long module = Alloc(0x4800000), data = Alloc(), context = Alloc(), avatar = Alloc(0xC000), player = avatar + 0x30,
                animation = Alloc(0x6000), renderer = Alloc(0x2000), source = Alloc(0x6000);
            Q(module + 0x4728460, context); Q(context, module + 0x2437900); Q(context + 0x330, avatar); Q(context + 0x1C0, renderer);
            Q(player, module + 0x2495CC0); B(player + 0xB930, 1);
            long component = player + 0x40 + (((uint)(player + 0x40) >> 9) & 0x18); Q(component, animation); Q(animation + 0x53F8, player);
            I(data, 1); I(data + 4, 100); Q(data + 8, context); Q(data + 16, player); Q(data + 24, renderer); I(renderer + 0x17C0, 101);
            bool velocitySite = false, taskSite = false; long velocityOutput = Alloc();
            void Reset() {
                Q(animation + 8, unchecked((long)CameraDronePoseController.Hash(CameraSkatingController.Actions[0])));
                I(animation + 0x1B04, 37); I(animation + 0x3468, 8); I(animation + 0x5328, BitConverter.SingleToInt32Bits(.1f));
                I(animation + 0x52CC, 37); I(animation + 0x52D4, 37);
                var name=System.Text.Encoding.ASCII.GetBytes("SlowWalkEmote\0");Marshal.Copy(name,0,(IntPtr)(source+0x80),name.Length);
                Q(source+0x90,13);Q(source+0x98,15);
                I(data+CameraSkatingController.ActivationFrameOffset,100);I(data+CameraSkatingController.ActivationReleaseOffset,1);
                Q(data+1216,velocitySite||taskSite ? source : 0);
                if (velocitySite||taskSite) { I(source+0x140,0); I(source+0x144,0); I(source+0x148,0); I(source+0x164,BitConverter.SingleToInt32Bits(1)); B(source+0xD30,0); B(source+0x1D0,0); }
                if(taskSite){I(source+0x5F8,37);B(source+0x24,2);}
            }
            byte[] prefix = Array.Empty<byte>(); string callerCleanup = "";
            long heightFrame = Alloc(0x2000); Q(heightFrame+0x12A0,source);
            Invoke Caller(int rva) => Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)Code(Join(prefix, "41FFD0", callerCleanup, "4883C4285F415E5B415D415C5EC3"), module + rva - prefix.Length - 3));
            Code(Join("48B8",data+880,"48FF0048C7410800000000B803000000C3"),module+CameraDronePoseController.CommandSite);
            Code(Convert.FromHexString("B8030000004883C4285F415E5B415D415C5EC3"),module+0xCA44BC);
            Code(Join("48B8",data+880,"48FF00B803000000C3"),module+CameraSkatingController.MotionVector);
            Code(Convert.FromHexString("B801000000C3"),module+0xCB1A62);
            foreach (var site in CameraSkatingController.Sites.DistinctBy(s => s.Kind)) {
                velocitySite = site.Kind == CameraSkatingController.Kind.AnimationMotion;
                taskSite = site.Kind == CameraSkatingController.Kind.TaskMotionExit;
                prefix=Join("5641544155534156574883EC284D89CD49BB",component,"4C89DB4531F64889CE4989D44889C8",
                    site.Kind==CameraSkatingController.Kind.StartMotion?"4889D6":"",
                    "BACDCCCC3D660F6EC2");
                if (site.Kind==CameraSkatingController.Kind.TaskMotionExit) {
                    prefix=Join(prefix,"48BE",source,"4889F7");
                    Q(source+0x5F0,player);Q(source+0x830,source);
                    Q(player+0x38,source-player-0x38);
                }
                if (velocitySite) prefix=Join(prefix,"48B9",source,"48BA",velocityOutput);
                callerCleanup = site.Kind==CameraSkatingController.Kind.ModelHeight ? "5D" : "";
                if (site.Kind==CameraSkatingController.Kind.ModelHeight) prefix=Join(prefix,"5548BD",heightFrame);
                var automatic = Caller(CameraSkatingController.AutomaticCancellationCallers[0]);
                var explicitExit = Caller(0xCA458B);
                var release = Caller(CameraSkatingController.AutomaticCancellationCallers[1]);
                var stop = Caller(CameraSkatingController.AutomaticCancellationCallers[2]);
                Reset();
                string unwind = site.Kind == CameraSkatingController.Kind.Stop ? "415E415F5D" : site.Kind == CameraSkatingController.Kind.Cancel ? "4881C4580900005B5F5E5D" : "";
                byte[] cancelGraph = Convert.FromHexString("48C7410800000000C781CC52000000000000C781D452000000000000");
                long continuation = Code(Join(unwind, site.Kind == CameraSkatingController.Kind.Cancel ? cancelGraph :
                    site.Kind==CameraSkatingController.Kind.TaskMotionExit ? Convert.FromHexString("80492404") : Array.Empty<byte>(), "B803000000C3"));
                byte[] bytes = CameraSkatingController.Build(site.Kind, data, module, continuation);
                long hook = Code(bytes), counter = data + 32 + (int)site.Kind * 8;
                byte[] before = Read(animation, 0x6000), body = Read(avatar, 0xC000);
                long dispatched=R(data+880);
                long n = R(counter); automatic(animation, source, hook, player);
                if(site.Kind is CameraSkatingController.Kind.Release or CameraSkatingController.Kind.MovementCommand)
                    check(R(data+880)==dispatched,site.Kind+" prevents the observed replacement command before it can mutate the graph");
                check(R(counter) == n + 1, site.Kind + " executes its full-body emote guard");
                check(Read(avatar, 0xC000).SequenceEqual(body), site.Kind + " never edits avatar position, velocity, acceleration or inertia");
                if (site.Kind is CameraSkatingController.Kind.StartMotion or CameraSkatingController.Kind.MovementCommand) {
                    check(Marshal.ReadInt32((IntPtr)(animation + 0x5328)) == BitConverter.SingleToInt32Bits(.1f), site.Kind + " preserves the motion value needed to activate the full-body graph");
                }
                check(Read(animation, 0x6000).SequenceEqual(before), site.Kind + " retains the complete native graph and both body channels");
                check(bytes.Length <= CameraSkatingController.SlotBytes, site.Kind + " fits its bounded executable slot");
                void Native(string name, Action change, Action restore) {
                    Reset(); change(); long old = R(counter); long result = automatic(animation, source, hook, player);
                    check(R(counter) == old && result == 3, site.Kind + ": " + name + " retains native behavior"); restore();
                }
                Native("switch off", () => I(data, 0), () => I(data, 1));
                Native("stale heartbeat", () => I(renderer + 0x17C0, 221), () => I(renderer + 0x17C0, 101));
                Native("scene replacement", () => Q(module + 0x4728460, context + 8), () => Q(module + 0x4728460, context));
                Native("scene type mismatch", () => Q(context, module + 1), () => Q(context, module + 0x2437900));
                Native("avatar replacement", () => Q(context + 0x330, avatar + 8), () => Q(context + 0x330, avatar));
                Native("avatar type mismatch", () => Q(player, module + 1), () => Q(player, module + 0x2495CC0));
                Native("remote avatar", () => B(player + 0xB930, 0), () => B(player + 0xB930, 1));
                Native("renderer replacement", () => Q(context + 0x1C0, renderer + 8), () => Q(context + 0x1C0, renderer));
                Native("missing animation", () => Q(component, 0), () => Q(component, animation));
                Native("foreign animation owner", () => Q(animation + 0x53F8, player + 8), () => Q(animation + 0x53F8, player));
                Native("other emote", () => { if(site.Kind==CameraSkatingController.Kind.StartMotion)B(source+0x80,(byte)'X');else Q(animation + 8, 1234); }, () => Reset());
                Native("native flight state", () => I(animation + 0x3468, 1), () => Reset());
                Reset(); Q(animation + 8, unchecked((long)CameraDronePoseController.Hash(CameraSkatingController.Actions[1])));
                n = R(counter); automatic(animation, source, hook, player);
                check(R(counter) == n + 1, site.Kind + " also supports level-two backhand emote");
                if (site.Kind == CameraSkatingController.Kind.StartMotion) {
                    Reset();Q(animation+8,1234);n=R(counter);automatic(animation,source,hook,player);
                    check(R(counter)==n+1&&Marshal.ReadInt32((IntPtr)(animation+0x5328))==BitConverter.SingleToInt32Bits(.1f),
                        "activation matches requested backhand action before the previous skating hash is replaced");
                    Native("non-inline action metadata",()=>Q(source+0x98,16),()=>Reset());
                    Native("different action name length",()=>Q(source+0x90,12),()=>Reset());
                }
                if (site.Kind == CameraSkatingController.Kind.MovementCommand) {
                    Reset(); n=R(counter);
                    check(automatic(animation,source,hook,player)==37&&R(counter)==n+1,
                        "a locomotion replacement returns the current graph handle without replacing either body channel");
                }
                if(taskSite) {
                    foreach(string action in CameraSkatingController.Actions) {
                        Reset();Q(animation+8,unchecked((long)CameraDronePoseController.Hash(action)));
                        byte[] taskBefore=Read(source,0x1000), graphBefore=Read(animation,0x6000);
                        check(automatic(animation,source,hook,player)==1 && Read(source,0x1000).SequenceEqual(taskBefore)
                            &&Read(animation,0x6000).SequenceEqual(graphBefore),
                            action+" retains the native task without changing its handle, movement flag, timer or graph");
                    }
                    foreach(var guard in new (string Name,Action Change)[]{
                        ("different task owner",()=>Q(source+0x5F0,player+8)),
                        ("replaced graph handle",()=>I(source+0x5F8,38)),
                        ("already ended task",()=>B(source+0x24,6)),
                        ("changed collision body",()=>Q(data+1216,source+8)),
                        ("airborne",()=>B(source+0xD30,1)), ("non-ground body state",()=>B(source+0x1D0,1)),
                        ("missing ground normal",()=>I(source+0x164,0)), ("invalid ground normal",()=>I(source+0x164,BitConverter.SingleToInt32Bits(float.NaN))),
                        ("invalid horizontal velocity",()=>I(source+0x140,BitConverter.SingleToInt32Bits(float.PositiveInfinity))),
                        ("invalid vertical velocity",()=>I(source+0x144,BitConverter.SingleToInt32Bits(float.NaN))),
                        ("invalid depth velocity",()=>I(source+0x148,BitConverter.SingleToInt32Bits(float.NaN)))}) {
                        Reset();Q(source+0x5F0,player);guard.Change();n=R(counter);
                        check(automatic(animation,source,hook,player)==3&&R(counter)==n
                            &&(Marshal.ReadByte((IntPtr)(source+0x24))&4)!=0,
                            guard.Name+" preserves native task termination rather than keeping an orphaned action alive");
                        Q(source+0x5F0,player);
                    }
                    Reset();I(data,0);automatic(animation,source,hook,player);I(data,1);
                    check((Marshal.ReadByte((IntPtr)(source+0x24))&4)!=0,
                        "the native movement-exit fixture reproduces the observed same-frame task termination when disabled");
                    check(CameraSkatingController.MetadataOffset>=128+Enum.GetValues<CameraSkatingController.Kind>().Length*80
                        &&CameraSkatingController.CancellationOffset+24<=CameraSkatingController.SiteCountersOffset
                        &&CameraSkatingController.SiteCountersOffset+CameraSkatingController.Sites.Length*8<=1200,
                        "task diagnostics, startup state and site counters occupy separate bounded data regions");
                }
                if (site.Kind == CameraSkatingController.Kind.PhysicsMotion) {
                    // Execute the native speed-multiplier branch after the
                    // trampoline, rather than just checking the hit counter.
                    var speed = new CandleHookCode.Builder();
                    speed.Jcc(0x85, "native");
                    speed.Hex("5248BA"); speed.Int64(source);
                    speed.Hex("C5FA108028530000C5FA5902C5FA11025A");
                    speed.Label("native"); speed.Hex("B803000000C3");
                    long speedHook = Code(CameraSkatingController.Build(site.Kind, data, module, Code(speed.Finish())));
                    Reset(); I(source, BitConverter.SingleToInt32Bits(12.5f));
                    automatic(animation, source, speedHook, player);
                    check(Marshal.ReadInt32((IntPtr)source) == BitConverter.SingleToInt32Bits(12.5f)
                        && Marshal.ReadInt32((IntPtr)(animation+0x5328)) == BitConverter.SingleToInt32Bits(.1f)
                        && Marshal.ReadInt32((IntPtr)(animation+0x3468)) == 8,
                        "native skating speed bypasses the 0.1 walking multiplier while full-body startup parameters stay intact");
                    I(data, 0); automatic(animation, source, speedHook, player); I(data, 1);
                    check(Marshal.ReadInt32((IntPtr)source) == BitConverter.SingleToInt32Bits(1.25f),
                        "the disabled trampoline reproduces native walking deceleration instead of masking the speed regression");
                    long flagsHook=Code(CameraSkatingController.Build(site.Kind,data,module,Code(Convert.FromHexString("9C58C3"))));
                    const long arithmeticFlags=0x8D5;
                    Reset(); long physicsFlags=automatic(animation,source,flagsHook,player)&arithmeticFlags;
                    check(physicsFlags==0x91,"physics ground comparison preserves carry, parity, sign, zero, auxiliary and overflow flags");
                    I(data,0); long nativeFlags=automatic(animation,source,flagsHook,player)&arithmeticFlags; I(data,1);
                    check(nativeFlags==0x44,"native mode-eight comparison still supplies its exact flags when protection is disabled");
                    var foreign=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)Code(Join(prefix,"48B8",source,"41FFD04883C4285F415E5B415D415C5EC3")));
                    Reset(); I(source+0x3468,8); n=R(counter); foreign(animation,source,flagsHook,player);
                    check(R(counter)==n,"a physics read for a foreign animation receiver stays native");
                    foreach(string action in CameraSkatingController.Actions) {
                        Reset(); Q(animation+8,unchecked((long)CameraDronePoseController.Hash(action)));
                        check((automatic(animation,source,flagsHook,player)&arithmeticFlags)==0x91,
                            action+" uses skating physics without clearing its animation motion amount");
                    }
                    for(int index=0;index<CameraSkatingController.Sites.Length;index++) {
                        var physicsSite=CameraSkatingController.Sites[index];
                        if(physicsSite.Kind!=site.Kind)continue;
                        long continuationAt=Code(Convert.FromHexString("9C58C3"),module+physicsSite.Rva+physicsSite.Original.Length);
                        // Keep the real rel32 fixture in the reserved module
                        // allocation, independent of the process ASLR layout.
                        long perSite=Code(CameraSkatingController.Build(site.Kind,data,module,continuationAt,index),module+0x3000000+index*0x1000);
                        Code(CameraAspectHookCode.Jump(module+physicsSite.Rva,perSite,physicsSite.Original.Length),module+physicsSite.Rva);
                        Reset(); long hits=R(data+CameraSkatingController.SiteCountersOffset+index*8);
                        long result=automatic(animation,source,module+physicsSite.Rva,player);
                        check((result&arithmeticFlags)==0x91&&R(data+CameraSkatingController.SiteCountersOffset+index*8)==hits+1,
                            "physics site 0x"+physicsSite.Rva.ToString("X")+" returns to its own native continuation and records a distinct hit");
                    }
                    // Execute the final native mode/motion expression and its
                    // actual skating flag store. Earlier speed-only coverage
                    // could pass while this later update still disabled skating.
                    int skatingIndex=Array.FindIndex(CameraSkatingController.Sites,s=>s.Rva==0xA8823B);
                    check(skatingIndex>=0,"the final native skating-state predicate is protected");
                    byte[] skatingBranch=Convert.FromHexString("0F95C1C5F857C0C5F82E80285300000F9BC20F94C020D008C82401888362050000B803000000C3");
                    long skatingHook=Code(CameraSkatingController.Build(site.Kind,data,module,Code(skatingBranch),skatingIndex));
                    var skatingCaller=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)Code(Join(prefix,"48BB",source,"41FFD04883C4285F415E5B415D415C5EC3")));
                    foreach(string action in CameraSkatingController.Actions) {
                        Reset();Q(animation+8,unchecked((long)CameraDronePoseController.Hash(action)));
                        B(source+0x562,1);I(source+0xA20,BitConverter.SingleToInt32Bits(12.5f));I(source+0xB0,3);
                        skatingCaller(animation,source,skatingHook,player);
                        check(Marshal.ReadByte((IntPtr)(source+0x562))==1&&IRead(data+1200)==1
                            &&IRead(data+1204)==BitConverter.SingleToInt32Bits(12.5f)&&IRead(data+1208)==3
                            &&IRead(animation+0x3468)==8&&IRead(animation+0x52CC)==37&&IRead(animation+0x52D4)==37,
                            action+" retains native skating state, speed and both body channels through the final physics update");
                    }
                    Reset();B(source+0x562,1);I(data,0);skatingCaller(animation,source,skatingHook,player);I(data,1);
                    check(Marshal.ReadByte((IntPtr)(source+0x562))==0,"the unprotected final update reproduces native skating-state loss");
                    Reset();Q(animation+8,1234);B(source+0x562,1);skatingCaller(animation,source,skatingHook,player);
                    check(Marshal.ReadByte((IntPtr)(source+0x562))==0,"unrelated moving emotes retain native skating-state rules");
                    int IRead(long at)=>Marshal.ReadInt32((IntPtr)at);
                }
                if (site.Kind == CameraSkatingController.Kind.NodeCompletion) {
                    // Execute the complete observed callback, including its
                    // resource check, RBP prologue/epilogue and real patch RVA.
                    long callback=Code(Convert.FromHexString("554889E54839918853000074025DC348C781885300000000000083B9683400000875EAC78168340000000000005DC3"),module+0x1AF1020);
                    long callbackHook=Code(CameraSkatingController.Build(site.Kind,data,module,module+site.Rva+site.Original.Length),module+0x2000000);
                    Code(CameraAspectHookCode.Jump(module+site.Rva,callbackHook,site.Original.Length),module+site.Rva);
                    var nativeCompletion=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)callback);
                    Reset(); Q(animation+0x5388,source); n=R(counter); nativeCompletion(animation,source,0,0);
                    check(R(animation+0x5388)==0 && Marshal.ReadInt32((IntPtr)(animation+0x3468))==8 && R(counter)==n+1,
                        "the complete native completion callback releases its old resource and returns with the new emote mode intact");
                    Reset(); Q(animation+0x5388,source); n=R(counter); nativeCompletion(animation,source+8,0,0);
                    check(R(animation+0x5388)==source && Marshal.ReadInt32((IntPtr)(animation+0x3468))==8 && R(counter)==n,
                        "a different native completion resource never enters the protected mode store");
                    Reset(); Q(animation+0x5388,source); Q(animation+8,1234); n=R(counter); nativeCompletion(animation,source,0,0);
                    check(R(animation+0x5388)==0 && Marshal.ReadInt32((IntPtr)(animation+0x3468))==0 && R(counter)==n,
                        "completion of an unrelated native emote still clears its own mode");
                    Reset(); Q(animation+0x5388,source); I(animation+0x3468,1); n=R(counter); nativeCompletion(animation,source,0,0);
                    check(R(animation+0x5388)==0 && Marshal.ReadInt32((IntPtr)(animation+0x3468))==1 && R(counter)==n,
                        "the native callback retains its flight-state early return");
                    Reset(); Q(animation+0x5388,source); I(renderer+0x17C0,221); n=R(counter); nativeCompletion(animation,source,0,0); I(renderer+0x17C0,101);
                    check(R(animation+0x5388)==0 && Marshal.ReadInt32((IntPtr)(animation+0x3468))==0 && R(counter)==n,
                        "an expired heartbeat lets the complete callback finish its native cleanup");
                    Reset(); n=R(counter); automatic(animation,source,hook,player);
                    check(Marshal.ReadInt32((IntPtr)(animation+0x3468))==8&&R(counter)==n+1,
                        "old graph completion cannot clear the next active full-body emote mode");
                    long cancelContinuation = Code(Join("4881C4580900005B5F5E5D", cancelGraph, "B803000000C3"));
                    long cancelHook = Code(CameraSkatingController.Build(CameraSkatingController.Kind.Cancel, data, module, cancelContinuation));
                    Reset(); I(data,0); automatic(animation,source,hook,player); I(data,1); automatic(animation,source,cancelHook,player);
                    check(R(animation+8)==0 && Marshal.ReadInt32((IntPtr)(animation+0x52CC))==0 && Marshal.ReadInt32((IntPtr)(animation+0x52D4))==0,
                        "native completion followed by automatic cleanup reproduces the observed loss of both body channels");
                    var complete=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)Code(Join(prefix,"48C7818853000000000000","41FFD04883C4285F415E5B415D415C5EC3")));
                    foreach (string action in CameraSkatingController.Actions) {
                        Reset(); long hash=unchecked((long)CameraDronePoseController.Hash(action)); Q(animation+8,hash); Q(animation+0x5388,source);
                        complete(animation,source,hook,player); automatic(animation,source,cancelHook,player);
                        check(Marshal.ReadInt32((IntPtr)(animation+0x3468))==8 && R(animation+8)==hash
                            && R(animation+0x5388)==0
                            && Marshal.ReadInt32((IntPtr)(animation+0x52CC))==37 && Marshal.ReadInt32((IntPtr)(animation+0x52D4))==37,
                            action+" keeps both body channels after old-node resource unlink and automatic cleanup");
                        explicitExit(animation,source,cancelHook,player);
                        check(R(animation+8)==0 && Marshal.ReadInt32((IntPtr)(animation+0x52CC))==0 && Marshal.ReadInt32((IntPtr)(animation+0x52D4))==0,
                            action+" still permits an explicit native cancellation after completion protection");
                    }
                    var foreignCompletion=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)Code(Join(prefix,"48B9",source,"41FFD04883C4285F415E5B415D415C5EC3")));
                    Reset(); I(source+0x3468,8); n=R(counter); foreignCompletion(animation,source,hook,player);
                    check(Marshal.ReadInt32((IntPtr)(source+0x3468))==0 && Marshal.ReadInt32((IntPtr)(animation+0x3468))==8 && R(counter)==n,
                        "a foreign completion receiver retains its native mode clear and cannot alter the local actor");
                    var nativeMode=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)Code(Convert.FromHexString("899168340000B803000000C3")));
                    foreach (int mode in new[] { 1, 3, 7 }) {
                        Reset(); n=R(counter); automatic(animation,source,hook,player); nativeMode(animation,mode,0,0);
                        check(Marshal.ReadInt32((IntPtr)(animation+0x3468))==mode&&R(counter)==n+1,
                            "native mode "+mode+" remains available after completion protection");
                    }
                }
                if(site.Kind==CameraSkatingController.Kind.ModelHeight) {
                    void Height(float y=.35f, float ground=0, float rest=.75f) {
                        Reset(); Q(data+1216,source); I(data+1240,1);
                        I(data+1232,BitConverter.SingleToInt32Bits(rest)); I(data+1236,BitConverter.SingleToInt32Bits(1));
                        I(source+0xC8,BitConverter.SingleToInt32Bits(1)); I(source+4,BitConverter.SingleToInt32Bits(y));
                        I(source+0x154,BitConverter.SingleToInt32Bits(ground)); I(source+0x164,BitConverter.SingleToInt32Bits(1));
                        B(source+0xD30,0); B(source+0x1D0,0);
                        I(heightFrame+0x894,BitConverter.SingleToInt32Bits(y));
                    }
                    float HeightY() => BitConverter.Int32BitsToSingle(Marshal.ReadInt32((IntPtr)(heightFrame+0x894)));
                    foreach(string action in CameraSkatingController.Actions) {
                        Height(); Q(animation+8,unchecked((long)CameraDronePoseController.Hash(action)));
                        byte[] physical=Read(source,0x1000), graph=Read(animation,0x6000);
                        automatic(animation,source,hook,player);
                        check(Math.Abs(HeightY()-.75f)<.00001f, action+" removes measured skating compression from the private model origin");
                        check(Read(source,0x1000).SequenceEqual(physical) && Read(animation,0x6000).SequenceEqual(graph),
                            action+" keeps collision position, velocity and every full-body animation field unchanged");
                        I(heightFrame+0x894,BitConverter.SingleToInt32Bits(.35f)); automatic(animation,source,hook,player);
                        check(Math.Abs(HeightY()-.75f)<.00001f,"fresh native model copy prevents height correction accumulating across frames");
                    }
                    foreach(float ground in new[]{-10f,0f,20f}) {
                        Height(ground+.35f,ground,.75f); automatic(animation,source,hook,player);
                        check(Math.Abs(HeightY()-(ground+.75f))<.00001f,"model clearance follows the native terrain raycast at "+ground);
                    }
                    Height(.4761f,.1324f,.7195f);I(data+1240,0);automatic(animation,source,hook,player);
                    check(Math.Abs(HeightY()-.4761f)<.00001f,
                        "the recorded high-speed sample reproduces missing compensation before a rest reference is learned");
                    Height(.4761f,.1324f,.7195f);automatic(animation,source,hook,player);
                    check(Math.Abs(HeightY()-.8519f)<.00001f,
                        "the same measured high-speed compression is corrected once the current actor's rest reference is ready");
                    foreach(var guard in new (string Name,Action Change)[]{
                        ("disabled",()=>I(data,0)), ("unlearned rest clearance",()=>I(data+1240,0)),
                        ("different body",()=>Q(data+1216,animation)), ("changed scale",()=>I(source+0xC8,BitConverter.SingleToInt32Bits(2))),
                        ("native airborne flag",()=>B(source+0xD30,1)), ("native body state",()=>B(source+0x1D0,1)),
                        ("steep or missing normal",()=>I(source+0x164,0)), ("invalid terrain",()=>I(source+0x154,BitConverter.SingleToInt32Bits(float.NaN))),
                        ("unrelated emote",()=>Q(animation+8,1234)), ("flight animation mode",()=>I(animation+0x3468,1)),
                        ("expired heartbeat",()=>I(renderer+0x17C0,221)) }) {
                        Height(); guard.Change(); automatic(animation,source,hook,player);
                        check(Math.Abs(HeightY()-.35f)<.00001f,"model height leaves native origin for "+guard.Name);
                        I(data,1); I(renderer+0x17C0,101);
                    }
                    Height(1,0,.75f); automatic(animation,source,hook,player);
                    check(HeightY()==1,"model height never pulls an actor down toward terrain");
                    Height(-1,0,.75f); automatic(animation,source,hook,player);
                    check(HeightY()==-1,"model height rejects correction larger than the measured rest clearance");
                    long xmmHook=Code(CameraSkatingController.Build(site.Kind,data,module,Code(Convert.FromHexString("660F7EC0C3"))));
                    Height(); check(automatic(animation,source,xmmHook,player)==BitConverter.SingleToInt32Bits(.1f),"model height preserves the evaluator SSE input");
                    long rdxHook=Code(CameraSkatingController.Build(site.Kind,data,module,Code(Convert.FromHexString("4889D0C3"))));
                    Height(); check(automatic(animation,source,rdxHook,player)==BitConverter.SingleToInt32Bits(.1f),"model height preserves the evaluator RDX input");
                    long flagsHook=Code(CameraSkatingController.Build(site.Kind,data,module,Code(Convert.FromHexString("9C58C3"))));
                    Height(); long protectedFlags=automatic(animation,source,flagsHook,player)&0x8D5;
                    Height(); I(data,0); long nativeFlags=automatic(animation,source,flagsHook,player)&0x8D5; I(data,1);
                    check(protectedFlags==nativeFlags,"private model correction preserves the native arithmetic flags");
                    Height(); I(data+1240,0);
                    int headingIndex = Array.FindIndex(CameraSkatingController.Sites, s => s.Rva == CameraSkatingController.HeadingSite);
                    long headingHook = Code(CameraSkatingController.Build(site.Kind, data, module,
                        Code(Convert.FromHexString("B803000000C3")), headingIndex));
                    check(CameraSkatingController.Sites.Length * CameraSkatingController.SlotBytes <= CameraSkatingController.CodeBytes,
                        "the optional heading hook fits without changing the proven skating hooks or overlapping data");
                    float F(long address) => BitConverter.Int32BitsToSingle(Marshal.ReadInt32((IntPtr)address));
                    void Basis(float yaw, float tilt = .2f, float scale = 1.3f) {
                        float sy = MathF.Sin(yaw), cy = MathF.Cos(yaw), st = MathF.Sin(tilt), ct = MathF.Cos(tilt);
                        float[] matrix = { cy*scale,0,-sy*scale,0, sy*st,ct,cy*st,0, sy*ct,-st,cy*ct,0, 12,34,56,1 };
                        for(int i=0;i<matrix.Length;i++) I(animation+0x80+4*i,BitConverter.SingleToInt32Bits(matrix[i]));
                    }
                    void Heading(float yaw=.6f) {
                        Height(); I(data+CameraSkatingController.HeadingEnabled,1); I(data+CameraSkatingController.HeadingReady,0);
                        Basis(yaw); automatic(animation,source,headingHook,player);
                    }
                    Heading();
                    check(IReadHeading(CameraSkatingController.HeadingReady)==1 && Math.Abs(F(data+CameraSkatingController.HeadingX)-MathF.Sin(.6f))<.00001f
                        &&Math.Abs(F(data+CameraSkatingController.HeadingZ)-MathF.Cos(.6f))<.00001f,
                        "heading captures the actual rendered character facing on the first active backhand frame");
                    foreach(string action in CameraSkatingController.Actions) {
                        foreach(float yaw in new[]{-3.1f,-1.7f,0f,1.7f,3.1f}) {
                            Reset();Q(data+1216,source);Q(animation+8,unchecked((long)CameraDronePoseController.Hash(action)));
                            Basis(yaw);byte[] physicsBefore=Read(source,0x1000), avatarBefore=Read(avatar,0xC000), graphBefore=Read(animation,0x6000);
                            automatic(animation,source,headingHook,player);
                            check(Math.Abs(F(animation+0xA0)-MathF.Sin(.6f)*MathF.Cos(.2f))<.00001f
                                && Math.Abs(F(animation+0xA8)-MathF.Cos(.6f)*MathF.Cos(.2f))<.00001f,
                                action+" retains the locked facing while native steering turns through "+yaw);
                            byte[] graphAfter=Read(animation,0x6000);
                            check(Read(source,0x1000).SequenceEqual(physicsBefore) && Read(avatar,0xC000).SequenceEqual(avatarBefore)
                                && graphAfter.Take(0x80).SequenceEqual(graphBefore.Take(0x80))
                                && graphAfter.Skip(0xB0).SequenceEqual(graphBefore.Skip(0xB0)),
                                "heading changes only the rendered basis, preserving translation, animation, velocity and collision steering");
                            check(Math.Abs(F(animation+0x80)-MathF.Cos(.6f)*1.3f)<.00001f
                                &&Math.Abs(F(animation+0x88)+MathF.Sin(.6f)*1.3f)<.00001f
                                && F(animation+0xA4)==-MathF.Sin(.2f),
                                "heading preserves native scale and vertical tilt without changing foot animation");
                        }
                    }
                    foreach(var guard in new (string Name,Action Change)[]{
                        ("heading off",()=>I(data+CameraSkatingController.HeadingEnabled,0)),("skating off",()=>I(data,0)),
                        ("stale heartbeat",()=>I(renderer+0x17C0,221)),("remote avatar",()=>B(player+0xB930,0)),
                        ("different owner",()=>Q(animation+0x53F8,player+8)),("different body",()=>Q(data+1216,source+8)),
                        ("airborne",()=>B(source+0xD30,1)),("body state",()=>B(source+0x1D0,1)),
                        ("invalid normal",()=>I(source+0x164,BitConverter.SingleToInt32Bits(float.NaN))),
                        ("other action",()=>Q(animation+8,1234)),("flight mode",()=>I(animation+0x3468,1)),
                        ("invalid matrix",()=>I(animation+0x90,BitConverter.SingleToInt32Bits(float.NaN))),
                        ("zero horizontal heading",()=>{I(animation+0xA0,0);I(animation+0xA8,0);})}) {
                        Heading(); I(data+CameraSkatingController.HeadingReady,0);Basis(1.5f);guard.Change();byte[] basisBefore=Read(animation+0x80,64);
                        automatic(animation,source,headingHook,player);
                        check(Read(animation+0x80,64).SequenceEqual(basisBefore)&&IReadHeading(CameraSkatingController.HeadingReady)==0,
                            "heading leaves the complete native model unchanged for "+guard.Name);
                        I(data,1);I(renderer+0x17C0,101);B(player+0xB930,1);Q(animation+0x53F8,player);
                    }
                    Heading(-1.2f);
                    check(Math.Abs(F(data+CameraSkatingController.HeadingX)-MathF.Sin(-1.2f))<.00001f,
                        "turning heading off and on captures a new direction instead of reusing an old facing");
                    long headingXmmHook=Code(CameraSkatingController.Build(site.Kind,data,module,Code(Convert.FromHexString("660F7EC0C3")),headingIndex));
                    Heading();Basis(2f);
                    check(automatic(animation,source,headingXmmHook,player)==BitConverter.SingleToInt32Bits(.1f),
                        "model heading preserves the native evaluator SSE inputs");
                    check(IReadHeading(CameraSkatingController.HeadingFrame)==101,"heading confirmation records an actual native render frame");
                    byte[] postureCode = CameraSkatingController.Build(site.Kind,data,module,
                        Code(Convert.FromHexString("B803000000C3")),headingIndex);
                    check(postureCode.Length <= CameraSkatingController.SlotBytes,
                        "combined heading and upright machine code fits the allocated executable slot: " + postureCode.Length);
                    void Tilted(float yaw, float pitch=.32f, float roll=-.45f, float sx=.7f, float sy=1.2f, float sz=1.9f) {
                        var rotation=System.Numerics.Quaternion.CreateFromYawPitchRoll(yaw,pitch,roll);
                        var columns=new[]{System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitX,rotation)*sx,
                            System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitY,rotation)*sy,
                            System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitZ,rotation)*sz};
                        for(int column=0;column<3;column++) {
                            var v=columns[column]; int offset=0x80+16*column;
                            I(animation+offset,BitConverter.SingleToInt32Bits(v.X));
                            I(animation+offset+4,BitConverter.SingleToInt32Bits(v.Y));
                            I(animation+offset+8,BitConverter.SingleToInt32Bits(v.Z));
                            I(animation+offset+12,BitConverter.SingleToInt32Bits(.125f*(column+1)));
                        }
                    }
                    float Length(int offset) => MathF.Sqrt(F(animation+offset)*F(animation+offset)
                        +F(animation+offset+4)*F(animation+offset+4)+F(animation+offset+8)*F(animation+offset+8));
                    void UprightStart() {
                        Height(); I(renderer+0x17C0,101); I(data,1); B(player+0xB930,1);Q(animation+0x53F8,player);
                        I(data+CameraSkatingController.HeadingEnabled,0); I(data+CameraSkatingController.HeadingReady,0);
                        I(data+CameraSkatingController.UprightEnabled,1);I(data+CameraSkatingController.UprightApplied,0);
                    }
                    foreach(string action in CameraSkatingController.Actions)
                        foreach(float yaw in new[]{-3.1f,-1.7f,0f,1.7f,3.1f})
                            foreach(float mirror in new[]{1f,-1f}) {
                                UprightStart(); Q(animation+8,unchecked((long)CameraDronePoseController.Hash(action)));
                                Tilted(yaw, .32f, -.45f, mirror*.7f);
                                float forwardX=F(animation+0xA0),forwardZ=F(animation+0xA8);
                                float horizontal=MathF.Sqrt(forwardX*forwardX+forwardZ*forwardZ);
                                byte[] actorBefore=Read(avatar,0xC000),physicalBefore=Read(source,0x1000),graphBefore=Read(animation,0x6000);
                                automatic(animation,source,headingHook,player);
                                check(F(animation+0x84)==0 && F(animation+0x90)==0 && F(animation+0x98)==0
                                    && F(animation+0xA4)==0 && Math.Abs(F(animation+0x94)-1.2f)<.00001f,
                                    action+" stays upright during curved skating at "+yaw+" mirrored "+mirror);
                                check(Math.Abs(F(animation+0xA0)/Length(0xA0)-forwardX/horizontal)<.00001f
                                    &&Math.Abs(F(animation+0xA8)/Length(0xA0)-forwardZ/horizontal)<.00001f
                                    &&IReadHeading(CameraSkatingController.HeadingReady)==0,
                                    "upright without heading lock follows each fresh native turn");
                                check(Math.Abs(Length(0x80)-.7f)<.00001f &&Math.Abs(Length(0x90)-1.2f)<.00001f
                                    &&Math.Abs(Length(0xA0)-1.9f)<.00001f
                                    && Math.Sign(F(animation+0x80)*F(animation+0xA8)-F(animation+0x88)*F(animation+0xA0))==Math.Sign(mirror),
                                    "upright retains nonuniform model scale and mirrored handedness");
                                byte[] graphAfter=Read(animation,0x6000);
                                check(Read(avatar,0xC000).SequenceEqual(actorBefore)&&Read(source,0x1000).SequenceEqual(physicalBefore)
                                    &&graphBefore.Take(0x80).SequenceEqual(graphAfter.Take(0x80))
                                    &&graphBefore.Skip(0xB0).SequenceEqual(graphAfter.Skip(0xB0))
                                    &&Enumerable.Range(0,3).All(i=>F(animation+0x8C+16*i)==.125f*(i+1)),
                                    "upright preserves translation, W lanes, skeleton, full animation, velocity, inertia and collision");
                                check(IReadHeading(CameraSkatingController.UprightApplied)==1
                                    &&IReadHeading(CameraSkatingController.UprightFrame)==101,"upright status confirms an executed valid model frame");
                            }
                    UprightStart();I(data+CameraSkatingController.HeadingEnabled,1);Tilted(.6f);
                    automatic(animation,source,headingHook,player);
                    foreach(float yaw in new[]{-2.8f,0f,1.7f}) {
                        Tilted(yaw);automatic(animation,source,headingHook,player);
                        check(Math.Abs(F(animation+0xA0)/1.9f-MathF.Sin(.6f))<.00001f
                            &&Math.Abs(F(animation+0xA8)/1.9f-MathF.Cos(.6f))<.00001f &&F(animation+0xA4)==0
                            &&F(animation+0x90)==0&&F(animation+0x98)==0,"upright combines with heading lock while preserving the captured facing");
                    }
                    I(data+CameraSkatingController.UprightEnabled,0);Tilted(2f);automatic(animation,source,headingHook,player);
                    check(Math.Abs(F(animation+0xA4)+MathF.Sin(.32f)*1.9f)<.00001f,
                        "disabling upright restores fresh native lean while heading remains active");
                    I(data+CameraSkatingController.HeadingEnabled,0);I(data+CameraSkatingController.UprightEnabled,1);Tilted(-1.2f);
                    automatic(animation,source,headingHook,player);
                    check(Math.Abs(F(animation+0xA0)/1.9f-MathF.Sin(-1.2f))<.00001f &&F(animation+0xA4)==0,
                        "disabling heading preserves upright and immediately allows native yaw changes");
                    foreach(var guard in new (string Name,Action Change)[]{
                        ("both options off",()=>I(data+CameraSkatingController.UprightEnabled,0)),("skating off",()=>I(data,0)),
                        ("stale heartbeat",()=>I(renderer+0x17C0,221)),("remote receiver",()=>B(player+0xB930,0)),
                        ("wrong owner",()=>Q(animation+0x53F8,player+8)),("body changed",()=>Q(data+1216,source+8)),
                        ("airborne",()=>B(source+0xD30,1)),("non-ground state",()=>B(source+0x1D0,1)),
                        ("invalid ground",()=>I(source+0x164,BitConverter.SingleToInt32Bits(float.NaN))),
                        ("other emote",()=>Q(animation+8,1234)),("flight mode",()=>I(animation+0x3468,1)),
                        ("NaN matrix",()=>I(animation+0x90,BitConverter.SingleToInt32Bits(float.NaN))),
                        ("infinite matrix",()=>I(animation+0x84,BitConverter.SingleToInt32Bits(float.PositiveInfinity))),
                        ("overflow norm",()=>I(animation+0x84,BitConverter.SingleToInt32Bits(float.MaxValue))),
                        ("collapsed column",()=>{I(animation+0x90,0);I(animation+0x94,0);I(animation+0x98,0);}),
                        ("vertical forward",()=>{I(animation+0xA0,0);I(animation+0xA8,0);}),
                        ("singular basis",()=>{for(int i=0;i<3;i++)I(animation+0x90+4*i,IReadHeadingFromAnimation(0x80+4*i));})}) {
                        UprightStart();Tilted(1.5f);guard.Change();byte[] matrixBefore=Read(animation+0x80,64);
                        automatic(animation,source,headingHook,player);
                        check(Read(animation+0x80,64).SequenceEqual(matrixBefore)
                            &&IReadHeading(CameraSkatingController.UprightApplied)==0,"upright leaves the entire native matrix intact for "+guard.Name);
                    }
                    int IReadHeadingFromAnimation(int offset) => Marshal.ReadInt32((IntPtr)(animation+offset));
                    UprightStart();Tilted(1f);
                    check(automatic(animation,source,headingXmmHook,player)==BitConverter.SingleToInt32Bits(.1f),
                        "upright restores native SSE arguments after a successful correction");
                    long sseInput=Alloc(),sseOutput=Alloc();
                    byte[] sseBytes=Enumerable.Range(0,128).Select(i=>(byte)(i*17+3)).ToArray();
                    Marshal.Copy(sseBytes,0,(IntPtr)sseInput,128);
                    byte[] savedPrefix=prefix;string savedCleanup=callerCleanup;
                    prefix=Join(prefix,"4883EC200F1134240F117C241048B8",sseInput);
                    for(int i=0;i<8;i++) prefix=Join(prefix,new byte[]{0x0F,0x10,(byte)(0x40+i*8),(byte)(16*i)});
                    callerCleanup="0F1034240F107C24104883C4205D";
                    byte[] storeSse=Join("48B8",sseOutput);
                    for(int i=0;i<8;i++)storeSse=Join(storeSse,new byte[]{0x0F,0x11,(byte)(0x40+i*8),(byte)(16*i)});
                    long allSseHook=Code(CameraSkatingController.Build(site.Kind,data,module,Code(Join(storeSse,"B803000000C3")),headingIndex));
                    var sseCaller=Caller(0xCA4900);
                    foreach(bool invalid in new[]{false,true}) {
                        UprightStart();Tilted(1f);if(invalid)I(animation+0x94,BitConverter.SingleToInt32Bits(float.NaN));
                        sseCaller(animation,source,allSseHook,player);
                        check(Read(sseOutput,128).SequenceEqual(sseBytes),
                            "upright preserves every 128-bit SSE lane including nonvolatile registers on "+(invalid?"invalid":"valid")+" frames");
                    }
                    prefix=savedPrefix;callerCleanup=savedCleanup;
                    UprightStart();Tilted(1f);I(data+CameraSkatingController.UprightEnabled,0);
                    long postureFlagsHook=Code(CameraSkatingController.Build(site.Kind,data,module,Code(Convert.FromHexString("9C58C3")),headingIndex));
                    long nativePostureFlags=automatic(animation,source,postureFlagsHook,player)&0x8D5;
                    I(data+CameraSkatingController.UprightEnabled,1);Tilted(1f);
                    check((automatic(animation,source,postureFlagsHook,player)&0x8D5)==nativePostureFlags,
                        "upright preserves native arithmetic flags through the original matrix continuation");
                    I(data+CameraSkatingController.UprightEnabled,0);I(data+CameraSkatingController.UprightApplied,0);
                    I(data+CameraSkatingController.HeadingEnabled,0);I(data+CameraSkatingController.HeadingReady,0);I(data+1240,0);
                    int IReadHeading(int offset) => Marshal.ReadInt32((IntPtr)(data+offset));
                }
                if (site.Kind == CameraSkatingController.Kind.AnimationMotion) {
                    // Reproduce a nonzero native projected response. The
                    // protected caller must use real horizontal velocity,
                    // while a disabled/invalid hook keeps the native result.
                    Code(Join("48B8",data+880,"48FF00C7020000A040C7420400000000C74208000000C0C7420C000000004889D0C3"),module+CameraSkatingController.MotionVector);
                    void Motion(float x=0,float z=0) {
                        Reset();I(source+0x140,BitConverter.SingleToInt32Bits(x));I(source+0x148,BitConverter.SingleToInt32Bits(z));
                        I(source+0x144,BitConverter.SingleToInt32Bits(2));I(source+0x14C,BitConverter.SingleToInt32Bits(float.NaN));
                        I(source+0x190,BitConverter.SingleToInt32Bits(4.883264f));
                    }
                    float V(int offset) => BitConverter.Int32BitsToSingle(Marshal.ReadInt32((IntPtr)(velocityOutput+offset)));
                    foreach(string action in CameraSkatingController.Actions) {
                        Motion();Q(animation+8,unchecked((long)CameraDronePoseController.Hash(action)));
                        byte[] physical=Read(source,0x1000),graph=Read(animation,0x6000);long nativeCalls=R(data+880);
                        check(automatic(animation,source,hook,player)==velocityOutput&&V(0)==0&&V(4)==0&&V(8)==0&&V(12)==0,
                            action+" supplies a stopped horizontal vector to the native emote task");
                        check(Read(source,0x1000).SequenceEqual(physical)&&Read(animation,0x6000).SequenceEqual(graph)&&R(data+880)==nativeCalls,
                            action+" changes only the caller's stack vector and retains all graph handles, playback parameters and physics");
                    }
                    foreach(var (x,z) in new[]{(8f,0f),(0f,8f),(-8f,0f),(0f,-8f),(.1f,.1f)}) {
                        Motion(x,z);automatic(animation,source,hook,player);
                        check(V(0)==x&&V(4)==0&&V(8)==z&&V(12)==0,"animation speed follows real X/Z coasting velocity: "+x+", "+z);
                    }
                    Motion();I(source+0x190,BitConverter.SingleToInt32Bits(float.NaN));automatic(animation,source,hook,player);
                    check(V(0)==0&&V(8)==0,"unrelated data at +190 cannot be mistaken for Z velocity");
                    foreach(var guard in new (string Name,Action Change)[]{
                        ("disabled",()=>I(data,0)),("expired heartbeat",()=>I(renderer+0x17C0,221)),
                        ("foreign body",()=>Q(data+1216,animation)),("airborne",()=>B(source+0xD30,1)),
                        ("body state",()=>B(source+0x1D0,1)),("invalid normal",()=>I(source+0x164,BitConverter.SingleToInt32Bits(float.NaN))),
                        ("negative normal",()=>I(source+0x164,BitConverter.SingleToInt32Bits(-1))),
                        ("invalid X",()=>I(source+0x140,BitConverter.SingleToInt32Bits(float.NaN))),
                        ("infinite Z",()=>I(source+0x148,BitConverter.SingleToInt32Bits(float.PositiveInfinity))),
                        ("flight mode",()=>I(animation+0x3468,1)),("different action",()=>Q(animation+8,1234))}) {
                        Motion();guard.Change();long nativeCalls=R(data+880);automatic(animation,source,hook,player);
                        check(R(data+880)==nativeCalls+1&&V(0)==5&&V(8)==-2,"animation speed retains the native reader for "+guard.Name);
                        I(data,1);I(renderer+0x17C0,101);
                    }
                    // Execute real CALL-site patching and the following native
                    // zero/nonzero decision, not just trampoline hit counts.
                    byte[] speedBranch=Convert.FromHexString("F30F1002F30F59C0F30F104A08F30F59C9F30F58C10F57C90F2EC10F97C00FB6C0C3");
                    for(int index=0;index<CameraSkatingController.Sites.Length;index++) {
                        var speedSite=CameraSkatingController.Sites[index];if(speedSite.Kind!=site.Kind)continue;
                        long continuationAt=Code(speedBranch,module+speedSite.Rva+speedSite.Original.Length);
                        long perSite=Code(CameraSkatingController.Build(site.Kind,data,module,continuationAt,index),module+0x3000000+index*0x1000);
                        byte[] call=CameraAspectHookCode.Jump(module+speedSite.Rva,perSite,speedSite.Original.Length);call[0]=0xE8;Code(call,module+speedSite.Rva);
                        Motion();check(automatic(animation,source,module+speedSite.Rva,player)==0,"native emote speed site "+speedSite.Rva.ToString("X")+" sees a complete stop");
                        Motion(0,8);check(automatic(animation,source,module+speedSite.Rva,player)==1,"native emote speed site resumes during Z-axis coasting");
                        Motion();I(data,0);check(automatic(animation,source,module+speedSite.Rva,player)==1,"disabled speed site reproduces the nonzero projected-response decision");I(data,1);
                    }
                    check(CameraSkatingController.Sites.All(s=>s.Rva!=0x1AD96B0),"native idle transitions never replace evaluator entry or dispatch graphs from inside skeleton evaluation");
                    Code(Join("48B8",data+880,"48FF00B803000000C3"),module+CameraSkatingController.MotionVector);
                }
                if (site.Kind == CameraSkatingController.Kind.Release) {
                    Native("explicit cancellation after the activation frame",()=>I(data+CameraSkatingController.ActivationFrameOffset,98),()=>Reset());
                    Native("already consumed activation release",()=>I(data+CameraSkatingController.ActivationReleaseOffset,0),()=>Reset());
                    Reset();n=R(counter);automatic(animation,source,hook,player);automatic(animation,source,hook,player);
                    check(R(counter)==n+1,"only one immediate release is ignored; another cancellation remains native");
                }
                if (site.Kind == CameraSkatingController.Kind.Cancel) {
                    Reset(); n = R(counter); check(explicitExit(animation, source, hook, player) == 3 && R(counter) == n, "native action-menu cancellation is never blocked");
                    Reset();
                    release(animation, source, hook, player); stop(animation, source, hook, player);
                    check(R(counter) == n + 2, "only known movement cancellation callers preserve the action");
                }
            }
            check(CameraSkatingController.Sites.Single(s=>s.Kind==CameraSkatingController.Kind.Release).Rva==0xCA44FE,
                "activation release is intercepted before its exit command is dispatched");
            check(CameraSkatingController.MovementCommands.Contains(0xA5E4C2),
                "the observed skating anticipation replacement has a guarded call site");
            check(CameraSkatingController.Sites.All(s => s.Rva != CameraDronePoseController.CommandSite && s.Rva != CameraDronePoseController.TickSite),
                "full-body skating shares no hook ownership with drone pose repair");
            check(CameraSkatingController.Sites.Length*CameraSkatingController.SlotBytes<=CameraSkatingController.CodeBytes
                &&128+Enum.GetValues<CameraSkatingController.Kind>().Length*80<=CameraSkatingController.MetadataOffset
                &&CameraSkatingController.MetadataOffset+16<=CameraSkatingController.CancellationOffset
                &&CameraSkatingController.CancellationOffset+24<=CameraSkatingController.SiteCountersOffset
                &&CameraSkatingController.SiteCountersOffset+CameraSkatingController.Sites.Length*8<=1200&&1248<=4096,
                "per-site trampolines and physics guard diagnostics occupy separate bounded storage");
        } finally { foreach (var p in blocks) VirtualFree(p, 0, 0x8000); }
    }
}

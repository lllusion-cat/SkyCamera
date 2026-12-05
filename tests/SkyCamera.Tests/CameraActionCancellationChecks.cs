using System.Runtime.InteropServices;
using InfiniteEnergy.Camera;

internal static class CameraActionCancellationChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long Invoke(long receiver,long a,long b,long d);
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr p,nuint n,uint type,uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(IntPtr p,nuint n,uint protection,out uint old);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(IntPtr p,nuint n,uint type);
    internal static void Run(Action<bool,string> check)
    {
        var blocks=new List<IntPtr>();
        long Alloc(int n=4096){var p=VirtualAlloc(IntPtr.Zero,(nuint)n,0x3000,4);if(p==IntPtr.Zero)throw new Exception("action alloc");blocks.Add(p);return p.ToInt64();}
        void Q(long p,long v)=>Marshal.WriteInt64((IntPtr)p,v);
        void I(long p,int v)=>Marshal.WriteInt32((IntPtr)p,v);
        void B(long p,byte v)=>Marshal.WriteByte((IntPtr)p,v);
        long R(long p)=>Marshal.ReadInt64((IntPtr)p);
        byte[] Read(long p,int n){var b=new byte[n];Marshal.Copy((IntPtr)p,b,0,n);return b;}
        byte[] Join(params object[] parts){var b=new List<byte>();foreach(var p in parts)b.AddRange(p is string s?Convert.FromHexString(s):p is long l?BitConverter.GetBytes(l):(byte[])p);return b.ToArray();}
        long Code(byte[] b,long p=0){if(p==0)p=Alloc();Marshal.Copy(b,0,(IntPtr)p,b.Length);if(!VirtualProtect((IntPtr)p,(nuint)b.Length,0x20,out _))throw new Exception("action executable");return p;}
        try
        {
            long module=Alloc(0x4800000),data=Alloc(8192),context=Alloc(),avatar=Alloc(0xC000),player=avatar+0x30,
                animation=Alloc(0x6000),renderer=Alloc(0x2000),counts=Alloc();
            Q(module+0x4728460,context);Q(context,module+0x2437900);Q(context+0x330,avatar);Q(context+0x1C0,renderer);
            Q(player,module+0x2495CC0);B(player+0xB930,1);
            long component=player+0x40+(((uint)(player+0x40)>>9)&0x18);Q(component,animation);Q(animation+0x53F8,player);
            I(data,1);I(data+4,100);Q(data+8,context);Q(data+16,player);Q(data+24,renderer);I(renderer+0x17C0,101);
            Q(animation+8,1234);I(animation+4,123);I(animation+0x3468,7);Q(animation+0x44,0x33445566);
            I(animation+0x5328,0x3F400000);I(animation+0x52CC,91);I(animation+0x52D4,92);I(animation+0x1B04,93);I(animation+0x1798,94);
            long native=Code(Join("4881C4580900005B5F5E5D49BA",counts,"49FF02498952084D8942104D894A18B87B000000C3"));
            byte[] code=CameraActionCancellationObservation.Build(data,module,native);
            var invoke=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)Code(code));
            byte[] before=Read(animation,0x6000),body=Read(avatar,0xC000);
            check(invoke(animation,12,13,14)==123&&R(counts)==1&&R(counts+8)==12&&R(counts+16)==13&&R(counts+24)==14,
                "action observation retains the native call, return value and every argument");
            int entry=CameraActionCancellationObservation.HeaderBytes+CameraActionCancellationObservation.EntryBytes;
            byte[] row=Read(data+entry,64);
            check(BitConverter.ToUInt32(row)==1&&BitConverter.ToUInt64(row,16)==1234&&BitConverter.ToInt32(row,24)==7
                &&BitConverter.ToUInt32(row,28)==123&&BitConverter.ToUInt64(row,32)==0x33445566
                &&BitConverter.ToSingle(row,40)==.75f&&BitConverter.ToInt32(row,44)==91&&BitConverter.ToInt32(row,48)==92
                &&BitConverter.ToInt32(row,52)==93&&BitConverter.ToInt32(row,56)==100&&BitConverter.ToInt32(row,60)==94,
                "cancellation trace publishes a complete local animation snapshot without changing channels");
            check(BitConverter.ToInt64(row,8)!=0&&Read(animation,0x6000).SequenceEqual(before)&&Read(avatar,0xC000).SequenceEqual(body),
                "diagnostic records the native return address and never edits local movement or animation");
            void Native(string name,Action change,Action restore)
            {
                change();long n=R(counts);int ticket=Marshal.ReadInt32((IntPtr)(data+32));invoke(animation,12,13,14);
                check(R(counts)==n+1&&Marshal.ReadInt32((IntPtr)(data+32))==ticket,name+" keeps native cancellation and produces no local record");restore();
            }
            Native("disabled observation",()=>I(data,0),()=>I(data,1));
            Native("expired heartbeat",()=>I(renderer+0x17C0,221),()=>I(renderer+0x17C0,101));
            Native("context replacement",()=>Q(module+0x4728460,context+8),()=>Q(module+0x4728460,context));
            Native("context type mismatch",()=>Q(context,module+1),()=>Q(context,module+0x2437900));
            Native("player replacement",()=>Q(context+0x330,avatar+8),()=>Q(context+0x330,avatar));
            Native("player type mismatch",()=>Q(player,module+1),()=>Q(player,module+0x2495CC0));
            Native("remote avatar",()=>B(player+0xB930,0),()=>B(player+0xB930,1));
            Native("renderer replacement",()=>Q(context+0x1C0,renderer+8),()=>Q(context+0x1C0,renderer));
            Native("missing animation",()=>Q(component,0),()=>Q(component,animation));
            Native("animation owner mismatch",()=>Q(animation+0x53F8,player+8),()=>Q(animation+0x53F8,player));
            int old=Marshal.ReadInt32((IntPtr)(data+32));invoke(animation+8,1,2,3);
            check(Marshal.ReadInt32((IntPtr)(data+32))==old,"another animation receiver is ignored");
            I(data+4,unchecked((int)0xfffffff0));I(renderer+0x17C0,5);invoke(animation,1,2,3);
            check(Marshal.ReadInt32((IntPtr)(data+32))==old+1,"action observation handles native frame counter wraparound");
            for(int n=0;n<100;n++)invoke(animation,1,2,3);
            check(code.Length<=1024&&CameraActionCancellationObservation.HeaderBytes+CameraActionCancellationObservation.Entries*CameraActionCancellationObservation.EntryBytes<=8192,
                "bounded action ring rolls over without growing game allocations");
            I(data+4,100);I(renderer+0x17C0,101);Q(data+104,1099511628211L);
            long command=Alloc();var commandBytes=System.Text.Encoding.ASCII.GetBytes("MoveSlowWalkEmote_1\0");Marshal.Copy(commandBytes,0,(IntPtr)command,commandBytes.Length);
            for(int kind=1;kind<=2;kind++) {
                string unwind=kind==1?"415E415F5D":"5D";
                long next=Code(Join(unwind,"49BA",counts,"49FF02498952084D8942104D894A18B87B000000C3"));
                byte[] trace=CameraActionCancellationObservation.Build(data,module,next,kind,CameraActionCancellationObservation.Sites[kind].Original);
                var observe=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)Code(trace));
                long argument=kind==1?command:8;
                check(observe(animation,argument,13,14)==123&&R(counts+8)==argument&&R(counts+16)==13&&R(counts+24)==14,
                    $"transition trace {kind} preserves every original argument and native result");
                int ticket=Marshal.ReadInt32((IntPtr)(data+32));
                byte[] snapshot=Read(data+CameraActionCancellationObservation.HeaderBytes+(ticket&(CameraActionCancellationObservation.Entries-1))*CameraActionCancellationObservation.EntryBytes,CameraActionCancellationObservation.EntryBytes);
                check(BitConverter.ToInt32(snapshot)==ticket&&BitConverter.ToInt32(snapshot,64)==kind&&BitConverter.ToInt64(snapshot,72)==argument,
                    $"transition trace {kind} publishes its kind and incoming request with the original ticket");
                check(BitConverter.ToUInt64(snapshot,88)==(kind==1?CameraDronePoseController.Hash("MoveSlowWalkEmote_1"):0UL),
                    $"transition trace {kind} hashes incoming names while their native storage is alive");
                check(trace.Length<=1024&&Read(animation,0x6000).SequenceEqual(before)&&Read(avatar,0xC000).SequenceEqual(body),
                    $"transition trace {kind} is bounded and leaves both animation channels and movement unchanged");
            }
            I(animation+0x3468,8); Q(animation+8,unchecked((long)CameraDronePoseController.Hash("MoveSlowWalkEmote_1")));
            byte[] beforeReset=Read(animation,0x6000); byte[] expectedReset=(byte[])beforeReset.Clone(); Array.Clear(expectedReset,0x3468,4);
            long resetContinuation=Code(Convert.FromHexString("B87B000000C3"));
            byte[] resetCode=CameraActionCancellationObservation.Build(data,module,resetContinuation,3,CameraActionCancellationObservation.Sites[3].Original);
            var reset=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)Code(resetCode));
            check(reset(animation,12,13,14)==123 && Read(animation,0x6000).SequenceEqual(expectedReset) && Read(avatar,0xC000).SequenceEqual(body),
                "completion observation executes the original mode clear without changing either body channel or movement");
            int resetTicket=Marshal.ReadInt32((IntPtr)(data+32));
            byte[] resetRow=Read(data+CameraActionCancellationObservation.HeaderBytes+(resetTicket&(CameraActionCancellationObservation.Entries-1))*CameraActionCancellationObservation.EntryBytes,CameraActionCancellationObservation.EntryBytes);
            check(BitConverter.ToInt32(resetRow,64)==3 && BitConverter.ToInt64(resetRow,8)==module+CameraActionCancellationObservation.CompletionModeReset
                && BitConverter.ToInt32(resetRow,24)==8 && BitConverter.ToInt64(resetRow,72)==0
                && BitConverter.ToUInt64(resetRow,16)==CameraDronePoseController.Hash("MoveSlowWalkEmote_1"),
                "completion observation records the direct writer and full-body hash before native mode zero is stored");
            check(resetCode.Length<=1024 && CameraActionCancellationObservation.Sites.Length*1024<=4096,
                "all transition observers fit the existing executable page");
            check(CameraActionCancellationObservation.Sites.Select(s=>s.Rva).Distinct().Count()==4
                &&CameraActionCancellationObservation.Sites.All(s=>s.Rva!=CameraDronePoseController.TickSite),
                "explicit diagnostic validates four distinct sites and never patches the drone tick");
            long task=Alloc(0x1000); Q(task+0x5F0,player); I(task+0x5F8,93); B(task+0x5FC,1);
            B(task+0x608,1); I(task+0x60C,BitConverter.SingleToInt32Bits(.25f));
            I(task+0x604,BitConverter.SingleToInt32Bits(.1f)); B(task+0x24,2);
            byte[] taskBefore=Read(task,0x1000), graphBefore=Read(animation,0x6000);
            long decisionNext=Code(Convert.FromHexString("0F94C00FB6C0C3"));
            Code(Convert.FromHexString("80492404B87B000000C3"),module+0x15FF190);
            for(int kind=4;kind<=6;kind++) {
                byte[] taskCode=CameraActionCancellationObservation.Build(data,module,decisionNext,kind,CameraActionCancellationObservation.TaskSites[kind-4].Original);
                long taskHook=Code(taskCode);
                var taskCall=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)Code(Join(
                    "564155415641574883EC284889CE4189D64489C041BD0100000041BF0300000049BB",taskHook,
                    "41FFD34883C428415F415E415D5EC3")));
                foreach(int valid in new[]{0,1})foreach(int condition in new[]{0,1}) {
                    B(task+0x24,2); long result=taskCall(task,condition,valid,0);
                    int ticket=Marshal.ReadInt32((IntPtr)(data+32));
                    byte[] snapshot=Read(data+CameraActionCancellationObservation.HeaderBytes+(ticket&31)*128,128);
                    check(BitConverter.ToInt32(snapshot,64)==kind && BitConverter.ToInt64(snapshot,72)==task
                        &&BitConverter.ToUInt64(snapshot,88)==93 && BitConverter.ToInt32(snapshot,96)==condition
                        &&BitConverter.ToInt32(snapshot,100)==valid && BitConverter.ToInt32(snapshot,104)==3
                        &&BitConverter.ToSingle(snapshot,108)==.25f && BitConverter.ToInt32(snapshot,112)==1
                        &&BitConverter.ToInt32(snapshot,116)==1 && BitConverter.ToInt32(snapshot,120)==2
                        &&BitConverter.ToSingle(snapshot,124)==.1f,
                        $"task trace {kind} records the original node result, cancellation precondition and task bookkeeping");
                    check(kind==4 ? result==(condition==0&&valid==1?1:0) : result==123&&Marshal.ReadByte((IntPtr)(task+0x24))==6,
                        $"task trace {kind} preserves native decision flags or the native termination call");
                }
                B(task+0x24,2);
                check(taskCode.Length<=1024 && Read(task,0x1000).SequenceEqual(taskBefore)
                    &&Read(animation,0x6000).SequenceEqual(graphBefore)&&Read(avatar,0xC000).SequenceEqual(body),
                    $"task trace {kind} never changes movement, graph or task state beyond native dispatch");
                foreach(var guard in new (Action Change,Action Restore)[]{
                    (()=>I(data,0),()=>I(data,1)), (()=>I(renderer+0x17C0,221),()=>I(renderer+0x17C0,101)),
                    (()=>Q(task+0x5F0,player+8),()=>Q(task+0x5F0,player)),
                    (()=>Q(animation+0x53F8,player+8),()=>Q(animation+0x53F8,player))}) {
                    int ticket=Marshal.ReadInt32((IntPtr)(data+32));guard.Change();long result=taskCall(task,0,1,0);guard.Restore();
                    check(Marshal.ReadInt32((IntPtr)(data+32))==ticket&&result==(kind==4?1:123),
                        $"task trace {kind} restores the original receiver and decision on disabled or invalid identity");
                }
            }
        }
        finally{foreach(var p in blocks)VirtualFree(p,0,0x8000);}
    }
}

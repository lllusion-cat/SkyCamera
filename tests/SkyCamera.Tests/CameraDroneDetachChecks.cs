using System.Runtime.InteropServices;
using System.IO;
using InfiniteEnergy.Camera;

internal static class CameraDroneDetachChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long Invoke(long camera, long context);
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr p,nuint n,uint type,uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(IntPtr p,nuint n,uint protection,out uint old);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(IntPtr p,nuint n,uint type);
    internal static void Run(Action<bool,string> check)
    {
        var blocks=new List<IntPtr>();
        long Alloc(int size=4096) {var p=VirtualAlloc(IntPtr.Zero,(nuint)size,0x3000,4);if(p==IntPtr.Zero)throw new Exception("hover allocation");blocks.Add(p);return p.ToInt64();}
        void Q(long p,long v)=>Marshal.WriteInt64((IntPtr)p,v);
        void I(long p,int v)=>Marshal.WriteInt32((IntPtr)p,v);
        void B(long p,byte v)=>Marshal.WriteByte((IntPtr)p,v);
        long ReadQ(long p)=>Marshal.ReadInt64((IntPtr)p);
        byte ReadB(long p)=>Marshal.ReadByte((IntPtr)p);
        byte[] Read(long p,int n){var b=new byte[n];Marshal.Copy((IntPtr)p,b,0,n);return b;}
        void Code(long p,byte[] bytes){Marshal.Copy(bytes,0,(IntPtr)p,bytes.Length);if(!VirtualProtect((IntPtr)p,(nuint)bytes.Length,0x20,out _))throw new Exception("hover code protection");}
        byte[] Join(params object[] parts){var b=new List<byte>();foreach(var p in parts)b.AddRange(p is string s?Convert.FromHexString(s):p is long l?BitConverter.GetBytes(l):(byte[])p);return b.ToArray();}
        Invoke Function(byte[] code){long p=Alloc();Code(p,code);return Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)p);}
        try
        {
            long global=Alloc(),data=Alloc(),context=Alloc(),avatar=Alloc(0xC000),player=avatar+0x30,
                renderer=Alloc(0x2000),manager=Alloc(),camera=Alloc(),table=Alloc(),route=Alloc(),counts=Alloc();
            const long ct=0x18023A8F20,pt=0x1802405F80;
            Q(global,context);Q(context,ct);Q(context+0x330,avatar);Q(context+0x1C0,renderer);Q(context+0x878,manager);
            Q(player,pt);B(player+0xB930,1);Q(manager+0x70,camera);Q(camera+0x48,player);B(camera+0x38,4);B(camera+0x64,1);
            Q(camera,table);Q(player+0xE8,route);Q(route+8,player);
            I(data,1);I(data+4,100);Q(data+8,context);Q(data+16,player);Q(data+24,renderer);I(renderer+0x17C0,101);
            Q(data+96,route);B(route,1);
            long ret=Alloc();Code(ret,new byte[]{0xC3});
            long eligibility=Alloc();var eligibilityBytes=CameraDroneDetachController.Build(data,global,ct,pt,ret);Code(eligibility,eligibilityBytes);
            var eligible=Function(Join("4883EC284889C849BB",eligibility,"41FFD34883C428C3"));
            check((eligible(camera,context)&255)==1 && ReadQ(data+40)==1,"hover gives only the local active drone the native stationary-camera exemption");
            check((eligible(camera,context)&~255L)==(camera&~255L),"eligibility bridge preserves all other RAX bits");
            check((eligible(camera+8,context)&255)==0,"eligibility rejects another camera receiver");

            long nativeExit=Alloc();Code(nativeExit,Join("48B8",counts,"48FF00C3"));
            // Reproduce the actual virtual wrapper; it is not the shared exit body.
            long exitWrapper=Alloc();Code(exitWrapper,Join("554889E541B0015DFF2500000000",nativeExit));Q(table+0x78,exitWrapper);
            long actionReturn=Alloc();Code(actionReturn,Convert.FromHexString("4883C428C3"));
            long actionCode=Alloc();var actionBytes=CameraDroneDetachController.BuildActionExit(data,global,ct,pt,exitWrapper,actionReturn);Code(actionCode,actionBytes);
            var dismiss=Function(Join("4883EC2848B8",actionCode,"FFE0"));
            dismiss(camera,context);
            check(ReadQ(counts)==0 && ReadQ(data+56)==1,"hover suppresses the verified virtual exit wrapper on the action path");
            Q(table+0x78,nativeExit);dismiss(camera,context);Q(table+0x78,exitWrapper);
            check(ReadQ(counts)==1,"action bridge never suppresses a different virtual target");
            var manual=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)exitWrapper);manual(camera,context);
            check(ReadQ(counts)==2,"explicit native exit is independently callable while hovering");

            long poseReturn=Alloc();Code(poseReturn,Join("415E415F5D48B8",counts+8,"48FF00C3"));
            long poseCode=Alloc();var poseBytes=CameraDroneDetachController.BuildPose(data,global,ct,pt,poseReturn);Code(poseCode,poseBytes);
            var pose=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)poseCode);
            pose(camera,context);
            check(ReadQ(counts+8)==0 && ReadQ(data+72)==1,"hover bypasses native pose updates without rewriting camera coordinates");

            string inputEpilogue="4883C4285F5EC3";
            long inputRun=Alloc(),inputSkip=Alloc();Code(inputRun,Join("B801000000",inputEpilogue));Code(inputSkip,Join("31C0",inputEpilogue));
            long inputCode=Alloc();var inputBytes=CameraDroneDetachController.BuildInput(data,global,ct,pt,inputRun,inputSkip);Code(inputCode,inputBytes);
            var input=Function(Join("56574883EC284889CE4889D748B8",inputCode,"FFE0"));
            long publishReturn=Alloc();Code(publishReturn,Convert.FromHexString("0F94C04883C4285F5EC3"));
            long publishCode=Alloc();var publishBytes=CameraDroneDetachController.BuildPublish(data,global,ct,pt,publishReturn);Code(publishCode,publishBytes);
            // Native site arguments: RCX=route, RDI=camera, RSI=context.
            var publish=Function(Join("56574883EC284889CF4889D648B9",route,"49BB",publishCode,"31C041FFE3"));
            B(route,0);I(route+0xC3,0);
            publish(camera,context);
            check(ReadB(route)==1 && ReadQ(data+112)==1,"native publication releases character input while accepting the original zero flag");
            for(int i=0;i<1000;i++){B(route,0);publish(camera,context);}
            check(ReadB(route)==1 && ReadQ(data+112)==1001,"native per-frame publication stays released for 1000 consecutive frames");
            I(data,0);publish(camera,context);
            check(ReadB(route)==1,"disabled publication preserves original SETE with incoming ZF set");
            var publishZero=Function(Join("56574883EC284889CF4889D648B9",route,"49BB",publishCode,"31C0FFC041FFE3"));
            publishZero(camera,context);check(ReadB(route)==0,"disabled publication preserves original SETE with incoming ZF clear");I(data,1);
            publishZero(camera,context+8);check(ReadB(route)==0,"publication rejects a different native context argument");
            publishZero(camera+8,context);check(ReadB(route)==0,"publication rejects a different native camera argument");
            long otherRoute=route+32;B(otherRoute,123);B(route,1);
            var wrongDestination=Function(Join("56574883EC284889CF4889D648B9",otherRoute,"49BB",publishCode,"31C0FFC041FFE3"));
            wrongDestination(camera,context);check(ReadB(otherRoute)==0&&ReadB(route)==1,"publication preserves the native write for another destination and leaves the local route untouched");
            B(route+0xC3,1);check((publish(camera,context)&255)==1,"publication reproduces native following compare flags");B(route+0xC3,0);B(route,1);
            check(input(camera,context)==0 && ReadQ(data+88)==1,"hover skips drone movement input and resumes before the native exit handling");
            check(input(camera,context+8)==1,"input bridge preserves native flight for another context argument");
            long n=ReadQ(counts+8);pose(camera,context+8);check(ReadQ(counts+8)==n+1,"pose bridge preserves another context's native update");
            n=ReadQ(counts);dismiss(camera,context+8);check(ReadQ(counts)==n+1,"action bridge preserves another context argument");

            void Native(string label,Action change,Action restore)
            {
                change();
                long p=ReadQ(counts+8),a=ReadQ(counts);
                bool result=(eligible(camera,context)&255)==(ReadB(camera+0x38)==3?1:0);
                pose(camera,context);dismiss(camera,context);
                result &= ReadQ(counts+8)==p+1 && ReadQ(counts)==a+1;
                result &= input(camera,context)==(ReadB(camera+0x38)==4?1:0);
                // Producer accepts zero, but must reject all identity/lifecycle
                // changes; a zero consumer flag alone remains a valid producer.
                if(label!="native input release ended")
                {publishZero(camera,context);result &= ReadB(route)==0;}
                check(result,label+" keeps every hook on its native path");restore();
                B(route,1);
            }
            Native("disabled hover",()=>I(data,0),()=>I(data,1));
            Native("expired frame heartbeat",()=>I(renderer+0x17C0,221),()=>I(renderer+0x17C0,101));
            Native("replaced context",()=>Q(global,context+8),()=>Q(global,context));
            Native("changed context type",()=>Q(context,ct+8),()=>Q(context,ct));
            Native("changed local player",()=>Q(context+0x330,avatar+8),()=>Q(context+0x330,avatar));
            Native("changed player type",()=>Q(player,pt+8),()=>Q(player,pt));
            Native("remote player",()=>B(player+0xB930,0),()=>B(player+0xB930,1));
            Native("native input release ended",()=>B(route,0),()=>B(route,1));
            Native("input route replaced",()=>Q(data+96,route+8),()=>Q(data+96,route));
            Native("input route owner changed",()=>Q(route+8,player+8),()=>Q(route+8,player));
            Native("replaced renderer",()=>Q(data+24,renderer+8),()=>Q(data+24,renderer));
            Native("null renderer",()=>Q(context+0x1C0,0),()=>Q(context+0x1C0,renderer));
            Native("another camera owner",()=>Q(camera+0x48,player+8),()=>Q(camera+0x48,player));
            Native("inactive camera",()=>B(camera+0x64,0),()=>B(camera+0x64,1));
            Native("missing camera manager",()=>Q(context+0x878,0),()=>Q(context+0x878,manager));
            Native("another active camera",()=>Q(manager+0x70,0),()=>Q(manager+0x70,camera));
            foreach(byte mode in new byte[]{0,1,2,3,5})Native("camera mode "+mode,()=>B(camera+0x38,mode),()=>B(camera+0x38,4));
            I(data+4,unchecked((int)0xfffffff0));I(renderer+0x17C0,5);
            check((eligible(camera,context)&255)==1,"native frame wraparound keeps a fresh hover heartbeat valid");I(data+4,100);I(renderer+0x17C0,101);
            check(new[]{eligibilityBytes,actionBytes,poseBytes,inputBytes,publishBytes}.All(b=>b.Length<CameraDroneDetachController.SlotBytes)
                && 5*CameraDroneDetachController.SlotBytes<=4096,"all five production bridges fit their executable page");
            check(CameraDroneDetachController.Exit==0x193CA00 && Convert.ToHexString(CameraDroneDetachController.ExitWrapper)=="554889E541B0015DE9633FFFFF","production validation targets the observed virtual wrapper rather than the shared exit body");

            // Delegate-backed memory executes the same production input lifecycle.
            const long module=0x180000000;
            B(route,0);
            bool cameraFreed=false;
            byte[] RoutedRead(long p,int size)
            {
                if(cameraFreed && p>=camera && p<camera+4096)throw new IOException("stale camera dereference");
                return p==module+0x4728460?BitConverter.GetBytes(context):p==context?BitConverter.GetBytes(module+0x2437900):
                    p==player?BitConverter.GetBytes(module+0x2495CC0):Read(p,size);
            }
            int writes=0;bool fail=false,ignore=false;
            void Write(long p,byte[] b){writes++;if(!ignore)Marshal.Copy(b,0,(IntPtr)p,b.Length);if(fail)throw new IOException("write followed by failure");}
            var routing=new CameraDroneInputRoute(RoutedRead,Write,module);
            routing.Restore();check(writes==0,"default-off hover never writes character input");
            B(camera+0x38,1);check(!routing.Update(context,player)&&writes==0,"waiting outside drone does not change character input");B(camera+0x38,4);
            routing.Update(context,player);int initialWrites=writes;for(int i=0;i<1000;i++){B(route,0);routing.Update(context,player);publish(camera,context);}
            check(ReadB(route)==1 && writes==initialWrites,"polling never rewrites native input and tolerates native per-frame publication");
            routing.Restore();check(ReadB(route)==0&&!routing.Captured,"unlock restores native drone input");
            B(route,1);routing.Update(context,player);int before=writes;routing.Restore();
            check(ReadB(route)==1&&writes==before,"preexisting native input release is preserved");B(route,0);
            routing.Update(context,player);publish(camera,context);fail=true;bool rejected=false;try{routing.Restore();}catch(IOException){rejected=true;}fail=false;
            check(rejected&&routing.Captured&&ReadB(route)==0,"partially failed restoration retains baseline ownership");B(route,1);
            ignore=true;rejected=false;try{routing.Restore();}catch(InvalidDataException){rejected=true;}ignore=false;
            check(rejected&&routing.Captured,"failed input restoration keeps ownership for retry");routing.Restore();
            check(ReadB(route)==0&&!routing.Captured,"input restoration retry completes the captured baseline");
            routing.Update(context,player);publish(camera,context);B(camera+0x38,3);before=writes;routing.Restore();
            check(ReadB(route)==1&&writes==before&&!routing.Captured,"native tripod transition keeps its newly published input state");B(camera+0x38,4);B(route,0);
            routing.Update(context,player);Q(manager+0x70,0);before=writes;cameraFreed=true;
            routing.Restore();check(writes==before&&!routing.Captured,"camera destruction is checked through the live manager before any captured-camera access");cameraFreed=false;Q(manager+0x70,camera);B(route,0);
            routing.Update(context,player);B(route,2);rejected=false;before=writes;try{routing.Restore();}catch(InvalidDataException){rejected=true;}
            check(rejected&&routing.Captured&&writes==before,"unknown input state is never overwritten during cleanup");B(route,1);routing.Restore();
            Q(route+8,player+8);rejected=false;before=writes;try{routing.Update(context,player);}catch(InvalidDataException){rejected=true;}
            check(rejected&&writes==before&&!routing.Captured,"input owner mismatch rejects hover before writing");Q(route+8,player);
            routing.Update(context,player);B(route,2);rejected=false;before=writes;
            try{routing.Update(context,player);}catch(InvalidDataException){rejected=true;}
            B(route,0);routing.Restore();try{routing.Update(context,player);}catch(InvalidDataException){rejected=true;}
            check(rejected&&writes==before&&ReadB(route)==0,"invalid native input state stops renewal until the switch is reset");routing.Reset();
            check(routing.Update(context,player)&&ReadB(route)==0,"explicitly reenabling hover captures a fresh input baseline without an external write");routing.Restore();
        }
        finally{foreach(var p in blocks)VirtualFree(p,0,0x8000);}
    }
}

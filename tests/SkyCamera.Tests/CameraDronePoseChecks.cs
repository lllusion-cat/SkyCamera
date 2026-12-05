using System.Runtime.InteropServices;
using InfiniteEnergy.Camera;

internal static class CameraDronePoseChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long Invoke(long receiver,long argument);
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr p,nuint n,uint type,uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(IntPtr p,nuint n,uint protection,out uint old);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(IntPtr p,nuint n,uint type);
    internal static void Run(Action<bool,string> check)
    {
        var blocks=new List<IntPtr>();
        long Alloc(int n=4096){var p=VirtualAlloc(IntPtr.Zero,(nuint)n,0x3000,4);if(p==IntPtr.Zero)throw new Exception("pose alloc");blocks.Add(p);return p.ToInt64();}
        void Q(long p,long v)=>Marshal.WriteInt64((IntPtr)p,v);
        void I(long p,int v)=>Marshal.WriteInt32((IntPtr)p,v);
        void B(long p,byte v)=>Marshal.WriteByte((IntPtr)p,v);
        long R(long p)=>Marshal.ReadInt64((IntPtr)p);
        byte[] Read(long p,int n){var b=new byte[n];Marshal.Copy((IntPtr)p,b,0,n);return b;}
        byte[] Join(params object[] parts){var b=new List<byte>();foreach(var p in parts)b.AddRange(p is string s?Convert.FromHexString(s):p is long l?BitConverter.GetBytes(l):(byte[])p);return b.ToArray();}
        long Code(byte[] b){long p=Alloc();Marshal.Copy(b,0,(IntPtr)p,b.Length);if(!VirtualProtect((IntPtr)p,(nuint)b.Length,0x20,out _))throw new Exception("pose executable");return p;}
        Invoke Fn(long p)=>Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)p);
        try
        {
            long module=Alloc(0x4800000),data=Alloc(),context=Alloc(),avatar=Alloc(0xC000),player=avatar+0x30,
                animation=Alloc(0x6000),renderer=Alloc(0x2000),manager=Alloc(),camera=Alloc(),counts=Alloc();
            Q(module+0x4728460,context);Q(context,module+0x2437900);Q(context+0x330,avatar);Q(context+0x1C0,renderer);Q(context+0x878,manager);
            Q(player,module+0x2495CC0);B(player+0xB930,1);Q(manager+0x70,camera);Q(camera+0x48,player);B(camera+0x38,4);B(camera+0x64,1);
            long component=player+0x40+(((uint)(player+0x40)>>9)&0x18);Q(component,animation);Q(animation+0x53F8,player);
            I(data,1);I(data+4,100);Q(data+8,context);Q(data+16,player);Q(data+24,renderer);I(renderer+0x17C0,101);
            long nativeTick=Code(Join("4881C4D00000005F5E5D48B8",counts,"48FF00C3"));
            // The release call deliberately destroys all volatile registers and SIMD.
            long release=Code(Join("49BB",counts+8,"49FF0349894B0849895310498B0049894318498B4008498943204889E14883E10F49894B28",
                "660FEFC0660FEFC9660FEFD2660FEFDB660FEFE4660FEFED31C931D24531C04531C94531D24531DBC3"));
            byte[] tickBytes=CameraDronePoseController.BuildTick(data,module,nativeTick,release);
            var tick=Fn(Code(tickBytes));
            ulong hash=CameraDronePoseController.Hash("RemoteControlTakeOut");Q(animation+8,unchecked((long)hash));
            byte[] before=Read(camera,512);
            tick(camera,context);
            check(R(counts)==0&&R(counts+8)==1&&R(data+40)==1&&R(data+80)==1,"drone posture releases a holding animation once without running the forced avatar-facing update");
            check(R(counts+16)==animation&&R(counts+24)==module+CameraDronePoseController.PutBack
                &&R(counts+32)==unchecked((long)0x3F80000000010000UL)&&R(counts+40)==0x3F800000L&&R(counts+48)==8,
                "posture release uses the native animation owner, put-back command, options and Windows x64 stack alignment");
            check(Read(camera,512).SequenceEqual(before),"posture repair never writes camera position, mode, optics or input");
            for(int n=0;n<1000;n++)tick(camera,context);
            check(R(counts+8)==1&&R(data+40)==1001,"held repair does not replay animations on every frame");
            Q(data+72,0);Q(animation+8,123);tick(camera,context);
            check(R(counts+8)==1,"enabling during an existing emote does not replace that emote");
            Q(data+72,0);Q(animation+8,unchecked((long)hash));tick(camera,context);
            check(R(counts+8)==2,"a fresh repair activation can release a newly held drone controller");
            long nativeCommand=Code(Join("415E415F5D48B8",counts+56,"48FF00B801000000C3"));
            byte[] commandBytes=CameraDronePoseController.BuildCommand(data,module,nativeCommand);
            var command=Fn(Code(commandBytes));
            foreach(int name in new[]{CameraDronePoseController.TakeOut,CameraDronePoseController.TurnLeft,CameraDronePoseController.TurnRight})
                check(command(animation,module+name)==0,"only the local drone holding/turn animation command is intercepted "+name.ToString("X"));
            check(command(animation,module+CameraDronePoseController.PutBack)==1&&command(animation,module+123)==1,
                "put-back and unrelated character actions retain their native dispatch");
            check(command(animation+8,module+CameraDronePoseController.TakeOut)==1,"another avatar animation receiver is untouched");
            check(command(animation,module+CameraDronePoseController.TakeOut+1)==1,"an unverified animation-name pointer is never dereferenced or suppressed");
            void Native(string label,Action change,Action restore)
            {
                change();long n=R(counts),a=R(counts+56);tick(camera,context);command(animation,module+CameraDronePoseController.TakeOut);
                check(R(counts)==n+1&&R(counts+56)==a+1,label+" preserves native avatar and animation updates");restore();
            }
            Native("disabled repair",()=>I(data,0),()=>I(data,1));
            Native("expired heartbeat",()=>I(renderer+0x17C0,221),()=>I(renderer+0x17C0,101));
            Native("different context",()=>Q(module+0x4728460,context+8),()=>Q(module+0x4728460,context));
            Native("changed context type",()=>Q(context,module+1),()=>Q(context,module+0x2437900));
            Native("changed local player",()=>Q(context+0x330,avatar+8),()=>Q(context+0x330,avatar));
            Native("changed player type",()=>Q(player,module+1),()=>Q(player,module+0x2495CC0));
            Native("remote player",()=>B(player+0xB930,0),()=>B(player+0xB930,1));
            Native("different renderer",()=>Q(context+0x1C0,renderer+8),()=>Q(context+0x1C0,renderer));
            Native("missing manager",()=>Q(context+0x878,0),()=>Q(context+0x878,manager));
            Native("missing active camera",()=>Q(manager+0x70,0),()=>Q(manager+0x70,camera));
            Native("inactive camera",()=>B(camera+0x64,0),()=>B(camera+0x64,1));
            Native("missing avatar animation component",()=>Q(component,0),()=>Q(component,animation));
            Native("replaced animation owner",()=>Q(animation+0x53F8,player+8),()=>Q(animation+0x53F8,player));
            Native("another camera owner",()=>Q(camera+0x48,player+8),()=>Q(camera+0x48,player));
            foreach(byte mode in new byte[]{0,1,2,3,5})Native("non-drone mode "+mode,()=>B(camera+0x38,mode),()=>B(camera+0x38,4));
            long prior=R(counts);tick(camera,context+8);tick(camera+8,context);
            check(R(counts)==prior+2,"body-facing repair rejects mismatched native context and camera arguments");
            long a=R(counts+56);Q(animation+0x53F8,player+8);command(animation,module+CameraDronePoseController.TakeOut);
            check(R(counts+56)==a+1,"animation component ownership is checked before suppressing a command");Q(animation+0x53F8,player);
            I(data+4,unchecked((int)0xfffffff0));I(renderer+0x17C0,5);long applied=R(data+40);tick(camera,context);
            check(R(data+40)==applied+1,"posture heartbeat tolerates native frame counter wraparound");
            I(data+4,100);I(renderer+0x17C0,101);
            long hoverData=Alloc(),route=Alloc();
            I(hoverData,1);I(hoverData+4,100);Q(hoverData+8,context);Q(hoverData+16,player);Q(hoverData+24,renderer);
            Q(player+0xE8,route);Q(route+8,player);Q(hoverData+96,route);B(route,1);
            string epilogue="4883C4285F5EC3";
            long flight=Code(Join("B801000000",epilogue)),locked=Code(Join("31C0",epilogue));
            long hoverCode=Code(CameraDroneDetachController.BuildInput(hoverData,module+0x4728460,module+0x2437900,module+0x2495CC0,flight,locked));
            var flightInput=Fn(Code(Join("56574883EC284889CE4889D748B8",hoverCode,"FFE0")));
            long oldApplied=R(data+40);tick(camera,context);
            check(R(data+40)==oldApplied+1&&flightInput(camera,context)==0,"native posture repair and native drone hover execute together");
            I(data,0);long native=R(counts);tick(camera,context);
            check(R(counts)==native+1&&flightInput(camera,context)==0,"turning off posture repair leaves native hover locked");
            I(data,1);I(hoverData,0);oldApplied=R(data+40);tick(camera,context);
            check(R(data+40)==oldApplied+1&&flightInput(camera,context)==1,"unlocking hover restores native flight while posture repair continues");
            B(route,0);oldApplied=R(data+40);tick(camera,context);
            check(R(data+40)==oldApplied+1,"posture repair also runs with the ordinary native drone input route");
            check(tickBytes.Length<=2048&&commandBytes.Length<=2048
                &&CameraDronePoseController.TickSite!=CameraDroneDetachController.PoseSite
                &&CameraDronePoseController.CommandSite!=CameraDroneDetachController.ActionSite,
                "posture hooks fit their allocation and share no patch sites with drone hover");
        }
        finally{foreach(var p in blocks)VirtualFree(p,0,0x8000);}
    }
}

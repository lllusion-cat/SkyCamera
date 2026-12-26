using System.Runtime.InteropServices;
using InfiniteEnergy.Camera;

internal static class CameraIconHideChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Invoke(long receiver, long context);
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr p,nuint n,uint type,uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(IntPtr p,nuint n,uint protection,out uint old);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(IntPtr p,nuint n,uint type);
    internal static void Run(Action<bool,string> check)
    {
        var blocks = new List<IntPtr>();
        long Alloc(int n=4096) { var p=VirtualAlloc(IntPtr.Zero,(nuint)n,0x3000,4); if(p==IntPtr.Zero)throw new Exception("icon hide allocation");blocks.Add(p);return p.ToInt64(); }
        void Q(long p,long v)=>Marshal.WriteInt64((IntPtr)p,v);
        void I(long p,int v)=>Marshal.WriteInt32((IntPtr)p,v);
        void B(long p,byte v)=>Marshal.WriteByte((IntPtr)p,v);
        long R(long p)=>Marshal.ReadInt64((IntPtr)p);
        byte[] Read(long p,int n) { var b=new byte[n];Marshal.Copy((IntPtr)p,b,0,n);return b; }
        long Code(byte[] bytes) { long p=Alloc();Marshal.Copy(bytes,0,(IntPtr)p,bytes.Length);if(!VirtualProtect((IntPtr)p,(nuint)bytes.Length,0x20,out _))throw new Exception("icon hide executable");return p; }
        try
        {
            long module=Alloc(0x4800000),data=Alloc(),context=Alloc(),avatar=Alloc(0xC000),player=avatar+0x30,
                renderer=Alloc(0x2000),ui=Alloc(0xC0000),recorder=Alloc(),count=Alloc();
            Q(module+0x4728460,context);Q(context,module+0x2437900);Q(context+0x330,avatar);
            Q(player,module+0x2495CC0);B(player+0xB930,1);Q(context+0x1C0,renderer);Q(context+0x740,ui);
            I(data,1);I(data+4,100);Q(data+8,context);Q(data+16,player);Q(data+24,renderer);Q(data+32,ui);I(renderer+0x17C0,101);
            // 执行原始 prologue 后，续体必须以准确的栈布局恢复原生调用。
            byte[] native=Convert.FromHexString("4881C4A80100005B5F5E5D48B8").Concat(BitConverter.GetBytes(count)).Concat(Convert.FromHexString("48FF00C3")).ToArray();
            byte[] code=CameraIconHideController.Build(data,module,Code(native));
            var draw=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)Code(code));
            byte[] original=Read(recorder,256);
            for(byte state=0;state<4;state++)
            {
                B(ui+CameraIconHideController.UiHideOffset,state);long n=R(count),s=R(data+56);
                draw(recorder,context);
                check(R(count)==n+(state==0?1:0)&&R(data+56)==s+(state==0?0:1),"native UI hide mode "+state+" controls only video icon drawing");
            }
            check(Read(recorder,256).SequenceEqual(original),"icon repair does not alter recorder availability, fps, duration or recording state");
            B(ui+CameraIconHideController.UiHideOffset,3);
            void Native(string name,Action change,Action restore)
            {
                change();long n=R(count),s=R(data+56);draw(recorder,context);
                check(R(count)==n+1&&R(data+56)==s,name+" preserves native video icon drawing");restore();
            }
            Native("disabled repair",()=>I(data,0),()=>I(data,1));
            Native("expired heartbeat",()=>I(renderer+0x17C0,221),()=>I(renderer+0x17C0,101));
            Native("context replaced",()=>Q(module+0x4728460,context+8),()=>Q(module+0x4728460,context));
            Native("invalid context type",()=>Q(context,module+1),()=>Q(context,module+0x2437900));
            Native("local actor replaced",()=>Q(context+0x330,avatar+8),()=>Q(context+0x330,avatar));
            Native("invalid actor type",()=>Q(player,module+1),()=>Q(player,module+0x2495CC0));
            Native("not local actor",()=>B(player+0xB930,0),()=>B(player+0xB930,1));
            Native("renderer replaced",()=>Q(context+0x1C0,renderer+8),()=>Q(context+0x1C0,renderer));
            Native("missing UI renderer",()=>Q(context+0x740,0),()=>Q(context+0x740,ui));
            Native("UI renderer replaced",()=>Q(context+0x740,ui+8),()=>Q(context+0x740,ui));
            Native("invalid native hide mode",()=>B(ui+CameraIconHideController.UiHideOffset,255),()=>B(ui+CameraIconHideController.UiHideOffset,3));
            long prior=R(count);draw(recorder,context+8);
            check(R(count)==prior+1,"another native context argument is never suppressed");
            I(data+4,unchecked((int)0xFFFFFFF0));I(renderer+0x17C0,5);long applied=R(data+56);draw(recorder,context);
            check(R(data+56)==applied+1,"native UI repair heartbeat supports frame counter wraparound");
            B(ui+CameraIconHideController.UiHideOffset,0);prior=R(count);draw(recorder,context);
            check(R(count)==prior+1,"restoring native UI resumes video icon drawing immediately");
            B(ui+CameraIconHideController.UiHideOffset,3);I(data,0);prior=R(count);draw(recorder,context);
            check(R(count)==prior+1,"disarming during hidden UI restores original video icon behavior immediately");
            check(code.Length<=4096&&CameraIconHideController.Site!=CameraRecordingHookCode.FpsSite,
                "icon repair uses a separate bounded draw hook from recording optimization");
        }
        finally { foreach(var p in blocks)VirtualFree(p,0,0x8000); }
    }
}

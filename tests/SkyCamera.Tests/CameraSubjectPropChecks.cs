using System.Runtime.InteropServices;
using InfiniteEnergy.Camera;

internal static class CameraSubjectPropChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate uint Selected(long selection,long prop);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long Update(long prop,long frame,long state);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long Original(long prop,long frame);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long Prepare(long part,long mesh,long assets,long shader,long pipeline,ulong flags,ulong optional);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long Pipeline(long shaderManager,uint id);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Uniform(long prop,uint pass,long name,long value,uint count);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Release(long part);
    internal static void Run(Action<bool,string> check,Func<int,long> alloc,long module,long context,long subject,long avatar,long selection,long executable)
    {
        void Q(long p,long v)=>Marshal.WriteInt64((IntPtr)p,v);void I(long p,int v)=>Marshal.WriteInt32((IntPtr)p,v);
        void B(long p,byte v)=>Marshal.WriteByte((IntPtr)p,v);int R(long p)=>Marshal.ReadInt32((IntPtr)p);
        long animation=alloc(0x6000),prop=alloc(4096),other=alloc(4096),state=alloc(8192),model=alloc(4096),asset=alloc(4096),mesh=alloc(4096),models=alloc(4096),materials=alloc(4096),part=alloc(4096);
        int bucket=(int)(((ulong)(subject+0x40)>>9)&0x18);
        Q(subject+0x40+bucket,animation);Q(animation+0x53F8,subject);B(animation+0x3398,1);
        Q(animation+0x33A8,module+0x380B376);Q(animation+0x5390,prop);
        Q(prop,module+0x241B510);Q(prop+0x18,1234);
        byte[] name=System.Text.Encoding.ASCII.GetBytes("Prop_AP24EmoteBook\0");Marshal.Copy(name,0,(IntPtr)(prop+0x70),name.Length);
        var selected=Marshal.GetDelegateForFunctionPointer<Selected>((IntPtr)(executable+CameraSubjectNativeCode.PropSelected));
        check(selected(selection,prop)==1&&selected(selection,other)==0,"book mask selects the exact native attachment, never a shared mesh or nearby object");
        void Guard(Action change,Action restore,string label){change();check(selected(selection,prop)==0,label);restore();}
        Guard(()=>B(animation+0x3398,0),()=>B(animation+0x3398,1),"book mask requires the live native action event");
        Guard(()=>Q(animation+0x33A8,module+0x380B377),()=>Q(animation+0x33A8,module+0x380B376),"book mask rejects other action prop definitions");
        Guard(()=>Q(animation+0x53F8,subject+8),()=>Q(animation+0x53F8,subject),"book mask rejects a transferred animation component");
        Guard(()=>Q(prop,module+0x241B518),()=>Q(prop,module+0x241B510),"book mask rejects a different renderer type");
        Guard(()=>B(prop+0x70,(byte)'X'),()=>B(prop+0x70,(byte)'P'),"book mask validates the native prop name after ownership");
        Guard(()=>I(subject+0xB934,999),()=>I(subject+0xB934,123),"book mask rejects player UID reuse");
        Guard(()=>I(selection+96,0),()=>I(selection+96,1),"book mask follows the selected person's enabled state");
        Q(animation+0x5390,0);B(animation+0x33D0,1);Q(animation+0x33E0,module+0x380B376);Q(animation+0x53C0,prop);
        check(selected(selection,prop)==1,"book mask supports the second native attachment slot");
        B(animation+0x33D0,0);Q(animation+0x53C0,0);Q(animation+0x5390,prop);
        Q(prop+0x260,models);Q(models,model);Q(model,asset);Q(asset+0x50,mesh);Q(prop+0x2B0,materials);Q(materials,part);
        B(prop+0x33D,1);B(prop+0x34D,1);B(prop+0x34E,0);
        int originals=0,prepares=0,uniforms=0,releases=0;bool args=true;
        Original original=(p,f)=>{originals++;args&=f==456;return 789;};
        Pipeline pipeline=(manager,id)=>{args&=id==10;return 987;};
        Prepare prepare=(p,m,a,s,pipelineValue,flags,optional)=>{prepares++;args&=p==part&&m==mesh&&Marshal.PtrToStringAnsi((IntPtr)s)=="CustomStencil"&&pipelineValue==987&&flags==9&&optional==0;B(p+0x1E5,1);return 1;};
        Uniform uniform=(p,pass,n,v,count)=>{uniforms++;args&=p==prop&&pass==6&&Marshal.PtrToStringAnsi((IntPtr)n)=="u_stencil"&&R(v)==128&&count==1;};
        Release release=p=>{releases++;args&=p==part;B(p+0x1E5,0);};
        Q(state,selection);Q(state+8,Marshal.GetFunctionPointerForDelegate(original).ToInt64());Q(state+16,Marshal.GetFunctionPointerForDelegate(prepare).ToInt64());
        Q(state+24,Marshal.GetFunctionPointerForDelegate(pipeline).ToInt64());Q(state+32,Marshal.GetFunctionPointerForDelegate(uniform).ToInt64());I(state+40,1);
        Q(state+72,Marshal.GetFunctionPointerForDelegate(release).ToInt64());
        var update=Marshal.GetDelegateForFunctionPointer<Update>((IntPtr)(executable+CameraSubjectNativeCode.PropUpdate));
        check(update(other,456,state)==789&&prepares==0&&originals==1,"unselected prop keeps native arguments and return value without GPU work");
        check(update(prop,456,state)==789&&prepares==1&&uniforms==1&&R(state+56)==1&&Marshal.ReadByte((IntPtr)(prop+0x140))==1&&args,
            "selected book creates its own native mask pass and writes the selected stencil value");
        update(prop,456,state);check(prepares==1&&uniforms==2,"book mask reuses its prepared material while the action is active");
        I(state+40,0);update(prop,456,state);
        check(R(state+56)==0&&releases==1&&Marshal.ReadByte((IntPtr)(part+0x1E5))==0&&Marshal.ReadByte((IntPtr)(prop+0x140))==0,"disabling releases the native GPU pass and restores both book flags before forwarding its update");
        I(state+40,1);update(prop,456,state);I(subject+0xB934,999);update(prop,456,state);I(subject+0xB934,123);
        check(R(state+56)==0&&Marshal.ReadByte((IntPtr)(part+0x1E5))==0,"UID handover restores the prior book and cannot transfer its stencil");
        int before=prepares;B(prop+0x33D,9);update(prop,456,state);B(prop+0x33D,1);
        check(prepares==before&&R(state+56)==0,"oversized model part counts cannot overrun fixed bookkeeping");
        I(state+44,1);int calls=originals;update(prop,456,state);I(state+44,0);
        check(originals==calls+1&&prepares==before,"contended callbacks preserve native rendering without waiting");
        check(args,"all book preparation, pipeline and uniform calls retain their native ABI");
        GC.KeepAlive(original);GC.KeepAlive(prepare);GC.KeepAlive(pipeline);GC.KeepAlive(uniform);GC.KeepAlive(release);
    }
}

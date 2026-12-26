using System.Runtime.InteropServices;
using InfiniteEnergy.Camera;
using InfiniteEnergy;

internal static class CameraSubjectNativeChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Observe(long state,long command,long pass,long node,uint descriptor);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Bind(long command,uint point,long pipeline);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long Uniform(long a,long b,long c,long d,long e,long f,long g,long h,long i,long j);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate uint Stencil(long state,long avatar,uint original);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long StencilThunk();
    [DllImport("kernel32.dll")]private static extern IntPtr VirtualAlloc(IntPtr p,nuint n,uint type,uint protection);
    [DllImport("kernel32.dll")]private static extern bool VirtualProtect(IntPtr p,nuint n,uint protection,out uint old);
    [DllImport("kernel32.dll")]private static extern bool VirtualFree(IntPtr p,nuint n,uint type);
    internal static void Run(Action<bool,string> check)
    {
        var blocks=new List<IntPtr>();long Alloc(int size){var p=VirtualAlloc(IntPtr.Zero,(nuint)size,0x3000,4);if(p==IntPtr.Zero)throw new Exception("subject allocation");blocks.Add(p);return p.ToInt64();}
        void Q(long p,long v)=>Marshal.WriteInt64((IntPtr)p,v);void I(long p,int v)=>Marshal.WriteInt32((IntPtr)p,v);
        long R(long p)=>Marshal.ReadInt64((IntPtr)p);
        Bind original=null; Uniform uniformOriginal=null;
        try{
            long module=Alloc(0x5080000),state=Alloc(229376),context=Alloc(4096),player=Alloc(0xC000),renderer=Alloc(0x2000),backend=Alloc(0x3000),pool=Alloc(0x1000),bits=Alloc(4096),command=Alloc(4096),node=Alloc(4096);
            int calls=0;bool arguments=true;
            original=(c,p,h)=>{calls++;arguments&=c==123&&p==0&&h==456;};
            Q(module+0x507AE20,Marshal.GetFunctionPointerForDelegate(original).ToInt64());Q(module+0x4728460,context);
            Q(context+0x1C0,renderer);Q(context+0x330,player-0x30);Marshal.WriteByte((IntPtr)(player+0xB930),1);
            Q(renderer+0x1840,backend);I(renderer+0x17C0,100);Q(backend+0xDE8,pool);Q(backend+0xDF0,bits);I(backend+0xDE0,4);I(bits,1);I(pool,433);
            Q(state,module);Q(state+8,context);Q(state+16,player);Q(state+24,renderer);Q(state+32,backend);I(state+40,1);I(state+44,100);Q(command+8,123);Q(node+0x18,456);
            byte[] code=CameraSubjectNativeCode.Bytes;long executable=Alloc(CameraSubjectNativeCode.CodeBytes);Marshal.Copy(code,0,(IntPtr)executable,code.Length);
            if(!VirtualProtect((IntPtr)executable,(nuint)CameraSubjectNativeCode.CodeBytes,0x20,out _))throw new Exception("subject executable");
            var run=Marshal.GetDelegateForFunctionPointer<Observe>((IntPtr)(executable+CameraSubjectNativeCode.Observe));
            run(state,command,0,node,0);
            check(calls==1&&arguments&&R(state+64+433*8)==1,"subject observer counts a native program and binds the exact original pipeline and command");
            I(state+40,0);run(state,command,0,node,0);I(state+40,1);I(renderer+0x17C0,701);run(state,command,0,node,0);
            check(calls==3&&R(state+64+433*8)==1,"disabled or expired subject observations always preserve native rendering");
            I(renderer+0x17C0,100);I(state+48,1);run(state,command,0,node,0);I(state+48,0);
            Q(module+0x4728460,0);run(state,command,0,node,0);Q(module+0x4728460,context);
            I(bits,0);run(state,command,0,node,0);I(bits,1);run(state,command,0,node,999);
            check(calls==7&&R(state+64+433*8)==1&&arguments,"observer contention, changed owner and invalid descriptor skip sampling without blocking or replacing rendering");
            long programs=Alloc(0x1000),programBits=Alloc(4096),materials=Alloc(0x2000),materialBits=Alloc(4096);
            Q(backend+0xF48,programs);Q(backend+0xF50,programBits);I(backend+0xF40,4);I(programBits,2);
            Q(backend+0x1098,materials);Q(backend+0x10A0,materialBits);I(backend+0x1090,2);I(materialBits,1);
            long group=materials,layout=programs+0x1A8+8;I(state+32832+4,0x5355424A);Q(group,789);
            int uniforms=0;bool uniformArgs=true;
            uniformOriginal=(a,b,c,d,e,f,g,h,i,j)=>{uniforms++;uniformArgs&=a==11&&b==group&&c==layout&&d==44&&e==55&&f==66&&g==77&&h==88&&i==99&&j==110;return 0x12345678;};
            Q(state+49224,Marshal.GetFunctionPointerForDelegate(uniformOriginal).ToInt64());
            byte[] thunk=CameraSubjectUniformObservation.Thunk(state,executable+CameraSubjectNativeCode.Uniform);
            long thunkMemory=Alloc(4096);Marshal.Copy(thunk,0,(IntPtr)thunkMemory,thunk.Length);VirtualProtect((IntPtr)thunkMemory,4096,0x20,out _);
            var runUniform=Marshal.GetDelegateForFunctionPointer<Uniform>((IntPtr)thunkMemory);
            long Invoke()=>runUniform(11,group,layout,44,55,66,77,88,99,110);
            check(Invoke()==0x12345678&&uniformArgs&&uniforms==1&&R(state+49232+24)==789,
                "uniform observer thunk preserves all ten register/stack arguments and native return value");
            Invoke();check(Marshal.ReadInt32((IntPtr)(state+49216))==1,"uniform observer deduplicates identical native resource groups");
            Q(group,790);Invoke();check(Marshal.ReadInt32((IntPtr)(state+49216))==2,"uniform observer captures changed resources without modifying the native material");
            I(state+40,0);Invoke();I(state+40,1);I(state+48,1);Invoke();I(state+48,0);
            I(renderer+0x17C0,701);Invoke();I(renderer+0x17C0,100);I(materialBits,0);Invoke();I(materialBits,1);
            I(state+32832+4,0);Invoke();I(state+32832+4,0x5355424A);
            check(uniforms==8&&uniformArgs&&Marshal.ReadInt32((IntPtr)(state+49216))==2,
                "disabled, contended, expired, retired and unselected uniform observations preserve the original call");
            I(state+49216,256);Q(group,791);Invoke();
            check(uniforms==9&&Marshal.ReadInt32((IntPtr)(state+49216))==256,"uniform capture stops at its fixed sample budget without allocation or waiting");
            I(state+49216,0);I(group+0x80,0);Q(group+0xC0,64);Q(group+0x140,136);
            long mapped=Alloc(4096);Q(pool,mapped);Q(mapped+64,0x12345);I(backend+0xFB0,4);Q(backend+0xFB8,pool);Q(backend+0xFC0,bits);
            Invoke();
            check(R(state+49232+552)==0x12345&&R(group+0xC0)==64&&R(group+0x140)==136,
                "uniform observer snapshots the live mapped vertex constant range without altering its offset or extent");
            I(state+49216,0);I(bits,0);Invoke();I(bits,1);
            check(R(state+49232+552)==0,"retired vertex buffers produce no constant snapshot and are never dereferenced");
            I(state+49216,0);Q(group+0xC0,16384);Invoke();
            check(R(state+49232+552)==0,"out-of-budget constant offsets skip native reads");
            I(state+52,7);Q(group+0xC0,64);Invoke();
            check(Marshal.ReadInt32((IntPtr)(state+49220))==7&&Marshal.ReadInt32((IntPtr)(state+49216))==1&&R(state+49232+552)==0x12345,
                "batch renewal is acknowledged under the native observation lock before publishing a fresh sample");
            I(state+52,8);I(state+48,1);Invoke();I(state+48,0);
            check(Marshal.ReadInt32((IntPtr)(state+49220))==7&&Marshal.ReadInt32((IntPtr)(state+49216))==1,
                "contended batch renewal leaves the published batch intact and preserves rendering");

            long selection=Alloc(4096),manager=Alloc(0x425000),avatar=Alloc(0x17000),scene=Alloc(4096),map=Alloc(4096);
            long subject=manager+0x30;
            Q(context+0x330,manager);Q(subject,module+0x2495CC0);Q(subject+0x38,scene-subject-0x38);
            Marshal.WriteByte((IntPtr)(subject+0xB930),1);I(subject+0x10AE0,8);Q(avatar+0x16148,subject);Q(manager+0x424AD0,avatar);
            byte[] mapBytes=System.Text.Encoding.ASCII.GetBytes("Data/Levels/CandleSpace\n");Marshal.Copy(mapBytes,0,(IntPtr)map,mapBytes.Length);
            uint mapHash=2166136261;foreach(byte value in mapBytes.Take(mapBytes.Length-1))mapHash=unchecked((mapHash^value)*16777619);
            foreach(var (offset,value) in new[]{(0,module),(8,context),(16,subject),(24,renderer),(32,manager),(40,subject),(48,avatar),(56,scene),(64,map)})Q(selection+offset,value);
            I(selection+76,1);I(selection+96,1);I(selection+100,100);I(selection+104,unchecked((int)mapHash));
            for(int n=0;n<4;n++){I(subject+0xB934+n*4,123+n);I(selection+80+n*4,123+n);}
            var selectStencil=Marshal.GetDelegateForFunctionPointer<Stencil>((IntPtr)(executable+CameraSubjectNativeCode.Stencil));
            check(selectStencil(selection,avatar,7)==128&&selectStencil(selection,avatar+8,7)==7,
                "stencil request uses the selected avatar's direct player owner and preserves all other avatars' native arguments");
            I(selection+96,0);check(selectStencil(selection,avatar,7)==7,"disabled stencil selection preserves native rendering");I(selection+96,1);
            I(subject+0xB934,999);check(selectStencil(selection,avatar,7)==7,"stencil selection rejects a reused player slot even at the exact same position");I(subject+0xB934,123);
            I(subject+0x10AE0,0);check(selectStencil(selection,avatar,7)==7,"departed selected player cannot keep requesting native stencil geometry");I(subject+0x10AE0,8);
            Q(manager+0x424AD0,avatar+8);check(selectStencil(selection,avatar,7)==7,"renderer slot handover never transfers stencil selection to another avatar");Q(manager+0x424AD0,avatar);
            I(renderer+0x17C0,400);check(selectStencil(selection,avatar,7)==7,"stale stencil observation stops at its heartbeat budget");I(renderer+0x17C0,100);
            Marshal.WriteByte((IntPtr)map,(byte)'X');check(selectStencil(selection,avatar,7)==7,"map changes invalidate selected-avatar stencil before native work is requested");Marshal.WriteByte((IntPtr)map,mapBytes[0]);
            Q(selection+56,scene+8);check(selectStencil(selection,avatar,7)==7,"scene identity changes invalidate stencil selection independently of coordinates");Q(selection+56,scene);

            long second=Alloc(4096),secondAvatar=Alloc(0x17000),groupSelection=Alloc(4096),secondPlayer=manager+0x30+ScenePlayerDataReader.SlotStride;
            byte[] secondRecord=new byte[128];Marshal.Copy((IntPtr)selection,secondRecord,0,128);Marshal.Copy(secondRecord,0,(IntPtr)second,128);
            Q(secondPlayer,module+0x2495CC0);I(secondPlayer+0x10AE0,0x10008);
            for(int n=0;n<4;n++)I(secondPlayer+0xB934+n*4,123+n);
            Q(second+40,secondPlayer);Q(second+48,secondAvatar);I(second+72,1);I(second+76,0);I(second+108,1);
            Q(secondAvatar+0x16148,secondPlayer);Q(manager+0x424AD0+8,secondAvatar);
            Q(groupSelection,0x5355424A47525031L);I(groupSelection+8,2);I(groupSelection+12,1);Q(groupSelection+16,selection);Q(groupSelection+24,second);
            check(selectStencil(groupSelection,avatar,7)==128&&selectStencil(groupSelection,secondAvatar,7)==128
                &&selectStencil(groupSelection,secondAvatar+8,7)==7,"multi-person stencil requests preserve both selected owners and leave unselected geometry unchanged");
            I(secondPlayer+0xB934,999);
            check(selectStencil(groupSelection,secondAvatar,7)==7&&selectStencil(groupSelection,avatar,7)==128,"identity reuse in one selected slot never transfers its mask to a replacement player");I(secondPlayer+0xB934,123);
            I(groupSelection+12,0);check(selectStencil(groupSelection,avatar,7)==7&&selectStencil(groupSelection,secondAvatar,7)==7,"disabling the group stops every selected avatar atomically");I(groupSelection+12,1);
            I(groupSelection+8,17);check(selectStencil(groupSelection,avatar,7)==7,"invalid multi-person group counts cannot read beyond the fixed pointer table");I(groupSelection+8,2);

            CameraSubjectPropChecks.Run(check,Alloc,module,context,subject,avatar,selection,executable);
            long coverage=Alloc(4096),coverageThunk=Alloc(4096);
            Q(coverage,selection);I(coverage+8,1);Q(coverage+32,Marshal.GetFunctionPointerForDelegate(uniformOriginal).ToInt64());Q(module+0x4868340,backend);
            I(avatar+0x11CD0,1);long stencilMaterial=avatar+6*0x1F0;
            Marshal.WriteByte((IntPtr)(stencilMaterial+0x1E5),1);I(stencilMaterial+0xB4,3);I(stencilMaterial+0xB8,1);I(stencilMaterial+0xC0,0);
            byte[] originalJump=Convert.FromHexString("FF25000000000000000000000000");
            BitConverter.GetBytes(Marshal.GetFunctionPointerForDelegate(uniformOriginal).ToInt64()).CopyTo(originalJump,6);
            Marshal.Copy(originalJump,0,(IntPtr)(module+0x1FD44F0),originalJump.Length);
            VirtualProtect((IntPtr)(module+0x1FD4000),4096,0x20,out _);
            byte[] coverageCode=CameraSubjectUniformObservation.Thunk(coverage,executable+CameraSubjectNativeCode.Coverage);
            Marshal.Copy(coverageCode,0,(IntPtr)coverageThunk,coverageCode.Length);VirtualProtect((IntPtr)coverageThunk,4096,0x20,out _);
            var prepare=Marshal.GetDelegateForFunctionPointer<Uniform>((IntPtr)coverageThunk);
            I(selection+124,90);int beforeUniforms=uniforms;
            check(prepare(11,group,layout,44,55,66,77,88,99,110)==0x12345678&&uniformArgs&&uniforms==beforeUniforms+1
                &&Marshal.ReadInt32((IntPtr)(coverage+16))==1&&Marshal.ReadInt32((IntPtr)(selection+124))==100,
                "selected native stencil material preparation refreshes coverage timing and forwards all ten arguments and result");
            void CoverageCall()=>prepare(11,group,layout,44,55,66,77,88,99,110);
            I(stencilMaterial+0xC0,1);I(selection+124,90);CoverageCall();I(stencilMaterial+0xC0,0);
            check(Marshal.ReadInt32((IntPtr)(selection+124))==90,"another avatar's resource group cannot refresh selected mask timing even with the same shader");
            I(stencilMaterial+0xB8,2);CoverageCall();I(stencilMaterial+0xB8,1);
            Marshal.WriteByte((IntPtr)(stencilMaterial+0x1E5),0);CoverageCall();Marshal.WriteByte((IntPtr)(stencilMaterial+0x1E5),1);
            I(materialBits,0);CoverageCall();I(materialBits,1);I(programBits,0);CoverageCall();I(programBits,2);
            check(Marshal.ReadInt32((IntPtr)(coverage+16))==1,"mismatched shader, disabled stencil pass and retired native resources never extend coverage validity");
            I(avatar+0x11CD0,15);CoverageCall();I(avatar+0x11CD0,1);
            I(subject+0xB934,999);CoverageCall();I(subject+0xB934,123);
            I(coverage+8,0);CoverageCall();I(coverage+8,1);
            check(Marshal.ReadInt32((IntPtr)(coverage+16))==1&&Marshal.ReadInt32((IntPtr)(selection+124))==90,
                "invalid part counts, reused selected identity and observer shutdown preserve stale-mask fallback");
            prepare(11,group+1,layout,44,55,66,77,88,99,110);
            prepare(11,group,layout+1,44,55,66,77,88,99,110);
            check(Marshal.ReadInt32((IntPtr)(coverage+16))==1,"unaligned resource groups and shader stages are rejected before inspecting selected material data");
            Q(coverage,0);beforeUniforms=uniforms;uniformArgs=true;CoverageCall();
            check(uniforms==beforeUniforms+1&&uniformArgs&&Marshal.ReadInt32((IntPtr)(coverage+16))==1,
                "empty selected-owner publication forwards native preparation without dereferencing a retired selection");
            I(coverage+8,0);CoverageCall();Q(coverage,selection);I(coverage+8,1);
            check(uniforms==beforeUniforms+2&&uniformArgs,"disabled observer forwards native work independently of selected-owner publication");
            Q(coverage,groupSelection);I(materialBits,3);
            I(secondAvatar+0x11CD0,1);long secondMaterial=secondAvatar+6*0x1F0;
            Marshal.WriteByte((IntPtr)(secondMaterial+0x1E5),1);I(secondMaterial+0xB8,1);I(secondMaterial+0xC0,1);
            I(selection+124,90);I(second+124,90);
            prepare(11,group+0x848,layout,44,55,66,77,88,99,110);
            check(Marshal.ReadInt32((IntPtr)(second+124))==100&&Marshal.ReadInt32((IntPtr)(selection+124))==90,
                "multi-person coverage refreshes only the owner whose exact native stencil material was prepared");
            I(groupSelection+12,0);I(second+124,90);prepare(11,group+0x848,layout,44,55,66,77,88,99,110);
            check(Marshal.ReadInt32((IntPtr)(second+124))==90,"disabled multi-person coverage cannot extend any selected mask lifetime");
            I(groupSelection+12,1);Q(coverage,selection);I(materialBits,1);uniformArgs=true;

            // Exercise the actual MOV-site thunk on a private, sufficiently
            // large native stack frame before any live installation is allowed.
            long harness=Alloc(4096),continuation=harness+0x300,hook=harness+0x100;
            var wrapper=new List<byte>(Convert.FromHexString("41544881ECA002000049BC"));wrapper.AddRange(BitConverter.GetBytes(avatar));
            wrapper.AddRange(Convert.FromHexString("B807000000F9FF2500000000"));wrapper.AddRange(BitConverter.GetBytes(hook));
            long publication=Alloc(4096);Q(publication,selection);
            byte[] selectedThunk=CameraSubjectStencilExperiment.Thunk(publication,executable+CameraSubjectNativeCode.Stencil,continuation);
            byte[] tail=Convert.FromHexString("8B8424700200009C5983E10148C1E1204809C84881C4A0020000415CC3");
            Marshal.Copy(wrapper.ToArray(),0,(IntPtr)harness,wrapper.Count);Marshal.Copy(selectedThunk,0,(IntPtr)hook,selectedThunk.Length);Marshal.Copy(tail,0,(IntPtr)continuation,tail.Length);
            VirtualProtect((IntPtr)harness,4096,0x20,out _);
            var invokeStencilThunk=Marshal.GetDelegateForFunctionPointer<StencilThunk>((IntPtr)harness);
            check(invokeStencilThunk()==0x100000080L,"stencil MOV-site thunk preserves stack alignment, nonvolatile registers, carry flag and the selected output");
            I(selection+96,0);check(invokeStencilThunk()==0x100000007L,"disabled MOV-site thunk replays the original stack write and native stencil argument");
            Q(publication,0);check(invokeStencilThunk()==0x100000007L,"empty atomic publication preserves the native stencil argument");
        }finally{GC.KeepAlive(original);GC.KeepAlive(uniformOriginal);foreach(var p in blocks)VirtualFree(p,0,0x8000);}
    }
}

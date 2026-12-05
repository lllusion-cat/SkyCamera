using System.IO;
using System.Runtime.InteropServices;
using InfiniteEnergy.Camera;
using InfiniteEnergy;

internal static class CameraSceneChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Bind(long state,long command,long pass,long node,uint descriptor);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void NativeBind(long command,uint point,long pipeline);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Create(long device,long cache,uint count,long info,long allocator,long output);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Module(long device,long info,long allocator,long output);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Destroy(long device,long module,long allocator);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Rebuild(long backend,long pass,uint descriptor);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate ulong Clock();
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Counter(long output);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Invoke();
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Requirements(long device,long buffer,long output);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void MemoryProperties(long physical,long output);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int BindMemory(long device,long buffer,long memory,long offset);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int MapMemory(long device,long memory,long offset,long bytes,uint flags,long output);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int AllocateSets(long device,long info,long output);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void UpdateSets(long device,uint count,long writes,uint copies,long source);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void BindSets(long command,uint point,long layout,uint first,uint count,long sets,uint dynamicCount,long offsets);
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr p,nuint n,uint type,uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(IntPtr p,nuint n,uint protection,out uint old);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(IntPtr p,nuint n,uint type);
    internal static void Run(Action<bool,string> check)
    {
        var blocks = new List<IntPtr>(); var delegates = new List<Delegate>();
        long Alloc(int size) { var p=VirtualAlloc(IntPtr.Zero,(nuint)size,0x3000,4); if(p==IntPtr.Zero) throw new Exception("scene allocation"); blocks.Add(p); return p.ToInt64(); }
        void Put(long p,byte[] b)=>Marshal.Copy(b,0,(IntPtr)p,b.Length);
        void Q(long p,long v)=>Marshal.WriteInt64((IntPtr)p,v);
        void I(long p,int v)=>Marshal.WriteInt32((IntPtr)p,v);
        long R(long p)=>Marshal.ReadInt64((IntPtr)p);
        long Fn(Delegate d) { delegates.Add(d); return Marshal.GetFunctionPointerForDelegate(d).ToInt64(); }
        void Code(long p,byte[] b) { Put(p,b); if(!VirtualProtect((IntPtr)p,(nuint)b.Length,0x20,out _)) throw new Exception("scene protect"); }
        try
        {
            long m=Alloc(0x5200000),s=Alloc(CameraSceneLayout.StateBytes),c=Alloc(4096),avatar=Alloc(0x425000),p=avatar+0x30,r=Alloc(0x2000),b=Alloc(0x3000),
                manager=Alloc(4096),camera=Alloc(4096),window=Alloc(4096),command=Alloc(4096),pass=Alloc(4096),node=Alloc(4096),
                pool=Alloc(4096),bits=Alloc(4096),descs=Alloc(4096),dbits=Alloc(4096),cfg=Alloc(4096),set=Alloc(4096),native=Alloc(CameraSceneLayout.CodeBytes),createThunk=Alloc(4096),bindThunk=Alloc(4096),caller=Alloc(4096),pi=Alloc(4096),stages=Alloc(4096);
            Put(native,CameraSceneNativeCode.Bytes); VirtualProtect((IntPtr)native,CameraSceneLayout.CodeBytes,0x20,out _);
            check(512+CameraSceneNativeCode.Bytes.Length<=CameraSceneLayout.CodeBytes,"scene renderer helper fits separate executable pages without overlapping mutable state");
            var bind=Marshal.GetDelegateForFunctionPointer<Bind>((IntPtr)(native+CameraSceneNativeCode.Bind));
            Code(createThunk,CameraSceneController.CreateThunk(s,native+CameraSceneNativeCode.Create));
            var create=Marshal.GetDelegateForFunctionPointer<Create>((IntPtr)createThunk);
            int builds=0,moduleCreates=0,moduleDestroys=0; long bound=0,expectedModuleCode=cfg+32,createdPipeline=555; bool nativeCacheUntouched=true,stageOriginal=true; bool fail=false;
            Q(s+8,m);Q(s+16,c);Q(s+24,p);Q(s+32,r);Q(s+40,b);Q(s+48,1000);I(s+56,1);Q(s+80,set);I(set,1);Q(set+8,cfg);
            ulong renderTick=1100;Q(s+88,Fn((Clock)(()=>renderTick)));I(s+132,1);I(s+136,1);
            Q(m+0x4728460,c);Q(c,m+0x2437900);Q(c+0x330,avatar);Q(p,m+0x2495CC0);Marshal.WriteByte((IntPtr)(p+0xB930),1);
            Q(c+0x1C0,r);Q(r+0x1840,b);Q(c+0x878,manager);Q(manager+0x70,camera);Q(camera+0x48,p);
            Marshal.WriteByte((IntPtr)(camera+0x64),1);Marshal.WriteByte((IntPtr)(camera+0x38),1);Q(c+0x90,window);
            I(window+0xBC0,BitConverter.SingleToInt32Bits(1920));I(window+0xBC4,BitConverter.SingleToInt32Bits(1008));
            I(b+0xDE0,2);Q(b+0xDE8,descs);Q(b+0xDF0,dbits);I(dbits,3);I(descs+0x108,1);
            I(b+0xF40,2);Q(b+0xF48,pool);Q(b+0xF50,bits);I(bits,3);Q(pool+0x1A8+0x88,333);
            Q(cfg,333);I(cfg+8,1);I(cfg+12,4);I(cfg+16,1920);I(cfg+20,1008);Q(cfg+24,777);
            Q(b+0x2040,123);Q(command+8,456);Q(pass+0x68,789);Q(node+0x18,222);
            I(pi,28);I(pi+20,2);Q(pi+24,stages);I(stages,18);I(stages+20,1);Q(stages+24,111);
            I(stages+48,18);I(stages+48+20,16);Q(stages+48+24,333);
            Q(m+0x507AE20,Fn((NativeBind)((cmd,point,pipeline)=>{ bound=pipeline; if(cmd!=456||point!=0) throw new Exception("wrong bind args"); })));
            Q(m+0x507AFF8,Fn((Module)((dev,info,alloc,output)=>{moduleCreates++;if(dev!=123||alloc!=0||Marshal.ReadInt32((IntPtr)info)!=15||R(info+24)!=4||R(info+32)!=expectedModuleCode)throw new Exception("wrong module info");Q(output,444);return 0;})));
            Q(m+0x507B098,Fn((Destroy)((dev,module,alloc)=>{if(dev!=123||module!=444||alloc!=0)throw new Exception("wrong destroy args");moduleDestroys++;})));
            Q(m+0x507AFB0,Fn((Create)((dev,cache,count,info,alloc,output)=>{
                if (Marshal.ReadInt32((IntPtr)(s+CameraSceneLayout.BuildPhase)) != 3
                    || R(s+CameraSceneLayout.BuildThread) == 0 || R(s+CameraSceneLayout.BuildStarted) != 1100)
                    throw new Exception("native pipeline compilation stage is not observable");
                builds++;long copyStages=R(info+24);stageOriginal &= R(stages+72)==333 && R(copyStages+24)==111 && R(copyStages+72)==444;
                nativeCacheUntouched &= output!=node+0x18 && R(node+0x18)==222;
                if(createdPipeline==558&&R(info+104)!=900)throw new Exception("dynamic marker pipeline did not use the augmented layout");
                if(fail)return -1;Q(output,createdPipeline);return 0;
            })));
            long rebuild=Fn((Rebuild)((backend,rp,descriptor)=>{
                if(backend!=b||rp!=pass||descriptor!=1)throw new Exception("wrong rebuild args");
                int result=create(123,888,1,pi,0,node+0x18);if(result!=0||R(node+0x18)!=222)throw new Exception("native pipeline was changed");
            }));
            Code(m+0x1FD4EC0,new byte[]{0x48,0xB8}.Concat(BitConverter.GetBytes(rebuild)).Concat(Convert.FromHexString("FFE0")).ToArray());
            bind(s,command,pass,node,1);
            check(bound==555 && builds==1 && moduleCreates==1 && moduleDestroys==1,"native scene helper creates and binds a private graphics pipeline");
            check(Marshal.ReadInt32((IntPtr)(s+CameraSceneLayout.BuildPhase))==0
                && R(s+CameraSceneLayout.BuildFinished)==1100,
                "native build diagnostics bracket compilation without retaining a busy phase after success");
            check(nativeCacheUntouched && stageOriginal && R(node+0x18)==222,"scene pipeline clones fragment stage without changing native shader or pipeline cache");
            bind(s,command,pass,node,1);check(builds==1 && bound==555,"scene pipeline cache reuses compatible pipeline");
            I(s+96,1);
            for(int i=0;i<1000;i++) {bound=0;bind(s,command,pass,node,1);if(bound!=555)throw new Exception("cached scene flickered while creation lock held");}
            check(builds==1 && R(s+6384)==0,"1000 stationary scene frames reuse cached pipeline while creation lock is held");
            long appliedBefore=R(s+72);
            Parallel.For(0,4,_=>{for(int i=0;i<250;i++)bind(s,command,pass,node,1);});
            check(bound==555 && builds==1 && R(s+72)-appliedBefore==1000 && R(s+6384)==0,"four render threads share immutable cached scene pipeline without dropped binds");
            I(s+96,0);
            // A valid pipeline bind can still have fallen back to the base
            // image. Keep separate evidence for display and native photos.
            long subject=Alloc(4096),subjectAvatar=Alloc(0x17000),subjectSet=Alloc(4096),subjectCfg=Alloc(4096),subjectMailbox=Alloc(4096);
            byte[] subjectMap=System.Text.Encoding.ASCII.GetBytes("Data/Levels/CandleSpace\n\0");Put(m+0x4867000,subjectMap);
            uint subjectHash=2166136261;foreach(byte value in subjectMap.TakeWhile(v=>v!=0&&v!=10))subjectHash=unchecked((subjectHash^value)*16777619);
            foreach(var (offset,value) in new[]{(0,m),(8,c),(16,p),(24,r),(32,avatar),(40,p),(48,subjectAvatar),(56,p+0x38),(64,m+0x4867000)})Q(subject+offset,value);
            I(subject+76,1);I(subject+96,1);I(subject+100,100);I(subject+104,unchecked((int)subjectHash));I(subject+124,100);
            I(p+0x10AE0,8);Q(avatar+0x424AD0,subjectAvatar);Q(subjectAvatar+0x16148,p);I(r+0x17C0,100);
            Put(subjectCfg,new byte[32]);Q(subjectCfg,333);I(subjectCfg+8,1);I(subjectCfg+12,4);I(subjectCfg+16,1920);I(subjectCfg+20,1008);Q(subjectCfg+24,778);
            I(subjectSet,1);I(subjectSet+4,0x40000000);Q(subjectSet+8,subjectCfg);Q(subjectSet+136,set);Q(subjectSet+144,subject);
            long subjectCache=s+184+48;Q(subjectCache,778);Q(subjectCache+8,222);Q(subjectCache+16,789);Q(subjectCache+24,123);Q(subjectCache+32,556);I(subjectCache+40,1);I(s+100,2);
            Q(s+80,subjectSet);bind(s,command,pass,node,1);
            check(bound==556&&Marshal.ReadInt32((IntPtr)(s+CameraSceneLayout.SubjectSamples))==1,
                "subject display diagnostics distinguish an applied selected-avatar mask from a successful base bind");
            long subjectGroup=Alloc(4096),secondSubject=Alloc(4096),secondSubjectAvatar=Alloc(0x17000),secondSubjectPlayer=avatar+0x30+ScenePlayerDataReader.SlotStride;
            byte[] secondIdentity=new byte[128];Marshal.Copy((IntPtr)subject,secondIdentity,0,128);Put(secondSubject,secondIdentity);
            Q(secondSubjectPlayer,m+0x2495CC0);I(secondSubjectPlayer+0x10AE0,0x10008);Q(secondSubjectAvatar+0x16148,secondSubjectPlayer);Q(avatar+0x424AD0+8,secondSubjectAvatar);
            Q(secondSubject+40,secondSubjectPlayer);Q(secondSubject+48,secondSubjectAvatar);I(secondSubject+72,1);I(secondSubject+76,0);I(secondSubject+108,1);
            Q(subjectGroup,0x5355424A47525031L);I(subjectGroup+8,2);I(subjectGroup+12,1);Q(subjectGroup+16,subject);Q(subjectGroup+24,secondSubject);Q(subjectSet+144,subjectGroup);
            bind(s,command,pass,node,1);check(bound==556,"the compositor accepts one fresh stencil texture shared by multiple validated selected owners");
            I(secondSubject+124,90);bind(s,command,pass,node,1);
            check(bound==556&&Marshal.ReadInt32((IntPtr)(s+CameraSceneLayout.SubjectSamples))==1
                &&Marshal.ReadInt32((IntPtr)(s+CameraSceneLayout.SubjectSamples+8))==100,"an offscreen selected owner cannot cancel the visible owners' current shared mask");
            var selectedRecords=new List<long>{subject,secondSubject};
            for(int n=2;n<16;n++){
                long record=Alloc(4096),renderOwner=Alloc(0x17000),player=avatar+0x30+n*ScenePlayerDataReader.SlotStride;
                byte[] identityRecord=new byte[128];Marshal.Copy((IntPtr)secondSubject,identityRecord,0,128);Put(record,identityRecord);
                Q(player,m+0x2495CC0);I(player+0x10AE0,(n<<16)|8);Q(renderOwner+0x16148,player);Q(avatar+0x424AD0+n*8,renderOwner);
                Q(record+40,player);Q(record+48,renderOwner);I(record+72,n);I(record+108,n);Q(subjectGroup+16+n*8,record);selectedRecords.Add(record);
            }
            foreach(int count in new[]{3,8,16}){
                I(subjectGroup+8,count);bool steady=true;
                for(int frame=0;frame<240;frame++){
                    for(int n=0;n<count;n++)I(selectedRecords[n]+124,n==frame%count?100:90);
                    bind(s,command,pass,node,1);steady&=bound==556&&Marshal.ReadInt32((IntPtr)(s+CameraSceneLayout.SubjectSamples))==1;
                }
                check(steady,"rapid visibility changes keep a "+count+"-person shared mask active for every visible-owner ordering");
            }
            long emptySubjectSet=Alloc(4096),emptySubjectCfg=Alloc(4096);byte[] emptyHeader=new byte[32];Marshal.Copy((IntPtr)subjectCfg,emptyHeader,0,32);Put(emptySubjectCfg,emptyHeader);Q(emptySubjectCfg+24,779);
            I(emptySubjectSet,1);Q(emptySubjectSet+8,emptySubjectCfg);Q(subjectSet+160,emptySubjectSet);I(subjectSet+4,0x60000000);
            long emptyCache=s+184+96;Q(emptyCache,779);Q(emptyCache+8,222);Q(emptyCache+16,789);Q(emptyCache+24,123);Q(emptyCache+32,558);I(emptyCache+40,1);I(s+100,3);
            foreach(long record in selectedRecords)I(record+124,90);
            bind(s,command,pass,node,1);
            check(bound==558&&Marshal.ReadInt32((IntPtr)(s+CameraSceneLayout.SubjectSamples))==4,"all selected people out of view uses the empty-background compositor without exposing the environment");
            I(selectedRecords[15]+124,100);bind(s,command,pass,node,1);
            check(bound==556,"a selected person returning into view resumes the shared mask without toggling the feature");
            I(secondSubjectPlayer+0xB934,1);bind(s,command,pass,node,1);I(secondSubjectPlayer+0xB934,0);
            check(bound==555&&Marshal.ReadInt32((IntPtr)(s+CameraSceneLayout.SubjectSamples))==2,"an offscreen owner's changed identity still invalidates the whole publication");
            I(subjectGroup+8,2);I(subject+124,100);
            I(secondSubject+124,100);I(secondSubjectPlayer+0xB934,1);bind(s,command,pass,node,1);I(secondSubjectPlayer+0xB934,0);
            check(bound==555&&Marshal.ReadInt32((IntPtr)(s+CameraSceneLayout.SubjectSamples))==2,"composite group identity is checked for every selected person");
            I(subjectGroup+12,0);bind(s,command,pass,node,1);I(subjectGroup+12,1);
            check(bound==555,"disabled multi-person publication cannot keep its cached custom pipeline active");
            Q(subjectSet+144,subject);
            I(subject+124,90);bind(s,command,pass,node,1);
            check(bound==558&&Marshal.ReadInt32((IntPtr)(s+CameraSceneLayout.SubjectSamples))==4,
                "expired subject stencil retains an empty background and records absent coverage without sampling stale pixels");
            I(subjectSet+4,0x40000000);bind(s,command,pass,node,1);I(subjectSet+4,0x60000000);
            check(bound==555&&Marshal.ReadInt32((IntPtr)(s+CameraSceneLayout.SubjectSamples))==3,"legacy diagnostic publications retain safe base fallback when no empty set exists");
            I(subject+124,100);I(p+0xB934,1);bind(s,command,pass,node,1);I(p+0xB934,0);
            check(bound==555&&Marshal.ReadInt32((IntPtr)(s+CameraSceneLayout.SubjectSamples))==2,
                "subject diagnostics distinguish changed player identity from an outdated stencil frame");
            Q(subjectMailbox+32,CameraSceneLayout.NativePhoto);Q(s+CameraSceneLayout.PhotoMailbox,subjectMailbox);
            Q(s+CameraSceneLayout.PhotoConfig,subjectSet);I(s+CameraSceneLayout.PhotoFrame,100);
            for(int n=0;n<4;n++)I(s+CameraSceneLayout.PhotoPrograms+n*4,n==0?1:-1);
            I(subject+124,90);bind(s,command,pass,node,1);
            int photoSubject=CameraSceneLayout.SubjectSamples+16;
            check(bound==558&&Marshal.ReadInt32((IntPtr)(s+photoSubject))==4
                &&Marshal.ReadInt32((IntPtr)(s+photoSubject+4))==100&&Marshal.ReadInt32((IntPtr)(s+photoSubject+8))==90,
                "native photo preserves empty background and records the exact absent-mask frame pair independently of display state");
            I(subject+124,100);bind(s,command,pass,node,1);
            check(bound==556&&Marshal.ReadInt32((IntPtr)(s+photoSubject))==1
                &&Marshal.ReadInt32((IntPtr)(s+CameraSceneLayout.SubjectSamples))==2,
                "fresh selected-avatar photo coverage is observable without overwriting the previous display result");
            long platform=Alloc(0x3000),platformType=Alloc(4096);Q(c+0x78,platform);Q(platform,platformType);
            Q(platformType+0x228,m+0x1FE4F00);Q(platformType+0x2D0,m+0x1FE5AA0);
            Q(subjectMailbox+32,0);Q(s+CameraSceneLayout.PhotoConfig,0);Marshal.WriteByte((IntPtr)(platform+0x2F18),1);
            Q(s+CameraSceneLayout.RecordingConfig,subjectSet);
            I(s+CameraSceneLayout.PhotoPrograms,-1);I(s+CameraSceneLayout.MoviePrograms,1);
            bind(s,command,pass,node,1);
            check(bound==556&&R(s+CameraSceneLayout.RecordingApplied)==1
                &&Marshal.ReadInt32((IntPtr)(s+CameraSceneLayout.SubjectSamples+32))==1,
                "active native recording applies the subject compositor without a shutter request or a frozen photo configuration");
            I(subject+124,90);bind(s,command,pass,node,1);I(subject+124,100);
            check(bound==558&&Marshal.ReadInt32((IntPtr)(s+CameraSceneLayout.SubjectSamples+32))==4,"native recording retains empty background rather than leaking the scene when owners leave the view");
            Marshal.WriteByte((IntPtr)(platform+0x2F18),0);bind(s,command,pass,node,1);
            check(bound==556,"native movie preparation is masked before the asynchronous recording flag turns on, preventing original-scene opening frames");
            Q(s+CameraSceneLayout.RecordingConfig,0);bind(s,command,pass,node,1);Q(s+CameraSceneLayout.RecordingConfig,subjectSet);
            check(bound==222,"clearing the recording publication immediately releases the continuous capture path");
            Marshal.WriteByte((IntPtr)(platform+0x2F18),1);Q(platformType+0x228,0);bind(s,command,pass,node,1);
            check(bound==222,"unrecognized recording owner cannot activate the subject capture path");Q(platformType+0x228,m+0x1FE4F00);
            I(s+56,0);bind(s,command,pass,node,1);I(s+56,1);
            check(bound==222,"disabling injection stops subject recording even while native recording remains active");
            Marshal.WriteByte((IntPtr)(platform+0x2F18),0);
            I(s+CameraSceneLayout.MoviePrograms,-1);
            Q(s+80,set);Q(s+CameraSceneLayout.PhotoMailbox,0);Q(s+CameraSceneLayout.PhotoConfig,0);I(s+100,1);
            for(int n=0;n<4;n++)I(s+CameraSceneLayout.PhotoPrograms+n*4,-1);
            // The display marker is selected from the actual native focus
            // state on each bind. Its base set stays safe for frozen photos.
            long focus=Alloc(4096),cameraNode=Alloc(4096),wrapperNode=Alloc(4096),marked=Alloc(4096),markedCfg=Alloc(4096);
            void F(long address,float value)=>I(address,BitConverter.SingleToInt32Bits(value));
            long fs=focus+392; ulong focusNow=1000000; bool counterWorks=true;int invalidateIn=0;
            Q(focus+64,Fn((Counter)(output=>{Q(output,(long)focusNow);if(invalidateIn>0 && --invalidateIn==0)I(fs+12,2);return counterWorks?1:0;})));
            I(focus,120);Q(focus+16,c);Q(focus+24,p);Q(focus+128,1000000);
            I(fs,1);I(fs+8,1);I(fs+12,1);Q(fs+16,65536);Q(fs+24,cameraNode);Q(fs+32,camera);Q(fs+40,c);Q(fs+48,p);Q(fs+56,65536);
            Q(fs+64,1000000);I(fs+72,1);I(fs+76,2);F(fs+92,10);F(fs+116,1);
            Q(camera+0x88,wrapperNode);Q(wrapperNode+0x10,cameraNode);F(cameraNode+0x148,1);
            Q(markedCfg,333);I(markedCfg+8,1);I(markedCfg+12,4);I(markedCfg+16,1920);I(markedCfg+20,1008);Q(markedCfg+24,991);
            I(marked,1);Q(marked+8,markedCfg); F(marked+144,10);I(marked+148,1);Q(marked+152,65536);
            long markerCache=s+184+48;Q(markerCache,991);Q(markerCache+8,222);Q(markerCache+16,789);Q(markerCache+24,123);Q(markerCache+32,557);I(markerCache+40,1);I(s+100,2);
            Q(s+CameraSceneLayout.MarkerConfig,marked);Q(s+CameraSceneLayout.MarkerBase,set);Q(s+CameraSceneLayout.FocusShared,focus);
            Marshal.WriteByte((IntPtr)(camera+0x38),4);bind(s,command,pass,node,1);
            check(bound==557 && R(s+168)==marked,"valid drone world target selects highlighted display pipeline at the actual look-at point");
            I(fs,2);bind(s,command,pass,node,1);
            check(bound==557,"actual native rendering retains an explicit XYZ target after preview drag or coordinate entry");
            I(fs,1);
            I(s+96,1);bool steadyMarker=true;
            for(int i=0;i<1000;i++){I(fs+76,4+2*i);bind(s,command,pass,node,1);steadyMarker &= bound==557;}
            check(steadyMarker && builds==1,"1000 stable target frames reuse highlighted pipeline even while creation lock is held");I(s+96,0);
            void MarkerHidden(string name,Action change,Action restore)
            {change();bind(s,command,pass,node,1);check(bound==555,name);restore();}
            MarkerHidden("highlight hides when its independent switch clears the focus publication",()=>Q(s+CameraSceneLayout.FocusShared,0),()=>Q(s+CameraSceneLayout.FocusShared,focus));
            foreach(int status in new[]{0,2,3})
                MarkerHidden("highlight hides waiting, invalid or near-target state "+status,()=>I(fs+12,status),()=>I(fs+12,1));
            MarkerHidden("highlight waits for complete focus snapshot",()=>I(fs+76,1),()=>I(fs+76,2));
            MarkerHidden("highlight does not show a pending retarget generation",()=>I(fs+8,2),()=>I(fs+8,1));
            MarkerHidden("highlight hides during a busy focus configuration",()=>I(fs,-1),()=>I(fs,1));
            MarkerHidden("highlight hides after fixed-point switch is off",()=>I(fs,0),()=>I(fs,1));
            MarkerHidden("highlight rejects an unsupported target request mode",()=>I(fs,3),()=>I(fs,1));
            MarkerHidden("highlight rejects expired focus heartbeat",()=>I(focus,0),()=>I(focus,120));
            MarkerHidden("highlight hides while drone pose is locked",()=>I(focus+120,1),()=>I(focus+120,0));
            MarkerHidden("highlight waits until resume has been consumed by a native frame",()=>I(focus+120,2),()=>I(focus+120,0));
            MarkerHidden("highlight rejects stale focus clock",()=>focusNow=1300000,()=>focusNow=1000000);
            MarkerHidden("highlight rejects backward focus clock",()=>focusNow=999999,()=>focusNow=1000000);
            MarkerHidden("highlight rejects failed focus clock",()=>counterWorks=false,()=>counterWorks=true);
            MarkerHidden("highlight rejects missing clock frequency",()=>Q(focus+128,0),()=>Q(focus+128,1000000));
            MarkerHidden("highlight rejects another account's focus state",()=>Q(fs+48,p+8),()=>Q(fs+48,p));
            MarkerHidden("highlight rejects another scene's target",()=>Q(fs+56,65544),()=>Q(fs+56,65536));
            MarkerHidden("highlight rejects another camera node",()=>Q(fs+24,cameraNode+8),()=>Q(fs+24,cameraNode));
            MarkerHidden("highlight stays hidden in handheld view",()=>Marshal.WriteByte((IntPtr)(camera+0x38),1),()=>Marshal.WriteByte((IntPtr)(camera+0x38),4));
            MarkerHidden("highlight requires the actual displayed direction to match focus output",()=>F(cameraNode+0x140,1),()=>F(cameraNode+0x140,0));
            MarkerHidden("highlight rejects geometry compiled for an older world point",()=>F(fs+84,2),()=>F(fs+84,0));
            MarkerHidden("highlight rejects an outdated Z coordinate",()=>F(fs+92,-10),()=>F(fs+92,10));
            MarkerHidden("highlight hides at the target instead of inventing its screen projection",()=>F(cameraNode+0x138,10),()=>F(cameraNode+0x138,0));
            F(cameraNode+0x130,2); bind(s,command,pass,node,1);
            check(bound==557,"world point remains eligible off-axis; native projection determines its actual position"); F(cameraNode+0x130,0);
            MarkerHidden("highlight rejects stale capture revision",()=>I(marked+148,2),()=>I(marked+148,1));
            MarkerHidden("highlight rejects stale capture scene",()=>Q(marked+152,65544),()=>Q(marked+152,65536));
            MarkerHidden("highlight refuses a nonfinite target",()=>F(fs+84,float.NaN),()=>F(fs+84,0));
            MarkerHidden("highlight never mixes its display set with an unrelated base publication",()=>Q(s+CameraSceneLayout.MarkerBase,set+8),()=>Q(s+CameraSceneLayout.MarkerBase,set));
            invalidateIn=2;bind(s,command,pass,node,1);
            check(bound==555 && Marshal.ReadInt32((IntPtr)(fs+12))==2,
                "focus expiring during render bind hides marker while retaining cached ratio and grading without a native-scene flash");I(fs+12,1);
            long markerPhotoMailbox=Alloc(4096);Q(markerPhotoMailbox+32,CameraSceneLayout.NativePhoto);
            Q(s+CameraSceneLayout.PhotoMailbox,markerPhotoMailbox);Q(s+CameraSceneLayout.PhotoConfig,set);I(s+CameraSceneLayout.PhotoPrograms,1);
            for(int i=1;i<4;i++)I(s+CameraSceneLayout.PhotoPrograms+4*i,-1);
            I(s+CameraSceneLayout.PhotoFrame,100);I(r+0x17C0,100);bind(s,command,pass,node,1);
            check(bound==555 && R(s+168)==set,"saved photo uses its unmarked frozen pipeline even with a valid highlighted drone target");
            Q(s+CameraSceneLayout.PhotoMailbox,0);Q(s+CameraSceneLayout.PhotoConfig,0);
            for(int i=0;i<4;i++)I(s+CameraSceneLayout.PhotoPrograms+4*i,-1);
            // Route target geometry has its own lease. It must remain visible
            // while route playback suspends the independent focus controller.
            long routeMarker=Alloc(4096),routeScene=p+0x38+R(p+0x38),routeMap=m+0x4867000;
            byte[] mapText=System.Text.Encoding.UTF8.GetBytes("CurrentLevel=CandleSpace\n\0");Put(routeMap,mapText);
            uint mapHash=2166136261;foreach(byte value in mapText.TakeWhile(v=>v!=10&&v!=0))mapHash=unchecked((mapHash^value)*16777619);
            long routeCounter=Fn((Counter)(output=>{Q(output,(long)focusNow);return counterWorks?1:0;}));
            Put(routeMarker,CameraRouteMarker.Encode(new("CandleSpace",0,0,10),2,1,c,p,routeScene,camera,cameraNode,routeMap,mapHash,1000000,1000000,routeCounter));
            Q(marked+152,routeScene);Q(s+CameraSceneLayout.FocusShared,routeMarker);I(focus,0);I(fs,0);
            F(cameraNode+0x140,.6f);F(cameraNode+0x148,.8f);bind(s,command,pass,node,1);
            check(bound==557,"native route target marker works with focus disabled and arbitrary recorded camera direction");
            I(s+96,1);bool steadyRoute=true;
            for(int i=0;i<1000;i++){Q(routeMarker+88,1000000+i);focusNow=(ulong)(1000000+i);bind(s,command,pass,node,1);steadyRoute&=bound==557;}
            check(steadyRoute&&builds==1,"1000 route marker heartbeat refreshes preserve cached geometry without blinking or recompilation");I(s+96,0);focusNow=1000000;Q(routeMarker+88,1000000);
            MarkerHidden("route marker hides when its display switch clears publication",()=>I(routeMarker+12,0),()=>I(routeMarker+12,1));
            MarkerHidden("route marker rejects incomplete publication",()=>I(routeMarker+8,3),()=>I(routeMarker+8,2));
            MarkerHidden("route marker rejects another account",()=>Q(routeMarker+24,p+8),()=>Q(routeMarker+24,p));
            MarkerHidden("route marker rejects replaced scene",()=>Q(routeMarker+32,routeScene+8),()=>Q(routeMarker+32,routeScene));
            MarkerHidden("route marker rejects replaced camera node",()=>Q(routeMarker+48,cameraNode+8),()=>Q(routeMarker+48,cameraNode));
            MarkerHidden("route marker rejects another map",()=>I(routeMarker+64,(int)mapHash+1),()=>I(routeMarker+64,(int)mapHash));
            MarkerHidden("route marker rejects expired heartbeat",()=>focusNow=2500001,()=>focusNow=1000000);
            MarkerHidden("route marker hides outside drone view",()=>Marshal.WriteByte((IntPtr)(camera+0x38),1),()=>Marshal.WriteByte((IntPtr)(camera+0x38),4));
            MarkerHidden("route marker cannot display geometry from a previous target",()=>F(routeMarker+72,3),()=>F(routeMarker+72,0));
            Q(s+CameraSceneLayout.PhotoMailbox,markerPhotoMailbox);Q(s+CameraSceneLayout.PhotoConfig,set);I(s+CameraSceneLayout.PhotoPrograms,1);
            bind(s,command,pass,node,1);check(bound==555,"route target model is excluded from native saved photographs");
            Q(s+CameraSceneLayout.PhotoMailbox,0);Q(s+CameraSceneLayout.PhotoConfig,0);I(s+CameraSceneLayout.PhotoPrograms,-1);
            // Execute the actual compiled dynamic marker helper against Vulkan
            // stand-ins. Verify ABI, native layout compatibility and retired
            // frame slots without attaching to any game process.
            long gpu=s+CameraSceneLayout.MarkerGpu,mapped=Alloc(24576),groups=Alloc(4096),groupBits=Alloc(4096),nativeSets=Alloc(4096),nativeSetBits=Alloc(4096);
            I(b+0xD70,1);Q(b+0xD78,groups);Q(b+0xD80,groupBits);I(groupBits,1);
            // Match the observed native display group: resource kinds 0,3
            // with sparse layout IDs 7,33. These kinds are not set indices.
            Q(groups+0x1A8,700);Marshal.WriteByte((IntPtr)(groups+0x1B1),2);Marshal.WriteByte((IntPtr)(groups+0x191),3);
            I(groups+0x194,7);I(groups+0x198,33);Q(b+0x1E30,876);
            I(b+0x21B8,64);Q(b+0x21C0,nativeSets);Q(b+0x21C8,nativeSetBits);I(nativeSetBits,1<<7);I(nativeSetBits+4,2);
            Q(nativeSets+7*96+0x18,710);Q(nativeSets+33*96+0x18,711);
            int bufferCreates=0,layoutCreates=0,descriptorWrites=0,descriptorBinds=0;bool uniformFailure=false;
            Q(m+0x507AF60,Fn((Module)((dev,info,alloc,output)=>{
                bufferCreates++;if(dev!=123||Marshal.ReadInt32((IntPtr)info)!=12||R(info+24)!=24576||Marshal.ReadInt32((IntPtr)(info+32))!=16)throw new Exception("marker buffer ABI");
                if(uniformFailure)return -2;Q(output,800);return 0;})));
            Q(m+0x507B0F8,Fn((Requirements)((dev,buffer,output)=>{if(dev!=123||buffer!=800)throw new Exception("marker requirements");Q(output,24576);Q(output+8,256);I(output+16,2);} )));
            Q(m+0x507B158,Fn((MemoryProperties)((physical,output)=>{if(physical!=876)throw new Exception("marker physical device");Put(output,new byte[520]);I(output,2);I(output+4,1);I(output+12,6);} )));
            Q(m+0x507ADE0,Fn((Module)((dev,info,alloc,output)=>{if(Marshal.ReadInt32((IntPtr)info)!=5||R(info+16)!=24576||Marshal.ReadInt32((IntPtr)(info+24))!=1)throw new Exception("marker coherent allocation");Q(output,801);return 0;})));
            Q(m+0x507ADF0,Fn((BindMemory)((dev,buffer,memory,offset)=>dev==123&&buffer==800&&memory==801&&offset==0?0:-1)));
            Q(m+0x507B198,Fn((MapMemory)((dev,memory,offset,bytes,flags,output)=>{if(dev!=123||memory!=801||bytes!=24576||offset!=0||flags!=0)throw new Exception("marker map ABI");Q(output,mapped);return 0;})));
            Q(m+0x507AF88,Fn((Module)((dev,info,alloc,output)=>{long binding=R(info+24);if(Marshal.ReadInt32((IntPtr)info)!=32||Marshal.ReadInt32((IntPtr)(info+20))!=1||Marshal.ReadInt32((IntPtr)(binding+4))!=6||Marshal.ReadInt32((IntPtr)(binding+12))!=16)throw new Exception("marker descriptor layout");Q(output,802);return 0;})));
            Q(m+0x507AF80,Fn((Module)((dev,info,alloc,output)=>{if(Marshal.ReadInt32((IntPtr)info)!=33||Marshal.ReadInt32((IntPtr)(info+20))!=3||Marshal.ReadInt32((IntPtr)(info+24))!=1)throw new Exception("marker descriptor pool");Q(output,803);return 0;})));
            Q(m+0x507ADD8,Fn((AllocateSets)((dev,info,output)=>{long layouts=R(info+32);if(Marshal.ReadInt32((IntPtr)info)!=34||R(info+16)!=803||Marshal.ReadInt32((IntPtr)(info+24))!=3||R(layouts)!=802||R(layouts+16)!=802)throw new Exception("marker triple descriptors");for(int i=0;i<3;i++)Q(output+i*8,810+i);return 0;})));
            Q(m+0x507B1F8,Fn((UpdateSets)((dev,count,writes,copies,source)=>{long range=R(writes+48);int i=descriptorWrites++;if(count!=1||copies!=0||Marshal.ReadInt32((IntPtr)writes)!=35||R(writes+16)!=810+i||Marshal.ReadInt32((IntPtr)(writes+36))!=6||R(range)!=800||R(range+8)!=i*8192||R(range+16)!=6176)throw new Exception("marker uniform descriptor range");})));
            Q(m+0x507AFD0,Fn((Module)((dev,info,alloc,output)=>{long layouts=R(info+24);if(Marshal.ReadInt32((IntPtr)info)!=30||Marshal.ReadInt32((IntPtr)(info+20))!=3||Marshal.ReadInt32((IntPtr)(info+32))!=0||R(layouts)!=710||R(layouts+8)!=711||R(layouts+16)!=802)throw new Exception("marker must preserve exact native descriptor layouts");layoutCreates++;Q(output,900);return 0;})));
            Q(m+0x507AE10,Fn((BindSets)((cmd,point,layout,first,count,sets,dynamicCount,offsets)=>{if(cmd!=456||point!=0||layout!=900||first!=2||count!=1||R(sets)!=810+Marshal.ReadInt32((IntPtr)(b+0x2190))||dynamicCount!=0)throw new Exception("marker append set binding");descriptorBinds++;})));
            expectedModuleCode=markedCfg+32;createdPipeline=558;Q(markedCfg+24,992);I(marked+4,unchecked((int)0x80000000));
            I(r+0x17C0,200);I(b+0x2190,0);bind(s,command,pass,node,1);
            check(bound==558&&bufferCreates==1&&layoutCreates==1&&descriptorWrites==3&&descriptorBinds==1&&R(pi+104)==0,
                "live native kinds 0,3 with sparse layout IDs append marker set 2 while preserving both original layouts");
            float ReadFloat(long address)=>BitConverter.Int32BitsToSingle(Marshal.ReadInt32((IntPtr)address));
            check(ReadFloat(mapped)==0&&ReadFloat(mapped+8)==10,"initial dynamic marker uses exact world target");
            Marshal.WriteByte((IntPtr)(groups+0x1B1),3);bind(s,command,pass,node,1);
            check(bound==555,"unexpected native layout count safely preserves grading without binding an incompatible marker");
            Marshal.WriteByte((IntPtr)(groups+0x1B1),2);
            F(routeMarker+72,10);I(r+0x17C0,201);I(b+0x2190,1);renderTick=1116;bind(s,command,pass,node,1);float intermediate=ReadFloat(mapped+8192);
            check(bound==558&&intermediate>0&&intermediate<10&&ReadFloat(mapped)==0,
                "retarget smoothly advances on native frames without overwriting another in-flight uniform region");
            I(r+0x17C0,202);I(b+0x2190,2);renderTick=1132;bind(s,command,pass,node,1);
            check(ReadFloat(mapped+16384)>intermediate&&ReadFloat(mapped+16384)<10&&ReadFloat(mapped+8192)==intermediate,
                "triple native frame slots retain each submitted marker position until retired");
            I(r+0x17C0,203);Marshal.WriteByte((IntPtr)(b+0x2220+2*0x58+0x50),1);float previous=ReadFloat(mapped+16384);bind(s,command,pass,node,1);
            check(bound==555&&ReadFloat(mapped+16384)==previous,"unretired native slot keeps its GPU data and falls back to cached grading");
            Marshal.WriteByte((IntPtr)(b+0x2220+2*0x58+0x50),0);
            int initialBuilds=builds;bool smooth=true;
            for(int i=0;i<1000;i++){I(r+0x17C0,204+i);I(b+0x2190,i%3);renderTick=1148+(ulong)i*16;Q(s+48,(long)renderTick-100);bind(s,command,pass,node,1);smooth&=bound==558;}
            check(smooth&&Math.Abs(ReadFloat(mapped+16384)-10)<.001&&builds==initialBuilds&&bufferCreates==1&&layoutCreates==1,
                "1000 native marker frames settle smoothly without allocating shader, layout or uniform variants");
            Q(s+CameraSceneLayout.FocusShared,focus);I(focus,120);I(fs,2);I(focus+124,1);F(fs+84,-3);F(fs+88,2);
            F(cameraNode+0x140,0);F(cameraNode+0x148,1);
            I(r+0x17C0,1300);I(b+0x2190,1);renderTick=18000;Q(s+48,17900);bind(s,command,pass,node,1);
            check(bound==558&&ReadFloat(mapped+8192)==-3&&ReadFloat(mapped+8196)==2&&ReadFloat(mapped+8200)==10,
                "switching route preview to soft focus immediately binds the exact captured world target without inherited marker damping");
            bool fixedTarget=true;
            for(int i=0;i<120;i++)
            {
                F(cameraNode+0x130,MathF.Sin(i*.05f)*5);F(cameraNode+0x134,MathF.Cos(i*.05f)*2);
                // The rendered direction deliberately lags the ideal target.
                float yaw=i*.006f;F(cameraNode+0x140,MathF.Sin(yaw));F(cameraNode+0x148,MathF.Cos(yaw));
                F(fs+108,MathF.Sin(yaw));F(fs+116,MathF.Cos(yaw));
                int slot=i%3;I(b+0x2190,slot);I(r+0x17C0,1301+i);renderTick=18016+(ulong)i*16;Q(s+48,(long)renderTick-100);
                bind(s,command,pass,node,1);long uniform=mapped+slot*8192;
                fixedTarget&=bound==558&&ReadFloat(uniform)==-3&&ReadFloat(uniform+4)==2&&ReadFloat(uniform+8)==10;
            }
            check(fixedTarget&&builds==initialBuilds&&bufferCreates==1,
                "all three native GPU slots retain explicit dragged target XYZ while the drone translates and soft-follow direction changes");
            I(focus+124,0);F(fs+84,0);F(fs+88,0);F(fs+108,0);F(fs+116,1);
            F(cameraNode+0x130,0);F(cameraNode+0x134,0);F(cameraNode+0x140,0);F(cameraNode+0x148,1);
            I(focus,0);I(fs,0);Q(s+CameraSceneLayout.FocusShared,routeMarker);I(r+0x17C0,1203);
            int bindCount=descriptorBinds;Q(s+CameraSceneLayout.PhotoMailbox,markerPhotoMailbox);Q(s+CameraSceneLayout.PhotoConfig,set);I(s+CameraSceneLayout.PhotoPrograms,1);I(s+CameraSceneLayout.PhotoFrame,1203);bind(s,command,pass,node,1);
            check(bound==555&&descriptorBinds==bindCount,"dynamic world marker uniform is never bound for native photographs");
            Q(s+CameraSceneLayout.PhotoMailbox,0);Q(s+CameraSceneLayout.PhotoConfig,0);I(s+CameraSceneLayout.PhotoPrograms,-1);
            Q(routeMarker+24,p+8);bind(s,command,pass,node,1);check(bound==555&&descriptorBinds==bindCount,"dynamic target still rejects another account before GPU binding");Q(routeMarker+24,p);
            Put(gpu,new byte[1024]);uniformFailure=true;bind(s,command,pass,node,1);bind(s,command,pass,node,1);
            check(bound==555&&Marshal.ReadInt32((IntPtr)(gpu+4))==1&&bufferCreates==2&&Marshal.ReadInt32((IntPtr)(s+60))==0,
                "failed marker resources are bounded to one attempt and preserve active ratio and grading");
            Put(gpu,new byte[1024]);F(routeMarker+72,0);I(marked+4,0);Q(markedCfg+24,991);I(s+100,2);renderTick=1100;Q(s+48,1000);I(r+0x17C0,100);
            expectedModuleCode=cfg+32;createdPipeline=555;builds=moduleCreates=moduleDestroys=1;
            Q(s+CameraSceneLayout.MarkerConfig,0);Q(s+CameraSceneLayout.MarkerBase,0);Q(s+CameraSceneLayout.FocusShared,0);I(s+100,1);
            Marshal.WriteByte((IntPtr)(camera+0x38),1);
            foreach(byte mode in new byte[]{1,2,3,4,3,2,1}) {
                Marshal.WriteByte((IntPtr)(camera+0x38),mode);bind(s,command,pass,node,1);
                check(bound==555 && R(s+168)==set,"scene ratio survives native photography mode switch to "+mode);
            }
            void Fallback(string name,Action change,Action restore) {change();bound=0;bind(s,command,pass,node,1);check(bound==222,name);restore();}
            Fallback("scene mask ignores expired external heartbeat",()=>Q(s+48,-1000),()=>Q(s+48,1000));
            Fallback("scene mask ignores inactive camera",()=>Marshal.WriteByte((IntPtr)(camera+0x64),0),()=>Marshal.WriteByte((IntPtr)(camera+0x64),1));
            Fallback("scene mask ignores another owner",()=>Q(camera+0x48,p+8),()=>Q(camera+0x48,p));
            Fallback("scene mask stops when leaving photography mode",()=>Marshal.WriteByte((IntPtr)(camera+0x38),0),()=>Marshal.WriteByte((IntPtr)(camera+0x38),1));
            Fallback("scene mask excludes unknown photography modes",()=>Marshal.WriteByte((IntPtr)(camera+0x38),5),()=>Marshal.WriteByte((IntPtr)(camera+0x38),1));
            Fallback("scene mask never replaces screenshot or HUD programs",()=>I(descs+0x108,0),()=>I(descs+0x108,1));
            Fallback("scene mask rejects changed framebuffer size",()=>I(window+0xBC0,BitConverter.SingleToInt32Bits(1280)),()=>I(window+0xBC0,BitConverter.SingleToInt32Bits(1920)));
            Fallback("scene mask rejects replaced shader module",()=>Q(cfg,334),()=>Q(cfg,333));
            Fallback("scene mask disable returns native pipeline",()=>I(s+56,0),()=>I(s+56,1));
            Marshal.WriteByte((IntPtr)(camera+0x38),4);bind(s,command,pass,node,1);check(bound==555,"scene mask supports native drone photography");
            Q(cfg+24,778);fail=true;bind(s,command,pass,node,1);
            check(bound==222 && Marshal.ReadInt32((IntPtr)(s+60))==-1 && R(node+0x18)==222 && moduleDestroys==2,"failed Vulkan creation returns native pipeline and reports error without corrupting cache");
            I(s+60,0);fail=false;Q(cfg+24,777);
            // Exercise the actual register/stack bridge used at the native bind site.
            var wrapper=new List<byte>(Convert.FromHexString("555657534883EC48488D6C243048BE"));wrapper.AddRange(BitConverter.GetBytes(command));
            wrapper.AddRange(Convert.FromHexString("48BF"));wrapper.AddRange(BitConverter.GetBytes(pass));wrapper.AddRange(Convert.FromHexString("48BB"));wrapper.AddRange(BitConverter.GetBytes(node));
            wrapper.AddRange(Convert.FromHexString("C745040100000048B8"));wrapper.AddRange(BitConverter.GetBytes(bindThunk));wrapper.AddRange(Convert.FromHexString("FFE0"));
            int tail=wrapper.Count;wrapper.AddRange(Convert.FromHexString("4883C4485B5F5E5DC3"));Code(caller,wrapper.ToArray());
            Code(bindThunk,CameraSceneController.BindThunk(s,native+CameraSceneNativeCode.Bind,caller+tail));
            Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)caller)();check(bound==555,"native bind bridge preserves nonvolatile registers and passes descriptor on the stack");
            // Publish a second verified display program beside the first. Its
            // cached pipeline must coexist; alternating native program binds
            // must never wait for an external configuration poll.
            long cfg2=Alloc(4096);Q(cfg2,334);I(cfg2+8,2);I(cfg2+12,4);I(cfg2+16,1920);I(cfg2+20,1008);Q(cfg2+24,888);
            I(set,2);Q(set+16,cfg2);I(s+132,2);I(s+140,2);
            I(b+0xDE0,3);I(dbits,7);I(descs+0x210,2);I(b+0xF40,3);I(bits,7);Q(pool+0x350+0x88,334);
            long cache2=s+184+48;Q(cache2,888);Q(cache2+8,222);Q(cache2+16,789);Q(cache2+24,123);Q(cache2+32,556);I(cache2+40,2);I(s+100,2);
            I(s+96,1);bool alternation=true;
            for(int i=0;i<1000;i++) {bind(s,command,pass,node,(uint)(1+i%2));alternation &= bound==555+i%2;}
            check(alternation && R(s+6384)==0,"one publication supports alternating display programs while creation lock is held");
            I(s+96,0);
            long photoMailbox=Alloc(4096),nextSet=Alloc(4096);
            Q(s+CameraSceneLayout.PhotoMailbox,photoMailbox);Q(photoMailbox+32,CameraSceneLayout.NativePhoto);
            Q(s+CameraSceneLayout.PhotoConfig,set);I(s+CameraSceneLayout.PhotoFrame,101);I(r+0x17C0,101);
            I(s+CameraSceneLayout.PhotoPrograms,2);I(s+CameraSceneLayout.PhotoPrograms+4,-1);
            I(nextSet,1);Q(nextSet+8,cfg);Q(s+80,nextSet);I(s+56,0);
            bind(s,command,pass,node,2);
            check(bound==556,"in-flight photo uses its frozen filter after current filter is changed or disabled");
            bind(s,command,pass,node,1);check(bound==222,"disabling filter stops live display while preserving pending photo");
            Q(photoMailbox+32,0);bind(s,command,pass,node,2);
            check(bound==222,"ordinary screenshots never inherit an old camera photo filter");
            Q(photoMailbox+32,CameraSceneLayout.NativePhoto);I(r+0x17C0,500);bind(s,command,pass,node,2);
            check(bound==222,"expired photo filters fall back to the original screenshot pipeline");
            I(r+0x17C0,101);Q(camera+0x48,p+8);bind(s,command,pass,node,2);
            check(bound==222,"frozen photo filter still rejects another local owner");Q(camera+0x48,p);
            Q(s+CameraSceneLayout.PhotoConfig,nextSet);bind(s,command,pass,node,2);
            check(bound==222,"aspect-only snapshot without capture shader keeps photos free of framing blur");
            Q(s+CameraSceneLayout.PhotoConfig,set);
            long overflow=s+6392;Q(overflow,888);Q(overflow+8,222);Q(overflow+16,789);Q(overflow+24,123);Q(overflow+32,556);I(overflow+40,2);
            Q(cache2,0);I(s+100,129);I(s+96,1);
            bind(s,command,pass,node,2);
            check(bound==556,"filter strength cache reuses immutable pipeline beyond the original 128 slots");
            I(s+96,0);
            // Execute the actual compiled helper across both expandable cache
            // boundaries. Native handles are synthetic; no game is accessed.
            I(s+56,1); Q(s+80,nextSet); Q(cfg+24,999); I(s+100,512);
            I(s+CameraSceneLayout.PipelineLimit,512); I(s+60,0);
            int beforeGrowth=builds; bind(s,command,pass,node,1);
            check(bound==222 && Marshal.ReadInt32((IntPtr)(s+60))==14 && builds==beforeGrowth,
                "full initial cache reports capacity without creating an out-of-range pipeline");
            I(s+CameraSceneLayout.PipelineLimit,1024); bind(s,command,pass,node,1);
            long firstExtended=s+CameraSceneLayout.ExtendedCache;
            check(bound==555 && Marshal.ReadInt32((IntPtr)(s+60))==0 && Marshal.ReadInt32((IntPtr)(s+100))==513
                && R(firstExtended)==999 && R(firstExtended+32)==555 && builds==beforeGrowth+1,
                "render thread recovers capacity error and publishes the first extended cache entry after expansion");
            I(s+96,1); appliedBefore=R(s+72);
            Parallel.For(0,4,_=>{for(int i=0;i<250;i++)bind(s,command,pass,node,1);});
            check(bound==555 && builds==beforeGrowth+1 && R(s+72)-appliedBefore==1000,
                "four rendering threads reuse the expanded immutable cache without waiting on creation lock");
            I(s+96,0); I(s+CameraSceneLayout.PipelineLimit,CameraSceneLayout.MaxPipelineCapacity);
            I(s+100,CameraSceneLayout.MaxPipelineCapacity-1); Q(cfg+24,1000); bind(s,command,pass,node,1);
            long lastExtended=s+CameraSceneLayout.ExtendedCache+(CameraSceneLayout.MaxPipelineCapacity-513L)*48;
            check(bound==555 && R(lastExtended)==1000 && R(lastExtended+32)==555
                && Marshal.ReadInt32((IntPtr)(s+100))==CameraSceneLayout.MaxPipelineCapacity,
                "native cache can create and retrieve its final bounded pipeline slot");
            Q(cfg+24,1001); bind(s,command,pass,node,1);
            check(bound==222 && Marshal.ReadInt32((IntPtr)(s+60))==14,
                "native cache stops growth safely at the final capacity");
            Q(cfg+24,999); bind(s,command,pass,node,1);
            check(bound==555 && R(firstExtended)==999 && R(lastExtended)==1000,
                "revisiting an existing effect works at final capacity without modifying old pipeline handles");
            I(s+CameraSceneLayout.PipelineLimit,int.MaxValue); bind(s,command,pass,node,1);
            check(bound==222,"invalid native expansion limit never permits an out-of-bounds cache read");
        }
        finally {GC.KeepAlive(delegates);foreach(var block in blocks)VirtualFree(block,0,0x8000);}
    }
}

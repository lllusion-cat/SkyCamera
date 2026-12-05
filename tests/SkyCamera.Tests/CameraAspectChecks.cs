using System.Runtime.InteropServices;
using InfiniteEnergy.Camera;

internal static class CameraAspectChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Request(long renderer, long caller, int original);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Crop(long owner, long pixels, long args);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate long Resolution(long renderer, long dimensions, long backend);
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr at, nuint size, uint type, uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(IntPtr at, nuint size, uint type);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(IntPtr at, nuint size, uint protection, out uint old);
    internal static void Run(Action<bool, string> check)
    {
        foreach (var aspect in Enum.GetValues<CameraAspect>())
        {
            foreach (var (w,h) in new[] { (1920,1009), (1009,1920), (3840,2160), (1023,769) })
            {
                var crop = CameraAspects.Crop(w,h,aspect); var (n,d) = CameraAspects.Parts(aspect);
                check(crop.X>=0 && crop.Y>=0 && crop.X+crop.Width<=w && crop.Y+crop.Height<=h
                    && (n==0 || crop.Width*d==crop.Height*n), $"exact centered {aspect} crop inside {w}x{h}");
            }
        }
        var blocks = new List<IntPtr>();
        long Alloc(int size) { var p=VirtualAlloc(IntPtr.Zero,(nuint)size,0x3000,4); if(p==IntPtr.Zero)throw new Exception("alloc"); blocks.Add(p); return p.ToInt64(); }
        void Q(long p,long v)=>Marshal.WriteInt64((IntPtr)p,v);
        void I(long p,int v)=>Marshal.WriteInt32((IntPtr)p,v);
        void B(long p,byte v)=>Marshal.WriteByte((IntPtr)p,v);
        int R(long p)=>Marshal.ReadInt32((IntPtr)p);
        void Put(long p,byte[] v)=>Marshal.Copy(v,0,(IntPtr)p,v.Length);
        byte[] Get(long p,int n) { var b=new byte[n];Marshal.Copy((IntPtr)p,b,0,n);return b; }
        void Executable(long p) { if(!VirtualProtect((IntPtr)p,4096,0x20,out _))throw new Exception("protect"); }
        byte[] Bind(string s,long at)
        {
            var b=Convert.FromHexString(s);for(int i=0;i<=b.Length-8;i++)if(BitConverter.ToInt64(b,i)==0x1111222233334444){BitConverter.GetBytes(at).CopyTo(b,i);break;}return b;
        }
        try
        {
            long data=Alloc(4096),context=Alloc(4096),avatar=Alloc(0xc000),player=avatar+0x30,
                global=Alloc(4096),renderer=Alloc(0x60000),manager=Alloc(4096),state=Alloc(4096),
                pixels=Alloc(4096),args=Alloc(4096),native=Alloc(4096),requestCode=Alloc(4096),cropCode=Alloc(4096),bridge=Alloc(4096);
            long module=global-0x4728460;const long ct=0x23450000,pt=0x23460000;
            long owner=renderer+0x52640;
            Q(global,context);Q(context,ct);Q(context+0x330,avatar);Q(player,pt);B(player+0xB930,1);
            Q(context+0x1c0,renderer);Q(context+0x878,manager);Q(manager+0x70,state);Q(state+0x48,player);B(state+0x38,1);B(state+0x64,1);
            Q(data+8,context);Q(data+16,renderer);Q(data+64,player);Q(owner+0x10,native);
            var req=CameraAspectHookCode.Request(data,module,ct,pt);
            Put(requestCode,req); B(requestCode+req.Length-14,0xc3); // native instructions execute, then return instead of jumping into game
            var cro=CameraAspectHookCode.Crop(data,module);Put(cropCode,cro);B(cropCode+cro.Length-14,0xc3);
            Put(bridge,Bind("555641564883EC60488BEC48895538488BF1458BF048B84444333322221111FFD04883C460415E5E5DC3",requestCode));
            Put(bridge+256,Bind("5553565741544155415641574881ECC8010000488BEC488BF14C8BFA4D8BE8458B7500418B5D04418B7D08458B650C418B45108985B801000048B84444333322221111FFD04589751441895D184881C4C8010000415F415E415D415C5F5E5B5DC3",cropCode));
            Executable(requestCode);Executable(cropCode);Executable(bridge);
            var request=Marshal.GetDelegateForFunctionPointer<Request>((IntPtr)bridge);
            var crop=Marshal.GetDelegateForFunctionPointer<Crop>((IntPtr)(bridge+256));
            long caller=module+0xCB9BBE;
            void Arm(CameraAspect aspect=CameraAspect.Square)
            {
                Q(data,CameraAspects.Packed(aspect));I(data+24,100);I(renderer+0x17c0,101);
                Q(data+32,0);I(args,32);I(args+4,24);I(args+8,4);I(args+12,32*24*4);I(args+16,8);
                request(renderer,caller,1);
            }
            Arm();check(Marshal.ReadInt64((IntPtr)(data+32))==CameraAspects.Packed(CameraAspect.Square),"native shutter latches requested aspect");
            check(Marshal.ReadByte((IntPtr)(renderer+0x1086))==1 && Marshal.ReadByte((IntPtr)(renderer+0x1087))==1,"request hook preserves original native capture flags");
            void RejectRequest(string name,Action change,Action reset)
            { Arm();change();request(renderer,caller,1);check(Marshal.ReadInt64((IntPtr)(data+32))==0,name);reset(); }
            RejectRequest("stale renewal cannot arm a crop",()=>I(data+24,-1000),()=>I(data+24,100));
            RejectRequest("ordinary camera mode cannot arm a crop",()=>B(state+0x38,0),()=>B(state+0x38,1));
            RejectRequest("unknown camera mode cannot arm a crop",()=>B(state+0x38,5),()=>B(state+0x38,1));
            foreach(byte mode in new byte[]{1,2,3,4,3,2,1}) {
                B(state+0x38,mode);Arm();
                check(Marshal.ReadInt64((IntPtr)(data+32))==CameraAspects.Packed(CameraAspect.Square),"native shutter keeps selected ratio in photography mode "+mode);
            }
            RejectRequest("another actor cannot arm a crop",()=>Q(state+0x48,player+8),()=>Q(state+0x48,player));
            RejectRequest("changed context cannot arm a crop",()=>Q(global,context+8),()=>Q(global,context));
            Arm();request(renderer,caller+1,1);check(Marshal.ReadInt64((IntPtr)(data+32))==0,"non-camera screenshots keep native output");
            byte[] original=Enumerable.Range(0,32*24*4).Select(i=>(byte)(i*7+i/128)).ToArray();
            foreach(var aspect in Enum.GetValues<CameraAspect>().Where(a=>a!=CameraAspect.Native))
            {
                Arm(aspect);Put(pixels,original);Q(data,CameraAspects.Packed(CameraAspect.NineSixteen));
                crop(owner,pixels,args);var expected=CameraAspects.Crop(32,24,aspect);
                check(R(args+20)==expected.Width && R(args+24)==expected.Height,"native encoder receives latched dimensions for "+aspect);
                byte[] expectedPixels=Enumerable.Range(0,expected.Height).SelectMany(y=>original.Skip(((y+expected.Y)*32+expected.X)*4).Take(expected.Width*4)).ToArray();
                check(Get(pixels,expectedPixels.Length).SequenceEqual(expectedPixels),"native pixels crop without stretching for "+aspect);
                check(Get(pixels+original.Length,16).All(v=>v==0),"crop stays inside original allocation for "+aspect);
            }
            void RejectCrop(string name,Action change)
            { Arm();Put(pixels,original);change();crop(owner,pixels,args);check(Get(pixels,original.Length).SequenceEqual(original)&&R(args+20)==32&&R(args+24)==24,name); }
            RejectCrop("undersized raw buffer is untouched",()=>I(args+12,16));
            RejectCrop("unsupported pixel size is untouched",()=>I(args+8,3));
            RejectCrop("non-photo capture flags are untouched",()=>I(args+16,0));
            RejectCrop("expired shutter crop is ignored",()=>I(renderer+0x17c0,500));
            Arm();Q(data,0);Put(pixels,original);crop(owner,pixels,args);
            check(R(args+20)==24 && R(args+24)==24,"an in-flight photo retains its latched ratio after disabling");
            Arm(CameraAspect.Native);Put(pixels,original);crop(owner,pixels,args);
            check(Get(pixels,original.Length).SequenceEqual(original),"native aspect leaves complete photo untouched");
            float Quality() => BitConverter.Int32BitsToSingle(R(native+0xE0));
            check(Quality()==92,"ordinary native photos retain original JPEG quality 92");
            Q(data,CameraSceneLayout.NativePhoto); I(data+96,1); request(renderer,caller,1); I(data+96,0);
            Put(pixels,original);crop(owner,pixels,args);
            check(Quality()==100 && R(args+20)==32 && R(args+24)==24 && Get(pixels,original.Length).SequenceEqual(original),
                "high quality is frozen at shutter and raises JPEG quality without resampling full-frame pixels");
            Arm();I(data+96,1);request(renderer,caller,1);Put(pixels,original);crop(owner,pixels,args);
            check(Quality()==100 && R(args+20)==24 && R(args+24)==24,"high-quality native encoding composes with exact pixel crop");
            crop(owner,pixels,args);
            check(Quality()==92,"consumed high-quality photo cannot leak into another native capture");
            foreach(var rejected in new Action[] { ()=>I(args+16,0), ()=>I(args+12,16), ()=>I(renderer+0x17C0,500), ()=>Q(global,context+8) })
            {
                Arm(); I(data+96,1); request(renderer,caller,1); rejected();crop(owner,pixels,args);
                check(Quality()==92,"invalid capture keeps native encoder quality and bypasses enhancement");
                Q(global,context);
            }
            I(data+96,0);
            long scene=Alloc(CameraSceneLayout.StateBytes), firstSet=Alloc(4096), secondSet=Alloc(4096);
            Q(data+88,scene);Q(scene+80,firstSet);
            Arm();
            check(Marshal.ReadInt64((IntPtr)(scene+CameraSceneLayout.PhotoConfig))==firstSet
                && R(scene+CameraSceneLayout.PhotoFrame)==101,"native shutter freezes scene filter config and frame alongside ratio");
            Q(scene+80,secondSet);Q(data,CameraAspects.Packed(CameraAspect.NineSixteen));
            check(Marshal.ReadInt64((IntPtr)(scene+CameraSceneLayout.PhotoConfig))==firstSet,
                "subsequent filter and ratio changes cannot rewrite a requested photo's scene config");
            Q(data,CameraSceneLayout.NativePhoto);request(renderer,caller,1);
            check(Marshal.ReadInt64((IntPtr)(data+32))==CameraSceneLayout.NativePhoto
                && Marshal.ReadInt64((IntPtr)(scene+CameraSceneLayout.PhotoConfig))==secondSet,
                "native full-frame photos can latch a filter without enabling aspect crop");
            Put(pixels,original);crop(owner,pixels,args);
            check(Get(pixels,original.Length).SequenceEqual(original) && R(args+20)==32 && R(args+24)==24
                && Marshal.ReadInt64((IntPtr)(data+32))==0,"filter-only photo consumes request without cropping native dimensions");

            I(secondSet+4,150); I(data+104,200); I(data+96,0); request(renderer,caller,1);
            check(R(data+108)==150 && R(data+100)==1,
                "photo freezes scale and JPEG quality from its immutable shader set while newer controls are unpublished");
            I(secondSet+156,1); request(renderer,caller,1);
            check(R(data+164)==1,"photo scene precision freezes with its immutable shader publication");
            I(secondSet+156,0);
            check(R(data+164)==1,"later scene precision changes cannot alter an in-flight photo");
            I(secondSet+4,0); I(data+96,1); request(renderer,caller,1);
            check(R(data+108)==0 && R(data+100)==0,
                "a retained native-quality shader set cannot be paired with a newer high-resolution request");
            Q(data+88,0);

            long resolutionCode=Alloc(4096), resolutionBridge=Alloc(4096), dimensions=Alloc(4096),backend=Alloc(0x3000),table=Alloc(4096);
            Q(renderer+0x1840,backend);Q(backend,table);Q(table+0x130,resolutionBridge+512);
            var fakeWait=new List<byte>(Convert.FromHexString("49BA"));fakeWait.AddRange(BitConverter.GetBytes(data));
            fakeWait.AddRange(Convert.FromHexString("49898A98000000488BC483E00F418982A0000000B878563412C3"));Put(resolutionBridge+512,fakeWait.ToArray());
            byte[] resolution=CameraPhotoResolutionCode.Build(data,global,ct,pt,table,resolutionBridge+768);
            check(resolution.Length<1024,"photo resolution hook fits its fixed executable slot");Put(resolutionCode,resolution);
            var wrapper=new List<byte>(Convert.FromHexString("555641544883EC20488BEA488BF1498BC841BC01000000FF2500000000"));
            wrapper.AddRange(BitConverter.GetBytes(resolutionCode));Put(resolutionBridge,wrapper.ToArray());
            Put(resolutionBridge+768,Convert.FromHexString("4883C420415C5E5DC3"));
            Executable(resolutionCode);Executable(resolutionBridge);
            var render=Marshal.GetDelegateForFunctionPointer<Resolution>((IntPtr)resolutionBridge);
            void ArmResolution(int percent=200)
            {
                I(data+96,1);I(data+104,percent);Q(data,CameraSceneLayout.NativePhoto);
                I(data+24,100);I(renderer+0x17C0,101);request(renderer,caller,1);
                I(dimensions,1920);I(dimensions+4,1009);I(data+132,0);
            }
            ArmResolution();I(data+104,100);I(data+96,0);long result=render(renderer,dimensions,backend);
            check(result==0x12345678 && Marshal.ReadInt64((IntPtr)(data+152))==backend && R(data+160)==8 && R(data+144)==0,
                "photo resolution replays native GPU wait with aligned stack, original backend and return value");
            check(R(dimensions)==3840 && R(dimensions+4)==2018 && R(data+112)==1920 && R(data+116)==1009
                &&R(data+120)==3840 &&R(data+124)==2018 &&R(data+128)==1 &&R(data+108)==0,
                "shutter-frozen 2x requests genuinely larger native render targets without touching displayed camera state");
            render(renderer,dimensions,backend);
            check(R(dimensions)==3840 &&R(dimensions+4)==2018 &&R(data+128)==1,"a consumed photo scale cannot recursively upscale later screenshot calls");
            ArmResolution(150);render(renderer,dimensions,backend);
            check(R(dimensions)==2880 &&R(dimensions+4)==1513,"1.5x native rendering scales both axes before allocation");
            ArmResolution(100);render(renderer,dimensions,backend);
            check(R(dimensions)==1920 &&R(dimensions+4)==1009,"native resolution remains an independent quality option");
            void RejectResolution(string title,Action change,Action undo)
            {
                ArmResolution();change();int w=R(dimensions),h=R(dimensions+4),count=R(data+128);
                render(renderer,dimensions,backend);
                check(R(dimensions)==w &&R(dimensions+4)==h &&R(data+128)==count &&R(data+144)==0,title);undo();
            }
            RejectResolution("resolution ignores private monitor captures without a local shutter",()=>Q(data+32,0),()=>{});
            RejectResolution("resolution preserves native recording path",()=>B(renderer+0x10F4,1),()=>B(renderer+0x10F4,0));
            RejectResolution("resolution excludes panorama capture",()=>I(renderer+0x17AC,1),()=>I(renderer+0x17AC,0));
            RejectResolution("resolution excludes preexisting native crop requests",()=>Q(renderer+0x1780,1),()=>Q(renderer+0x1780,0));
            RejectResolution("resolution rejects acquired window images",()=>B(backend+0x219A,1),()=>B(backend+0x219A,0));
            RejectResolution("resolution rejects a replaced context",()=>Q(global,context+8),()=>Q(global,context));
            RejectResolution("resolution rejects expired photo ownership",()=>I(renderer+0x17C0,500),()=>I(renderer+0x17C0,101));
            RejectResolution("resolution rejects another local actor",()=>Q(data+64,player+8),()=>Q(data+64,player));
            RejectResolution("resolution rejects camera ownership changes",()=>Q(state+0x48,player+8),()=>Q(state+0x48,player));
            RejectResolution("resolution rejects inactive camera",()=>B(state+0x64,0),()=>B(state+0x64,1));
            RejectResolution("resolution rejects nonphotography cameras",()=>B(state+0x38,0),()=>B(state+0x38,1));
            RejectResolution("resolution checks unsigned width bounds before multiplication",()=>I(dimensions,-1),()=>{});
            RejectResolution("resolution checks unsigned height bounds before multiplication",()=>I(dimensions+4,int.MaxValue),()=>{});
            RejectResolution("resolution bounds total render pixels",()=>{I(dimensions,3840);I(dimensions+4,2160);},()=>{});
            check(R(data+132)==1,"oversized photos retain native dimensions and publish a size-limit fallback");
            foreach(byte mode in new byte[]{1,2,3,4})
            { B(state+0x38,mode);ArmResolution();render(renderer,dimensions,backend);check(R(dimensions)==3840,"high-resolution photo supports native camera mode "+mode); }
            B(state+0x38,1);Q(data+32,0);

            long sceneCode=Alloc(4096),sceneBridge=Alloc(4096),window=Alloc(4096);
            const long photoReturn=0x12345000;
            var sceneHook=CameraPhotoSceneCode.Build(data,photoReturn,sceneBridge+512);
            Put(sceneCode,sceneHook);B(sceneBridge+512,0xc3);
            // Synthetic native target-builder frame, including its saved caller.
            var sw=new List<byte>(Convert.FromHexString("5556534881ECA0000000488BEC0F29B5800000000F29BD90000000488BF1488BDAC4C17A1030C4C17A107804498B40084889456848B8"));
            sw.AddRange(BitConverter.GetBytes(sceneCode));sw.AddRange(Convert.FromHexString("FFD00F28B5800000000F28BD900000004881C4A00000005B5E5DC3"));
            Put(sceneBridge,sw.ToArray());Executable(sceneCode);Executable(sceneBridge);
            var sceneRender=Marshal.GetDelegateForFunctionPointer<Resolution>((IntPtr)sceneBridge);
            void F(long at,float value)=>Put(at,BitConverter.GetBytes(value));
            void PrepareScene()
            {
                Q(data+32,CameraSceneLayout.NativePhoto);I(data+100,1);I(data+164,1);I(data+132,0);
                I(data+120,3840);I(data+124,2018);
                F(window+0xb9c,1920);F(window+0xba0,1009);F(dimensions,3840);F(dimensions+4,2018);
                Q(dimensions+8,photoReturn);
            }
            PrepareScene();sceneRender(renderer,window,dimensions);
            check(R(renderer+0x1028)==BitConverter.SingleToInt32Bits(3840f) && R(renderer+0x102c)==BitConverter.SingleToInt32Bits(2018f)
                &&R(data+168)==1 &&R(data+184)==0,"native photo scene and HDR target sizes genuinely match enlarged output dimensions");
            check(R(window+0xb9c)==BitConverter.SingleToInt32Bits(1920f) &&R(window+0xba0)==BitConverter.SingleToInt32Bits(1009f),
                "photo scene enhancement never changes the window dimensions");
            foreach(var reject in new Action[]{()=>I(data+164,0),()=>Q(data+32,0),()=>I(data+100,0),()=>I(data+132,1),()=>I(data+120,2880),()=>Q(data+16,renderer+8),()=>Q(dimensions+8,photoReturn+8)})
            {
                PrepareScene();Q(data+16,renderer);reject();int count=R(data+168);sceneRender(renderer,window,dimensions);
                check(R(renderer+0x1028)==BitConverter.SingleToInt32Bits(1920f) &&R(renderer+0x102c)==BitConverter.SingleToInt32Bits(1009f)
                    &&R(data+168)==count &&R(data+184)==0,"inactive, foreign, fallback or mismatched scene rebuild preserves native target dimensions");
            }
            PrepareScene();Q(data+16,renderer);sceneRender(renderer,window,dimensions);
            F(dimensions,1920);F(dimensions+4,1009);sceneRender(renderer,window,dimensions);
            check(R(renderer+0x1028)==BitConverter.SingleToInt32Bits(1920f) &&R(renderer+0x102c)==BitConverter.SingleToInt32Bits(1009f),
                "native window rebuild restores scene sampling after the enlarged photo");
        }
        finally { foreach(var block in blocks)VirtualFree(block,0,0x8000); }
    }
}

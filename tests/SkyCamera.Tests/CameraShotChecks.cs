using System.Numerics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraShotChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Invoke(long camera,long context,long node,float fov);
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr p,nuint size,uint type,uint protect);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(IntPtr p,nuint size,uint type);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(IntPtr p,nuint size,uint protect,out uint old);
    internal static void Run(Action<bool,string> check)
    {
        var pose=new CameraRigPose(100,200,300,0.6f,0,0.8f,0.25f,0.7f,0.3f,0.8f,0.6f);
        var look=new CameraShotLook(true,CameraAspect.Square,CameraFilter.OldMovie,77,
            new CameraProfessional { Enabled=true,Temperature=7400,Tint=15,ExposureThirds=3,Contrast=25,Iso=800,Shutter=500,
                Metering=CameraMetering.Spot,Guides=CameraGuides.Thirds,HueDegrees=23,HslSaturation=-17,HslLightness=9,
                MasterCurve=CameraToneCurve.Identity.Insert(366,410,out _),RedCurve=CurveFixtures.LegacyIdentity.Move(4,540,620),
                GreenCurve=CurveFixtures.LegacyIdentity.Move(1,140,110),BlueCurve=CurveFixtures.LegacyIdentity.Move(7,866,910) },
            new CameraPhotoQuality { Enabled=true,Detail=73 });
        var shot=new CameraShot(Guid.NewGuid(),"侧面机位", "CandleSpace",pose,look);
        var target=new GameProcessIdentity(4321,12345,"Sky","C:/shots/Sky.exe","");
        string root=Path.Combine(Path.GetTempPath(),"SkyCamera-shot-check-"+Guid.NewGuid().ToString("N"));
        bool Rejected(Action action) { try {action();return false;}catch(Exception ex) when(ex is ArgumentException or System.IO.InvalidDataException or System.Text.Json.JsonException) {return true;} }
        try
        {
            var store=new CameraShotStore(target,root); store.Save(new[]{shot});
            check(store.Load().Single()==shot,"shot storage round-trips position, optics, filter, quality, every RGB curve and professional setting");
            check(new CameraShotStore(target,root).Load().Single()==shot,"reopening a tool against the same running account preserves named shots");
            check(new CameraShotStore(target with{CreatedFileTime=12346},root).Load().Length==0
                && new CameraShotStore(target with{ProcessId=4322},root).Load().Length==0,
                "another game session or account cannot inherit a shot library from a shared installation");
            foreach(var filter in new[]{CameraFilter.Impact,CameraFilter.FishEye,CameraFilter.Cartoon})
            {
                var special=shot with{Look=look with{Filter=filter,FilterStrength=83}};
                store.Save(new[]{special});
                check(new CameraShotStore(target,root).Load().Single()==special,
                    "saved shot restores special filter and strength: "+filter);
            }
            store.Save(new[]{shot});
            foreach(var bad in new[]{pose with{X=float.NaN},pose with{Zoom=1.1f},pose with{Brightness=-1},pose with{Blur=float.NaN},pose with{ForwardZ=0},pose with{Roll=4}})
                check(Rejected(bad.Validate),"invalid saved rig is rejected before a native request: "+bad);
            check(Rejected(()=>store.Save(new[]{shot,shot})) && store.Load().Single()==shot,"duplicate identities do not overwrite the valid shot file");
            check(Rejected(()=>CameraShot.ValidName("\n")) && Rejected(()=>CameraShot.ValidName(new string('x',41))),"shot names reject empty, control and oversized input");
            check(CameraShot.UniqueName(shot.Name, new[] { shot }) == shot.Name + "（2）"
                && CameraShot.UniqueName(shot.Name, new[] { shot }, shot.Id) == shot.Name,
                "new shots disambiguate reused names while renaming the selected shot can preserve its name");
            check(CameraShot.UniqueName(new string('x', 40), new[] { shot with { Name = new string('x', 40) } }).Length == 40,
                "automatic name suffixes preserve the existing forty-character limit");
            check(CameraShot.UniqueName(shot.Name+"（2）", new[]{shot,shot with{Id=Guid.NewGuid(),Name=shot.Name+"（2）"}}) == shot.Name+"（3）",
                "repeated recording advances the name suffix without nesting generated suffixes");
            string path=Directory.GetFiles(root,"*.json").Single();
            var legacyCurve=CurveFixtures.LegacyIdentity.Move(4,510,610);
            var legacyShot=shot with{Look=look with{Professional=look.Professional with{MasterCurve=legacyCurve}}};
            store.Save(new[]{legacyShot});
            string saved=File.ReadAllText(path);
            string[] names={"Black","DeepShadows","Shadows","LowMidtones","Midtones","HighMidtones","Lights","HighLights","White"};
            string old=System.Text.Json.JsonSerializer.Serialize(names.Select((name,i)=>(name,point:legacyCurve.Points[i])).ToDictionary(p=>p.name,p=>p.point));
            var oldDocument=System.Text.Json.Nodes.JsonNode.Parse(saved);
            oldDocument["Shots"][0]["Look"]["Professional"]["MasterCurve"]=System.Text.Json.Nodes.JsonNode.Parse(old);
            string legacyFile=oldDocument.ToJsonString(); File.WriteAllText(path,legacyFile);
            check(legacyFile!=saved && store.Load().Single()==legacyShot && File.ReadAllText(path)==legacyFile,"old named curve library loads without rewriting user files");
            File.WriteAllText(path,"{bad");
            check(Rejected(()=>store.Load()) && File.ReadAllText(path)=="{bad","corrupt library is preserved for recovery");
        }
        finally { if(Directory.Exists(root))Directory.Delete(root,true); }

        var allocations=new List<IntPtr>();
        long Alloc(int n=4096) {var p=VirtualAlloc(IntPtr.Zero,(nuint)n,0x3000,4);if(p==IntPtr.Zero)throw new Exception("shots alloc");allocations.Add(p);return p.ToInt64();}
        void Q(long at,long value)=>Marshal.WriteInt64((IntPtr)at,value);
        void I(long at,int value)=>Marshal.WriteInt32((IntPtr)at,value);
        void F(long at,float value)=>I(at,BitConverter.SingleToInt32Bits(value));
        void B(long at,byte value)=>Marshal.WriteByte((IntPtr)at,value);
        int R(long at)=>Marshal.ReadInt32((IntPtr)at);
        float RF(long at)=>BitConverter.Int32BitsToSingle(R(at));
        byte[] Read(long at,int length) {var bytes=new byte[length];Marshal.Copy((IntPtr)at,bytes,0,length);return bytes;}
        void Put(long at,byte[] bytes)=>Marshal.Copy(bytes,0,(IntPtr)at,bytes.Length);
        void Executable(long at,int n) {if(!VirtualProtect((IntPtr)at,(nuint)n,0x20,out _))throw new Exception("shot protect");}
        try
        {
            long data=Alloc(),context=Alloc(),avatar=Alloc(0xC000),player=avatar+0x30,camera=Alloc(),manager=Alloc(),wrapper=Alloc(),node=Alloc(),global=Alloc(),code=Alloc(CameraHookCode.AllocationBytes),caller=Alloc(),map=Alloc(),clock=Alloc(),ticks=Alloc();
            long scene=avatar+0x1000,module=map-0x4867000;
            const long ct=0x12340000,pt=0x12350000;
            Q(global,context);Q(context,ct);Q(context+0x330,avatar);Q(player,pt);B(player+0xB930,1);
            Q(player+0x38,scene-player-0x38);Q(context+0x878,manager);Q(manager+0x70,camera);Q(camera+0x48,player);B(camera+0x38,4);B(camera+0x64,1);
            Q(camera+0x88,wrapper);Q(wrapper+0x10,node);Q(data+16,context);Q(data+24,player);
            Put(map,Encoding.UTF8.GetBytes("CurrentLevel=CandleSpace\n\0"));
            var clockCode=new List<byte>(Convert.FromHexString("48B8"));clockCode.AddRange(BitConverter.GetBytes(ticks));
            clockCode.AddRange(Convert.FromHexString("488B10488911B801000000C3"));Put(clock,clockCode.ToArray());Executable(clock,4096);Q(data+64,clock);Q(data+128,1000000);Q(ticks,1000000);
            Put(code,CameraHookCode.Build(data,global,ct,pt,code+4000,code+8192+CameraZoomNativeCode.Smooth));
            Put(code+8192,CameraZoomNativeCode.Bytes);B(code+4000,0xC3);Executable(code,CameraHookCode.AllocationBytes);
            var call=new List<byte>(Convert.FromHexString("5641544889CE4989D44C89C00F28CB49BB"));call.AddRange(BitConverter.GetBytes(code));
            call.AddRange(Convert.FromHexString("41FFD3415C5EC3"));Put(caller,call.ToArray());Executable(caller,4096);
            var invoke=Marshal.GetDelegateForFunctionPointer<Invoke>((IntPtr)caller);
            float coefficient=BitConverter.Int32BitsToSingle(unchecked((int)0xBFBCFF8B));
            void Frame(long elapsed=10000) {Q(ticks,Marshal.ReadInt64((IntPtr)ticks)+elapsed);invoke(camera,context,node,MathF.PI/2+coefficient*RF(camera+0x134));}
            Vector3 Position()=>new(RF(node+0x130),RF(node+0x134),RF(node+0x138));
            Vector3 Direction()=>new(RF(node+0x140),RF(node+0x144),RF(node+0x148));
            void Raw(Vector3 p,Vector3? d=null)
            {
                F(node+0x130,p.X);F(node+0x134,p.Y);F(node+0x138,p.Z);I(node+0x13C,0x13572468);
                var v=d??Vector3.UnitZ;F(node+0x140,v.X);F(node+0x144,v.Y);F(node+0x148,v.Z);I(node+0x14C,0x24681357);
            }
            bool autoFrame=true;
            var protocol=new CameraShotProtocol(Read,(at,bytes)=>{Put(at,bytes);if(autoFrame && at==data+576 && bytes.Length==4 && BitConverter.ToInt32(bytes) is >=1 and <=3)Frame();},data,module);
            CameraRigPose Execute(int cmd,CameraRigPose p=null)=>protocol.Execute(cmd,context,player,scene,camera,node,"CandleSpace",p,CancellationToken.None);
            Raw(new(12,34,56),new(.6f,0,.8f));F(node+0x154,-.25f);F(camera+0x108,.9f);F(camera+0x128,.9f);F(camera+0x134,.4f);F(camera+0x154,.3f);F(camera+0x164,.8f);
            var captured=Execute(1);
            check(new Vector3(captured.X,captured.Y,captured.Z)==new Vector3(12,34,56) && Math.Abs(captured.Zoom-.4f)<.00001 && captured.Blur==.3f && captured.Brightness==.8f && captured.Roll==.25f,
                "production hook captures composed photo-node roll instead of the unused drone angular roll");
            F(data+4,.69f);Raw(new(1,2,3));Execute(2,pose);
            check(protocol.Active && Position()==new Vector3(100,200,300) && Direction()==new Vector3(.6f,0,.8f),"switch applies the selected world pose on the native frame");
            check(Math.Abs(RF(camera+0x120)-MathF.Atan2(.6f,.8f))<.00001 && RF(camera+0x128)==.25f
                && RF(camera+0x134)==.7f && RF(camera+0x130)==.7f && RF(camera+0x138)==0
                && RF(camera+0x150)==.3f && RF(camera+0x154)==.3f && RF(camera+0x158)==0
                && RF(camera+0x160)==.8f && RF(camera+0x164)==.8f && RF(camera+0x168)==0,
                "switch seeds native angular, optical and exposure targets plus damping without fighting controller polling");
            check(Math.Abs(RF(node+0x150)-(MathF.PI/2+coefficient*.7f+.69f*.3f))<.00001,
                "recalled zoom uses the selected wide-angle curve immediately");
            check(RF(node+0x154)==-pose.Roll,"recalled roll reaches the native LookAt composer with the viewing-axis sign conversion");
            for(int frame=0;frame<1000;frame++) {Raw(new(1+frame*.001f,2,3));I(data,120);Frame();}
            check(Vector3.Distance(Position(),new(100.999f,200,300))<.0001f && protocol.Active,"1000 native flight frames retain the virtual location without offset accumulation or snapback");
            Raw(new(1.999f,2,3));F(node+0x154,0);I(data,120);Frame();
            check(RF(node+0x154)==-pose.Roll,"virtual flight republishes visible roll when native updates replace the photo-node input");
            Raw(new(2,2,3));captured=Execute(1);
            check(Math.Abs(captured.X-101)<.0001 && captured.Y==200 && captured.Z==300,"recording after a switch captures the displayed virtual position");
            Raw(new(3,2,3));Execute(2,pose with{X=-50,Y=25,Z=10});Raw(new(4,2,3));I(data,120);Frame();
            check(Position()==new Vector3(-49,25,10),"repeated switching computes offsets from fresh native input rather than the previous virtual output");
            check(R(node+0x13C)==0x13572468 && R(node+0x14C)==0x24681357 && Marshal.ReadInt64((IntPtr)(player+0x38))==scene-player-0x38,
                "shot handling preserves fourth vector lanes and never teleports the actor");
            Raw(new(4,2,3));Execute(3);Raw(new(5,2,3));I(data,120);Frame();
            check(!protocol.Active && Position()==new Vector3(5,2,3),"reset releases virtual translation and leaves subsequent native flight untouched");
            Raw(new(1,2,3));Execute(2,pose);Put(map,Encoding.UTF8.GetBytes("CurrentLevel=Prairie\n\0"));Raw(new(1,2,3));I(data,120);Frame();
            check(!protocol.Active && Position()==new Vector3(1,2,3),"map text changes invalidate the offset even if heap scene identity is reused");
            check(Rejected(()=>Execute(2,pose)),"managed map mismatch rejects a switch before publishing any command");
            Put(map,Encoding.UTF8.GetBytes("CurrentLevel=CandleSpace\n\0"));
            foreach(int guard in Enumerable.Range(0,5))
            {
                Raw(new(1,2,3));Execute(2,pose);
                if(guard==0)B(camera+0x38,1);
                if(guard==1)Q(player+0x38,scene-player-0x38+16);
                if(guard==2)I(data,0);
                if(guard==3)Q(data+16,context+16);
                Raw(guard==4?new(100,2,3):new(1,2,3));if(guard!=2)I(data,120);Frame();
                check(!protocol.Active,"native virtual rig clears on mode/scene/heartbeat/owner/spatial discontinuity: "+guard);
                B(camera+0x38,4);Q(player+0x38,scene-player-0x38);Q(data+16,context);
            }
            Raw(new(1,2,3));Execute(2,pose);I(data+392,1);I(data+404,1);I(data+108,1);I(data+188,1);I(data+276,1);
            Raw(new(1,2,3));Execute(2,pose);
            check(R(data+404)==2 && R(data+512)==12 && R(data+108)==0 && R(data+188)==0 && R(data+276)==0,
                "shot switch invalidates the old focus and resets independent damping histories");
            I(data+392,0);Raw(new(1,2,3));Execute(3);
            // Owner mismatch reaches the helper but is refused before all writes.
            Raw(new(1,2,3));
            check(Rejected(()=>protocol.Execute(2,context,player,scene+16,camera,node,"CandleSpace",pose,CancellationToken.None)) && !protocol.Active && Position()==new Vector3(1,2,3),
                "native scene revalidation refuses stale requests without changing the camera");
            using var cancelled=new CancellationTokenSource();cancelled.Cancel();
            bool wasCancelled=false;try{protocol.Execute(2,context,player,scene,camera,node,"CandleSpace",pose,cancelled.Token);}catch(OperationCanceledException){wasCancelled=true;}
            check(wasCancelled && R(data+576)==0 && !protocol.Active,"cancel before publication leaves no latent switch");
            autoFrame=false;
            using var delayedCancel=new CancellationTokenSource(30);wasCancelled=false;
            try{protocol.Execute(2,context,player,scene,camera,node,"CandleSpace",pose,delayedCancel.Token);}catch(OperationCanceledException){wasCancelled=true;}
            Raw(new(1,2,3));I(data,120);Frame();
            check(wasCancelled && R(data+576)==0 && !protocol.Active && Position()==new Vector3(1,2,3),"cancel while awaiting a frame disarms the mailbox and cannot switch on a later frame");
            autoFrame=true;
            foreach (int fps in CameraRecordingRates.Values)
            {
                Raw(new(1,2,3));Execute(2,pose);
                for(int frame=0;frame<fps;frame++) {Raw(new(1+2f*(frame+1)/fps,2,3));I(data,120);Frame(1000000/fps);}
                check(Vector3.Distance(Position(),new(102,200,300))<.0001f && protocol.Active,"virtual flight retains the selected point without time-dependent translation at "+fps+" FPS");
            }
            int heartbeat=R(data);long otherCamera=Alloc(),otherNode=Alloc();
            invoke(otherCamera,context,otherNode,.7f);
            check(protocol.Active && R(data)==heartbeat && RF(otherNode+0x150)==.7f,"unrelated camera calls preserve the active virtual rig and do not spend its heartbeat");
            I(data+264,1);F(data+268,.5f);I(data+136,1);F(data+140,.5f);F(data+152,14f/60);I(data+56,1);F(data+60,.5f);
            Raw(new(3,2,3));I(data,120);Frame();Raw(new(7,2,3),Vector3.UnitX);F(camera+0x134,.2f);
            captured=Execute(1);
            check(Math.Abs(captured.X-Position().X)<.00001 && captured.X<106 && captured.X>102
                && Vector3.Distance(new(captured.ForwardX,captured.ForwardY,captured.ForwardZ),Direction())<.00001
                && captured.ForwardZ>0 && Math.Abs(captured.FieldOfView-RF(node+0x150))<.00001,
                "capture with all damping active records the displayed smoothed position, angle and focal length rather than raw input");
            I(data+264,0);I(data+136,0);I(data+56,0);Raw(new(7,2,3));Execute(3);
            B(camera+0x38,1);
            check(Rejected(()=>Execute(1)) && Rejected(()=>Execute(2,pose)) && !protocol.Active,"native capture and recall independently reject handheld mode even if a stale UI request reaches the worker");
            B(camera+0x38,4);
            Put(map,Encoding.UTF8.GetBytes("CurrentLevel=CandleSpace\n"+new string('x',104)));
            Raw(new(1,2,3));Execute(2,pose);
            Put(map+25,Encoding.UTF8.GetBytes("other diagnostic state changed"));Raw(new(1,2,3));I(data,120);Frame();
            check(protocol.Active && Position()==new Vector3(100,200,300),"native newline-terminated map records do not require a null terminator or include unrelated following diagnostics in map identity");
            CameraRouteChecks.Native(check,data,context,player,scene,camera,node,map,module,Read,Put,Frame);
        }
        finally {foreach(var p in allocations)VirtualFree(p,0,0x8000);}
    }
}

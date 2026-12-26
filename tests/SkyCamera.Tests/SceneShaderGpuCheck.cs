using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using InfiniteEnergy.Camera;

// Explicit offline GPU check: uses a separate Vulkan device, never the game.
// The driver compiles every transformed display shader and all supported ratios.
internal static class SceneShaderGpuCheck
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Enumerate(IntPtr instance,ref uint count,IntPtr devices);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void QueueProperties(IntPtr physical,ref uint count,IntPtr props);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int CreateDevice(IntPtr physical,IntPtr info,IntPtr alloc,out IntPtr device);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Create(IntPtr device,IntPtr info,IntPtr alloc,out ulong handle);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Pipelines(IntPtr device,ulong cache,uint count,IntPtr info,IntPtr alloc,out ulong pipeline);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Destroy(IntPtr device,ulong handle,IntPtr alloc);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void DestroyRoot(IntPtr root,IntPtr alloc);
    [DllImport("vulkan-1.dll")] private static extern int vkCreateInstance(IntPtr info,IntPtr allocator,out IntPtr instance);
    [DllImport("vulkan-1.dll",CharSet=CharSet.Ansi)] private static extern IntPtr vkGetInstanceProcAddr(IntPtr instance,string name);
    private sealed class Arena:IDisposable
    {
        private readonly List<IntPtr> _blocks=new();
        internal IntPtr New(int n,int type=-1) {var p=Marshal.AllocHGlobal(n);_blocks.Add(p);Marshal.Copy(new byte[n],0,p,n);if(type>=0)I(p,0,type);return p;}
        internal IntPtr Data(byte[] b) {var p=New(b.Length);Marshal.Copy(b,0,p,b.Length);return p;}
        public void Dispose(){foreach(var p in _blocks)Marshal.FreeHGlobal(p);}
    }
    private static void I(IntPtr p,int off,int n)=>Marshal.WriteInt32(p,off,n);
    private static void Q(IntPtr p,int off,ulong n)=>Marshal.WriteInt64(p,off,(long)n);
    private static void P(IntPtr p,int off,IntPtr n)=>Marshal.WriteIntPtr(p,off,n);
    private static void Ok(int r,string operation){if(r!=0)throw new Exception(operation+": VkResult "+r);}
    internal static int Run(string[] args)
    {
        if(args.Length!=3)return 2;
        string folder=Path.GetFullPath(args[2]);Directory.CreateDirectory(folder);
        using var arena=new Arena();IntPtr instance=IntPtr.Zero,device=IntPtr.Zero;ulong layout=0,set=0,markerSet=0,renderpass=0,vertex=0;
        T Fn<T>(string name)where T:Delegate=>Marshal.GetDelegateForFunctionPointer<T>(vkGetInstanceProcAddr(instance,name));
        Create createShader=null;Destroy destroyShader=null,destroyPipeline=null;var results=new List<object>();
        try
        {
            var app=arena.New(48,0);I(app,44,(1<<22)|(2<<12));var ici=arena.New(64,1);P(ici,24,app);Ok(vkCreateInstance(ici,IntPtr.Zero,out instance),"instance");
            uint count=0;var enumerate=Fn<Enumerate>("vkEnumeratePhysicalDevices");Ok(enumerate(instance,ref count,IntPtr.Zero),"physical count");
            if(count==0)throw new Exception("No Vulkan GPU");var devices=arena.New((int)count*8);Ok(enumerate(instance,ref count,devices),"physical");var physical=Marshal.ReadIntPtr(devices);
            uint queues=0;var props=Fn<QueueProperties>("vkGetPhysicalDeviceQueueFamilyProperties");props(physical,ref queues,IntPtr.Zero);var qp=arena.New((int)queues*24);props(physical,ref queues,qp);
            int queue=-1;for(int i=0;i<queues;i++)if((Marshal.ReadInt32(qp,i*24)&1)!=0){queue=i;break;}if(queue<0)throw new Exception("No graphics queue");
            var priority=arena.New(4);I(priority,0,BitConverter.SingleToInt32Bits(1));var qci=arena.New(40,2);I(qci,20,queue);I(qci,24,1);P(qci,32,priority);
            var dci=arena.New(72,3);I(dci,20,1);P(dci,24,qci);Ok(Fn<CreateDevice>("vkCreateDevice")(physical,dci,IntPtr.Zero,out device),"device");
            createShader=Fn<Create>("vkCreateShaderModule");destroyShader=Fn<Destroy>("vkDestroyShaderModule");destroyPipeline=Fn<Destroy>("vkDestroyPipeline");
            ulong Shader(byte[] bytes){var ci=arena.New(40,15);Q(ci,24,(ulong)bytes.Length);P(ci,32,arena.Data(bytes));Ok(createShader(device,ci,IntPtr.Zero,out ulong result),"shader module");return result;}
            var bindings=arena.New(9*24);for(int i=0;i<9;i++){I(bindings,i*24,i);I(bindings,i*24+4,i<3?6:1);I(bindings,i*24+8,1);I(bindings,i*24+12,0x11);}
            var sci=arena.New(32,32);I(sci,20,9);P(sci,24,bindings);Ok(Fn<Create>("vkCreateDescriptorSetLayout")(device,sci,IntPtr.Zero,out set),"descriptor layout");
            var markerBinding=arena.New(24);I(markerBinding,4,6);I(markerBinding,8,1);I(markerBinding,12,16);
            var markerInfo=arena.New(32,32);I(markerInfo,20,1);P(markerInfo,24,markerBinding);
            Ok(Fn<Create>("vkCreateDescriptorSetLayout")(device,markerInfo,IntPtr.Zero,out markerSet),"marker uniform layout");
            var sets=arena.New(24);Q(sets,0,set);Q(sets,8,set);Q(sets,16,markerSet);var lci=arena.New(48,30);I(lci,20,3);P(lci,24,sets);Ok(Fn<Create>("vkCreatePipelineLayout")(device,lci,IntPtr.Zero,out layout),"pipeline layout");
            var attachment=arena.New(36);I(attachment,4,37);I(attachment,8,1);I(attachment,12,2);I(attachment,16,0);I(attachment,20,2);I(attachment,24,1);I(attachment,32,2);
            var reference=arena.New(8);I(reference,4,2);var subpass=arena.New(72);I(subpass,24,1);P(subpass,32,reference);
            var rpci=arena.New(64,38);I(rpci,20,1);P(rpci,24,attachment);I(rpci,32,1);P(rpci,40,subpass);Ok(Fn<Create>("vkCreateRenderPass")(device,rpci,IntPtr.Zero,out renderpass),"renderpass");
            using var pak=ZipFile.OpenRead(args[1]);byte[] Read(string name){using var input=pak.GetEntry("Data/Shaders/Bin/"+name).Open();using var data=new MemoryStream();input.CopyTo(data);return data.ToArray();}
            vertex=Shader(Read("Tonemap_rec709-12f.win.vs.spv"));
            var name=arena.Data(System.Text.Encoding.ASCII.GetBytes("main\0"));var stages=arena.New(96);I(stages,0,18);I(stages,20,1);Q(stages,24,vertex);P(stages,32,name);I(stages,48,18);I(stages,68,16);P(stages,80,name);
            var vi=arena.New(48,19);var ia=arena.New(32,20);I(ia,20,3);
            var viewport=arena.New(24);I(viewport,8,BitConverter.SingleToInt32Bits(1920));I(viewport,12,BitConverter.SingleToInt32Bits(1008));I(viewport,20,BitConverter.SingleToInt32Bits(1));
            var scissor=arena.New(16);I(scissor,8,1920);I(scissor,12,1008);var vs=arena.New(48,22);I(vs,20,1);P(vs,24,viewport);I(vs,32,1);P(vs,40,scissor);
            var rs=arena.New(64,23);I(rs,28,0);I(rs,60,BitConverter.SingleToInt32Bits(1));var ms=arena.New(48,24);I(ms,20,1);
            var blend=arena.New(32);I(blend,28,15);var bs=arena.New(56,26);I(bs,28,1);P(bs,32,blend);
            var pci=arena.New(144,28);I(pci,20,2);P(pci,24,stages);P(pci,32,vi);P(pci,40,ia);P(pci,56,vs);P(pci,64,rs);P(pci,72,ms);P(pci,88,bs);Q(pci,104,layout);Q(pci,112,renderpass);I(pci,136,-1);
            var createPipeline=Fn<Pipelines>("vkCreateGraphicsPipelines");
            bool professionalCheck = args[0] == "--professional-shader-gpu-check";
            bool specialCheck = args[0] == "--special-filter-gpu-check";
            bool subjectCheck=args[0]=="--subject-shader-gpu-check";
            bool guidesCheck = args[0] == "--composition-guides-gpu-check";
            bool curvesCheck = args[0] == "--tone-curve-gpu-check";
            bool routeVisualCheck = args[0] == "--route-visual-shader-gpu-check";
            bool markerCheck = args[0] == "--focus-marker-shader-gpu-check" || routeVisualCheck;
            var shaderNames=new[]{"Tonemap_p3_display","Tonemap_p3_display_pq","Tonemap_p3_linear","Tonemap_p3_dci","Tonemap_rec2020_pq","Tonemap_rec709_sRGB","Tonemap_rec709","Tonemap_screenshot","Tonemap_screenshot_hdr","Tonemap_screenshot_uirecord","Tonemap_screenshot_uirecord_hdr"};
            if(subjectCheck||specialCheck)shaderNames=shaderNames.Concat(new[]{"Tonemap_movie","Tonemap_movie_hdr","Tonemap_movie_uirecord","Tonemap_movie_uirecord_hdr","Tonemap_movie_uirecord_rgb","Tonemap_movie_uirecord_rgb_hdr"}).ToArray();
            foreach(string shaderName in shaderNames)
            foreach(var subjectColor in subjectCheck?Enum.GetValues<CameraSubjectColor>():new[]{CameraSubjectColor.Green})
            foreach(var outline in subjectCheck?Enum.GetValues<CameraSubjectOutline>():new[]{CameraSubjectOutline.None})
            foreach(var test in specialCheck?SpecialCases():subjectCheck?SubjectCases():curvesCheck ? CurveCases() : guidesCheck ? GuideCases() : markerCheck ? MarkerCases(shaderName.StartsWith("Tonemap_screenshot")) : Cases(shaderName.StartsWith("Tonemap_screenshot"), professionalCheck))
            {
                bool photo=shaderName.StartsWith("Tonemap_screenshot");
                var pro=photo ? test.Pro.ForPhoto : test.Pro;
                byte[] transformed=CameraSceneShader.Build(Read(shaderName+"-12f.win.fs.spv"),CameraAspects.Crop(1920,1008,photo?CameraAspect.Native:test.Aspect),1920,1008,test.Strength,test.Filter,pro,CameraAspects.Crop(1920,1008,test.Aspect),professionalCheck||markerCheck?new CameraPhotoQuality{Enabled=true,Detail=65}:null,
                    marker:markerCheck && !photo && test.Tag!="unmarked" ? new CameraFocusMarker(2,3,10,1,65536,test.Tag.Contains("through"),routeVisualCheck||test.Tag.Contains("dynamic"),routeVisualCheck,!routeVisualCheck||test.Tag!="dynamic-target") : null);
                if(subjectCheck)transformed=CameraSubjectShader.Build(transformed,1920,1008,subjectColor,test.Tag=="mask",outline,empty:test.Tag=="empty");
                File.WriteAllBytes(Path.Combine(folder,shaderName+"-"+subjectColor+"-"+outline+"-"+test.Aspect+"-"+test.Filter+"-"+test.Strength+"-"+test.Tag+".spv"),transformed);
                ulong fragment=Shader(transformed),pipeline=0;
                try{Q(stages,72,fragment);Ok(createPipeline(device,0,1,pci,IntPtr.Zero,out pipeline),shaderName+" "+test.Aspect+" "+test.Filter+" "+test.Tag);results.Add(new{Shader=shaderName,Color=subjectColor.ToString(),Outline=outline.ToString(),Aspect=test.Aspect.ToString(),Filter=test.Filter.ToString(),test.Strength,test.Tag,Highlight=markerCheck&&!photo&&test.Tag!="unmarked",Compiled=true});}
                finally{if(pipeline!=0)destroyPipeline(device,pipeline,IntPtr.Zero);destroyShader(device,fragment,IntPtr.Zero);}
            }
            File.WriteAllText(Path.Combine(folder,"result.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(results.Count+" scene shader GPU pipelines compiled");return 0;
        }
        catch(Exception ex){File.WriteAllText(Path.Combine(folder,"error.txt"),ex.ToString());Console.Error.WriteLine(ex);return 1;}
        finally
        {
            if(device!=IntPtr.Zero){if(vertex!=0)destroyShader(device,vertex,IntPtr.Zero);if(renderpass!=0)Fn<Destroy>("vkDestroyRenderPass")(device,renderpass,IntPtr.Zero);if(layout!=0)Fn<Destroy>("vkDestroyPipelineLayout")(device,layout,IntPtr.Zero);if(markerSet!=0)Fn<Destroy>("vkDestroyDescriptorSetLayout")(device,markerSet,IntPtr.Zero);if(set!=0)Fn<Destroy>("vkDestroyDescriptorSetLayout")(device,set,IntPtr.Zero);Fn<DestroyRoot>("vkDestroyDevice")(device,IntPtr.Zero);}
            if(instance!=IntPtr.Zero)Fn<DestroyRoot>("vkDestroyInstance")(instance,IntPtr.Zero);
        }
    }
    private static IEnumerable<(CameraAspect Aspect,CameraFilter Filter,int Strength,CameraProfessional Pro,string Tag)> SpecialCases()
    {
        foreach(var effect in new[]{CameraFilter.Impact,CameraFilter.FishEye})
        foreach(var filter in new[]{CameraFilter.None,CameraFilter.Cartoon,CameraFilter.OldMovie})
        foreach(int strength in new[]{0,35,100})
        foreach(bool enabled in new[]{false,true})
            yield return (CameraAspect.Square,filter,65,new CameraProfessional{Enabled=enabled,Contrast=30,
                ShootingEffect=effect,EffectStrength=strength,Guides=CameraGuides.Thirds},"independent-effect");
        foreach(var aspect in Enum.GetValues<CameraAspect>())
        foreach(var filter in new[]{CameraFilter.Impact,CameraFilter.FishEye,CameraFilter.Cartoon})
        foreach(int strength in new[]{0,1,35,65,100})
            yield return (aspect,filter,strength,CameraProfessional.Default,"special");
        foreach(var filter in new[]{CameraFilter.Impact,CameraFilter.FishEye,CameraFilter.Cartoon})
            yield return (CameraAspect.Square,filter,100,new CameraProfessional{Enabled=true,Contrast=30,Temperature=8200,Guides=CameraGuides.Thirds},"special-professional");
    }
    private static IEnumerable<(CameraAspect Aspect,CameraFilter Filter,int Strength,CameraProfessional Pro,string Tag)> SubjectCases()
    {
        yield return (CameraAspect.Native,CameraFilter.None,0,CameraProfessional.Default,"baseline");
        yield return (CameraAspect.Square,CameraFilter.None,0,CameraProfessional.Default,"mask");
        yield return (CameraAspect.Square,CameraFilter.OldMovie,65,new CameraProfessional{Enabled=true,Contrast=30,Guides=CameraGuides.Thirds},"graded");
        yield return (CameraAspect.Square,CameraFilter.OldMovie,65,new CameraProfessional{Enabled=true,Contrast=30,Guides=CameraGuides.Thirds},"empty");
    }
    private static IEnumerable<(CameraAspect Aspect,CameraFilter Filter,int Strength,CameraProfessional Pro,string Tag)> GuideCases()
    {
        foreach(var guide in new[] { CameraGuides.Thirds, CameraGuides.Golden, CameraGuides.Cross })
        foreach(var aspect in new[] { CameraAspect.Native, CameraAspect.Square })
            yield return (aspect, CameraFilter.None, 0,
                new CameraProfessional { Enabled=false, ExposureThirds=12, Temperature=10000, Guides=guide }, "independent-"+guide);
    }
    private static IEnumerable<(CameraAspect Aspect,CameraFilter Filter,int Strength,CameraProfessional Pro,string Tag)> CurveCases()
    {
        foreach(var curve in new[]{CameraToneCurve.Identity, CameraToneCurve.Identity.Insert(377,650,out _), CurveFixtures.Dense})
            yield return (CameraAspect.Square,CameraFilter.OldMovie,65,new CameraProfessional{Enabled=true,MasterCurve=curve,RedCurve=curve,GreenCurve=curve,BlueCurve=curve,Guides=CameraGuides.Thirds},"free-curve-"+curve.Count);
    }
    private static IEnumerable<(CameraAspect Aspect,CameraFilter Filter,int Strength,CameraProfessional Pro,string Tag)> MarkerCases(bool photo)
    {
        foreach(var aspect in Enum.GetValues<CameraAspect>())
        {
            yield return (aspect,CameraFilter.None,0,CameraProfessional.Default,"unmarked");
            yield return (aspect,CameraFilter.None,0,CameraProfessional.Default,"target");
            yield return (aspect,CameraFilter.None,0,CameraProfessional.Default,"target-through");
            yield return (aspect,CameraFilter.None,0,CameraProfessional.Default,"dynamic-target");
            yield return (aspect,CameraFilter.None,0,CameraProfessional.Default,"dynamic-target-through");
            foreach(var filter in new[]{CameraFilter.OldMovie,CameraFilter.Sketch,CameraFilter.Watercolor,CameraFilter.InkWash,CameraFilter.UkiyoE})
                yield return (aspect,filter,100,CameraProfessional.Default with {Enabled=true,Contrast=40,Guides=CameraGuides.Thirds},"graded-target");
        }
    }
    private static IEnumerable<(CameraAspect Aspect,CameraFilter Filter,int Strength,CameraProfessional Pro,string Tag)> Cases(bool photo,bool professional)
    {
        if(!professional)
        {
            foreach(var aspect in photo?new[]{CameraAspect.Native}:Enum.GetValues<CameraAspect>())
            foreach(var filter in Enum.GetValues<CameraFilter>())
            foreach(int strength in filter==CameraFilter.None?new[]{0}:new[]{35,65,100})
                yield return (aspect,filter,strength,CameraProfessional.Default,"baseline");
            yield break;
        }
        foreach(var guide in new[] { CameraGuides.Thirds, CameraGuides.Golden, CameraGuides.Cross })
        foreach(var aspect in Enum.GetValues<CameraAspect>())
            yield return (aspect,CameraFilter.None,0,new CameraProfessional{Enabled=false,ExposureThirds=12,Temperature=10000,Guides=guide},"independent-"+guide);
        foreach(var aspect in photo?new[]{CameraAspect.Native}:Enum.GetValues<CameraAspect>())
        foreach(var mode in Enum.GetValues<CameraMetering>())
        foreach(var guide in Enum.GetValues<CameraGuides>())
        {
            var filter = new[]{CameraFilter.None,CameraFilter.OldMovie,CameraFilter.Cinematic,CameraFilter.Watercolor}[(int)guide];
            yield return (aspect,filter,65,new CameraProfessional{Enabled=true,Contrast=(int)mode*25-25,HueDegrees=-35,HslSaturation=25,HslLightness=10,MasterCurve=CurveFixtures.LegacyIdentity.Move(2,220,320),RedCurve=CurveFixtures.LegacyIdentity.Move(4,510,600),GreenCurve=CurveFixtures.LegacyIdentity.Move(4,490,460),BlueCurve=CurveFixtures.LegacyIdentity.Move(6,780,710),Temperature=8200,Tint=20,ExposureThirds=2,Iso=400,Shutter=500,Metering=mode,Guides=guide},mode+"-"+guide);
        }
        foreach(var filter in Enum.GetValues<CameraFilter>())
            yield return (CameraAspect.Square,filter,100,new CameraProfessional{Enabled=true,Contrast=40,HueDegrees=150,HslSaturation=-50,HslLightness=-20,RedCurve=CurveFixtures.LegacyIdentity.Move(4,490,650),BlueCurve=CurveFixtures.LegacyIdentity.Move(4,520,400),Temperature=3000,Tint=-20,ExposureThirds=-2,Iso=800,Shutter=1000,Metering=CameraMetering.Spot,Guides=CameraGuides.Golden},"all-looks");
        foreach (var (hue, saturation, lightness) in new[] { (-180, -100, -100), (180, 100, 100), (120, 0, 0), (0, 100, 0), (0, 0, 50) })
            yield return (CameraAspect.Native, CameraFilter.None, 0,
                new CameraProfessional { Enabled = true, HueDegrees = hue, HslSaturation = saturation, HslLightness = lightness },
                $"hsl-{hue}-{saturation}-{lightness}");
        foreach (int contrast in new[] { -100, 100 })
            yield return (CameraAspect.Square, CameraFilter.Cinematic, 65,
                new CameraProfessional { Enabled = true, Contrast = contrast,
                    MasterCurve = CurveFixtures.LegacyIdentity.Move(1, 125, 200).Move(3, 375, 300).Move(5, 625, 700).Move(7, 875, 800) },
                $"contrast-{contrast}-nine-knots");
    }

}

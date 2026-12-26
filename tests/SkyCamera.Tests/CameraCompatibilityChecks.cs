using System.Diagnostics;
using System.IO;
using System.Reflection;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraCompatibilityChecks
{
    // 与生产开屏使用同一检测入口，只打开 QUERY_INFORMATION | VM_READ 句柄。
    internal static int VerifyProcess(int pid, string folder)
    {
        Directory.CreateDirectory(folder);
        try {
            using var process = Process.GetProcessById(pid);
            var target = GameProcessIdentity.Capture(process);
            var report = CameraCompatibilityChecker.Check(target);
            Sky.Camera.ReShade.ReShadeCaptureTarget? capture = null;
            string captureError = null;
            if (report.Interfaces.Any(x => x.Id == "capture" && x.Passed)
                && report.Interfaces.Any(x => x.Id == "actor" && x.Passed))
                try { using var source = new CameraReShadeCaptureSource(target); capture = source.Read(); }
                catch (Exception ex) { captureError = ex.Message; }
            File.WriteAllText(Path.Combine(folder,"compatibility-live.json"),System.Text.Json.JsonSerializer.Serialize(
                new { target.ProcessId, target.CreatedFileTime, report, capture, captureError, Writes = false },new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            foreach(var item in report.Interfaces)Console.WriteLine($"{(item.Passed?"PASS":"FAIL")} {item.Id}: {item.Name}: {item.Reason}");
            if (capture.HasValue) Console.WriteLine("PASS runtime ReShade capture lease (read-only)");
            if (captureError != null) Console.WriteLine("FAIL runtime ReShade capture: " + captureError);
            return report.Passed && capture.HasValue ? 0 : 1;
        } catch(Exception ex) {
            File.WriteAllText(Path.Combine(folder,"error.json"),System.Text.Json.JsonSerializer.Serialize(new {Error=ex.Message,Writes=false}));
            Console.Error.WriteLine(ex.Message);return 1;
        }
    }
    // Optional read-only diagnostic against an installed image; never launches
    // the game or writes to it. Heap/object checks are covered by the fixture.
    internal static int VerifyInstalledImage(string imagePath)
    {
        using var input=File.OpenRead(imagePath);
        using var pe=new System.Reflection.PortableExecutable.PEReader(input);
        if(pe.PEHeaders.PEHeader?.Magic!=System.Reflection.PortableExecutable.PEMagic.PE32Plus)
            throw new InvalidDataException("Expected x64 image");
        var fixture=new Fixture();var ranges=new List<(long At,int Size,bool Execute)>();
        var checker=new CameraCompatibilityChecker(Fixture.Module,fixture.Read,
            (at,size,execute)=>ranges.Add((at,size,execute)),_=>CameraSceneController.ValidateResources(imagePath));
        checker.Validate("informational only").RequirePassed();
        int checkedAnchors=0, runtimeOnly=0;
        foreach(var (at,size,execute) in ranges.Distinct())
        {
            if(!execute||!Enumerable.Range(0,size).All(i=>fixture.Data.ContainsKey(at+i)))continue;
            int rva=checked((int)(at-Fixture.Module));
            var section=pe.PEHeaders.SectionHeaders.Single(s=>rva>=s.VirtualAddress&&rva+size<=s.VirtualAddress+s.VirtualSize);
            if((section.SectionCharacteristics&System.Reflection.PortableExecutable.SectionCharacteristics.MemExecute)==0)
                throw new InvalidDataException($"Non-executable code anchor: 0x{rva:X}");
            var block=pe.GetSectionData(rva);
            // Some distributed images leave code sections to the loader. Do
            // not mislabel missing on-disk bytes as a runtime interface match.
            if(block.Length<size){runtimeOnly++;continue;}
            byte[] actual=block.GetContent(0,size).ToArray();
            if(!actual.SequenceEqual(fixture.Read(at,size)))throw new InvalidDataException($"Installed interface mismatch at module+0x{rva:X}: {Convert.ToHexString(actual)}");
            checkedAnchors++;
        }
        Console.WriteLine($"All compositor resources passed; {checkedAnchors} disk code anchors matched; {runtimeOnly} anchors require loaded process memory; no game writes");
        return runtimeOnly==0?0:2;
    }
    internal static void Run(Action<bool,string> check)
    {
        RuntimeCapture(check);
        void Reject<T>(Action action,string label) where T:Exception
        { try { action(); } catch(T) { check(true,label); return; } throw new Exception(label); }
        InterfaceCheck Good(string id) => new(id,id,_=>{});
        var validator=new InterfaceValidator([Good("camera"),Good("render")]);
        var updates=new List<InterfaceCheckProgress>();
        validator.Validate("any",progress:new ImmediateProgress<InterfaceCheckProgress>(updates.Add));
        check(updates.Count==4&&updates.Select(p=>p.Completed).SequenceEqual(new[]{0,1,1,2})
            &&updates.All(p=>p.Total==2)&&updates[0].Result==null&&updates[1].Result.Passed,
            "interface progress reports start and completion with real counts");
        foreach(string version in new[]{"未知","999.12.31",CameraGameLayout.ImageSha256,"different hash"})
            check(validator.Validate(version).Passed,"interface admission ignores version hint: "+version);
        int visited=0;
        var rejected=new InterfaceValidator([
            new("camera","原生相机",_=>throw new IOException("anchor moved")),
            new("render","渲染接口",_=>{visited++;throw new InvalidOperationException("unreadable");}),Good("other")]).Validate("future");
        check(!rejected.Passed&&visited==1&&rejected.Interfaces.Length==3&&rejected.Interfaces[2].Passed,
            "independent failures do not abort remaining interface checks");
        check(rejected.Summary=="当前游戏版本暂不适配"&&rejected.Details.Contains("原生相机：anchor moved")
            &&rejected.Details.Contains("渲染接口：unreadable"),"failed report names each interface and reason");
        Reject<CompatibilityException>(rejected.RequirePassed,"failed report blocks admission");
        Reject<ArgumentException>(()=>new InterfaceValidator([]),"empty interface registry rejected");
        Reject<ArgumentException>(()=>new InterfaceValidator([Good("a"),Good("a")]),"duplicate registry IDs rejected");
        Reject<ArgumentException>(()=>new InterfaceValidator([Good("")]),"blank registry ID rejected");
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();
        Reject<OperationCanceledException>(()=>validator.Validate("",cancelled.Token),"cancelled compatibility check propagates");
        using var during=new CancellationTokenSource();
        Reject<OperationCanceledException>(()=>new InterfaceValidator([new("c","c",_=>during.Cancel()),Good("after")])
            .Validate("",during.Token),"cancellation between interfaces prevents admission");
        var wildcard=new AobPattern("48 8B ?? A? ?F");
        check(wildcard.Matches(new byte[]{0x48,0x8B,0x12,0xA3,0x9F})
            &&!wildcard.Matches(new byte[]{0x48,0x8B,0x12,0xB3,0x9F}),"AOB full and nibble wildcards match correctly");
        Reject<ArgumentException>(()=>new AobPattern("? ?? ?? ??"),"all wildcard AOB rejected");
        Reject<ArgumentException>(()=>new AobPattern("48 8B"),"overly short AOB rejected");
        Reject<FormatException>(()=>new AobPattern("48 8B GG 01"),"invalid AOB token rejected");
        const long start=0x100000;
        byte[] buffer=new byte[80];byte[] signature={0x48,0x8B,0x12,0xA3,0x9F};signature.CopyTo(buffer,14);
        byte[] Read(long address,int count)=>buffer.AsSpan(checked((int)(address-start)),count).ToArray();
        check(AobScanner.FindUnique(Read,[new(start,buffer.Length)],wildcard,blockBytes:16)==start+14,
            "AOB finds signature crossing chunk boundary");
        check(AobScanner.FindUnique(Read,[new(start,buffer.Length),new(start+10,30)],wildcard,blockBytes:16)==start+14,
            "overlapping ranges do not create false ambiguity for same address");
        signature.CopyTo(buffer,60);
        Reject<InvalidDataException>(()=>AobScanner.FindUnique(Read,[new(start,buffer.Length)],wildcard,blockBytes:16),
            "multiple AOB matches rejected");
        Array.Clear(buffer,60,5);
        Reject<InvalidDataException>(()=>AobScanner.FindUnique(Read,[new(start,16),new(start+17,30)],wildcard,blockBytes:16),
            "AOB cannot bridge unreadable gap");
        Reject<IOException>(()=>AobScanner.FindUnique((_,_)=>[],[new(start,80)],wildcard),"partial read cannot prove AOB uniqueness");
        Reject<InvalidDataException>(()=>AobScanner.FindUnique(Read,[new(1,80)],wildcard),"invalid scan range rejected");
        Reject<OperationCanceledException>(()=>AobScanner.FindUnique(Read,[new(start,80)],wildcard,cancelled.Token),"AOB scan cancellation");

        var fixture=new Fixture();
        CompatibilityReport Validate()=>new CameraCompatibilityChecker(Fixture.Module,fixture.Read,fixture.Range,_=>{}).Validate("unrecognized");
        var pass=Validate();
        // Install order: avatar coverage owns its call site before prop creation.
        long coverageSite=Fixture.Module+CameraSubjectUniformObservation.Site;
        byte oldCoverage=fixture.Data[coverageSite];fixture.Data[coverageSite]^=0xFF;
        new CameraCompatibilityChecker(Fixture.Module,fixture.Read,fixture.Range,_=>{}).ValidateSubjectProps();
        check(!Validate().Interfaces.Single(i=>i.Id=="players").Passed,
            "prop-only validation coexists with owned coverage while startup still rejects foreign coverage");
        fixture.Data[coverageSite]=oldCoverage;
        foreach(var (rva,_) in CameraSubjectPropStencil.Dependencies.Prepend((CameraSubjectPropStencil.Site,CameraSubjectPropStencil.Original)))
        {
            long at=Fixture.Module+rva;byte old=fixture.Data[at];fixture.Data[at]^=0xFF;
            Reject<InvalidDataException>(()=>new CameraCompatibilityChecker(Fixture.Module,fixture.Read,fixture.Range,_=>{}).ValidateSubjectProps(),
                $"prop validation rejects changed dependency {rva:X}");
            check(Validate().Interfaces.Single(i=>i.Id=="players").Passed!=CameraSubjectStencilExperiment.IncludeExperimentalProps,$"startup gates optional prop dependency {rva:X} with its experiment");
            fixture.Data[at]=old;
        }
        check(pass.Passed&&pass.Interfaces.Length==19&&pass.Interfaces.Length==CameraCompatibilityChecker.InterfaceCount,"all production interfaces pass independent memory fixture");
        check(pass.Interfaces.Select(i=>i.Id).SequenceEqual(new[]{"actor","camera","capture","drone","fpv-flight","hover","icon-hide","motion","photo","players","players-uid","recording","recording-duration","render","resources","rotation","skating-animation","skating-model","skating-physics"}),
            "startup registry includes all nineteen interface groups in stable order");
        long hideAddress=Fixture.Ui+CameraIconHideController.UiHideOffset;
        for(byte hidden=0;hidden<=3;hidden++)
        {
            fixture.Put(hideAddress,[hidden]);
            check(Validate().Interfaces.Single(i=>i.Id=="icon-hide").Passed,
                "startup accepts readable heap UI state outside module: "+hidden);
        }
        fixture.Put(hideAddress,[4]);
        check(!Validate().Interfaces.Single(i=>i.Id=="icon-hide").Passed,"startup rejects invalid heap UI hide flag");
        fixture.Put(hideAddress,[0]);
        CompatibilityReport ReadUi(Func<long,int,byte[]> read)=>
            new CameraCompatibilityChecker(Fixture.Module,read,fixture.Range,_=>{}).Validate("future");
        check(!ReadUi((at,size)=>at==hideAddress?throw new IOException("unreadable UI"):fixture.Read(at,size))
            .Interfaces.Single(i=>i.Id=="icon-hide").Passed,"startup rejects unreadable heap UI hide flag");
        check(!ReadUi((at,size)=>at==hideAddress?[]:fixture.Read(at,size))
            .Interfaces.Single(i=>i.Id=="icon-hide").Passed,"startup rejects incomplete heap UI hide read");
        int uiReads=0;
        check(!ReadUi((at,size)=>at==Fixture.Context+0x740&&++uiReads==2
                ?BitConverter.GetBytes(Fixture.Ui+8):fixture.Read(at,size))
            .Interfaces.Single(i=>i.Id=="icon-hide").Passed,"startup rejects UI object changing during hide validation");
        foreach(var (id,rva) in new (string,long)[]{("camera",CameraHookCode.Site),("motion",0x1938675),
            ("drone",CameraDroneGate.Readers[0].Item1),("hover",CameraDroneDetachController.Site),
            ("photo",CameraAspectHookCode.RequestSite),("render",CameraSceneController.BindSite),
            ("recording",CameraRecordingHookCode.FpsSite),("rotation",CameraRotationHookCode.Site),("players",0x1BB71F0),
            ("players-uid",ScenePlayerDataReader.UidDecodeSite),("capture",0x1FE5AA0),("recording-duration",CameraRecordingHookCode.DurationSite),("icon-hide",CameraIconHideController.Site)})
        {
            long address=Fixture.Module+rva;byte old=fixture.Data[address];fixture.Data[address]^=0xFF;
            var report=Validate();check(!report.Passed&&report.Interfaces.Single(i=>i.Id==id).Passed==false,
                "production interface identifies changed anchor: "+id);fixture.Data[address]=old;
            fixture.Denied=address;report=Validate();
            check(!report.Interfaces.Single(i=>i.Id==id).Passed,"non-executable interface rejected: "+id);fixture.Denied=0;
        }
        foreach(var site in CameraSkatingController.Sites)
        {
            string id=site.Kind switch {
                CameraSkatingController.Kind.PhysicsMotion=>"skating-physics",
                CameraSkatingController.Kind.ModelHeight=>"skating-model",
                _=>"skating-animation"
            };
            long address=Fixture.Module+site.Rva;byte old=fixture.Data[address];fixture.Data[address]^=0xFF;
            check(!Validate().Interfaces.Single(i=>i.Id==id).Passed,$"startup rejects changed skating {site.Kind} at {site.Rva:X}");
            fixture.Data[address]=old;fixture.Denied=address;
            check(!Validate().Interfaces.Single(i=>i.Id==id).Passed,$"startup rejects unreadable skating {site.Kind} at {site.Rva:X}");
            fixture.Denied=0;
        }
        foreach(var (rva,_) in CameraSkatingController.DependencyAnchors)
        {
            long address=Fixture.Module+rva;byte old=fixture.Data[address];fixture.Data[address]^=0xFF;
            check(!Validate().Interfaces.Single(i=>i.Id=="skating-animation").Passed,$"startup rejects changed skating dependency at {rva:X}");
            fixture.Data[address]=old;
        }
        fixture.Put(Fixture.Player+0xB930,[0]);
        check(!Validate().Interfaces.Single(i=>i.Id=="players-uid").Passed,"startup rejects inactive local UID");
        fixture.Put(Fixture.Player+0xB930,[1]);
        var identity=fixture.Read(Fixture.Player+0xB934,16);
        uint uidKey=unchecked((uint)(Fixture.Player+0xB934));
        for(int i=0;i<4;i++)fixture.Put(Fixture.Player+0xB934+i*4,BitConverter.GetBytes(uidKey));
        check(!Validate().Interfaces.Single(i=>i.Id=="players-uid").Passed,"startup rejects decoded empty UID");
        fixture.Put(Fixture.Player+0xB934,identity);
        int uidReads=0;
        var changingUid=new CameraCompatibilityChecker(Fixture.Module,(at,size)=>{
            var bytes=fixture.Read(at,size);
            if(at==Fixture.Player+0xB930&&size==20&&++uidReads==2)bytes[4]^=1;
            return bytes;
        },fixture.Range,_=>{}).Validate("future");
        check(!changingUid.Interfaces.Single(i=>i.Id=="players-uid").Passed,"startup rejects UID changing during observation");
        fixture.Put(0x290002F18,[2]);
        check(!Validate().Interfaces.Single(i=>i.Id=="capture").Passed,"startup rejects invalid native recording flag");
        fixture.Put(0x290002F18,[0]);
        fixture.Put(Fixture.Backend+0x1020,BitConverter.GetBytes(65537));
        check(!Validate().Interfaces.Single(i=>i.Id=="capture").Passed,"startup rejects unbounded capture texture pool");
        fixture.Put(Fixture.Backend+0x1020,BitConverter.GetBytes(0));
        check(Validate().Interfaces.Single(i=>i.Id=="capture").Passed,"startup permits empty capture pool without requiring a photograph");
        fixture.Put(Fixture.Module+0x24D0228,BitConverter.GetBytes(Fixture.Module+0x1FE4F08));
        check(!Validate().Interfaces.Single(i=>i.Id=="capture").Passed,"startup rejects native capture vtable mismatch");
        fixture.Put(Fixture.Module+0x24D0228,BitConverter.GetBytes(Fixture.Module+0x1FE4F00));
        fixture.Put(Fixture.Player+0xB930,[0]);
        check(!Validate().Interfaces.Single(i=>i.Id=="actor").Passed,"local avatar ownership mismatch rejected");
        fixture.Put(Fixture.Player+0xB930,[1]);fixture.Put(Fixture.Position,BitConverter.GetBytes(float.NaN));
        check(!Validate().Interfaces.Single(i=>i.Id=="actor").Passed,"nonfinite scene coordinates rejected");
        fixture.Put(Fixture.Position,BitConverter.GetBytes(1f));
        fixture.Put(Fixture.Backend+0xF40,BitConverter.GetBytes(999999));
        check(!Validate().Interfaces.Single(i=>i.Id=="render").Passed,"unbounded render program pool rejected");
        fixture.Put(Fixture.Backend+0xF40,BitConverter.GetBytes(10));
        var resourceFailure=new CameraCompatibilityChecker(Fixture.Module,fixture.Read,fixture.Range,
            _=>throw new InvalidDataException("Tonemap_movie ABI changed")).Validate("future");
        check(!resourceFailure.Passed&&resourceFailure.Interfaces.Single(i=>i.Id=="resources").Reason.Contains("Tonemap_movie"),
            "resource ABI failure is reported separately before injection");
        var partial=new CameraCompatibilityChecker(Fixture.Module,(_,_)=>[],fixture.Range,_=>{}).Validate("future");
        check(!partial.Passed&&partial.Interfaces.Count(i=>!i.Passed)==CameraCompatibilityChecker.InterfaceCount-1,"short reads become named failures without crashing");

        using var self=Process.GetCurrentProcess();var processIdentity=GameProcessIdentity.Capture(self);
        using var memory=new CompatibilityMemory(processIdentity);
        check(memory.Read(memory.Module,2).SequenceEqual(new byte[]{0x4D,0x5A}),"read-only process discovery reads module header");
        memory.RequireRange(memory.Module,2,false);
        Reject<InvalidDataException>(()=>memory.RequireRange(memory.Module,2,true),"data page is not accepted as executable interface");
        Reject<InvalidDataException>(()=>memory.RequireRange(memory.Module-8,8,false),"interface range must belong to main module");
        check(memory.ExecutableRanges().Length>0,"discovery enumerates committed executable module regions");
        var wrong=processIdentity with{CreatedFileTime=processIdentity.CreatedFileTime+1};
        bool denied=false;try{using var invalid=new CompatibilityMemory(wrong);}catch{denied=true;}
        check(denied,"read-only discovery rejects reused process identity");
        var unavailable=CameraCompatibilityChecker.Check(processIdentity with{ProcessId=int.MaxValue});
        check(!unavailable.Passed&&unavailable.Interfaces.Single().Id=="process","missing process produces usable failure report");
        using var controller=new CameraController(processIdentity);
        Reject<CompatibilityException>(()=>controller.Inject(default),"production controller rejects incompatible self image safely");
        check(controller.Compatibility?.Passed==false,"production controller retains named rejection report");
        check(typeof(CameraController).GetField("_memory",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(controller)==null,
            "failed production admission never opens write-capable memory connection or allocates hooks");
    }

    private sealed class ImmediateProgress<T>(Action<T> report) : IProgress<T>
    { public void Report(T value)=>report(value); }

    private static void RuntimeCapture(Action<bool,string> check)
    {
        var fixture = new Fixture();
        CameraCompatibilityChecker Checker(Func<long,int,byte[]> read = null) =>
            new(Fixture.Module, read ?? fixture.Read, fixture.Range, _ => { });
        var checker = Checker();
        var capture = checker.ReadCaptureTarget();
        check(capture.Module == (ulong)Fixture.Module && capture.Context == (ulong)Fixture.Context
            && capture.Player == (ulong)Fixture.Player && capture.Renderer == 0x260000000UL && capture.Heartbeat > 0,
            "runtime capture uses verified interfaces without an executable hash or version parameter");
        foreach (long site in new[] { CameraHookCode.Site, CameraRecordingHookCode.FpsSite, CameraSceneController.BindSite })
        {
            long address = Fixture.Module + site; byte saved = fixture.Data[address]; fixture.Data[address] ^= 0xFF;
            check(checker.ReadCaptureTarget().Player == capture.Player,
                "runtime capture allows unrelated camera hooks already owned by the tool: " + site.ToString("X"));
            fixture.Data[address] = saved;
        }
        void RejectChange(long address, byte[] value, string name)
        {
            byte[] saved = fixture.Read(address, value.Length); fixture.Put(address, value);
            bool rejected = false;
            try { checker.ReadCaptureTarget(); } catch (InvalidDataException) { rejected = true; }
            check(rejected, name); fixture.Put(address, saved);
            check(checker.ReadCaptureTarget().Player == capture.Player, name + " recovers after interfaces become valid");
        }
        foreach (var (rva, _) in CameraCompatibilityChecker.CaptureAnchors)
        {
            RejectChange(Fixture.Module + rva, [0xCC], "runtime capture rechecks native capture anchor " + rva.ToString("X"));
            fixture.Denied = Fixture.Module + rva;
            bool rejected = false;
            try { checker.ReadCaptureTarget(); } catch (InvalidDataException) { rejected = true; }
            check(rejected, "runtime capture refuses nonexecutable native capture entry"); fixture.Denied = 0;
        }
        RejectChange(Fixture.Player + 0xB930, [0], "runtime capture refuses foreign actor");
        RejectChange(Fixture.Position, BitConverter.GetBytes(float.NaN), "runtime capture refuses invalid position");
        RejectChange(0x230000658, BitConverter.GetBytes(Fixture.Player + 8), "runtime capture refuses foreign scene node");
        RejectChange(0x290002F18, [2], "runtime capture refuses invalid recording state");
        RejectChange(Fixture.Backend + 0x1020, BitConverter.GetBytes(-1), "runtime capture refuses negative texture count");
        RejectChange(Fixture.Backend + 0x1020, BitConverter.GetBytes(65537), "runtime capture refuses oversized texture count");
        RejectChange(Fixture.Module + 0x24D0228, BitConverter.GetBytes(Fixture.Module + 0x1FE4F08), "runtime capture refuses photo vtable mismatch");
        RejectChange(Fixture.Module + 0x24D02D0, BitConverter.GetBytes(Fixture.Module + 0x1FE5AA8), "runtime capture refuses recording vtable mismatch");
        RejectChange(Fixture.Module + 0x4868340, BitConverter.GetBytes(Fixture.Backend + 8), "runtime capture refuses renderer global mismatch");
        RejectChange(Fixture.Backend, BitConverter.GetBytes(Fixture.Module + 0x24D6568), "runtime capture refuses backend type mismatch");
        bool shortRead = false;
        try { Checker((_, _) => []).ReadCaptureTarget(); } catch (IOException) { shortRead = true; }
        check(shortRead, "runtime capture rejects incomplete reads");
        int rendererReads = 0; bool handover = false;
        try {
            Checker((at, size) => at == Fixture.Context + 0x1C0 && ++rendererReads == 4
                ? BitConverter.GetBytes(0x260000008L) : fixture.Read(at, size)).ReadCaptureTarget();
        } catch (InvalidDataException) { handover = true; }
        check(handover, "runtime capture never publishes a renderer changed during validation");
        using var self = Process.GetCurrentProcess();
        using var source = new CameraReShadeCaptureSource(GameProcessIdentity.Capture(self));
        source.Dispose(); bool disposed = false;
        try { source.Read(); } catch (ObjectDisposedException) { disposed = true; }
        check(disposed, "disposed capture source cannot reopen its process connection");
    }

    private sealed class Fixture
    {
        internal const long Module=0x140000000,Context=0x200000000,Player=0x210000030,Position=0x220000000,
            Backend=0x240000000,Ui=0x2A0000000;
        internal readonly Dictionary<long,byte> Data=new();
        internal long Denied;
        internal void Put(long at,byte[] bytes){for(int i=0;i<bytes.Length;i++)Data[at+i]=bytes[i];}
        void Q(long at,long value)=>Put(at,BitConverter.GetBytes(value));
        void A(long rva,string hex)=>Put(Module+rva,Convert.FromHexString(hex));
        internal byte[] Read(long at,int size)=>Enumerable.Range(0,size).Select(i=>Data.GetValueOrDefault(at+i)).ToArray();
        internal void Range(long at,int size,bool execute)
        {
            // 与 CompatibilityMemory.RequireRange 一致：这里仅允许主模块，不能把堆对象当作代码/静态数据。
            if(at<Module||size<=0||checked(at+size)>Module+0x8500000)
                throw new InvalidDataException("接口超出主模块范围。");
            if(Denied>=at&&Denied<at+size)throw new InvalidDataException("permission denied");
        }
        internal Fixture()
        {
            foreach(string name in new[]{"RenderAnchors","RecordingAnchors","CaptureAnchors"})
                foreach(var (rva,hex) in ((long,string)[])typeof(CameraCompatibilityChecker).GetField(name,BindingFlags.NonPublic|BindingFlags.Static).GetValue(null))A(rva,hex);
            foreach(var site in CameraSkatingController.Sites)Put(Module+site.Rva,site.Original);
            Put(Module+CameraSubjectPropStencil.Site,CameraSubjectPropStencil.Original);
            foreach(var item in CameraSubjectPropStencil.Dependencies)Put(Module+item.Rva,item.Bytes);
            foreach(var (rva,hex) in CameraSkatingController.DependencyAnchors)A(rva,hex);
            foreach(var (rva,hex) in CameraDroneOwnershipReader.Fingerprints)A(rva,hex);
            foreach(var (rva,hex) in CameraDroneGate.Readers)A(rva,hex);
            foreach(var (at,bytes) in new (long,byte[])[]{(CameraHookCode.Site,CameraHookCode.Original),
                (CameraDroneDetachController.Site,CameraDroneDetachController.Original),(CameraDroneDetachController.ActionSite,CameraDroneDetachController.ActionOriginal),
                (CameraDroneDetachController.InputSite,CameraDroneDetachController.InputOriginal),(CameraDroneDetachController.PublishSite,CameraDroneDetachController.PublishOriginal),
                (CameraDroneDetachController.Exit,CameraDroneDetachController.ExitWrapper),(CameraDronePoseController.TickSite,CameraDronePoseController.TickOriginal),
                (CameraAspectHookCode.RequestSite,CameraAspectHookCode.RequestOriginal),(CameraAspectHookCode.CropSite,CameraAspectHookCode.CropOriginal),
                (CameraPhotoResolutionCode.Site,CameraPhotoResolutionCode.Original),(CameraPhotoSceneCode.Site,CameraPhotoSceneCode.Original),
                (CameraSceneController.BindSite,CameraSceneController.BindOriginal),(CameraSceneController.CreateSite,CameraSceneController.CreateOriginal),
                (CameraRecordingHookCode.FpsSite,CameraRecordingHookCode.FpsOriginal),(CameraRecordingHookCode.StopSite,CameraRecordingHookCode.StopOriginal),
                (CameraRecordingHookCode.LimitSite,CameraRecordingHookCode.LimitOriginal),(CameraRecordingHookCode.ExitSite,CameraRecordingHookCode.ExitOriginal),
                (CameraRecordingHookCode.RenderSite,CameraRecordingHookCode.RenderOriginal),(CameraRecordingHookCode.BitrateSite,CameraRecordingHookCode.BitrateOriginal),
                (CameraRecordingHookCode.ResultSite,CameraRecordingHookCode.ResultOriginal),(CameraRotationHookCode.Site,CameraRotationHookCode.Original),
                (CameraRecordingHookCode.DurationSite,CameraRecordingHookCode.DurationOriginal),
                (CameraRecordingHookCode.ProgressSite,CameraRecordingHookCode.ProgressOriginal),
                (CameraRecordingHookCode.SavingSite,CameraRecordingHookCode.SavingOriginal),
                (CameraSubjectStencilExperiment.Site,CameraSubjectStencilExperiment.Original),(CameraSubjectUniformObservation.Site,CameraSubjectUniformObservation.Original)})Put(Module+at,bytes);
            foreach(long at in new long[]{0x1938675,0x1938CFD,0x1939125})A(at,"C578299040010000");
            foreach(long at in new long[]{0x1938358,0x193868C,0x1938CEA,0x1939112})A(at,"C5F8298030010000");
            A(0x1937FED,"C5F8298E20010000");A(0x19380E1,"C5F8299610010000");A(0x19380F3,"C5F8298600010000");
            A(0x19392D8,"488B8688000000488B4010C5FA108634010000");
            Put(Module+0x246DBB0,BitConverter.GetBytes(CameraController.NativeCoefficient));Put(Module+0x22BA85C,BitConverter.GetBytes(MathF.PI/2));
            Put(Module+0x39BF918,BitConverter.GetBytes(600f));
            A(CameraDroneDetachController.PoseSite,"5541574156415541545657534881ECF8020000");
            A(0x1ACF31B,"488B4E184885C97419488B01FF507848837E18000F94C0");
            A(CameraDronePoseController.CommandSite,"5541574156415541545657534881EC58090000");
            foreach(var (at,name) in new[]{(CameraDronePoseController.TakeOut,"RemoteControlTakeOut"),(CameraDronePoseController.PutBack,"RemotePutBack"),
                (CameraDronePoseController.TurnLeft,"Remote180TurnL"),(CameraDronePoseController.TurnRight,"Remote180TurnR")})Put(Module+at,System.Text.Encoding.ASCII.GetBytes(name+"\0"));
            A(0xCB9BB0,"4C8D0DC4F7AF02B201E8B26AB800");A(0xE34F6,"4489B0A80000008998AC00000089B8B00000004C89B8A0000000");
            A(0xFA4F9,"C5FA2C86E0000000488B8EA0000000448B8EAC000000");
            A(0x1929CF9,"C5FC108680010000C5FC1180F0000000");A(0x1929EC4,"E8D73671FE");A(0x1929EFB,"E8603771FE");
            A(0x1BB71F0,"554889E50FB781E00A010083E0186683F8080F94C05DC3");A(0x1BAC6B4,"4981C4600D01004981FCA04A4200");
            A(ScenePlayerDataReader.UidDecodeSite,ScenePlayerDataReader.UidDecodeCode);
            A(0x1BB1D00,"554889E54885D20F8426010000488B81D04A4200");A(CameraSubjectStencilExperiment.Site-8,"B8010000000F44C2");
            A(0x1FD678E,"4889DA4D89F1C5F877");
            var layout=CameraGameLayout.Create();Q(Module+layout.ContextGlobal,Context);Q(Context,Module+layout.ContextVtable);
            Q(Module+layout.ContextVtable,Module+0x1000);Q(Context+0x330,Player-0x30);Q(Player,Module+layout.PlayerVtable);
            Q(Module+layout.PlayerVtable,Module+0x1100);Put(Player+layout.LocalPlayerFlag,[1]);
            Q(Player+0x38,Position-Player-0x38);Q(Module+layout.PositionRelative,Position-Module-layout.PositionRelative);
            Put(Position,BitConverter.GetBytes(1f));Q(Player+0x78,0x230000000);Q(0x230000000,Player);Q(0x230000658,Player);
            Q(Context+0x878,0x250000000);Q(Context+0x1C0,0x260000000);Q(0x260001840,Backend);
            Q(Context+0x740,Ui);Put(Ui+CameraIconHideController.UiHideOffset,[0]);
            A(CameraIconHideController.Site,Convert.ToHexString(CameraIconHideController.Original));
            foreach(var (rva,hex) in CameraIconHideController.Anchors)A(rva,hex);
            Q(Module+0x4868340,Backend);Q(Backend,Module+0x24D6560);Put(Backend+0xF40,BitConverter.GetBytes(10));
            Q(Backend+0xF48,0x270000000);Q(Backend+0xF50,0x280000000);
            uint key=unchecked((uint)(Player+0xB934));
            for(int i=0;i<4;i++)Put(Player+0xB934+i*4,BitConverter.GetBytes(0x11111111u^key));
            Q(Context+0x78,0x290000000);Q(0x290000000,Module+0x24D0000);
            Q(Module+0x24D0228,Module+0x1FE4F00);Q(Module+0x24D02D0,Module+0x1FE5AA0);
        }
    }
}

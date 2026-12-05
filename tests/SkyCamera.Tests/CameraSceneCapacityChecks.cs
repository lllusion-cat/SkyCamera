using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraSceneCapacityChecks
{
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr address, nuint size, uint allocation, uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(IntPtr address, nuint size, uint type);
    internal static void Run(Action<bool, string> check)
    {
        // Run the production Update and remote-memory API against synthetic
        // objects in this test process. No hook is installed or executed.
        using var self = Process.GetCurrentProcess();
        using var memory = new ActivityMemory(self.Id, GameProcessIdentity.Capture(self));
        var blocks = new List<IntPtr>();
        var expandedPages = new List<long>();
        long Alloc(int bytes)
        {
            var p = VirtualAlloc(IntPtr.Zero, (nuint)bytes, 0x3000, 4);
            if (p == IntPtr.Zero) throw new Exception("capacity fixture allocation failed");
            blocks.Add(p); return p.ToInt64();
        }
        void Q(long address, long value) => memory.Write(address, BitConverter.GetBytes(value));
        void I(long address, int value) => memory.Write(address, BitConverter.GetBytes(value));
        long R(long address) => BitConverter.ToInt64(memory.Read(address, 8));
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        void Set(object instance, string field, object value) => instance.GetType().GetField(field, flags).SetValue(instance, value);
        try
        {
            long module = Alloc(0x2000000), cave = Alloc(CameraSceneController.Capacity + 4096);
            long context = Alloc(4096), player = Alloc(4096), renderer = Alloc(0x2000), backend = Alloc(0x3000), window = Alloc(4096), pool = Alloc(8192);
            Set(memory, "<ModuleBase>k__BackingField", module);
            var controller = new CameraSceneController(memory, "fixture.exe");
            expandedPages = (List<long>)controller.GetType().GetField("_configPages", flags).GetValue(controller);
            Set(controller, "_cave", cave); Set(controller, "_context", context); Set(controller, "_player", player);
            Set(controller, "_renderer", renderer); Set(controller, "_backend", backend);
            Set(controller, "_bindInstalled", true); Set(controller, "_createInstalled", true);
            var marker = new byte[] { 0x53, 0x4b, 0x59 };
            Set(controller, "_bindJump", marker); Set(controller, "_createCall", marker);
            memory.Write(module + CameraSceneController.BindSite, marker); memory.Write(module + CameraSceneController.CreateSite, marker);
            Q(context + 0x1C0, renderer); Q(renderer + 0x1840, backend); Q(context + 0x90, window); Q(backend + 0xF48, pool);
            I(window + 0xBC0, BitConverter.SingleToInt32Bits(1920)); I(window + 0xBC4, BitConverter.SingleToInt32Bits(1008));
            var programs = (Dictionary<int, string>)controller.GetType().GetField("_programs", flags).GetValue(controller);
            var sources = (Dictionary<string, byte[]>)controller.GetType().GetField("_sourceCode", flags).GetValue(controller);
            string[] names = { "Tonemap_p3_display", "Tonemap_p3_display_pq", "Tonemap_p3_linear", "Tonemap_p3_dci",
                "Tonemap_rec2020_pq", "Tonemap_rec709_sRGB", "Tonemap_rec709", "Tonemap_screenshot", "Tonemap_screenshot_hdr",
                "Tonemap_screenshot_uirecord", "Tonemap_screenshot_uirecord_hdr" };
            for (int index = 0; index < names.Length; index++)
            { programs.Add(index, names[index]); sources.Add(names[index], CameraFilterChecks.Source(worldFrame:true)); Q(pool + index * 0x1A8 + 0x88, 65536 + index); }
            var professional = CameraProfessional.Default with { Enabled = true, Contrast = 30 };
            Set(controller, "_requestedProfessional", professional);
            long state = cave + CameraSceneLayout.CodeBytes, previous = cave + CameraSceneController.ConfigStart;
            I(state + 56, 1); Q(state + 80, previous); Q(state + 48, 1);
            Set(controller, "_nextConfig", CameraSceneController.Capacity - 1);
            long focusShared = 0;
            bool seeThrough=false;
            var quality = CameraPhotoQuality.Default;
            void Update() => controller.Update(CameraAspect.Native, context, player, true, 0, professional: professional, quality: quality, focusShared: focusShared,targetSeeThrough:seeThrough);
            Update(); long published = R(state + 80), initialSet = published;
            check(controller.AdjustmentNotice == null && published != previous && expandedPages.Count == 1
                && published >= expandedPages[0] && published < expandedPages[0] + CameraSceneController.Capacity
                && memory.Int32(state + 56) == 1 && R(state + 48) > 1,
                "actual controller grows beyond 32 MiB and publishes a complete set without restarting or disarming");
            sources.Clear(); Update();
            check(controller.AdjustmentNotice == null && R(state + 80) == published && expandedPages.Count == 1,
                "repeated polling reuses expanded configuration without rebuilding shaders or allocating another page");
            foreach (string name in names) sources.Add(name, CameraFilterChecks.Source(worldFrame:true));
            I(state + CameraSceneLayout.PipelineLimit, 512); I(state + 100, 512);
            professional = professional with { Contrast = 31 }; Set(controller, "_requestedProfessional", professional);
            Update();
            long expandedSet = R(state + 80);
            check(controller.AdjustmentNotice == null && expandedSet != published
                && memory.Int32(state + CameraSceneLayout.PipelineLimit) == 1024 && memory.Int32(state + 56) == 1,
                "controller automatically grows full native pipeline cache in 512-slot blocks");
            published = expandedSet; I(state + 100, 1024); I(state + 60, 14);
            professional = professional with { Contrast = 32 }; Set(controller, "_requestedProfessional", professional); Update();
            check(controller.AdjustmentNotice == null && memory.Int32(state + CameraSceneLayout.PipelineLimit) == 1536
                && memory.Int32(state + 60) == 14 && R(state + 80) != published,
                "capacity error permits expansion while controller leaves native error ownership with render thread");
            published = R(state + 80); I(state + 60, 0);
            for (int limit = 1536; limit < CameraSceneLayout.MaxPipelineCapacity; limit += 512)
            {
                I(state + 100, limit); Update();
                check(memory.Int32(state + CameraSceneLayout.PipelineLimit) == limit + 512,
                    "pipeline capacity grows monotonically to " + (limit + 512));
            }
            I(state + 100, CameraSceneLayout.MaxPipelineCapacity); Update();
            check(controller.AdjustmentNotice == null && R(state + 80) == published,
                "already prepared choices remain usable when the pipeline budget is full");
            professional = professional with { Contrast = 33 }; Set(controller, "_requestedProfessional", professional); Update();
            controller.Disarm(); Q(state + 48, 1); Update();
            check(controller.AdjustmentNotice != null && R(state + 80) == published && memory.Int32(state + 56) == 1 && R(state + 48) > 1,
                "returning to camera mode reactivates the last complete publication even when the pending adjustment exceeds budget");
            I(state + 60, 14); Update();
            check(controller.AdjustmentNotice?.Contains("安全上限") == true && R(state + 80) == published && memory.Int32(state + 56) == 1,
                "native cache-full diagnostic retains cached effects rather than disarming the entire scene");
            professional = professional with { Contrast = 30 }; Set(controller, "_requestedProfessional", professional); Update();
            check(controller.AdjustmentNotice == null && R(state + 80) == initialSet && R(state + 80) != published,
                "historical prepared choices remain selectable at the final capacity limit");
            int usedBefore = (int)controller.GetType().GetField("_nextConfig", flags).GetValue(controller);
            professional = professional with { Iso = 200, Shutter = 250 }; Set(controller, "_requestedProfessional", professional); Update();
            check(controller.AdjustmentNotice == null && R(state + 80) == initialSet
                && (int)controller.GetType().GetField("_nextConfig", flags).GetValue(controller) == usedBefore,
                "equivalent exposure parameters reuse identical shader configs and pipelines even at final capacity");
            // Content equality is stronger than parameter equality: guides never
            // affect photo shaders. Keep photo configs and frozen set untouched.
            I(state + 60, 0); I(state + 100, 0); Set(controller, "_deferredSettings", null);
            published = R(state + 80); long photoBefore = R(published + 8 + 7 * 8);
            long frozenSet = published;
            byte[] frozenBefore = memory.Read(frozenSet, 144); Q(state + CameraSceneLayout.PhotoConfig, frozenSet);
            professional = professional with { Guides = CameraGuides.Thirds }; Set(controller, "_requestedProfessional", professional); Update();
            long guideSet = R(state + 80), photoAfter = R(guideSet + 8 + 7 * 8);
            check(controller.AdjustmentNotice == null && guideSet != published && photoBefore == photoAfter
                && R(state + CameraSceneLayout.PhotoConfig) == published && memory.Read(published, 144).SequenceEqual(frozenBefore),
                "changing guides reuses identical photo shader and never alters the frozen photo publication");
            focusShared = Alloc(4096); I(focusShared+392,1);I(focusShared+400,1);I(focusShared+404,1);
            Q(focusShared+408,65536);Q(focusShared+432,context);Q(focusShared+440,player);Q(focusShared+448,65536);
            I(focusShared+464,1);I(focusShared+468,2);I(focusShared+484,BitConverter.SingleToInt32Bits(10));
            byte[] focusBefore = memory.Read(focusShared,512);
            Update();long markedSet=R(state+CameraSceneLayout.MarkerConfig);
            check(controller.AdjustmentNotice==null && R(state+80)==guideSet && markedSet!=0 && markedSet!=guideSet
                && memory.Int32(markedSet)==7 && R(state+CameraSceneLayout.MarkerBase)==guideSet
                && R(state+CameraSceneLayout.FocusShared)==focusShared,
                "production controller publishes a separate seven-program highlighted display set with the unchanged base set");
            check(R(state+CameraSceneLayout.PhotoConfig)==frozenSet && R(guideSet+8+7*8)==photoAfter
                && memory.Read(frozenSet,144).SequenceEqual(frozenBefore) && memory.Read(focusShared,512).SequenceEqual(focusBefore),
                "marker publication changes neither frozen photo shaders nor native focus target state");
            int markerBytes=(int)controller.GetType().GetField("_nextConfig",flags).GetValue(controller);
            I(focusShared+392,2);Update();
            check(CameraFocusMarker.Read(memory,focusShared,context,player)?.Z==10
                &&R(state+CameraSceneLayout.MarkerConfig)==markedSet,
                "explicit XYZ focus retains the same native world-marker rendering path");
            I(focusShared+392,1);
            seeThrough=true;Update();long throughSet=R(state+CameraSceneLayout.MarkerConfig);
            check(throughSet!=markedSet && R(state+80)==guideSet && R(state+CameraSceneLayout.PhotoConfig)==frozenSet
                && memory.Read(focusShared,512).SequenceEqual(focusBefore),
                "see-through switches immutable display geometry without altering scene, frozen photo or native fixed point");
            seeThrough=false;Update();
            check(R(state+CameraSceneLayout.MarkerConfig)==markedSet,"disabling see-through reuses the original depth-tested marker");
            int bothMarkerBytes=(int)controller.GetType().GetField("_nextConfig",flags).GetValue(controller);
            for(int i=0;i<20;i++){seeThrough=!seeThrough;Update();}
            check(R(state+CameraSceneLayout.MarkerConfig)==markedSet
                && (int)controller.GetType().GetField("_nextConfig",flags).GetValue(controller)==bothMarkerBytes,
                "repeated occlusion toggling reuses both cached configurations without target recapture or allocation");
            markerBytes=bothMarkerBytes;
            Update();check(R(state+CameraSceneLayout.MarkerConfig)==markedSet
                && (int)controller.GetType().GetField("_nextConfig",flags).GetValue(controller)==markerBytes,
                "repeated target highlight polling allocates no additional shader or configuration");
            I(focusShared+468,3);Update();
            check(R(state+CameraSceneLayout.MarkerConfig)==markedSet
                && (int)controller.GetType().GetField("_nextConfig",flags).GetValue(controller)==markerBytes,
                "polling during an in-flight focus update retains immutable geometry instead of blinking it off");
            I(focusShared+468,4); I(focusShared+400,2);I(focusShared+464,2);
            I(focusShared+476,BitConverter.SingleToInt32Bits(3));Update();
            long retargeted=R(state+CameraSceneLayout.MarkerConfig);
            check(retargeted==markedSet && R(state+80)==guideSet
                && (memory.Int32(retargeted+4)&int.MinValue)!=0
                && (int)controller.GetType().GetField("_nextConfig",flags).GetValue(controller)==markerBytes,
                "retargeting uses a dynamic world uniform without allocating shaders, pipelines or identity tables");
            check(R(state+CameraSceneLayout.PhotoConfig)==frozenSet
                && memory.Read(frozenSet,144).SequenceEqual(frozenBefore),
                "retargeting world geometry cannot alter an in-flight photo publication");
            int retargetBytes=(int)controller.GetType().GetField("_nextConfig",flags).GetValue(controller);
            I(focusShared+400,3);I(focusShared+464,3);Update();
            long samePoint=R(state+CameraSceneLayout.MarkerConfig);
            check(samePoint==retargeted && R(samePoint+8)==R(retargeted+8)
                && (int)controller.GetType().GetField("_nextConfig",flags).GetValue(controller)==retargetBytes,
                "recapturing the same XYZ reuses the complete immutable marker publication");
            for(int i=0;i<1000;i++){I(focusShared+476,BitConverter.SingleToInt32Bits(i*.01f));I(focusShared+400,4+i);I(focusShared+464,4+i);Update();}
            check(R(state+CameraSceneLayout.MarkerConfig)==markedSet
                && (int)controller.GetType().GetField("_nextConfig",flags).GetValue(controller)==retargetBytes,
                "1000 moving target updates consume no additional marker configuration or pipeline cache");
            check(CameraFocusMarker.Read(memory,focusShared,context,player+8)==null,
                "external world capture refuses a different account identity");
            I(focusShared+404,2);
            check(CameraFocusMarker.Read(memory,focusShared,context,player)==null,
                "invalid native focus state never becomes a new world geometry capture");
            I(focusShared+404,1);
            focusShared=0;Update();
            check(R(state+CameraSceneLayout.FocusShared)==0 && R(state+CameraSceneLayout.MarkerConfig)==0 && R(state+80)==guideSet,
                "disabling target highlight retains the current grading and leaves photos unchanged");
            I(window+0xB78,BitConverter.SingleToInt32Bits(1920)); I(window+0xB7C,BitConverter.SingleToInt32Bits(1008));
            foreach (int percent in CameraPhotoQuality.RenderPercents)
            {
                quality = new CameraPhotoQuality { Enabled=true, Detail=0, RenderPercent=percent };
                long before=R(state+80); Update();
                check(R(state+80)==before,"debounced photo resolution preserves the entire preceding publication at "+percent);
                Set(controller,"_strengthChanged",Environment.TickCount64-1000); Update();
                long selected=R(state+80), photo=R(selected+8+7*8);
                var size=quality.RenderSize(1920,1008);
                check(memory.Int32(selected+4)==percent && memory.Int32(photo+16)==size.Width && memory.Int32(photo+20)==size.Height,
                    "immutable photo set carries matching scale and photo shader dimensions at "+percent);
                check(R(state+CameraSceneLayout.PhotoConfig)==frozenSet && memory.Read(frozenSet,144).SequenceEqual(frozenBefore),
                    "photo resolution changes leave an in-flight photo publication immutable at "+percent);
            }
            quality=quality with { SceneResolution=true }; Set(controller,"_requestedQuality",quality);Update();
            long preciseSet=R(state+80);
            check(memory.Int32(preciseSet+156)==1 && memory.Int32(preciseSet+4)==200,
                "full scene precision is part of the immutable photo settings publication");
            quality=quality with { SceneResolution=false };Set(controller,"_requestedQuality",quality);Update();
            check(R(state+80)!=preciseSet && memory.Int32(R(state+80)+156)==0 &&memory.Int32(preciseSet+156)==1,
                "disabling scene precision selects a complete set without rewriting an in-flight publication");
            quality=CameraPhotoQuality.Default; Set(controller,"_requestedQuality",quality); Update();
            check(R(state+80)==guideSet && memory.Int32(guideSet+4)==0,"disabling high-resolution photos restores the cached native-quality publication");
            // Force each additional page boundary; only four pages may exist.
            for (int page = 2; page <= CameraSceneController.MaxConfigPages; page++)
            {
                Set(controller, "_nextConfig", CameraSceneController.Capacity - 1);
                professional = professional with { Contrast = 40 + page }; Set(controller, "_requestedProfessional", professional); Update();
                check(page < CameraSceneController.MaxConfigPages
                    ? controller.AdjustmentNotice == null && expandedPages.Count == page
                    : controller.AdjustmentNotice?.Contains("安全上限") == true && expandedPages.Count == page - 1,
                    "configuration pages remain bounded at boundary " + page);
                check(R(state + CameraSceneLayout.PhotoConfig) == frozenSet
                    && memory.Read(frozenSet, 144).SequenceEqual(frozenBefore),
                    "configuration expansion preserves pending photo snapshot at boundary " + page);
            }
            published = R(state + 80); sources.Clear(); Update();
            check(controller.AdjustmentNotice?.Contains("安全上限") == true && R(state + 80) == published,
                "deferred final-budget requests do not repeatedly allocate or rebuild shaders");
            I(state + 60, 13); bool rejected = false;
            try { Update(); } catch (InvalidDataException) { rejected = true; }
            check(rejected, "genuine shader creation failures remain errors rather than being hidden as capacity deferrals");
            I(state + 60, 0); I(state + CameraSceneLayout.PipelineLimit, CameraSceneLayout.MaxPipelineCapacity + 512); rejected = false;
            try { Update(); } catch (InvalidDataException) { rejected = true; }
            check(rejected, "capacity growth refuses corrupt native capacity metadata");
            I(state + CameraSceneLayout.PipelineLimit, 512); I(state + 100, 513); rejected = false;
            try { Update(); } catch (InvalidDataException) { rejected = true; }
            check(rejected, "capacity growth refuses out-of-range native cache counts");
            I(state + 100, 0); I(state + 60, 14); Q(renderer + 0x1840, backend + 16); rejected = false;
            try { Update(); } catch (InvalidDataException) { rejected = true; }
            check(rejected, "capacity handling never bypasses renderer identity validation");
        }
        finally
        {
            // Only this test's unused synthetic pages are released; production
            // never frees published graphics configurations under live commands.
            foreach (long page in expandedPages) memory.FreeUninstalled(page);
            foreach (var block in blocks) VirtualFree(block, 0, 0x8000);
        }
    }
}


using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Security.Cryptography;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraVersionChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var camera = CameraGameLayout.Create();
        var other = new ActivityLayout();
        check(camera.ImageSha256 == other.ImageSha256 && camera.ContextGlobal == 0x4728460
            && camera.LocalPlayerFlag == 0xB930, "camera uses its separately validated December image and local actor field");
        check(other.ContextGlobal == 0x4728460 && other.LocalPlayerFlag == 0xB930,
            "business and camera layouts independently validate the same December image");
    }

    // Read-only check of loaded native code and actor identity against the pinned on-disk image hash.
    internal static int VerifyImage(int pid, string folder)
    {
        using var process = Process.GetProcessById(pid);
        var target = GameProcessIdentity.Capture(process);
        using var image = File.OpenRead(target.ImagePath);
        if (Convert.ToHexString(SHA256.HashData(image)) != CameraGameLayout.ImageSha256)
            throw new InvalidDataException("Unexpected game image");
        using var memory = new ActivityMemory(pid, target);
        var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
        var sites = new (long Site, byte[] Original)[]
        {
            (CameraHookCode.Site, CameraHookCode.Original),
            (CameraAspectHookCode.RequestSite, CameraAspectHookCode.RequestOriginal),
            (CameraAspectHookCode.CropSite, CameraAspectHookCode.CropOriginal),
            (CameraPhotoResolutionCode.Site, CameraPhotoResolutionCode.Original),
            (CameraPhotoSceneCode.Site, CameraPhotoSceneCode.Original),
            (CameraRotationHookCode.Site, CameraRotationHookCode.Original),
            (CameraSceneController.BindSite, CameraSceneController.BindOriginal),
            (CameraSceneController.CreateSite, CameraSceneController.CreateOriginal),
            (CameraDroneDetachController.Site, CameraDroneDetachController.Original),
            (CameraDroneDetachController.ActionSite, CameraDroneDetachController.ActionOriginal),
            (CameraDroneDetachController.PoseSite, CameraDroneDetachController.PoseOriginal),
            (CameraDroneDetachController.InputSite, CameraDroneDetachController.InputOriginal),
            (CameraDroneDetachController.PublishSite, CameraDroneDetachController.PublishOriginal),
            (CameraDroneDetachController.Exit, CameraDroneDetachController.ExitWrapper),
            (CameraDronePoseController.TickSite, CameraDronePoseController.TickOriginal),
            (CameraDronePoseController.CommandSite, CameraDronePoseController.CommandOriginal),
            (CameraRecordingHookCode.FpsSite, CameraRecordingHookCode.FpsOriginal),
            (CameraRecordingHookCode.LimitSite, CameraRecordingHookCode.LimitOriginal),
            (CameraRecordingHookCode.StopSite, CameraRecordingHookCode.StopOriginal),
            (CameraRecordingHookCode.ExitSite, CameraRecordingHookCode.ExitOriginal),
            (CameraRecordingHookCode.RenderSite, CameraRecordingHookCode.RenderOriginal),
            (CameraRecordingHookCode.BitrateSite, CameraRecordingHookCode.BitrateOriginal),
            (CameraRecordingHookCode.ResultSite, CameraRecordingHookCode.ResultOriginal)
        };
        sites=sites.Concat(CameraDroneOwnershipReader.Fingerprints.Select(f=>(f.Site,Convert.FromHexString(f.Bytes)))).ToArray();
        foreach (var (site, original) in sites)
        {
            byte[] actual = memory.Read(memory.ModuleBase + site, original.Length);
            if (!actual.SequenceEqual(original)) throw new InvalidDataException($"Native site mismatch: {site:X}: {Convert.ToHexString(actual)}");
        }
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "image-validation.json"), JsonSerializer.Serialize(new { Target = target, Sites = sites.Length, Actor = actor, Writes = false }));
        Console.WriteLine($"{sites.Length} loaded native camera sites match the pinned game image");
        return 0;
    }

    internal static int VerifyDroneOwnership(int pid,string folder)
    {
        using var process=Process.GetProcessById(pid);
        var target=GameProcessIdentity.Capture(process);
        using var image=File.OpenRead(target.ImagePath);
        if(Convert.ToHexString(SHA256.HashData(image))!=CameraGameLayout.ImageSha256)
            throw new InvalidDataException("Unexpected game image");
        using var memory=new ActivityMemory(pid,target);
        foreach(var(site,bytes) in CameraDroneOwnershipReader.Fingerprints)
            if(!memory.Read(memory.ModuleBase+site,bytes.Length/2).SequenceEqual(Convert.FromHexString(bytes)))
                throw new InvalidDataException($"Ownership query mismatch: {site:X}");
        var reader=new CameraDroneOwnershipReader(memory.Read,memory.ModuleBase);
        var samples=new List<string>();
        for(int i=0;i<20;i++){
            var actor=LocalActorResolver.Resolve(memory,CameraGameLayout.Create());
            samples.Add(reader.Read(actor.Context,actor.Player).ToString());
            Thread.Sleep(100);
        }
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder,"drone-ownership.json"),JsonSerializer.Serialize(new{Target=target,Samples=samples,Writes=false}));
        Console.WriteLine("Native drone ownership (read only): "+string.Join(", ",samples.Distinct()));
        return 0;
    }
}

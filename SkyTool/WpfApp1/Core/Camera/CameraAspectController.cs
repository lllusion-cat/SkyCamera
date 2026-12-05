using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace InfiniteEnergy.Camera;

internal sealed class CameraAspectController(ActivityMemory memory)
{
    private long _cave;
    private byte[] _requestJump, _cropJump, _resolutionJump, _sceneJump;
    private bool _requestInstalled, _cropInstalled, _resolutionInstalled, _everInstalled;
    private bool _installAttempted;
    private bool _sceneInstalled;
    internal bool Installed => _requestInstalled && _cropInstalled && _resolutionInstalled && _sceneInstalled;
    internal long PhotoMailbox => _cave == 0 ? 0 : _cave + 4096;
    internal void Install()
    {
        if (Installed) return;
        if (_installAttempted) throw new InvalidOperationException("比例注入尚未完成，请关闭注入后重试");
        _installAttempted = true;
        long module = memory.ModuleBase;
        Require(module + CameraAspectHookCode.RequestSite, CameraAspectHookCode.RequestOriginal);
        Require(module + CameraAspectHookCode.CropSite, CameraAspectHookCode.CropOriginal);
        Require(module + CameraPhotoResolutionCode.Site, CameraPhotoResolutionCode.Original);
        Require(module + CameraPhotoSceneCode.Site, CameraPhotoSceneCode.Original);
        // Establish that this is still the game's native shutter -> request -> pixel encoder path.
        Require(module + 0xCB9BB0, Convert.FromHexString("4C8D0DC4F7AF02B201E8B26AB800"));
        Require(module + 0xE34F6, Convert.FromHexString("4489B0A80000008998AC00000089B8B00000004C89B8A0000000"));
        Require(module + 0xFA4F9, Convert.FromHexString("C5FA2C86E0000000488B8EA0000000448B8EAC000000"));
        _cave = memory.AllocateNear(module + CameraAspectHookCode.CropSite);
        memory.Write(_cave + 4096, new byte[192]);
        memory.Write(_cave, CameraAspectHookCode.Request(_cave + 4096, module,
            module + 0x2437900, module + 0x2495CC0));
        memory.Write(_cave + 1024, CameraAspectHookCode.Crop(_cave + 4096, module));
        byte[] resolution = CameraPhotoResolutionCode.Build(_cave + 4096, module + 0x4728460,
            module + 0x2437900, module + 0x2495CC0, module + 0x24D6560,
            module + CameraPhotoResolutionCode.Site + CameraPhotoResolutionCode.Original.Length);
        if (resolution.Length > 1024) throw new InvalidDataException("照片分辨率代码超出容量");
        memory.Write(_cave + 2048, resolution);
        byte[] scene = CameraPhotoSceneCode.Build(_cave + 4096, module + 0x183FABE,
            module + CameraPhotoSceneCode.Site + CameraPhotoSceneCode.Original.Length);
        if (scene.Length > 1024) throw new InvalidDataException("照片场景代码超出容量");
        memory.Write(_cave + 3072, scene);
        memory.MakeExecutable(_cave, 4096);
        _requestJump = CameraAspectHookCode.Jump(module + CameraAspectHookCode.RequestSite, _cave, CameraAspectHookCode.RequestOriginal.Length);
        _cropJump = CameraAspectHookCode.Jump(module + CameraAspectHookCode.CropSite, _cave + 1024, CameraAspectHookCode.CropOriginal.Length);
        _resolutionJump = CameraAspectHookCode.Jump(module + CameraPhotoResolutionCode.Site, _cave + 2048, CameraPhotoResolutionCode.Original.Length);
        _sceneJump = CameraAspectHookCode.Jump(module + CameraPhotoSceneCode.Site, _cave + 3072, CameraPhotoSceneCode.Original.Length);
        // Install the inert encoder before arming any shutter request. Preserve
        // ownership on partial installation/protection/readback failures for retry.
        _cropInstalled = _everInstalled = true;
        memory.Patch(module + CameraAspectHookCode.CropSite, CameraAspectHookCode.CropOriginal, _cropJump);
        _resolutionInstalled = true;
        memory.Patch(module + CameraPhotoResolutionCode.Site, CameraPhotoResolutionCode.Original, _resolutionJump);
        _sceneInstalled = true;
        memory.Patch(module + CameraPhotoSceneCode.Site, CameraPhotoSceneCode.Original, _sceneJump);
        _requestInstalled = true;
        memory.Patch(module + CameraAspectHookCode.RequestSite, CameraAspectHookCode.RequestOriginal, _requestJump);
    }
    private void Require(long at, byte[] expected)
    {
        if (!memory.Read(at, expected.Length).SequenceEqual(expected))
            throw new InvalidDataException("原生拍照比例指令校验失败，未覆盖现有修改");
    }
    internal (int Width, int Height) Update(CameraAspect aspect, long context, long player, bool inCamera, bool filter = false, bool highQuality = false, int renderPercent = 100)
    {
        CameraAspects.Parts(aspect);
        CameraPhotoQuality.Validate(new() { Enabled = highQuality, RenderPercent = renderPercent });
        if (aspect == CameraAspect.Native && !filter && !highQuality) { Disarm(); return default; }
        Install();
        Require(memory.ModuleBase + CameraAspectHookCode.RequestSite, _requestJump);
        Require(memory.ModuleBase + CameraAspectHookCode.CropSite, _cropJump);
        Require(memory.ModuleBase + CameraPhotoResolutionCode.Site, _resolutionJump);
        Require(memory.ModuleBase + CameraPhotoSceneCode.Site, _sceneJump);
        if (!inCamera) { Disarm(); return default; }
        // Native screen capture is the only verified frame-to-photo mapping.
        if (memory.Byte(memory.ModuleBase + 0x39A9798) != 1
            || memory.Read(memory.ModuleBase + 0x436D901, 15).Any(v => v != 0))
            throw new InvalidDataException("原生拍摄尺寸设置已变化，比例功能暂缓");
        long window = memory.Pointer(context + 0x90), renderer = memory.Pointer(context + 0x1C0);
        float w = memory.Float(window + 0xB78), h = memory.Float(window + 0xB7C);
        if (!float.IsFinite(w) || !float.IsFinite(h) || w is < 8 or > 16384 || h is < 8 or > 16384)
            throw new InvalidDataException("原生取景尺寸无效");
        var crop = CameraAspects.Crop((int)w, (int)h, aspect);
        if (BitConverter.ToInt64(memory.Read(_cave + 4104, 8)) != context
            || BitConverter.ToInt64(memory.Read(_cave + 4112, 8)) != renderer
            || BitConverter.ToInt64(memory.Read(_cave + 4160, 8)) != player)
        {
            Disarm();
            memory.Write(_cave + 4128, BitConverter.GetBytes(0L));
            memory.Write(_cave + 4104, BitConverter.GetBytes(context).Concat(BitConverter.GetBytes(renderer)).ToArray());
            memory.Write(_cave + 4160, BitConverter.GetBytes(player));
        }
        // One aligned atomic ratio write. Each shutter freezes its own ratio;
        // changing the dropdown cannot alter an already requested photo.
        memory.Write(_cave + 4200, BitConverter.GetBytes(highQuality ? renderPercent : 100));
        memory.Write(_cave + 4192, BitConverter.GetBytes(highQuality ? 1 : 0));
        memory.Write(_cave + 4120, memory.Read(renderer + 0x17C0, 4));
        long request = aspect == CameraAspect.Native ? CameraSceneLayout.NativePhoto : CameraAspects.Packed(aspect);
        memory.Write(_cave + 4096, BitConverter.GetBytes(request));
        if (BitConverter.ToInt64(memory.Read(_cave + 4096, 8)) != request)
            throw new InvalidDataException("比例设置读回不一致");
        return ((int)w, (int)h);
    }
    internal void Disarm()
    {
        if (_cave != 0 && !memory.HasExited) memory.Write(_cave + 4096, BitConverter.GetBytes(0L));
    }
    internal void Restore()
    {
        Disarm();
        if (memory.HasExited) return;
        if (_requestInstalled)
        {
            long site = memory.ModuleBase + CameraAspectHookCode.RequestSite;
            if (!memory.Read(site, CameraAspectHookCode.RequestOriginal.Length).SequenceEqual(CameraAspectHookCode.RequestOriginal))
                memory.Patch(site, _requestJump, CameraAspectHookCode.RequestOriginal);
            _requestInstalled = false;
        }
        // A shutter freezes its ratio until the native encoder consumes it.
        // Preserve that encoder hook while a photo is still in flight, including
        // when the user closes the tool immediately after pressing the shutter.
        if (_cave != 0 && _cropInstalled)
        {
            var wait = Stopwatch.StartNew();
            while (BitConverter.ToInt64(memory.Read(_cave + 4128, 8)) != 0)
            {
                if (wait.ElapsedMilliseconds >= 2000)
                    throw new InvalidOperationException("原生照片仍在处理中，请稍后再次关闭");
                Thread.Sleep(10);
                if (memory.HasExited) return;
            }
        }
        if (_sceneInstalled)
        {
            if (memory.Int32(_cave + 4096 + 184) != 0)
                throw new InvalidOperationException("原生照片场景仍在处理中，请稍后再次关闭");
            long site = memory.ModuleBase + CameraPhotoSceneCode.Site;
            if (!memory.Read(site, CameraPhotoSceneCode.Original.Length).SequenceEqual(CameraPhotoSceneCode.Original))
                memory.Patch(site, _sceneJump, CameraPhotoSceneCode.Original);
            _sceneInstalled = false;
        }
        if (_resolutionInstalled)
        {
            if (memory.Int32(_cave + 4096 + 144) != 0)
                throw new InvalidOperationException("原生照片分辨率仍在处理中，请稍后再次关闭");
            long site = memory.ModuleBase + CameraPhotoResolutionCode.Site;
            if (!memory.Read(site, CameraPhotoResolutionCode.Original.Length).SequenceEqual(CameraPhotoResolutionCode.Original))
                memory.Patch(site, _resolutionJump, CameraPhotoResolutionCode.Original);
            _resolutionInstalled = false;
        }
        // Already-entered trampolines can return after removal. Inert pages stay
        // allocated, as for other Core hooks.
        if (_cropInstalled)
        {
            long site = memory.ModuleBase + CameraAspectHookCode.CropSite;
            if (!memory.Read(site, CameraAspectHookCode.CropOriginal.Length).SequenceEqual(CameraAspectHookCode.CropOriginal))
                memory.Patch(site, _cropJump, CameraAspectHookCode.CropOriginal);
            _cropInstalled = false;
        }
        if (_cave != 0 && !_everInstalled) { memory.FreeUninstalled(_cave); _cave = 0; }
    }
}

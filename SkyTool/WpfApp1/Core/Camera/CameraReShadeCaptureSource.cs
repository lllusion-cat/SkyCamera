using System;
using System.IO;
using System.Security.Cryptography;
using Sky.Camera.ReShade;

namespace InfiniteEnergy.Camera;

// 独立只读桥，不要求开启相机注入，也不改变相机或录像状态。
internal sealed class CameraReShadeCaptureSource(GameProcessIdentity target) : IReShadeCaptureSource
{
    private ActivityMemory memory;
    private bool verified;
    public ReShadeCaptureTarget Read()
    {
        if (!verified) {
            using var file = File.OpenRead(target.ImagePath);
            if (!GameImageVersions.Matches(Convert.ToHexString(SHA256.HashData(file)), CameraGameLayout.ImageSha256))
                throw new InvalidDataException("当前游戏版本未通过拍摄接口校验，ReShade 拍摄联动暂缓。");
            verified = true;
        }
        memory ??= new ActivityMemory(target.ProcessId, target);
        var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
        long renderer = memory.Pointer(actor.Context + 0x1C0), backend = memory.Pointer(renderer + 0x1840);
        if (memory.Pointer(backend) != memory.ModuleBase + 0x24D6560
            || memory.Pointer(memory.ModuleBase + 0x4868340) != backend)
            throw new InvalidDataException("拍摄渲染器身份已变化，ReShade 拍摄联动暂缓。");
        if (actor != LocalActorResolver.Resolve(memory, CameraGameLayout.Create()))
            throw new InvalidDataException("角色正在切换，暂缓 ReShade 拍摄联动。");
        return new((ulong)memory.ModuleBase, (ulong)actor.Context, (ulong)actor.Player, (ulong)renderer, (ulong)Environment.TickCount64);
    }
    public void Dispose() { memory?.Dispose(); memory = null; }
}

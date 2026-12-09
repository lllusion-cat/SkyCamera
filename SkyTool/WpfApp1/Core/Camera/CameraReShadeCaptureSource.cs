using System;
using Sky.Camera.ReShade;

namespace InfiniteEnergy.Camera;

// 独立只读桥，不要求开启相机注入，也不改变相机或录像状态。
internal sealed class CameraReShadeCaptureSource(GameProcessIdentity target) : IReShadeCaptureSource
{
    private CompatibilityMemory memory;
    private bool disposed;
    public ReShadeCaptureTarget Read()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        memory ??= new CompatibilityMemory(target);
        memory.RequireIdentity();
        // 与开屏共用实际接口校验；每次发布短租约都复核，不缓存旧场景的通过状态。
        var result = new CameraCompatibilityChecker(memory.Module, memory.Read, memory.RequireRange, _ => { }).ReadCaptureTarget();
        memory.RequireIdentity();
        return result;
    }
    public void Dispose() { disposed = true; memory?.Dispose(); memory = null; }
}

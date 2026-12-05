using System;
using System.IO;
using System.Linq;

namespace InfiniteEnergy.Camera;

internal sealed record CameraSecondaryImage(CameraShot Shot, long Sequence, byte[] Rgba);
internal sealed record CameraSecondaryUpdate(string Notice, CameraSecondaryImage Image = null);
internal interface ICameraSecondaryPreview : IDisposable
{
    long ScopeAddress { get; }
    CameraSecondaryUpdate Tick(CameraShot target);
}
internal interface ICameraSecondarySource : IDisposable
{
    long ScopeAddress { get; }
    long RotationPhaseAddress { get; }
    void Install();
    bool Pause();
    bool ArmShot(CameraShot shot);
    byte[] Snapshot();
    double CaptureCostMilliseconds();
    byte[] PoseSnapshot();
    byte[] Pixels();
}

// Called serially by the existing account worker under its camera lease.
// One native request and one immutable CPU publication; never queues frames.
// A paused session keeps its allocation/hooks for reuse until injection ends.
internal sealed class CameraSecondaryPreview(GameProcessIdentity identity, Action<long> publishScope = null,
    Func<GameProcessIdentity, ICameraSecondarySource> create = null, Func<long> clock = null) : ICameraSecondaryPreview
{
    internal const int FastIntervalMilliseconds = 500;
    private ICameraSecondarySource owner;
    private CameraShot pending;
    private long armedAt, nextAt, sequence;
    private int intervalMilliseconds = FastIntervalMilliseconds;
    private double renderCostMilliseconds;
    private bool installed;
    internal double LastCaptureCostMilliseconds { get; private set; }
    internal int QuietIntervalMilliseconds => intervalMilliseconds;
    public long ScopeAddress => installed ? owner.ScopeAddress : 0;
    public CameraSecondaryUpdate Tick(CameraShot target)
    {
        if (target == null)
        {
            if (owner != null && !owner.Pause()) return new("正在等待副机位恢复主视角…");
            pending = null;
            return new("副机位预览已暂停。");
        }
        target.Validate();
        if (!installed)
        {
            // Retain even a partially installed owner so cleanup can retry.
            owner ??= create != null ? create(identity) : new CameraSecondaryAutoExperiment(identity);
            owner.Install(); installed = true;
            // Phase 1 is only the alternate view. Phase 2 already renders the
            // main camera's history recovery and must retain its normal roll.
            publishScope?.Invoke(owner.RotationPhaseAddress);
        }
        long now = clock != null ? clock() : Environment.TickCount64;
        if (pending != null)
        {
            byte[] h = owner.Snapshot(), p = owner.PoseSnapshot();
            if (BitConverter.ToInt32(h, 76) == 1
                && (BitConverter.ToInt32(h, 152) != 0 || !ReferenceEquals(pending, target)) && owner.Pause())
            {
                pending = null;
                return new("取帧已暂停：原生拍照、录像或预览机位正在变化。");
            }
            if (BitConverter.ToInt32(h, 76) == 3 && BitConverter.ToInt32(h, 72) == 0 && BitConverter.ToInt32(h, 80) == 0)
            {
                var completed = pending; pending = null;
                double captureMilliseconds = owner.CaptureCostMilliseconds();
                if (!double.IsFinite(captureMilliseconds) || captureMilliseconds < 0)
                    captureMilliseconds = Math.Max(FastIntervalMilliseconds, now - armedAt);
                LastCaptureCostMilliseconds = captureMilliseconds;
                // Budget approximately 10% of elapsed time for this shared
                // render pass. Immediately back off on a slow pass; recover
                // gradually. This is pacing, not a guarantee of unchanged FPS.
                renderCostMilliseconds = Math.Max(captureMilliseconds, renderCostMilliseconds * .8);
                intervalMilliseconds = (int)Math.Clamp(Math.Ceiling(renderCostMilliseconds * 9), FastIntervalMilliseconds, 90000);
                nextAt = now + intervalMilliseconds;
                if (BitConverter.ToInt32(p, 72) != 2 || !p.AsSpan(80, 80).SequenceEqual(p.AsSpan(320, 80)))
                    throw new InvalidDataException("副机位主视角恢复读回不一致，已停止刷新");
                if (!p.AsSpan(160, 80).SequenceEqual(p.AsSpan(240, 80)))
                    throw new InvalidDataException("副机位目标姿态未进入渲染，已停止刷新");
                byte[] pixels = owner.Pixels();
                if (pixels == null || pixels.Length != CameraSecondaryAutoExperiment.Capacity)
                    throw new InvalidDataException("副机位像素未完成，已停止刷新");
                if (!ReferenceEquals(completed, target)) return new("正在更换预览机位…");
                return new($"正在预览“{target.Name}” · 640×360 · 自适应 {intervalMilliseconds / 1000.0:0.#} 秒 · 第 {++sequence} 帧", new(target, sequence, pixels));
            }
            if (now - armedAt > 10000) throw new InvalidDataException("副机位取帧超时，已暂停；请保持无人机取景且停止原生录像后重试");
            return new("等待副机位像素与主视角恢复…");
        }
        if (now < nextAt) return new($"正在预览“{target.Name}” · 自适应 {intervalMilliseconds / 1000.0:0.#} 秒 · 等待下一帧");
        if (!owner.ArmShot(target)) return new("等待无人机取景；拍照、预览或录像期间暂停取帧。");
        pending = target; armedAt = now;
        return new("正在渲染副机位…");
    }
    public void Dispose()
    {
        owner?.Dispose(); publishScope?.Invoke(0); owner = null; installed = false; pending = null;
    }
}

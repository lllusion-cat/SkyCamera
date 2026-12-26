using System;
namespace InfiniteEnergy.Camera;

internal enum FollowLensMode { Relative, Absolute }
internal enum CameraFocusMode { Strict, Soft }

internal sealed record CameraMotion(bool Cinematic = false, int Smoothness = 50,
    bool Breathing = false, int BreathStrength = 25, int BreathsPerMinute = 14,
    bool SmoothMovement = false, int MovementStrength = 50,
    bool FixedPoint = false, float FocusDistance = 50, uint FocusRevision = 0, bool HighlightTarget = false,
    bool TargetSeeThrough = false, CameraFocusMode FocusMode = CameraFocusMode.Strict,
    int CinematicRate = 100, int MovementRate = 100, CameraRouteTarget FocusTarget = null,
    bool Follow = false, CameraFocusMode FollowMode = CameraFocusMode.Soft,
    bool RelativePosition = false, bool LockLens = false, FollowLensMode LensMode = FollowLensMode.Relative,
    int FollowSmoothness = 50)
{
    // 仅由当前账号的工作线程附加，绝不写进配置或轨迹。
    internal ScenePlayerEntry FollowActor { get; init; }
    internal static readonly CameraMotion Default = new();
    internal bool NeedsHeading => RelativePosition || (LockLens && LensMode==FollowLensMode.Relative);
    // 低两位控制缓动；机位、相对镜头、绝对镜头各用一位。
    internal uint FollowFlags => (RelativePosition?4u:0u) | (!LockLens?0u:LensMode==FollowLensMode.Relative?8u:16u);
    internal bool Active => Cinematic || Breathing || SmoothMovement || FixedPoint || Follow;
    // Keep the UI normalized to 100%; double the original response at each value.
    // Independent response rate: 100% preserves the original timing. Scaling
    // the time constant keeps the damping stable at every render frame rate.
    internal float SmoothSeconds => 2 * (0.07f + Smoothness * 0.0043f) * (100f / CinematicRate);
    internal float MovementSeconds => (0.07f + MovementStrength * 0.0043f) * (100f / MovementRate);
    internal float Amplitude => BreathStrength * (1.2f * MathF.PI / 180 / 100);
    internal float Frequency => BreathsPerMinute / 60f;
    internal static CameraMotion Validate(CameraMotion settings)
    {
        settings ??= Default;
        settings.FocusTarget?.Validate();
        if (settings.FollowSmoothness is < 1 or > 100 || settings.Smoothness is < 1 or > 100 || settings.BreathStrength is < 0 or > 100
            || settings.BreathsPerMinute is < 6 or > 30 || settings.MovementStrength is < 1 or > 100
            || settings.CinematicRate is < 10 or > 300 || settings.MovementRate is < 10 or > 300
            || !float.IsFinite(settings.FocusDistance) || settings.FocusDistance is < .1f or > 200 || !Enum.IsDefined(settings.FocusMode) || !Enum.IsDefined(settings.FollowMode) || !Enum.IsDefined(settings.LensMode))
            throw new ArgumentOutOfRangeException(nameof(settings));
        return settings;
    }
}

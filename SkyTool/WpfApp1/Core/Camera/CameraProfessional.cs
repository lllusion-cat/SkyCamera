using System;
using System.Numerics;

namespace InfiniteEnergy.Camera;

internal enum CameraMetering { Manual, Matrix, CenterWeighted, Spot }
internal enum CameraGuides { None, Thirds, Golden, Cross }

// Immutable snapshots are shared by the UI, account worker and shader cache.
// ISO/shutter simulate exposure at a fixed virtual aperture, not sensor timing.
internal sealed record CameraProfessional
{
    internal static readonly CameraProfessional Default = new();
    internal static readonly int[] IsoValues = { 100, 200, 400, 800, 1600, 3200, 6400 };
    internal static readonly int[] ShutterValues = { 30, 60, 125, 250, 500, 1000, 2000, 4000, 8000 };
    internal bool Enabled { get; init; }
    // 拍摄特效独立于专业调色；保留旧滤镜编号以兼容已有机位文件。
    internal CameraFilter ShootingEffect { get; init; }
    internal int EffectStrength { get; init; } = CameraFilters.DefaultStrength;
    internal int Temperature { get; init; } = 6500;
    internal int Tint { get; init; }
    internal int ExposureThirds { get; init; }
    internal int Contrast { get; init; }
    internal int Iso { get; init; } = 100;
    internal int Shutter { get; init; } = 125;
    internal CameraMetering Metering { get; init; }
    internal CameraGuides Guides { get; init; }
    internal int HueDegrees { get; init; }
    internal int HslSaturation { get; init; }
    internal int HslLightness { get; init; }
    internal CameraToneCurve MasterCurve { get; init; } = CameraToneCurve.Identity;
    internal CameraToneCurve RedCurve { get; init; } = CameraToneCurve.Identity;
    internal CameraToneCurve GreenCurve { get; init; } = CameraToneCurve.Identity;
    internal CameraToneCurve BlueCurve { get; init; } = CameraToneCurve.Identity;
    internal bool HasCurves => !MasterCurve.IsIdentity || !RedCurve.IsIdentity || !GreenCurve.IsIdentity || !BlueCurve.IsIdentity;
    internal bool HasHsl => HueDegrees != 0 || HslSaturation != 0 || HslLightness != 0;
    internal bool PhotoAdjustments => Enabled && (Temperature != 6500 || Tint != 0 || ExposureThirds != 0
        || Iso != 100 || Shutter != 125 || Metering != CameraMetering.Manual || HasCurves || HasHsl || Contrast != 0);
    internal bool HasEffect => ShootingEffect != CameraFilter.None && EffectStrength > 0;
    internal bool Active => PhotoAdjustments || Guides != CameraGuides.None || HasEffect;
    internal CameraProfessional ForPhoto => this with { Guides = CameraGuides.None };
    internal static CameraProfessional Validate(CameraProfessional settings)
    {
        settings ??= Default;
        if (settings.Temperature is < 2000 or > 12000 || settings.Temperature % 100 != 0
            || settings.Tint is < -100 or > 100 || settings.Tint % 5 != 0
            || settings.ExposureThirds is < -15 or > 15 || Array.IndexOf(IsoValues, settings.Iso) < 0
            || Array.IndexOf(ShutterValues, settings.Shutter) < 0 || !Enum.IsDefined(settings.Metering)
            || !Enum.IsDefined(settings.Guides) || settings.HueDegrees is < -180 or > 180
            || settings.HslSaturation is < -100 or > 100 || settings.HslLightness is < -100 or > 100
            || settings.Contrast is < -100 or > 100 || settings.EffectStrength is < 0 or > 100
            || settings.ShootingEffect != CameraFilter.None && !CameraFilters.IsSpecial(settings.ShootingEffect))
            throw new ArgumentOutOfRangeException(nameof(settings), "专业相机参数无效");
        settings.MasterCurve.Validate(); settings.RedCurve.Validate(); settings.GreenCurve.Validate(); settings.BlueCurve.Validate();
        // Composition guides are independent of grading. Disabled professional
        // preferences remain in the UI snapshot, while render snapshots are neutral.
        return settings.Enabled ? settings : Default with { Guides = settings.Guides,
            ShootingEffect = settings.ShootingEffect, EffectStrength = settings.EffectStrength };
    }
    internal float ExposureGain => MathF.Pow(2, Math.Clamp(ExposureThirds / 3f + MathF.Log2(Iso / 100f)
        + MathF.Log2(125f / Shutter), -8, 8));
    internal float ContrastGain => MathF.Pow(2, Contrast / 50f);
    internal Vector3 WhiteBalance
    {
        get
        {
            // A neutral, luminance-preserving chromatic adaptation. Positive
            // Kelvin warms the image; tint spans green to magenta.
            float warmth = (Temperature - 6500) / 6500f, tint = Tint / 100f;
            var gain = new Vector3(MathF.Pow(2, warmth * .8f + tint * .15f),
                MathF.Pow(2, -tint * .3f), MathF.Pow(2, -warmth * .8f + tint * .15f));
            return gain / Vector3.Dot(gain, new(.2126f, .7152f, .0722f));
        }
    }
}

using System.Runtime.InteropServices;

namespace Sky.Camera.ReShade;

public enum ReShadeCommand : uint { None, Preset, Parameter, Enable, Release }
public enum ReShadeParameter { Sharpen, Saturation, Bloom, Contrast, FilmGrain }
public enum ReShadeStatus : uint { Waiting, Applied, MissingEffects, Released, InvalidParameters, MissingPreset }

// 必须与 ReShadeProtocol.h 的 pack(8)、字段顺序及 static_assert 一致。
[StructLayout(LayoutKind.Sequential, Pack = 8, Size = 192)]
public struct ReShadePacket
{
    public uint Magic, Version, Size, ProcessId;
    public long CreatedFileTime;
    public ReShadeCommand Command;
    public uint Sequence;
    public int PresetIndex, ParameterId;
    public float ParameterValue;
    public uint Enabled;
    public float Sharpen, Saturation, Bloom, Contrast, FilmGrain;
    public uint CapturePolicy;
    public ulong ControllerHeartbeat, AddonHeartbeat;
    public uint AppliedSequence;
    public ReShadeStatus Status;
    public ulong ControllerToken;
    public uint MissingMask, ApiVersion, ActualEnabled, Capabilities;
    public ulong PhotoFrames, VideoFrames;
    public ulong CaptureModule, CaptureContext, CapturePlayer, CaptureRenderer, CaptureHeartbeat;
    public uint CaptureState, CaptureError;
    public ulong Reserved3;

    public const uint ExpectedMagic = 0x53435253, ExpectedVersion = 2;
    public const int ByteSize = 192;
    public static string Name(int pid, long created) => $"Local\\SkyCamera.ReShade.v2.{pid}.{created:X16}";
    public readonly bool Matches(int pid, long created) => Magic == ExpectedMagic && Version == ExpectedVersion && Size == ByteSize && ProcessId == pid && CreatedFileTime == created;
}

public sealed record ReShadeSettings
{
    public bool Enabled { get; init; }
    // 与总开关分离；关闭后原生相机取景及照片、录像保持原图。
    public bool ApplyToCapture { get; init; } = true;
    public int PresetIndex { get; init; }
    public float Sharpen { get; init; } = .90f;
    public float Saturation { get; init; } = .22f;
    public float Bloom { get; init; } = .65f;
    public float Contrast { get; init; } = .16f;
    public float FilmGrain { get; init; }
    public ReShadeSettings SelectPreset(int index) => Preset(index, Enabled) with { ApplyToCapture = ApplyToCapture };
    public static ReShadeSettings Preset(int index, bool enabled = false) => index switch {
        0 => new() { Enabled = enabled },
        // qUINT 对辉光强度取三次方；旧值 0.08/0.18 的实际亮度贡献几乎不可见。
        1 => new() { Enabled = enabled, PresetIndex = 1, Sharpen = .30f, Saturation = .12f, Bloom = 1f, Contrast = -.10f },
        2 => new() { Enabled = enabled, PresetIndex = 2, Sharpen = .60f, Saturation = -.22f, Bloom = .50f, Contrast = .28f, FilmGrain = .02f },
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };
    public void Validate()
    {
        static bool Range(float v, float lo, float hi) => float.IsFinite(v) && v >= lo && v <= hi;
        if (PresetIndex is < 0 or > 2 || !Range(Sharpen, 0, 2) || !Range(Saturation, -1, 1) || !Range(Bloom, 0, 1)
            || !Range(Contrast, -.5f, .5f) || !Range(FilmGrain, 0, .1f)) throw new ArgumentOutOfRangeException(nameof(ReShadeSettings));
    }
}

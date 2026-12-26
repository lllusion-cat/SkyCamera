using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using InfiniteEnergy.Camera;

namespace WpfApp1;

internal enum CameraConfigArea { All, Enhancement, Filters, Professional, Quality, Guides, Display, Motion, Hsl, MasterCurve, RedCurve, GreenCurve, BlueCurve, ShootingEffects }

// Preferences only. Never persist controllers, process identities or live targets.
internal sealed record CameraUserPreferences
{
    internal CameraUserPreferences Reset(CameraConfigArea area)
    {
        var d = new CameraUserPreferences();
        return area switch {
            CameraConfigArea.All => d,
            CameraConfigArea.Enhancement => this with { FlightPercent = 100, Rotation = d.Rotation },
            CameraConfigArea.Filters => this with { Aspect = d.Aspect, Filter = d.Filter, FilterStrength = d.FilterStrength },
            CameraConfigArea.Professional => this with { Professional = d.Professional with { ShootingEffect = Professional.ShootingEffect, EffectStrength = Professional.EffectStrength } },
            CameraConfigArea.ShootingEffects => this with { SelectedEffect = d.SelectedEffect,
                Professional = Professional with { ShootingEffect = CameraFilter.None, EffectStrength = d.Professional.EffectStrength } },
            CameraConfigArea.Quality => this with { Quality = d.Quality, RepairStrength = d.RepairStrength, RepairTileSize = d.RepairTileSize, RepairOverlap = d.RepairOverlap },
            CameraConfigArea.Guides => this with { Guides = d.Guides },
            CameraConfigArea.Display => this with { SubjectColor = d.SubjectColor, SubjectOutline = d.SubjectOutline, GameFps = d.GameFps, 
                RecordingHours = d.RecordingHours,
                Quality = Quality with { SceneResolution = false }, ReShade = d.ReShade },
            CameraConfigArea.Motion => this with { Orbit = d.Orbit, Motion = d.Motion, Zoom = d.Zoom },
            CameraConfigArea.Hsl => this with { Professional = Professional with { HueDegrees = 0, HslSaturation = 0, HslLightness = 0 } },
            CameraConfigArea.MasterCurve => this with { Professional = Professional with { MasterCurve = CameraToneCurve.Identity } },
            CameraConfigArea.RedCurve => this with { Professional = Professional with { RedCurve = CameraToneCurve.Identity } },
            CameraConfigArea.GreenCurve => this with { Professional = Professional with { GreenCurve = CameraToneCurve.Identity } },
            CameraConfigArea.BlueCurve => this with { Professional = Professional with { BlueCurve = CameraToneCurve.Identity } },
            _ => throw new ArgumentOutOfRangeException(nameof(area))
        };
    }
    public int FlightPercent { get; init; } = 100;
    public CameraAspect Aspect { get; init; } = CameraAspect.Square;
    public CameraFilter Filter { get; init; } = CameraFilter.OldMovie;
    public CameraFilter SelectedEffect { get; init; } = CameraFilter.Impact;
    public CameraGuides Guides { get; init; } = CameraGuides.Thirds;
    public int FilterStrength { get; init; } = CameraFilters.DefaultStrength;
    public CameraSubjectColor SubjectColor { get; init; } = CameraSubjectColor.Green;
    public CameraSubjectOutline SubjectOutline { get; init; } = CameraSubjectOutline.None;
    public int GameFps { get; init; } = CameraRecordingRates.Default;
    // 只兼容读取旧配置；帧率始终以 GameFps 为准。
    [JsonIgnore] public int RecordingFps { get => GameFps; init { } }
    public int RecordingHours { get; init; } = CameraRecordingDurations.DefaultHours;
    public CameraProfessional Professional { get; init; } = CameraProfessional.Default;
    public CameraPhotoQuality Quality { get; init; } = CameraPhotoQuality.Default;
    public double RepairStrength { get; init; } = .65;
    public int RepairTileSize { get; init; } = 256;
    public int RepairOverlap { get; init; } = 16;
    public Sky.Camera.ReShade.ReShadeSettings ReShade { get; init; } = new();
    public CameraOrbit Orbit { get; init; } = new();
    public CameraMotion Motion { get; init; } = CameraMotion.Default;
    public CameraZoom Zoom { get; init; } = CameraZoom.Default;
    public CameraRotation Rotation { get; init; } = CameraRotation.Default;
    internal CameraUserPreferences Normalize()
    {
        if (!CameraFilters.IsSpecial(SelectedEffect) || !Enum.IsDefined(Aspect) || !Enum.IsDefined(Filter) || !Enum.IsDefined(Guides)
            || !Enum.IsDefined(SubjectColor) || !Enum.IsDefined(SubjectOutline)
            || FilterStrength is < 0 or > 100 || !CameraRecordingRates.Values.Contains(GameFps)
            || FlightPercent is <20 or >500 || !CameraRecordingDurations.Hours.Contains(RecordingHours)
            || Professional == null || Quality == null || Motion == null || Zoom == null || Rotation == null)
            throw new InvalidDataException("配置参数无效。");
        // Validate disabled preferences too, before stripping activation flags.
        CameraProfessional.Validate(Professional with { Enabled = true });
        CameraPhotoQuality.Validate(Quality with { Enabled = true });
        new Sky.Camera.Imaging.UpscaleOptions { Strength = RepairStrength, TileSize = RepairTileSize, Overlap = RepairOverlap }.Validate();
        (ReShade ?? throw new InvalidDataException("ReShade 参数缺失。")).Validate();
        (Orbit ?? throw new InvalidDataException("环绕参数缺失。 ")).Validate();CameraMotion.Validate(Motion); CameraZoom.Validate(Zoom); CameraRotation.Validate(Rotation);
        return this with {
            Professional = Professional with { Enabled = false, Guides = CameraGuides.None, ShootingEffect = CameraFilter.None },
            Quality = Quality with { Enabled = false, SceneResolution = false },
            ReShade = ReShade with { Enabled = false },
            Motion = Motion with { Cinematic = false, Breathing = false, SmoothMovement = false,
                Follow = false, FixedPoint = false, FocusTarget = null, FocusRevision = 0, HighlightTarget = false, TargetSeeThrough = false },
            Zoom = Zoom with { Enabled = false },
            Rotation = Rotation with { Enabled = false, Smooth = false, FpvFlight = false, ManualInput = true, Keys = CameraRotationKeys.Default }
        };
    }
}

internal sealed record CameraConfigDocument(
    [property: JsonRequired] string Format,
    [property: JsonRequired] int SchemaVersion,
    [property: JsonRequired] string CreatedWithVersion,
    [property: JsonRequired] string MinimumReaderVersion,
    [property: JsonRequired] CameraUserPreferences Preferences)
{
    internal const int Schema = 1, MaximumBytes = 256 * 1024;
    private static readonly JsonSerializerOptions Options = CreateOptions();
    private static JsonSerializerOptions CreateOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info => {
            // These two older models expose internal preference properties.
            // Explicit allowlist excludes private/computed and runtime fields.
            if (info.Type != typeof(CameraProfessional) && info.Type != typeof(CameraPhotoQuality)) return;
            foreach (var p in info.Type.GetProperties(BindingFlags.Instance | BindingFlags.NonPublic)) {
                if (p.GetMethod == null || p.SetMethod == null) continue;
                var property = info.CreateJsonPropertyInfo(p.PropertyType, p.Name);
                property.Get = p.GetValue; property.Set = p.SetValue; info.Properties.Add(property);
            }
        });
        return new() { WriteIndented = true, MaxDepth = 24, TypeInfoResolver = resolver,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    }
    internal static CameraConfigDocument Create(CameraUserPreferences preferences, string version) =>
        new("SkyCamera.Config", Schema, version, version, preferences.Normalize());
    internal CameraUserPreferences Validate(string reader)
    {
        if (Format != "SkyCamera.Config" || SchemaVersion != Schema)
            throw new InvalidDataException("不支持此 Config 格式，请更新程序后再读取。原文件已保留。");
        if (!Version.TryParse(reader, out var current) || !Version.TryParse(CreatedWithVersion, out var writer)
            || !Version.TryParse(MinimumReaderVersion, out var minimum) || minimum < writer || current < minimum)
            throw new InvalidDataException("此配置来自更新的程序版本，请升级 SkyCamera 后导入。");
        return (Preferences ?? throw new InvalidDataException("配置内容缺失。")).Normalize();
    }
    internal static CameraUserPreferences Read(string path, string reader)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaximumBytes) throw new InvalidDataException("配置文件过大。");
        try { return (JsonSerializer.Deserialize<CameraConfigDocument>(stream, Options)
            ?? throw new InvalidDataException("配置文件为空。")).Validate(reader); }
        catch (Exception ex) when (ex is JsonException or ArgumentException) { throw new InvalidDataException("配置文件无效：" + ex.Message, ex); }
    }
    internal void Write(string path, string reader)
    {
        Validate(reader); string text = JsonSerializer.Serialize(this, Options);
        if (System.Text.Encoding.UTF8.GetByteCount(text) > MaximumBytes) throw new InvalidDataException("配置文件过大。");
        string full = Path.GetFullPath(path); Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, text); File.Move(temp, full, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

internal sealed class CameraUserConfigStore(string path = null)
{
    internal string FilePath { get; } = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SkySaki", "SkyCamera", "Config", "user-config.json");
    internal string Error { get; private set; } = "";
    internal bool ReadBlocked { get; private set; }
    internal CameraUserPreferences Load()
    {
        if (!File.Exists(FilePath)) return new();
        try { var value = CameraConfigDocument.Read(FilePath, AppInformation.Version); Error = ""; ReadBlocked = false; return value; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) {
            Error = ex.Message; ReadBlocked = true; return new();
        }
    }
    internal void Save(CameraUserPreferences value, bool replace = false)
    {
        if (ReadBlocked && !replace) throw new InvalidDataException("原配置未能读取，已暂停自动保存，避免覆盖原文件：" + Error);
        CameraConfigDocument.Create(value, AppInformation.Version).Write(FilePath, AppInformation.Version);
        Error = ""; ReadBlocked = false;
    }
}

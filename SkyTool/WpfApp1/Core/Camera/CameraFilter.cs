using System;
using System.Numerics;

namespace InfiniteEnergy.Camera;

// Append new values: saved preferences and shot files persist the numeric IDs.
internal enum CameraFilter { None, OldMovie, Macaron, SilentFilm, Island, Blackcurrant, Sweet, Cinematic, Sketch, Watercolor, InkWash, UkiyoE, Clear, Impact, FishEye, Cartoon }
internal static class CameraFilters
{
    internal const int DefaultStrength = 65;
    internal static string Name(CameraFilter filter) => filter switch
    {
        CameraFilter.None => "无滤镜", CameraFilter.OldMovie => "老电影", CameraFilter.Macaron => "马卡龙",
        CameraFilter.SilentFilm => "默片", CameraFilter.Island => "海岛", CameraFilter.Blackcurrant => "黑加仑",
        CameraFilter.Sweet => "糖水片", CameraFilter.Cinematic => "电影氛围", CameraFilter.Clear => "高清通透",
        CameraFilter.Sketch => "素描滤镜", CameraFilter.Watercolor => "水彩滤镜",
        CameraFilter.InkWash => "水墨滤镜", CameraFilter.UkiyoE => "浮世绘滤镜",
        CameraFilter.Impact => "冲击感效果", CameraFilter.FishEye => "鱼眼效果",
        CameraFilter.Cartoon => "简笔卡通画",
        _ => throw new ArgumentOutOfRangeException(nameof(filter))
    };
    internal static string Description(CameraFilter filter) => filter switch
    {
        CameraFilter.None => "保留原始画面，选择滤镜后可调节效果强度。",
        CameraFilter.OldMovie => "暖褐色、褪色影调、柔和暗角与细颗粒。",
        CameraFilter.Macaron => "低饱和粉彩、明亮柔和的影调与淡粉色调。",
        CameraFilter.SilentFilm => "黑白影调、鲜明明暗对比、暗角与细颗粒。",
        CameraFilter.Island => "通透鲜亮、青蓝阴影与温暖高光。",
        CameraFilter.Blackcurrant => "冷紫色调、浓郁层次与轻微暗角。",
        CameraFilter.Sweet => "明亮暖色、鲜活色彩与柔和明暗过渡。",
        CameraFilter.Cinematic => "偏光遇电影氛围：柔和高光、清透暖光、偏冷阴影与克制的色彩，保留暗部层次和清晰细节。建议从 65% 开始调整。",
        CameraFilter.Clear => "明亮通透、鲜活色彩、清晰光影与轻度细节增强，保留亮部层次。建议从 65% 开始调整。",
        CameraFilter.Sketch => "铅笔轮廓、交错排线与暖白纸面。",
        CameraFilter.Watercolor => "柔和晕染、淡彩色块与纸面颗粒。",
        CameraFilter.InkWash => "黑白墨色、浓淡晕染与宣纸纹理。",
        CameraFilter.UkiyoE => "平涂套色、深色勾线与暖色版画纸纹。",
        CameraFilter.Impact => "保留中心主体，向画面边缘逐渐加入径向拖影，营造速度与冲击感。强度越高，拖影越明显。",
        CameraFilter.FishEye => "中心放大、边缘弯曲的鱼眼镜头效果；强度控制变形幅度，保持满幅画面。游戏 UI 不参与变形。",
        CameraFilter.Cartoon => "柔和色块、分层明暗与细轮廓线，减弱立体光影，呈现清爽的卡通插画感。建议从 80% 开始调整。",
        _ => throw new ArgumentOutOfRangeException(nameof(filter))
    };
    internal sealed record Style(float Saturation, float Contrast, float Exposure, Vector3 Gain,
        Vector3 Lift, Vector3 Shadows, Vector3 Highlights, float Vignette = 0, float Grain = 0,
        float HighlightShoulder = 0);
    internal static bool IsArt(CameraFilter filter) => filter is CameraFilter.Sketch or CameraFilter.Watercolor
        or CameraFilter.InkWash or CameraFilter.UkiyoE or CameraFilter.Cartoon;
    internal static bool IsSpecial(CameraFilter filter) => filter is CameraFilter.Impact or CameraFilter.FishEye;
    internal static bool IsSpatial(CameraFilter filter) => IsArt(filter) || filter == CameraFilter.Clear || IsSpecial(filter);
    // All grades operate on the same linear scene samples before native tonemapping.
    // OldMovie keeps its original arithmetic in CameraSceneShader.
    internal static Style Look(CameraFilter filter) => filter switch
    {
        CameraFilter.Macaron => new(.66f, .84f, 1.08f, new(1.035f, 1.005f, 1.025f), new(.035f, .028f, .038f), Vector3.Zero, Vector3.Zero),
        CameraFilter.SilentFilm => new(0, 1.22f, 1, Vector3.One, Vector3.Zero, Vector3.Zero, Vector3.Zero, .20f, .025f),
        CameraFilter.Island => new(1.22f, 1.06f, 1.06f, Vector3.One, new(.005f), new(-.015f, .025f, .04f), new(.035f, .022f, -.015f)),
        CameraFilter.Blackcurrant => new(.88f, 1.12f, .96f, new(1.025f, .96f, 1.06f), new(.008f, 0, .015f), new(.035f, -.008f, .055f), new(.025f, -.005f, .035f), .10f),
        CameraFilter.Sweet => new(1.18f, .92f, 1.12f, new(1.045f, 1.015f, .965f), new(.022f, .016f, .012f), Vector3.Zero, new(.012f, .006f, 0)),
        CameraFilter.Cinematic => new(.90f, 1.08f, 1.035f, new(1.01f, 1, .99f), new(.019f),
            new(-.003f, .004f, .012f), new(.035f, .019f, -.006f), .045f, 0, .18f),
        CameraFilter.Clear => new(1.13f, 1.13f, 1.10f, Vector3.One, new(.028f),
            new(.002f, .006f, .012f), new(.015f, .012f, .005f), 0, 0, .10f),
        _ => throw new ArgumentOutOfRangeException(nameof(filter))
    };
    internal static int Effective(CameraFilter filter, int strength)
    {
        if (!Enum.IsDefined(filter) || strength is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(strength), "滤镜强度须为 0～100%");
        return filter == CameraFilter.None ? 0 : strength;
    }
}

// Shared with CameraSceneNative.cpp; keep the original diagnostic counters stable.
internal static class CameraSceneLayout
{
    // Append capacity after all existing fields: the shutter hook relies on the
    // original photo offsets. Cache entries are never moved after publication.
    internal const int InitialPipelineCapacity = 512, MaxPipelineCapacity = 4096;
    internal const int ExtendedCache = 29024, PipelineLimit = ExtendedCache + (MaxPipelineCapacity - InitialPipelineCapacity) * 48;
    internal const int CodeBytes = 16384;
    internal const int MarkerConfig = PipelineLimit + 8, MarkerBase = MarkerConfig + 8, FocusShared = MarkerBase + 8;
    internal const int BuildPhase = FocusShared + 8, BuildStarted = BuildPhase + 8,
        BuildFinished = BuildStarted + 8, BuildThread = BuildFinished + 8;
    internal const int MarkerGpu = BuildThread + 8, VisualShared = MarkerGpu + 1024,
        VisualSnapshots = VisualShared + 8, SubjectSamples = VisualSnapshots + CameraRouteVisuals.SnapshotBytes * 2,
        RecordingBinds=SubjectSamples+48,RecordingApplied=RecordingBinds+8,
        RecordingConfig=RecordingApplied+8,MoviePrograms=RecordingConfig+8,
        StateBytes = MoviePrograms+24, PhotoConfig = 24824, PhotoFrame = 24832,
        PhotoMailbox = 24840, PhotoPrograms = 24848;
    internal const long NativePhoto = long.MinValue; // armed photo with no aspect crop
}

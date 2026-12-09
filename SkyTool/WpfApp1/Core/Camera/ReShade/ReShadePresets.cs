namespace Sky.Camera.ReShade;

public sealed record ReShadePreset(int Index, string Name, string FileName, string Description,
    float Sharpen, float Saturation, float Bloom, float Contrast, float FilmGrain = 0);

/// <summary>预设目录供界面、配置校验、部署和安装共用；旧预设索引保持不变。</summary>
public static class ReShadePresets
{
    public static IReadOnlyList<ReShadePreset> All { get; } = Array.AsReadOnly(new[] {
        new ReShadePreset(0,"清晰锐利型","Clear.ini","提高清晰度和色彩，保留自然画面。",.90f,.22f,.65f,.16f),
        new ReShadePreset(1,"梦幻氛围型","Dream.ini","柔和低反差与明显辉光，适合云海和霞光。",.30f,.12f,1f,-.10f),
        new ReShadePreset(2,"电影感型","Cinema.ini","适度压暗、低饱和与轻微颗粒。",.60f,-.22f,.50f,.28f,.02f),
        new ReShadePreset(3,"高反差电影","HighContrast.ini","冷调、深黑阴影和强烈明暗对比；暗部细节会有取舍。",.85f,.12f,.30f,.48f,.012f),
        new ReShadePreset(4,"赛博青橙","Cyberpunk.ini","青蓝阴影、橙暖高光、高饱和与锐利边缘。",1.25f,.42f,.75f,.30f),
        new ReShadePreset(5,"竞技清晰","Competitive.ini","提亮暗部、降低灰雾并强化远景细节；只调整颜色与清晰度。",1.20f,.12f,.12f,.12f),
        new ReShadePreset(6,"黑白版画","Monochrome.ini","完全去色、强反差和明显暗角，视觉聚焦中心。",.80f,-1f,0f,.50f)
    });
    public static IEnumerable<string> FileNames => All.Select(p => p.FileName);
    public static IReadOnlyList<string> EffectFiles { get; } = Array.AsReadOnly(new[] {
        "LumaSharpen.fx","Tonemap.fx","qUINT_bloom.fx","Curves.fx","FilmGrain.fx",
        "Levels.fx","LiftGammaGain.fx","Technicolor2.fx","Vibrance.fx","FakeHDR.fx","Monochrome.fx","Vignette.fx"
    });
    public static IEnumerable<string> RequiredEffectFiles => EffectFiles.Concat(new[] { "ReShade.fxh","ReShadeUI.fxh","qUINT_common.fxh" });
}

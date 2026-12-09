namespace Sky.Camera.ReShade;

/// <summary>由相机业务模块完成拍摄接口和对象身份校验；ReShade 通信层不定位游戏地址。</summary>
public readonly record struct ReShadeCaptureTarget(ulong Module, ulong Context, ulong Player, ulong Renderer, ulong Heartbeat);
public interface IReShadeCaptureSource : IDisposable
{
    ReShadeCaptureTarget Read();
}

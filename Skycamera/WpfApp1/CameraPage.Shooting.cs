#nullable enable
using InfiniteEnergy.Camera;
namespace WpfApp1;
public partial class CameraPage
{
    internal CameraFilter SelectedEffect => _workspace?.LastEffect ?? CameraFilter.Impact;
    internal HistogramSession? Histogram => _workspace?.Histogram;
    internal bool FpvRequested => false;
    internal void SetFpvFlight(bool enabled)
    {
        // 用户反馈未生效，暂时封闭所有启用请求；保留实现，暂不维修。
        if (_workspace == null) return;
        _workspace.FpvRequested = false; Refresh();
    }
    internal void SetShootingEffect(CameraFilter effect)
    {
        if (!GameFrameRate.CanEdit || _workspace == null || effect != CameraFilter.None && !CameraFilters.IsSpecial(effect)) return;
        if (effect != CameraFilter.None) _workspace.LastEffect = effect;
        SetProfessional(Professional with { ShootingEffect = effect });
    }
}

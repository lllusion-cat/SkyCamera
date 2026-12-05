#nullable enable
namespace WpfApp1;

public partial class CameraPage
{
    internal readonly record struct ActionOptimizationState(bool CanEdit, bool Requested, bool Active,
        bool HeadingRequested, bool HeadingActive, bool UprightRequested, bool UprightActive, string Notice);
    internal ActionOptimizationState ActionOptimization => new(GameFrameRate.CanEdit,
        _workspace?.SkatingRequested == true, _workspace?.SkatingActive == true,
        _workspace?.SkatingHeadingRequested == true, _workspace?.SkatingHeadingActive == true,
        _workspace?.SkatingUprightRequested == true, _workspace?.SkatingUprightActive == true,
        _workspace == null ? "请先选择游戏进程。" : !_workspace.Running || !_workspace.Injected
            ? "请先在相机增强中开启注入。" : _workspace.SkatingNotice);
    internal void SetSkatingOptimization(bool enabled)
    {
        if (!GameFrameRate.CanEdit || _workspace == null) return;
        _workspace.SkatingRequested = enabled;
        if (!enabled) {
            _workspace.SkatingActive = false;
            _workspace.SkatingHeadingRequested = _workspace.SkatingHeadingActive = false;
            _workspace.SkatingUprightRequested = _workspace.SkatingUprightActive = false;
        }
        _workspace.SkatingNotice = enabled ? "请先在平整地面站稳约 1 秒，等待高度校准。" : "动作优化已关闭。";
        Refresh();
    }
    internal void SetSkatingUpright(bool enabled)
    {
        if (!GameFrameRate.CanEdit || _workspace?.SkatingRequested != true) return;
        _workspace.SkatingUprightRequested = enabled;
        if (!enabled) _workspace.SkatingUprightActive = false;
        Refresh();
    }
    internal void SetSkatingHeadingLock(bool enabled)
    {
        if (!GameFrameRate.CanEdit || _workspace?.SkatingRequested != true) return;
        _workspace.SkatingHeadingRequested = enabled;
        if (!enabled) _workspace.SkatingHeadingActive = false;
        Refresh();
    }
}

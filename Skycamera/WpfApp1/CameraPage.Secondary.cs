#nullable enable
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

namespace WpfApp1;
public partial class CameraPage
{
    internal Func<GameProcessIdentity, Action<long>, ICameraSecondaryPreview> CreateSecondary = (target, scope) => new CameraSecondaryPreview(target, scope);
    internal readonly record struct SecondaryState(bool CanStart, bool Enabled, string Notice, BitmapSource? Image);
    internal SecondaryState Secondary => new(
        CanUseDrone && _workspace?.InDrone == true && !_workspace.DroneDetachRequested
            && !_workspace.SecondaryFailed && _workspace.Shots.Any(s => s.Id == _workspace.SelectedShot),
        _workspace?.SecondaryShot != null,
        _workspace?.SecondaryNotice ?? "先选择账号、开启注入，并记录一个无人机机位。",
        _workspace?.SecondaryImage);

    internal void SetSecondaryEnabled(bool enabled)
    {
        var w = _workspace;
        if (w == null || (enabled && !Secondary.CanStart)) return;
        w.SecondaryShot = enabled ? w.Shots.FirstOrDefault(s => s.Id == w.SelectedShot) : null;
        w.SecondaryImage = null;
        w.SecondaryNotice = enabled ? "正在准备所选机位预览…" : "正在暂停副机位预览…";
        Refresh();
    }
    private async Task PollSecondaryAsync(Workspace w, CameraStatus status)
    {
        var target = w.SecondaryShot;
        bool available = status.Injected && status.DroneAvailable && status.InDrone && !w.DroneDetachRequested;
        try
        {
            if (target != null && w.SecondaryController == null)
                w.SecondaryController = CreateSecondary(w.Target, scope => { if (w.Controller is CameraController c) c.SetSecondaryScope(scope); });
            if (w.SecondaryController == null) return;
            var update = w.SecondaryController.Tick(available ? target : null);
            // Freeze on the account worker; the dispatcher receives a complete,
            // immutable bitmap, never a native buffer still being written.
            var bitmap = update.Image is { } frame ? SecondaryBitmap(frame.Rgba) : null;
            await Dispatcher.InvokeAsync(() =>
            {
                if (!ReferenceEquals(w.SecondaryShot, target)) return;
                if (!w.SecondaryFailed) w.SecondaryNotice = !available && target != null ? "预览已暂停：等待无人机取景并解除机位锁定。" : update.Notice;
                if (!available || target == null) w.SecondaryImage = null;
                else if (bitmap != null && ReferenceEquals(update.Image!.Shot, target)) w.SecondaryImage = bitmap;
                Refresh();
            });
        }
        catch (Exception ex)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                w.SecondaryShot = null; w.SecondaryImage = null; w.SecondaryFailed = true;
                w.SecondaryNotice = "副机位已停止，请关闭注入后重试：" + ex.Message;
                Refresh();
            });
            // Recovery is retried by this same worker; the camera lease remains
            // held until both preview and ordinary controllers are restored.
            try { w.SecondaryController?.Tick(null); } catch { }
        }
    }
    internal static BitmapSource SecondaryBitmap(byte[] rgba)
    {
        if (rgba.Length != CameraSecondaryAutoExperiment.Capacity) throw new System.IO.InvalidDataException("副机位图像长度无效");
        var bgra = new byte[rgba.Length];
        for (int i = 0; i < rgba.Length; i += 4)
        { bgra[i] = rgba[i + 2]; bgra[i + 1] = rgba[i + 1]; bgra[i + 2] = rgba[i]; bgra[i + 3] = 255; }
        var result = BitmapSource.Create(640, 360, 96, 96, PixelFormats.Bgra32, null, bgra, 2560);
        result.Freeze(); return result;
    }
}

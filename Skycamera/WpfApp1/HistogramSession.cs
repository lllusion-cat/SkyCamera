#nullable enable
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

namespace WpfApp1;

// 账号持有采样生命周期；页面导航不停止其他账号的悬浮图。
internal sealed class HistogramSession(GameProcessIdentity target)
{
    internal bool Enabled { get; private set; }
    internal bool Floating { get; private set; }
    internal int[][]? Values { get; private set; }
    internal string Status { get; private set; } = "显示当前可见游戏画面的亮度及 RGB 分布，包含游戏 UI。";
    internal event Action? Changed;
    private bool _displayed;
    private long _revision;
    private CancellationTokenSource? _cancel;
    private Task _pending = Task.CompletedTask;
    private HistogramOverlay? _overlay;
    internal void SetDisplayed(bool value) { _displayed = value; RefreshOverlay(); }
    internal void SetEnabled(bool value)
    {
        if (Enabled == value) return;
        Enabled = value; _revision++;
        if (!value) { Floating = false; Values = null; _overlay?.Hide(); Status = "直方图已关闭。"; }
        else { _cancel ??= new(); if (_pending.IsCompleted) _pending = RunAsync(_cancel.Token); }
        Changed?.Invoke();
    }
    internal void SetFloating(bool value) { Floating = Enabled && value; RefreshOverlay(); Changed?.Invoke(); }
    private void RefreshOverlay()
    {
        if (!Enabled || !Floating || !_displayed) { _overlay?.Hide(); return; }
        try {
            var location = CameraHistogram.Locate(target);
            _overlay ??= new HistogramOverlay();
            _overlay.EnsureCaptureExcluded();
            var source = PresentationSource.FromVisual(_overlay);
            var transform = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var point = transform.Transform(new Point(location.Bounds.Right, location.Bounds.Top));
            _overlay.Left = point.X - _overlay.Width - 20; _overlay.Top = point.Y + 24;
            _overlay.Chart.Values = Values;
            if (!_overlay.IsVisible) _overlay.Show();
        } catch (Exception ex) { _overlay?.Hide(); Status = ex.Message; }
    }
    private async Task RunAsync(CancellationToken token)
    {
        try {
            while (!token.IsCancellationRequested && Enabled) {
                long revision = _revision;
                try {
                    var values = await Task.Run(() => CameraHistogram.Capture(target), token);
                    if (token.IsCancellationRequested || !Enabled || revision != _revision) continue;
                    Values = values; Status = "亮度（白） / 红 / 绿 / 蓝 · 每秒采样 2 次 · 游戏需在前台；悬浮支持无边框和窗口模式。";
                } catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                catch (Exception ex) { Status = ex.Message + (Values != null ? " 保留上次采样。" : ""); }
                RefreshOverlay(); Changed?.Invoke();
                await Task.Delay(500, token);
            }
        } catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }
    internal async Task StopAsync()
    {
        Enabled = Floating = false; _revision++; _cancel?.Cancel();
        await _pending; _cancel?.Dispose(); _cancel = null;
        _overlay?.Close(); _overlay = null; Values = null; Changed?.Invoke();
    }
}

internal sealed class HistogramOverlay : Window
{
    internal HistogramView Chart { get; } = new();
    private bool _captureExcluded;
    internal void EnsureCaptureExcluded()
    {
        new WindowInteropHelper(this).EnsureHandle();
        if (!_captureExcluded) throw new InvalidOperationException("系统不支持排除悬浮窗采样，无法显示悬浮图。");
    }
    internal HistogramOverlay()
    {
        Width = 280; Height = 120; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true;
        ShowInTaskbar = false; ShowActivated = false; Focusable = false; IsHitTestVisible = false;
        Content = Chart;
        SourceInitialized += (_, _) => {
            var handle = new WindowInteropHelper(this).Handle;
            var style = GetWindowLongPtr(handle, -20).ToInt64();
            SetWindowLongPtr(handle, -20, (IntPtr)(style | 0x20 | 0x08000000 | 0x80));
            // 不让悬浮图进入屏幕采样，避免自反馈；无法排除时不显示悬浮图。
            _captureExcluded = SetWindowDisplayAffinity(handle, 0x11);
        };
    }
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
}

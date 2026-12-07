#nullable enable
using Sky.Camera.Dlss5;
using System.Threading;

namespace WpfApp1;

public partial class CameraPage
{
    internal bool Dlss5InstalledInCurrentDirectory => _workspace is { } workspace &&
        System.IO.File.Exists(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(workspace.Target.ImagePath)!, "dlss5-feed.addon64"));
    internal DeploymentService Dlss5Service { get; } = new();
    private Task _dlss5Pending = Task.CompletedTask;
    private CancellationTokenSource? _dlss5Cancellation;
    internal bool Dlss5Busy => !_dlss5Pending.IsCompleted;
    internal bool Dlss5CanInteract => !_stopping;
    internal Task<CompatibilityRuntimeResult> DownloadDlss5RuntimeAsync(IProgress<DeploymentProgress>? progress) =>
        RunDlss5RuntimeOperation(token => new CompatibilityRuntimeService().AcquireAsync(progress, token));
    internal Task<SwapperSourceReport> CheckDlss5SwapperAsync() =>
        RunDlss5RuntimeOperation(token => new SwapperSourceService().CheckAsync(token));
    internal Task<CompatibilityRuntimeResult> ImportDlss5RuntimeAsync(string path, IProgress<DeploymentProgress>? progress) =>
        RunDlss5RuntimeOperation(token => new CompatibilityRuntimeService().ImportAsync(path, progress, token));
    private async Task<T> RunDlss5RuntimeOperation<T>(Func<CancellationToken, Task<T>> action)
    {
        if (_stopping || Dlss5Busy || _workspaces.Values.Any(w => !w.ReShadeDeployment.IsCompleted))
            throw new InvalidOperationException("已有操作或工具正在关闭，请稍后重试。");
        var cancellation = new CancellationTokenSource();
        _dlss5Cancellation = cancellation;
        var operation = Task.Run(() => action(cancellation.Token));
        _dlss5Pending = operation;
        try { return await operation; }
        finally {
            if (_dlss5Cancellation == cancellation) _dlss5Cancellation = null;
            cancellation.Dispose();
        }
    }
    internal async Task<System.Diagnostics.ProcessStartInfo> PrepareDlss5LaunchAsync(string path)
    {
        if (_stopping || Dlss5Busy) throw new InvalidOperationException("已有操作或工具正在关闭。");
        var operation = Task.Run(() => Dlss5Service.CreateVulkanLaunch(path));
        _dlss5Pending = operation;
        return await operation;
    }
    internal async Task<DeploymentReport> ChangeDlss5Async(string path, bool install, IProgress<DeploymentProgress>? progress, string? neuralRuntime = null)
    {
        if (_stopping) throw new InvalidOperationException("工具正在关闭，请稍后重试。");
        if (Dlss5Busy || _workspaces.Values.Any(w => !w.ReShadeDeployment.IsCompleted))
            throw new InvalidOperationException("已有插件部署操作，请等待完成。");
        var cancellation = new CancellationTokenSource();
        _dlss5Cancellation = cancellation;
        // 生命周期归宿主所有，换页不取消；关闭时等待脚本完成或回滚，禁止强杀脚本。
        Task<DeploymentReport> operation = install
            ? Task.Run(() => Dlss5Service.DeployAsync(path, progress, cancellation.Token, neuralRuntime))
            : Dlss5Service.UninstallAsync(path, cancellation.Token);
        _dlss5Pending = operation;
        try { return await operation; }
        finally {
            if (_dlss5Cancellation == cancellation) _dlss5Cancellation = null;
            cancellation.Dispose();
        }
    }
    internal void CancelDlss5Download() => _dlss5Cancellation?.Cancel();
    private async Task DrainDlss5Async()
    {
        _dlss5Cancellation?.Cancel();
        try { await _dlss5Pending; }
        catch (Exception ex) { SkyCameraDebug.Exception("dlss5.deployment", ex); }
    }
}

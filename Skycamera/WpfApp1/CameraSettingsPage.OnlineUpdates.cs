using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using SkyCamera.Update;
using SkyCamera.Update.Client;
namespace WpfApp1;

public partial class CameraSettingsPage
{
    private static readonly HttpClient OnlineUpdateHttp = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10) }) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly IUpdateCheckService _onlineUpdates = new GeneralUpdateOssService(OnlineUpdateHttp);
    private OnlineUpdatePlan _onlinePlan;
    private UpdateSourceOptions _onlineSourceOptions = new();
    private CancellationTokenSource _onlineCancellation;
    private string OnlineRoot => InstallationPaths.WritableRoot(AppContext.BaseDirectory);
    private UpdateSourceOptions ReadOnlineSource() => _onlineSourceOptions;
    private void InitializeOnlineUpdates()
    {
        try
        {
            string path = SafePath.Under(OnlineRoot, "update-source.json");
            var options = File.Exists(path) ? UpdateJson.Read<UpdateSourceOptions>(path) : new UpdateSourceOptions();
            options.UpgradePlaceholderSource();
            options.Validate();
            _onlineSourceOptions = options;
        }
        catch (Exception ex)
        {
            UpdateInstallNotice.Text = "更新配置读取失败，已使用内置更新配置。";
            SkyCameraDebug.Exception("update.source-load-failed", ex);
        }
    }
    private void SetOnlineBusy(bool busy)
    {
        CheckOnlineUpdateButton.IsEnabled = InstallLocalUpdateButton.IsEnabled = !busy;
        DownloadOnlineUpdateButton.IsEnabled = !busy && _onlinePlan != null;
        CancelOnlineUpdateButton.IsEnabled = busy;
        OnlineUpdateProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }
    private async void CheckOnlineUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_onlineCancellation != null) return;
        _onlinePlan = null; _onlineCancellation = new(); SetOnlineBusy(true); OnlineUpdateProgress.IsIndeterminate = true;
        try
        {
            if (!File.Exists(Path.Combine(OnlineRoot, "active.json"))) throw new InvalidOperationException("请通过模块化安装目录的 SkyCamera.exe 启动。");
            var options = ReadOnlineSource(); options.Validate();
            UpdateJson.WriteAtomic(SafePath.Under(OnlineRoot, "update-source.json"), options);
            UpdateInstallNotice.Text = "正在比较线路速度并检查更新…";
            _onlinePlan = await Task.Run(() => _onlineUpdates.CheckAsync(OnlineRoot, options, _onlineCancellation.Token));
            UpdateInstallNotice.Text = _onlinePlan is null ? "当前已是最新版本。"
                : $"发现 {_onlinePlan.Target.Version}：下载 {_onlinePlan.Changed.Length} 个变化文件（{_onlinePlan.DownloadBytes / 1048576d:F1} MiB），移除 {_onlinePlan.Removed.Length} 个旧文件。点击下载并安装后将自动安全退出和重启。";
        }
        catch (OperationCanceledException) { UpdateInstallNotice.Text = "已取消检查。"; }
        catch (Exception ex) { UpdateInstallNotice.Text = "检查更新失败，请检查网络后重试；可启用 Debug 后重试以记录详情。"; SkyCameraDebug.Exception("update.check-failed", ex); }
        finally { _onlineCancellation.Dispose(); _onlineCancellation = null; SetOnlineBusy(false); }
    }
    private async void DownloadOnlineUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_onlineCancellation != null || _onlinePlan is null) return;
        _onlineCancellation = new(); SetOnlineBusy(true); OnlineUpdateProgress.IsIndeterminate = false; OnlineUpdateProgress.Value = 0;
        try
        {
            string root = OnlineRoot;
            string updaterId = UpdateJson.Read<string>(SafePath.Under(root, "updater/active.json"));
            string updater = SafePath.Under(root, "updater/" + updaterId + "/SkyCamera.Updater.exe");
            if (!File.Exists(updater)) throw new FileNotFoundException("独立更新器缺失，请重新解压完整安装包。");
            var options = ReadOnlineSource();
            var progress = new Progress<UpdateProgress>(p =>
            {
                UpdateInstallNotice.Text = p.Message;
                OnlineUpdateProgress.Value = p.TotalFiles == 0 ? 100 : 100d * p.CompletedFiles / p.TotalFiles;
            });
            string prepared = await _onlineUpdates.DownloadAsync(root, _onlinePlan, options, progress, _onlineCancellation.Token);
            var start = new ProcessStartInfo(updater) { UseShellExecute = true, WorkingDirectory = root };
            start.ArgumentList.Add("--apply"); start.ArgumentList.Add(prepared); start.ArgumentList.Add("--root"); start.ArgumentList.Add(root);
            _ = Process.Start(start) ?? throw new IOException("无法启动独立更新器。");
            UpdateInstallNotice.Text = "下载及哈希校验完成。独立更新器将恢复各账号控制、等待安全退出后安装并重启；恢复失败时当前窗口会保留。";
            _onlinePlan = null;
        }
        catch (OperationCanceledException) { UpdateInstallNotice.Text = "下载已取消，当前版本保持不变。"; }
        catch (Exception ex) { UpdateInstallNotice.Text = "无法完成在线更新，请稍后重试；可启用 Debug 后重试以记录详情。"; SkyCameraDebug.Exception("update.download-failed", ex); }
        finally { _onlineCancellation.Dispose(); _onlineCancellation = null; SetOnlineBusy(false); }
    }
    private void CancelOnlineUpdateClicked(object sender, RoutedEventArgs e) => _onlineCancellation?.Cancel();
}

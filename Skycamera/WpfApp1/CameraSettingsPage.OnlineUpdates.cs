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
    private UpdateSourceOptions ReadOnlineSource() => new()
    {
        ManifestUrl = OnlineManifestUrl.Text.Trim(), DirectFirst = OnlineDirectFirst.IsChecked == true,
        ManifestTimeoutSeconds = _onlineSourceOptions.ManifestTimeoutSeconds, FileTimeoutSeconds = _onlineSourceOptions.FileTimeoutSeconds,
        ProxyPrefixes = OnlineProxyPrefixes.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    };
    private void InitializeOnlineUpdates()
    {
        try
        {
            string path = SafePath.Under(OnlineRoot, "update-source.json");
            var options = File.Exists(path) ? UpdateJson.Read<UpdateSourceOptions>(path) : new UpdateSourceOptions();
            options.UpgradePlaceholderSource();
            options.Validate();
            _onlineSourceOptions = options;
            OnlineManifestUrl.Text = options.ManifestUrl;
            OnlineProxyPrefixes.Text = string.Join(Environment.NewLine, options.ProxyPrefixes ?? []);
            OnlineDirectFirst.IsChecked = options.DirectFirst;
        }
        catch (Exception ex) { UpdateInstallNotice.Text = "更新来源配置读取失败：" + ex.Message; }
    }
    private void SaveOnlineSourceClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var options = ReadOnlineSource(); options.Validate();
            UpdateJson.WriteAtomic(SafePath.Under(OnlineRoot, "update-source.json"), options);
            _onlineSourceOptions = options;
            _onlinePlan = null; DownloadOnlineUpdateButton.IsEnabled = false;
            UpdateInstallNotice.Text = "更新来源已保存，请点击检查更新。";
        }
        catch (Exception ex) { UpdateInstallNotice.Text = "无法保存更新来源：" + ex.Message; }
    }
    private void SetOnlineBusy(bool busy)
    {
        CheckOnlineUpdateButton.IsEnabled = SaveOnlineSourceButton.IsEnabled = InstallLocalUpdateButton.IsEnabled = !busy;
        OnlineManifestUrl.IsEnabled = OnlineProxyPrefixes.IsEnabled = OnlineDirectFirst.IsEnabled = !busy;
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
            UpdateInstallNotice.Text = "正在读取版本清单并比较本地文件…";
            _onlinePlan = await Task.Run(() => _onlineUpdates.CheckAsync(OnlineRoot, options, _onlineCancellation.Token));
            UpdateInstallNotice.Text = _onlinePlan is null ? "当前已是最新版本。"
                : $"发现 {_onlinePlan.Target.Version}：下载 {_onlinePlan.Changed.Length} 个变化文件（{_onlinePlan.DownloadBytes / 1048576d:F1} MiB），移除 {_onlinePlan.Removed.Length} 个旧文件。点击下载并安装后将自动安全退出和重启。";
        }
        catch (OperationCanceledException) { UpdateInstallNotice.Text = "已取消检查。"; }
        catch (Exception ex) { UpdateInstallNotice.Text = "检查更新失败：" + ex.Message; SkyCameraDebug.Exception("update.check-failed", ex); }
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
        catch (Exception ex) { UpdateInstallNotice.Text = "无法开始在线更新：" + ex.Message; SkyCameraDebug.Exception("update.download-failed", ex); }
        finally { _onlineCancellation.Dispose(); _onlineCancellation = null; SetOnlineBusy(false); }
    }
    private void CancelOnlineUpdateClicked(object sender, RoutedEventArgs e) => _onlineCancellation?.Cancel();
}

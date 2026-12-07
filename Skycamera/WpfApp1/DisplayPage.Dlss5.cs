#nullable enable
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using InfiniteEnergy;
using Sky.Camera.Dlss5;

namespace WpfApp1;

public partial class DisplayPage
{
    private GameProcessIdentity? _dlss5ObservedTarget;
    private string _dlss5Path = "";
    private string? _dlss5NeuralRuntime;
    private bool _dlss5InspectBusy;
    private string _dlss5OperationPath = "";
    private DeploymentProgress _dlss5Progress = new("", false);
    private bool _dlss5OperationActive, _dlss5RuntimeDownloading;
    private string _dlss5RuntimeLog = "", _dlss5RuntimeStatus = "";
    private int _dlss5ProgressId;
    private readonly Dictionary<string, DeploymentReport> _dlss5Reports = new(StringComparer.OrdinalIgnoreCase);
    internal Func<string, bool> ConfirmDlss5 = text => MessageBox.Show("严重声明：此功能仅为实验性功能，请根据设备情况和自身技术能力慎重启用。可能不稳定并消耗大量 GPU / 显存。\n\n" + text, "实验性 DLSS 5 · 严重警告", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
    internal Func<string, string?>? SelectDlss5Executable;
    internal Func<string, Task<DeploymentReport>> InspectDlss5Deployment;
    internal Func<string?>? SelectDlss5NeuralRuntime;
    internal Func<string, bool, IProgress<DeploymentProgress>?, string?, Task<DeploymentReport>> ChangeDlss5Deployment;
    internal Func<IProgress<DeploymentProgress>?, Task<CompatibilityRuntimeResult>> FetchDlss5Runtime;
    internal Func<Task<SwapperSourceReport>> CheckDlss5Swapper;
    internal Func<string, IProgress<DeploymentProgress>?, Task<CompatibilityRuntimeResult>> ImportDlss5Runtime;

    private void RefreshDlss5()
    {
        if (_dlss5ObservedTarget != _session.CurrentTarget) {
            _dlss5ObservedTarget = _session.CurrentTarget;
            if (_dlss5ObservedTarget != null) _dlss5Path = _dlss5ObservedTarget.ImagePath;
            // 游戏退出不清空已选路径，否则无法在退出后安装。
        }
        Dlss5GamePath.Text = _dlss5Path;
        Dlss5GamePath.ToolTip = string.IsNullOrEmpty(_dlss5Path) ? "选择 sky.exe 所在的游戏目录" : _dlss5Path;
        bool busy = _session.Dlss5Busy || _dlss5InspectBusy || _session.ReShadeInstalling;
        bool selected = File.Exists(_dlss5Path);
        _dlss5Reports.TryGetValue(_dlss5Path, out var report);
        Dlss5Switch.IsEnabled = selected && !busy;
        Dlss5Switch.IsChecked = report?.Installed == true && report.Managed;
        Dlss5Switch.IsActive = false; // 文件部署不冒充实际渲染确认。
        Dlss5Switch.HasError = report?.Managed == true && !report.Healthy;
        Dlss5InspectButton.IsEnabled = !busy && _session.Dlss5CanInteract;
        Dlss5ChooseButton.IsEnabled = !busy && _session.Dlss5CanInteract;
        Dlss5RemoveButton.IsEnabled = selected && !busy && report?.Managed == true;
        Dlss5LaunchButton.IsEnabled = selected && !busy && report is { Managed: true, Healthy: true };
        Dlss5RuntimeButton.IsEnabled = Dlss5RuntimeClearButton.IsEnabled = !busy && _session.Dlss5CanInteract;
        Dlss5RuntimeDownloadButton.IsEnabled = !busy && _session.Dlss5CanInteract;
        Dlss5SwapperButton.IsEnabled = Dlss5RuntimeDownloadButton.IsEnabled;
        Dlss5RuntimePath.Text = _dlss5NeuralRuntime ?? "未选择：使用官方脚本默认运行库（神经通道面向 RTX 50）";
        bool ownProgress = _dlss5OperationActive && (_dlss5RuntimeDownloading || _dlss5OperationPath.Equals(_dlss5Path, StringComparison.OrdinalIgnoreCase));
        Dlss5CancelButton.Visibility = ownProgress && _dlss5Progress.CanCancel ? Visibility.Visible : Visibility.Collapsed;
        string message = ownProgress ? _dlss5Progress.Message : report?.Message ?? "未检测。默认关闭；可在游戏退出后选择 sky.exe 进行部署。";
        Dlss5Status.Text = message.Split('\n')[0];
        Dlss5RuntimeStatus.Text = _dlss5RuntimeStatus.Split('\n')[0];
        Dlss5ProgressPanel.Visibility = ownProgress ? Visibility.Visible : Visibility.Collapsed;
        Dlss5Phase.Text = _dlss5Progress.Phase;
        Dlss5ProgressBar.IsIndeterminate = !_dlss5Progress.Percent.HasValue;
        Dlss5ProgressBar.Value = _dlss5Progress.Percent ?? 0;
        Dlss5Transfer.Text = _dlss5Progress.BytesReceived > 0 || _dlss5Progress.TotalBytes.HasValue
            ? FormatTransfer(_dlss5Progress) : "此阶段无法取得总量，请等待完成。";
        Dlss5StepDetail.Text = ownProgress ? _dlss5Progress.Detail : "";
        string log = ownProgress ? _dlss5Progress.LogPath : report?.LogPath ?? _dlss5RuntimeLog;
        if (string.IsNullOrEmpty(log)) log = _dlss5RuntimeLog;
        Dlss5Log.Text = log;
        Dlss5Details.Text = message + (ownProgress ? "\n" + _dlss5Progress.Detail : "") + "\n" + _dlss5RuntimeStatus;
        Dlss5OpenLogButton.IsEnabled = File.Exists(log);
        bool feeder = _session.Dlss5InstalledInCurrentDirectory;
        PhotoSceneSwitch.IsEnabled &= !busy && !feeder;
        ReShadeInstallButton.IsEnabled &= !busy && !feeder;
        ReShadeDeployButton.IsEnabled &= !busy && !feeder;
        if (feeder) ReShadeNotice.Text = "此游戏目录已部署 DLSS5-Feeder；请先卸载 / 回滚，再使用本程序 ReShade画质调优接管预设。";
    }
    private void RenderDlss5()
    {
        bool updating = _updating; _updating = true;
        try { RefreshDlss5(); } finally { _updating = updating; }
    }
    private void Dlss5ChooseClick(object sender, RoutedEventArgs e)
    {
        if (_session.Dlss5Busy || _dlss5InspectBusy || _session.ReShadeInstalling || !_session.Dlss5CanInteract) return;
        string? path = PickDlss5Executable(_dlss5Path);
        if (path != null) { _dlss5Path = path; RenderDlss5(); }
    }
    private async void Dlss5RuntimeClick(object sender, RoutedEventArgs e)
    {
        if (_session.Dlss5Busy || _dlss5InspectBusy || _session.ReShadeInstalling || !_session.Dlss5CanInteract) return;
        if (SelectDlss5NeuralRuntime != null) {
            string? selected = SelectDlss5NeuralRuntime();
            if (selected != null) _dlss5NeuralRuntime = selected;
        } else {
            var picker = new OpenFileDialog { Title = "导入已取得的 Swapper ZIP 或 x64 nvngx_dlssnr.dll", Filter = "兼容运行库|*.zip;nvngx_dlssnr.dll|ZIP 压缩包|*.zip|神经运行库|nvngx_dlssnr.dll", CheckFileExists = true };
            if (picker.ShowDialog(Window.GetWindow(this)) == true) {
                if (Path.GetExtension(picker.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase)) await ImportDlss5RuntimeAsync(picker.FileName);
                else _dlss5NeuralRuntime = picker.FileName;
            }
        }
        RenderDlss5();
    }
    private void Dlss5RuntimeClearClick(object sender, RoutedEventArgs e)
    {
        if (_session.Dlss5Busy || _dlss5InspectBusy || _session.ReShadeInstalling || !_session.Dlss5CanInteract) return;
        _dlss5NeuralRuntime = null; _dlss5RuntimeStatus = "已恢复默认神经运行库；游戏文件未改动。"; RenderDlss5();
    }
    private static string FormatTransfer(DeploymentProgress p)
    {
        static string Size(double bytes) => $"{bytes / (1024 * 1024):0.0} MiB";
        string total = p.TotalBytes.HasValue ? Size(p.TotalBytes.Value) : "未知大小";
        string speed = p.BytesPerSecond > 0 ? $" · {Size(p.BytesPerSecond)}/s" : "";
        string percent = p.Percent.HasValue ? $" · {p.Percent:0}%" : "";
        return $"{Size(p.BytesReceived)} / {total}{percent}{speed}";
    }
    private IProgress<DeploymentProgress> BeginDlss5Progress(string path, bool runtime)
    {
        _dlss5OperationPath = path; _dlss5RuntimeDownloading = runtime; _dlss5OperationActive = true;
        int id = ++_dlss5ProgressId;
        _dlss5Progress = new("正在准备…", true);
        return new Progress<DeploymentProgress>(value => {
            if (!_dlss5OperationActive || id != _dlss5ProgressId) return;
            _dlss5Progress = value;
            RenderDlss5();
        });
    }
    private void EndDlss5Progress()
    {
        _dlss5OperationActive = _dlss5RuntimeDownloading = false;
        _dlss5ProgressId++;
    }
    private async void Dlss5RuntimeDownloadClick(object sender, RoutedEventArgs e) => await DownloadDlss5RuntimeAsync();
    internal async Task DownloadDlss5RuntimeAsync(bool confirmed = false)
    {
        if (_session.Dlss5Busy || _dlss5InspectBusy || _session.ReShadeInstalling || !_session.Dlss5CanInteract) return;
        if (!confirmed && !ConfirmDlss5("是否下载备用社区兼容运行库？\n\n来源：" + CompatibilityRuntimeService.Release + "\n" + CompatibilityRuntimeService.SourcePage
            + "\n\n" + CompatibilityRuntimeService.Notice)) return;
        _dlss5InspectBusy = true;
        var progress = BeginDlss5Progress(_dlss5Path, true); RenderDlss5();
        try {
            var result = await FetchDlss5Runtime(progress);
            _dlss5NeuralRuntime = result.Path; _dlss5RuntimeLog = result.LogPath;
            _dlss5RuntimeStatus = "已下载并选用 · " + result.Source + "。尚未部署，Vulkan 兼容性未验证。";
        } catch (Exception ex) {
            _dlss5RuntimeLog = ex.Data["LogPath"] as string ?? _dlss5Progress.LogPath;
            _dlss5RuntimeStatus = ex.Message;
        } finally { EndDlss5Progress(); _dlss5InspectBusy = false; RenderDlss5(); }
    }
    private async void Dlss5SwapperClick(object sender, RoutedEventArgs e) => await CheckDlss5SwapperAsync();
    internal async Task CheckDlss5SwapperAsync()
    {
        if (_session.Dlss5Busy || _dlss5InspectBusy || _session.ReShadeInstalling || !_session.Dlss5CanInteract) return;
        _dlss5InspectBusy = true;
        BeginDlss5Progress(_dlss5Path, true); _dlss5Progress = new("正在优先检查 Swapper 发布资产…", true, "检查来源"); RenderDlss5();
        bool fallback = false;
        try {
            var report = await CheckDlss5Swapper();
            _dlss5RuntimeStatus = report.Message; _dlss5RuntimeLog = report.LogPath;
            if (_session.Dlss5CanInteract) fallback = ConfirmDlss5("Swapper 优先来源检查结果：\n\n" + report.Message
                + "\n\n是否改用以下备用来源？\n" + CompatibilityRuntimeService.Release + "\n" + CompatibilityRuntimeService.SourcePage + "\n\n" + CompatibilityRuntimeService.Notice);
        } catch (Exception ex) { _dlss5RuntimeStatus = "Swapper 检查未完成：" + ex.Message; }
        finally { EndDlss5Progress(); _dlss5InspectBusy = false; RenderDlss5(); }
        if (fallback) await DownloadDlss5RuntimeAsync(confirmed: true);
    }
    internal async Task ImportDlss5RuntimeAsync(string path)
    {
        if (_session.Dlss5Busy || _dlss5InspectBusy || _session.ReShadeInstalling || !_session.Dlss5CanInteract) return;
        if (!ConfirmDlss5("是否从此 ZIP 导入兼容运行库？\n" + path + "\n\n只提取唯一的 nvngx_dlssnr.dll，不运行安装器或复制代理 DLL。格式与摘要检查不验证安全性或 Vulkan 兼容性。游戏文件暂不修改。")) return;
        _dlss5InspectBusy = true; var progress = BeginDlss5Progress(_dlss5Path, true); RenderDlss5();
        try {
            var result = await ImportDlss5Runtime(path, progress);
            _dlss5NeuralRuntime = result.Path; _dlss5RuntimeLog = result.LogPath;
            _dlss5RuntimeStatus = "已导入并选用 · " + result.Source + "。尚未部署，Vulkan 兼容性未验证。";
        } catch (Exception ex) { _dlss5RuntimeLog = ex.Data["LogPath"] as string ?? ""; _dlss5RuntimeStatus = ex.Message; }
        finally { EndDlss5Progress(); _dlss5InspectBusy = false; RenderDlss5(); }
    }
    private void Dlss5SourceClick(object sender, RoutedEventArgs e) => OpenDlss5Link(SwapperSourceService.SourcePage);
    private void OpenDlss5Link(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Dlss5Status.Text = "无法打开来源页：" + ex.Message; }
    }
    private void Dlss5OpenLogClick(object sender, RoutedEventArgs e)
    {
        try {
            if (!File.Exists(Dlss5Log.Text)) return;
            var start = new ProcessStartInfo("notepad.exe") { UseShellExecute = false };
            start.ArgumentList.Add(Dlss5Log.Text); Process.Start(start)?.Dispose();
        } catch (Exception ex) { Dlss5Status.Text = "无法打开日志：" + ex.Message; }
    }
    private string? PickDlss5Executable(string current)
    {
        if (SelectDlss5Executable != null) return SelectDlss5Executable(current);
        var picker = new OpenFileDialog {
            Title = "选择部署位置：请选择游戏目录中的 sky.exe（先正常退出游戏）",
            Filter = "光遇游戏程序|sky.exe", CheckFileExists = true,
            FileName = File.Exists(current) ? current : "sky.exe",
            InitialDirectory = File.Exists(current) ? Path.GetDirectoryName(current) : ""
        };
        return picker.ShowDialog(Window.GetWindow(this)) == true ? picker.FileName : null;
    }
    private async void Dlss5InspectClick(object sender, RoutedEventArgs e) => await InspectDlss5Async();
    internal async Task InspectDlss5Async()
    {
        if (_session.Dlss5Busy || _dlss5InspectBusy || _session.ReShadeInstalling || !_session.Dlss5CanInteract) return;
        string path = _dlss5Path;
        string? deployPath = null;
        _dlss5InspectBusy = true; RenderDlss5();
        try {
            if (!File.Exists(path)) {
                string? selected = PickDlss5Executable(path);
                if (selected == null) return;
                path = _dlss5Path = selected;
                RenderDlss5();
            }
            var report = await InspectDlss5Deployment(path);
            _dlss5Reports[path] = report;
            if (!path.Equals(_dlss5Path, StringComparison.OrdinalIgnoreCase) || !_session.Dlss5CanInteract) return;
            // 已有文件或未完成的备份清单必须走现有卸载/回滚，不能当作全新安装。
            if (report.Installed || report.Managed) return;
            if (!ConfirmDlss5("未检测到 DLSS5-Feeder，是否获取并部署？\n\n" + CurrentDlss5InstallWarning
                + "\n\n确认后请选择游戏目录中的 sky.exe，程序会将其所在目录作为部署位置，然后开始下载和部署。")) return;
            string? destination = PickDlss5Executable(path);
            if (destination == null) {
                _dlss5Reports[path] = report with { Message = "已取消选择部署位置，未开始下载。" };
                return;
            }
            deployPath = _dlss5Path = destination;
        }
        catch (Exception ex) { _dlss5Reports[path] = new(false, false, false, false, "检测失败：" + ex.Message); }
        finally { _dlss5InspectBusy = false; RenderDlss5(); }
        if (deployPath != null && deployPath.Equals(_dlss5Path, StringComparison.OrdinalIgnoreCase) && _session.Dlss5CanInteract)
            await ChangeDlss5Async(true, confirmed: true);
    }
    private const string Dlss5InstallWarning = DeploymentService.Warning
        + "\n\n将校验官方 v2.0.0 脚本，并对缓存副本应用路径分隔符兼容补丁；使用 -Api Vulkan、-MvProvider 5 和 RenoDX 神经消费者。安装后由本程序复检文件、Vulkan 登记与配置。其他依赖由脚本引用的维护者来源下载。现有配置会备份。需要先安装完整 Add-on 支持版 Vulkan ReShade。";
    private string CurrentDlss5InstallWarning => Dlss5InstallWarning + (_dlss5NeuralRuntime == null
        ? "\n\n当前使用默认神经运行库：RTX 20 / 30 / 40 的神经通道不会因此自动可用。"
        : "\n\n将使用自行选择的运行库：" + _dlss5NeuralRuntime + "\n仅检查 x64 DLL 格式和复制完整性，不验证安全性或显卡适配能力。已有部署需先卸载，再用所选文件重新部署。");
    private async void Dlss5Changed(object sender, RoutedEventArgs e)
    {
        if (!_updating) await ChangeDlss5Async(Dlss5Switch.IsChecked == true);
    }
    private async void Dlss5RemoveClick(object sender, RoutedEventArgs e) => await ChangeDlss5Async(false);
    private async Task ChangeDlss5Async(bool install, bool confirmed = false)
    {
        if (_session.Dlss5Busy || _dlss5InspectBusy || _session.ReShadeInstalling || !_session.Dlss5CanInteract) return;
        string path = _dlss5Path;
        _dlss5InspectBusy = true; RenderDlss5();
        try {
            var report = await InspectDlss5Deployment(path);
            _dlss5Reports[path] = report;
            if (!path.Equals(_dlss5Path, StringComparison.OrdinalIgnoreCase) || !_session.Dlss5CanInteract) return;
            if (install && report.Managed && report.Healthy) { _dlss5Reports[path] = report with { Message = report.Message + "\n该目录已部署。如需更换运行库，请先卸载再重新部署。" }; return; }
            // 选择目标后重新检测，避免覆盖另一个目录中已有或待回滚的部署。
            if (install && (report.Installed || report.Managed)) { _dlss5Reports[path] = report with { Message = report.Message + "\n请先处理已有部署或使用卸载 / 回滚。" }; return; }
            string prompt = install ? CurrentDlss5InstallWarning + "\n\n部署位置：" + Path.GetDirectoryName(path) + "\n是否继续部署？"
                : "是否卸载 DLSS5-Feeder 并恢复本程序部署前的文件？\n\n请先退出该目录全部游戏窗口。共享 INI 配置仅撤销部署修改，保留之后的其他设置；无配置快照或插件文件被未知改写时会停止回滚并保留备份。此操作影响同目录全部账号。";
            if (!confirmed && !ConfirmDlss5(prompt)) return;
            var progress = BeginDlss5Progress(path, false);
            _dlss5Progress = new(install ? "准备部署…" : "准备恢复原文件…", false);
            RenderDlss5();
            _dlss5Reports[path] = await ChangeDlss5Deployment(path, install, progress, install ? _dlss5NeuralRuntime : null);
        } catch (Exception ex) {
            DeploymentReport? current = null;
            try { current = await InspectDlss5Deployment(path); } catch { }
            _dlss5Reports[path] = (current ?? new(false, false, false, false, "")) with {
                Message = (install ? "部署失败：" : "卸载失败：") + ex.Message,
                LogPath = !_dlss5OperationActive || string.IsNullOrEmpty(_dlss5Progress.LogPath) ? current?.LogPath ?? "" : _dlss5Progress.LogPath
            };
        } finally { EndDlss5Progress(); _dlss5InspectBusy = false; RenderDlss5(); }
    }
    private void Dlss5CancelClick(object sender, RoutedEventArgs e) => _session.CancelDlss5Download();
    private async void Dlss5LaunchClick(object sender, RoutedEventArgs e)
    {
        string path = _dlss5Path;
        try {
            if (ConfirmDlss5(DeploymentService.Warning + "\n\n现在使用官方捆绑 Vulkan 层启动所选 sky.exe？")) {
                var start = await _session.PrepareDlss5LaunchAsync(path);
                if (_session.Dlss5CanInteract) Process.Start(start)?.Dispose();
            }
        } catch (Exception ex) { _dlss5Reports[path] = new(true, true, false, false, "启动失败：" + ex.Message); RenderDlss5(); }
    }
    private void Dlss5WebsiteClick(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(DeploymentService.OfficialReleases) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Dlss5Status.Text = "无法打开官方发布页：" + ex.Message; }
    }
}

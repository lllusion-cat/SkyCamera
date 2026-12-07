using System.IO;
using Sky.Camera.ReShade;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class CameraPage
{
    private readonly ImageRepairViewModel _unboundImageRepair = new();
    internal ImageRepairViewModel ImageRepair => _workspace?.ImageRepair ?? _unboundImageRepair;
    internal ReShadeSettings ReShadeSettings => _workspace?.ReShade?.Settings ?? _workspace?.ReShadePreferences ?? new();
    internal ReShadeConnection ReShadeConnection => _workspace?.ReShade?.Connection ?? new(false, false, "选择游戏进程后自动检测 ReShade；无需注入相机。");
    internal bool ReShadeInstalling => _workspace?.ReShadeDeployment.IsCompleted == false;
    internal ReShadeInstallProgress ReShadeInstallation => _workspace?.ReShadeInstallProgress ?? new("");
    internal async Task<ReShadeDependencies> InspectReShadeDependenciesAsync()
    {
        if (_stopping || _workspace is not { } w) throw new InvalidOperationException("请先选择游戏进程。");
        var target = new ReShadeTarget(w.Target.ProcessId, w.Target.CreatedFileTime, w.Target.ImagePath);
        return await Task.Run(() => { using var process = target.Open(); return ReShadeDeployment.Inspect(target.ImagePath); });
    }
    internal async Task<string> InstallReShadeDependenciesAsync()
    {
        if (Dlss5Busy) throw new InvalidOperationException("请等待 DLSS5 部署或回滚完成。");
        if (Dlss5InstalledInCurrentDirectory) throw new InvalidOperationException("请先卸载 / 回滚 DLSS5，再安装 ReShade 依赖。");
        if (_stopping || _workspace is not { } w) throw new InvalidOperationException("请先选择游戏进程。");
        if (!w.ReShadeDeployment.IsCompleted) throw new InvalidOperationException("该账号已有安装或部署操作，请等待完成。");
        var target = new ReShadeTarget(w.Target.ProcessId, w.Target.CreatedFileTime, w.Target.ImagePath);
        string payload = Path.Combine(AppContext.BaseDirectory, "ReShade");
        var cancellation = new CancellationTokenSource(); w.ReShadeInstallCancellation = cancellation;
        w.ReShadeInstallProgress = new("正在准备依赖安装…");
        var progress = new Progress<ReShadeInstallProgress>(state => { w.ReShadeInstallProgress = state; if (_workspace == w) Refresh(); });
        var operation = Task.Run(async () => {
            using var process = target.Open();
            return await new ReShadeDependencyInstaller().InstallAsync(target.ImagePath, payload, progress, cancellation.Token);
        });
        w.ReShadeDeployment = operation;
        try {
            var result = await operation;
            w.ReShadeInstallProgress = new(result.Message, false); return result.Message;
        } catch (OperationCanceledException) {
            w.ReShadeInstallProgress = new("已取消安装。再次启用时可以重试。", false); throw;
        } catch (Exception ex) {
            w.ReShadeInstallProgress = new("安装失败：" + ex.Message + "。可点击“安装 / 修复依赖”重试。", false); throw;
        } finally {
            if (w.ReShadeInstallCancellation == cancellation) w.ReShadeInstallCancellation = null;
            cancellation.Dispose(); if (_workspace == w) Refresh();
        }
    }
    internal void CancelReShadeInstallation()
    {
        if (ReShadeInstallation.CanCancel) _workspace?.ReShadeInstallCancellation?.Cancel();
    }
    internal void SetReShade(ReShadeSettings settings, ReShadeCommand command = ReShadeCommand.Parameter, ReShadeParameter parameter = ReShadeParameter.Sharpen, float value = 0)
    {
        if (settings.Enabled && (Dlss5Busy || Dlss5InstalledInCurrentDirectory)) return;
        if (_stopping || _workspace is not { } w) return;
        EnsureReShade(w);
        w.ReShade!.Set(settings, command, parameter, value);
        Refresh();
    }
    private static void EnsureReShade(Workspace w)
        => w.ReShade ??= new(new(w.Target.ProcessId, w.Target.CreatedFileTime, w.Target.ImagePath), w.ReShadePreferences, new CameraReShadeCaptureSource(w.Target));
    internal async Task<string> DeployReShadeAsync()
    {
        if (Dlss5Busy) return "请等待 DLSS5 部署或回滚完成。";
        if (Dlss5InstalledInCurrentDirectory) return "请先卸载 / 回滚 DLSS5，再修复 ReShade Add-on。";
        if (_stopping || _workspace is not { } w) return "请先选择游戏进程。";
        if (!w.ReShadeDeployment.IsCompleted) return "该账号正在安装或部署，请等待完成。";
        var target = new ReShadeTarget(w.Target.ProcessId, w.Target.CreatedFileTime, w.Target.ImagePath);
        string payload = Path.Combine(AppContext.BaseDirectory, "ReShade");
        var operation = Task.Run(() => {
            using var process = target.Open();
            return ReShadeDeployment.DeployAddon(target.ImagePath, payload);
        });
        w.ReShadeDeployment = operation;
        return await operation;
    }
    internal string CurrentPhotoDirectory()
    {
        if (_workspace is not { } w) return "";
        string saved = new CameraMediaPathStore().Load(w.Target.ImagePath).Photos;
        return Directory.Exists(saved) ? saved : CameraMediaPaths.Detect(w.Target.ImagePath).Photos;
    }
}

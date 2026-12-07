using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Sky.Camera.ReShade;

namespace Sky.Camera.Dlss5;

public sealed record DeploymentReport(bool Installed, bool Managed, bool Healthy, bool SupportedGpu, string Message, string LogPath = "");
public sealed record DeploymentProgress(string Message, bool CanCancel, string Phase = "准备", long BytesReceived = 0,
    long? TotalBytes = null, double BytesPerSecond = 0, string LogPath = "", string Detail = "")
{
    public double? Percent => Phase == "下载" && TotalBytes is > 0 ? Math.Clamp(BytesReceived * 100d / TotalBytes.Value, 0, 100) : null;
}

/// <summary>磁盘部署管理器。部署完成与神经渲染实际运行是两个不同状态。</summary>
public sealed class DeploymentService
{
    public const string Version = "2.0.0";
    public const string OfficialReleases = "https://github.com/jlrouzies-fr/DLSS5-Feeder/releases";
    public const string Warning = "实验性功能：不稳定，可能引起闪退、画面异常，并占用大量 GPU / 显存资源，帧数可能大幅下降。RTX 20 / 30 / 40 也可下载部署及使用 Vulkan 层启动；默认神经运行库仅支持 RTX 50，旧系列需自行提供适配的运行库，兼容性与实际效果尚未验收。部署成功不代表 DLAA 或神经渲染已生效。部署和卸载均需正常退出游戏，完成后重新启动游戏。部署状态由游戏目录共享，影响使用同一目录的全部账号。";
    internal const string ScriptHash = "69E05C4E48ECDA67D68987BB7325C7609AC35246A58E32EE5998BF54C81B4F47";
    internal const string ZipHash = "FA41FE2C5D3DA803688775B802DC373A922DAAB0E721C8154A17066FCDD62584";
    private const string ReleasePrefix = OfficialReleases + "/download/v2.0.0/";
    internal static readonly string[] Required =
    [
        "dlss5-feed.addon64", "renodx-dlss5.addon64", "nvngx_dlssnr.dll", "nvngx_dlss.dll",
        "reshade-shaders/Shaders/DLSS5_Feed.fx", "layer/VkLayer_feed_vk.dll", "layer/VkLayer_feed_vk.json"
    ];
    internal Func<string[]> GetGpuNames = GpuNames;
    internal Action<string> RequireStopped = EnsureStopped;
    internal Func<string, bool> RuntimeInstalled = ReShadeDependencyInstaller.IsRuntimeInstalled;
    internal Func<ProcessStartInfo, string, IProgress<DeploymentProgress>?, Task<int>> RunInstaller = RunPowerShell;
    internal Func<string, string, string, CancellationToken, IProgress<DeploymentProgress>?, Task> Download = DownloadVerified;
    internal Func<string, string> HashExecutable = FileTransaction.Hash;
    internal Func<string, string, string> PrepareScript = PrepareInstaller;

    // 只表示默认神经运行库的硬件条件，不能作为文件部署和 Vulkan 启动的门槛。
    public static bool IsSupportedGpu(IEnumerable<string> names) => names.Any(n =>
        n.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(n, @"\bRTX\s*50\d{2}\b", RegexOptions.IgnoreCase));

    public Task<DeploymentReport> InspectAsync(string gameExe, CancellationToken token = default) =>
        Logged("inspect", gameExe, () => Task.Run(() => Inspect(gameExe), token));

    public DeploymentReport Inspect(string gameExe)
    {
        string root = Root(gameExe);
        bool gpu = IsSupportedGpu(GetGpuNames());
        string manifest = FileTransaction.ManifestPath(root);
        bool installed = Required.Any(p => File.Exists(SafePath(root, p)));
        if (!File.Exists(manifest)) return new(installed, false, false, gpu,
            installed ? "发现手动或其他工具部署的 Feeder。缺少本程序备份清单，不能自动覆盖或卸载。" :
            "未部署，可获取官方文件并部署。" + RuntimeNotice(gpu, false));
        var journal = FileTransaction.Load(root);
        if (journal.State != "Installed") return new(installed, true, false, gpu, "上次部署 / 回滚未完成，请使用卸载 / 回滚重试。备份：" + journal.Backup);
        if (!string.Equals(journal.ExecutableHash, HashExecutable(gameExe), StringComparison.OrdinalIgnoreCase))
            return new(installed, true, false, gpu, "游戏程序已改变，需卸载后重新适配；当前不报告神经渲染已生效。", journal.Log);
        bool healthy = Required.All(p => {
            string path = SafePath(root, p);
            var item = journal.Writes.FirstOrDefault(w => w.Path.Equals(p, StringComparison.OrdinalIgnoreCase));
            return File.Exists(path) && item != null && FileTransaction.Hash(path) == item.After;
        });
        return new(installed, true, healthy, gpu, healthy
            ? "已部署 Vulkan 路径，可使用 Vulkan 层启动。尚未验收神经渲染；请检查 dlss5-feed.log 的 feature ready / frame delivered 及实际画面。" + RuntimeNotice(gpu, journal.CustomNeuralRuntimeHash != null)
            : "部署文件缺失或被改写，可能被隔离或游戏更新影响。请查看日志并卸载 / 回滚。", journal.Log);
    }

    public Task<DeploymentReport> DeployAsync(string gameExe, IProgress<DeploymentProgress>? progress = null, CancellationToken token = default, string? neuralRuntimePath = null) =>
        Logged("deploy", gameExe, () => DeployCoreAsync(gameExe, progress, token, neuralRuntimePath));

    private async Task<DeploymentReport> DeployCoreAsync(string gameExe, IProgress<DeploymentProgress>? progress, CancellationToken token, string? neuralRuntimePath)
    {
        string root = Root(gameExe);
        RequireStopped(gameExe);
        string? runtimeHash = string.IsNullOrWhiteSpace(neuralRuntimePath) ? null : ValidateNeuralRuntime(neuralRuntimePath);
        if (!RuntimeInstalled(gameExe)) throw new InvalidOperationException("请先在 ReShade画质调优中安装完整 Add-on 支持版 Vulkan 运行库，再正常退出游戏后部署 Feeder。");
        using var gate = FileTransaction.Lock(root);
        RequireStopped(gameExe);
        if (File.Exists(FileTransaction.ManifestPath(root)) || Required.Any(p => File.Exists(SafePath(root, p))))
            throw new InvalidOperationException("已发现部署或未完成事务。请先检测并卸载 / 回滚，不能覆盖已有安装。");
        string addonPath = ReadAddonPath(root);
        if (addonPath != "." && !addonPath.TrimStart('.', '\\', '/').Equals("addons", StringComparison.OrdinalIgnoreCase))
            throw new IOException("自定义 AddonPath 请按官方说明手动集成；自动部署仅支持根目录或 addons。");
        string oldAddonDirectory = SafePath(root, addonPath);
        // 官方脚本会统一使用游戏根目录。只接受可完整迁移、回滚的本程序既有目录。
        if (addonPath != "." && Directory.Exists(oldAddonDirectory) &&
            Directory.EnumerateFiles(oldAddonDirectory, "*", SearchOption.TopDirectoryOnly)
                .Any(p => !Path.GetFileName(p).StartsWith("SkyCamera.", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("现有 AddonPath 包含其他插件，请按官方说明手动集成，以免改变其他插件的加载位置。");
        ValidatePreset(root);
        string cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkySaki", "SkyCamera", "DLSS5", "downloads", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(cache);
        string log = Path.Combine(cache, "deployment.log");
        File.WriteAllText(log, $"DLSS5-Feeder {Version}\nGame: {gameExe}\nAPI: Vulkan; MV: 5; Consumer: RenoDX; Helper: No\n");
        var originalProgress = progress;
        progress = new InlineProgress(p => originalProgress?.Report(p with { LogPath = log }));
        progress?.Report(new("下载并校验官方 v2.0.0 脚本和 Feeder 压缩包…", true));
        string script = Path.Combine(cache, "Install-DLSS5Feeder.ps1"), zip = Path.Combine(cache, "DLSS5-Feeder-2.0.0.zip");
        string? stagedRuntime = null;
        if (runtimeHash != null) {
            stagedRuntime = Path.Combine(cache, "nvngx_dlssnr.dll");
            File.Copy(neuralRuntimePath!, stagedRuntime);
            if (FileTransaction.Hash(stagedRuntime) != runtimeHash) throw new IOException("所选神经运行库在读取期间改变，请重新选择后重试。尚未修改游戏文件。");
            File.AppendAllText(log, "User-supplied neural runtime SHA-256: " + runtimeHash + "\nCompatibility is unverified.\n");
        }
        await Download(ReleasePrefix + "Install-DLSS5Feeder.ps1", script, ScriptHash, token, progress).ConfigureAwait(false);
        await Download(ReleasePrefix + "DLSS5-Feeder-2.0.0.zip", zip, ZipHash, token, progress).ConfigureAwait(false);
        // 只对固定摘要的脚本副本修复路径分隔符比较；不改全局 ReShadeApps.ini。
        string preparedScript = PrepareScript(script, log);
        token.ThrowIfCancellationRequested();
        RequireStopped(gameExe);
        var transaction = FileTransaction.Begin(root, HashExecutable(gameExe), log, runtimeHash);
        try {
            progress?.Report(new("已备份，正在安装 Vulkan 组件。此阶段请等待完成，关闭工具也会等待或回滚。", false, "安装"));
            var start = BuildStartInfo(preparedScript, gameExe, zip, cache, stagedRuntime);
            int exit = await RunInstaller(start, log, progress).ConfigureAwait(false);
            RequireStopped(gameExe);
            if (exit != 0) throw new IOException(InstallerFailure(log, exit));
            progress?.Report(new("安装结束，正在复检文件、Vulkan 登记和配置…", false, "复检"));
            if (!RuntimeInstalled(gameExe)) throw new IOException("ReShade Vulkan 运行库或游戏登记在安装过程中改变，请先修复依赖。");
            PreserveSkyCamera(root, addonPath);
            PreserveSilentConfiguration(root);
            foreach (string relative in Required)
                if (!File.Exists(SafePath(root, relative))) throw new IOException("部署复检缺少：" + relative);
            ValidateNeuralRuntime(SafePath(root, "nvngx_dlssnr.dll"));
            if (runtimeHash != null && FileTransaction.Hash(SafePath(root, "nvngx_dlssnr.dll")) != runtimeHash)
                throw new IOException("安装结果与所选神经运行库不一致，已停止并准备回滚。");
            string preset = ValidatePreset(root);
            string presetText = File.ReadAllText(preset);
            if (!presetText.Contains("DLSS5_MV_PROVIDER=5", StringComparison.Ordinal) || !presetText.Contains("DLSS5_Feed@DLSS5_Feed.fx", StringComparison.Ordinal))
                throw new IOException("官方脚本没有启用内置运动估计或 Feeder 技术，不能认定部署成功。");
            transaction.Seal("Installed");
            progress?.Report(new("部署完成，需重启游戏；神经渲染效果尚未验收。", false, "完成"));
            return Inspect(gameExe);
        } catch (Exception error) {
            progress?.Report(new("部署未完成，正在恢复部署前文件…", false, "回滚"));
            File.AppendAllText(log, "\nFAILED: " + error + "\n");
            try {
                transaction.Seal("RollbackPending");
                RequireStopped(gameExe);
                transaction.Restore(() => RequireStopped(gameExe));
            } catch (Exception rollback) {
                throw new IOException("部署失败，自动回滚未完成；保留备份供“卸载 / 回滚”重试。日志：" + log + "\n" + rollback.Message, error);
            }
            throw new IOException("部署失败，已恢复部署前文件。日志：" + log + "\n" + error.Message, error);
        }
    }

    public Task<DeploymentReport> UninstallAsync(string gameExe, CancellationToken token = default) => Logged("uninstall", gameExe, () => Task.Run(() => {
        string root = Root(gameExe);
        using var gate = FileTransaction.Lock(root);
        RequireStopped(gameExe);
        token.ThrowIfCancellationRequested();
        var transaction = FileTransaction.Open(root);
        // 进入恢复阶段后不再因下载取消令牌中断；恢复按文件记录进度，可重试。
        transaction.Restore(() => RequireStopped(gameExe));
        var report = Inspect(gameExe);
        return transaction.PreservedSettings.Count == 0 ? report : report with {
            Message = report.Message + " 已保留卸载前由用户或运行时修改的配置键（" + transaction.PreservedSettings.Count + " 项）。"
        };
    }, token));

    private static async Task<DeploymentReport> Logged(string action, string gameExe, Func<Task<DeploymentReport>> operation)
    {
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkySaki", "SkyCamera", "DLSS5", "logs");
        Directory.CreateDirectory(folder);
        string log = Path.Combine(folder, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + action + "-" + Guid.NewGuid().ToString("N") + ".log");
        await File.WriteAllTextAsync(log, $"UTC: {DateTime.UtcNow:O}\nAction: {action}\nGame: {gameExe}\nFeeder: {Version}\n").ConfigureAwait(false);
        try {
            var report = await operation().ConfigureAwait(false);
            await File.AppendAllTextAsync(log, report.Message + "\nDetail log: " + report.LogPath).ConfigureAwait(false);
            return report with { LogPath = string.IsNullOrEmpty(report.LogPath) ? log : report.LogPath };
        } catch (Exception ex) {
            await File.AppendAllTextAsync(log, ex.ToString()).ConfigureAwait(false);
            throw new IOException(ex.Message + "\n操作日志：" + log, ex);
        }
    }

    public ProcessStartInfo CreateVulkanLaunch(string gameExe)
    {
        var report = Inspect(gameExe);
        if (!report.Managed || !report.Healthy) throw new InvalidOperationException("请先完成有效的 Vulkan 部署；文件缺失或校验失败时请修复 / 回滚。");
        RequireStopped(gameExe);
        string root = Root(gameExe);
        var start = new ProcessStartInfo(Path.GetFullPath(gameExe)) { UseShellExecute = false, WorkingDirectory = root };
        // 官方捆绑层的等效启动方式：仅影响这个子进程，不写全局环境或 Vulkan 注册表。
        string inherited = start.Environment.TryGetValue("VK_LAYER_PATH", out var current) ? current ?? "" : "";
        start.Environment["VK_LAYER_PATH"] = SafePath(root, "layer") + (inherited.Length == 0 ? "" : ";" + inherited);
        string layers = start.Environment.TryGetValue("VK_INSTANCE_LAYERS", out current) ? current ?? "" : "";
        start.Environment["VK_INSTANCE_LAYERS"] = string.Join(';', layers.Split(';', StringSplitOptions.RemoveEmptyEntries).Append("VK_LAYER_feed_vk").Distinct(StringComparer.Ordinal));
        return start;
    }

    internal static ProcessStartInfo BuildStartInfo(string script, string gameExe, string zip, string cache, string? neuralRuntime = null)
    {
        string powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(powershell) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(gameExe)!, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        // 固定参数消除交互选择。-NoElevate 阻止脚本修改全局层及添加安全排除项；缺失时失败回滚。
        foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-GameExe", gameExe, "-Api", "Vulkan", "-Consumer", "RenoDX", "-HelperMode", "No", "-MvProvider", "5", "-FeederZip", zip, "-Downloads", cache, "-NoElevate", "-NoPause", "-NoVerify" })
            start.ArgumentList.Add(arg);
        if (neuralRuntime != null) { start.ArgumentList.Add("-DlssNrDll"); start.ArgumentList.Add(neuralRuntime); }
        return start;
    }
    private static string RuntimeNotice(bool supportedGpu, bool custom) => custom
        ? " 已使用自行选择的神经运行库，其安全性、GPU 适配和实际效果需自行确认；文件校验不代表渲染兼容性。"
        : supportedGpu ? " 已检测到 RTX 50，但仍须核对游戏实际使用的显卡、驱动与运行库。"
        : " 未检测到 RTX 50，允许部署和启动；默认神经运行库不支持 RTX 20 / 30 / 40。可在部署前选择适配的本地 nvngx_dlssnr.dll；普通 DLAA 和神经渲染均需实机验证。";

    internal static string ValidateNeuralRuntime(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !Path.GetFileName(path).Equals("nvngx_dlssnr.dll", StringComparison.OrdinalIgnoreCase))
            throw new IOException("请选择完整路径的 nvngx_dlssnr.dll。");
        using var stream = File.OpenRead(path);
        if (stream.Length < 128 || stream.Length > 384L * 1024 * 1024) throw new IOException("神经运行库大小异常，请重新检查文件。");
        using var reader = new BinaryReader(stream);
        if (reader.ReadUInt16() != 0x5A4D) throw new IOException("所选运行库不是有效的 Windows DLL。");
        stream.Position = 0x3C;
        int pe = reader.ReadInt32();
        if (pe < 64 || pe > stream.Length - 26) throw new IOException("所选运行库 PE 文件头无效。");
        stream.Position = pe;
        if (reader.ReadUInt32() != 0x4550 || reader.ReadUInt16() != 0x8664) throw new IOException("请选择 64 位 x64 神经运行库。");
        stream.Position = pe + 22;
        if ((reader.ReadUInt16() & 0x2000) == 0 || reader.ReadUInt16() != 0x20B) throw new IOException("请选择 x64 PE32+ DLL 文件。");
        stream.Position = 0;
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    internal static async Task<int> RunPowerShell(ProcessStartInfo start, string log, IProgress<DeploymentProgress>? progress)
    {
        using var process = Process.Start(start) ?? throw new IOException("无法启动官方安装脚本。");
        process.StandardInput.Close();
        using var writer = new StreamWriter(new FileStream(log, FileMode.Append, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
        using var gate = new SemaphoreSlim(1, 1);
        string phase = "安装";
        async Task Pump(StreamReader reader) {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line) {
                await gate.WaitAsync().ConfigureAwait(false);
                try {
                    await writer.WriteLineAsync(line).ConfigureAwait(false);
                    string clean = Regex.Replace(line, @"\x1B\[[0-?]*[ -/]*[@-~]", "").Trim();
                    if (clean.Length == 0) continue;
                    if (clean.StartsWith('─')) phase = clean.Trim('─', ' ');
                    // 脚本内部下载无法取得字节总量，显示真实阶段而非虚构百分比。
                    progress?.Report(new("正在执行安装脚本 · " + phase, false, "安装", Detail: clean.Length > 500 ? clean[..500] : clean));
                } finally { gate.Release(); }
            }
        }
        Task output = Pump(process.StandardOutput), error = Pump(process.StandardError);
        await process.WaitForExitAsync().ConfigureAwait(false);
        await Task.WhenAll(output, error).ConfigureAwait(false);
        return process.ExitCode;
    }
    internal static async Task DownloadVerified(string url, string path, string expectedHash, CancellationToken token, IProgress<DeploymentProgress>? progress = null)
    {
        var current = new Uri(url);
        if (!current.AbsoluteUri.StartsWith(ReleasePrefix, StringComparison.Ordinal)) throw new IOException("拒绝非官方 v2.0.0 Release 下载源。");
        await new VerifiedAssetDownloader().DownloadAsync(url, path, expectedHash, 8 * 1024 * 1024, null, progress, token).ConfigureAwait(false);
    }

    internal static string PrepareInstaller(string original, string log)
    {
        if (!FileTransaction.Hash(original).Equals(ScriptHash, StringComparison.OrdinalIgnoreCase)) throw new IOException("安装脚本原件校验失败。");
        string text = File.ReadAllText(original);
        const string before = "$e.TrimEnd('\\') -ieq $exePath.TrimEnd('\\')";
        const string after = "$e.Replace('/', '\\').TrimEnd('\\') -ieq $exePath.Replace('/', '\\').TrimEnd('\\')";
        if (text.Split(before).Length != 2) throw new IOException("脚本路径兼容补丁位置不唯一，拒绝执行。");
        string path = Path.Combine(Path.GetDirectoryName(original)!, "Install-SkyCamera-Vulkan.ps1");
        File.WriteAllText(path, text.Replace(before, after), new System.Text.UTF8Encoding(true));
        File.AppendAllText(log, "Reviewed path-separator compatibility patch; no global Apps modification.\nOriginal SHA-256: " + ScriptHash +
            "\nAdapted SHA-256: " + FileTransaction.Hash(path) + "\n-NoVerify: SkyCamera validates local artifacts, runtime registration and preset after installer exit.\n");
        return path;
    }

    internal static string InstallerFailure(string log, int exit)
    {
        string text = File.ReadAllText(log);
        if (text.Contains("nvngx_dlssnr.dll: download failed", StringComparison.Ordinal) || text.Contains("nvngx_dlssnr.dll is not available", StringComparison.Ordinal))
            return "神经运行库下载失败。可先使用“下载兼容运行库”，或选择本地 nvngx_dlssnr.dll 后重新部署。";
        if (text.Contains("cannot add the game to ReShadeApps.ini", StringComparison.Ordinal))
            return "ReShade 的 Vulkan 游戏登记未通过，请先使用“安装 / 修复依赖”修复登记后重试。";
        string? reason = text.Split('\n').LastOrDefault(l => l.Contains("[FAIL]", StringComparison.Ordinal));
        return $"安装脚本返回 {exit}。" + (reason?.Trim() ?? "请展开详细信息并查看安装日志。");
    }

    internal static string Root(string exe)
    {
        if (!Path.IsPathFullyQualified(exe) || !Path.GetFileName(exe).Equals("Sky.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe))
            throw new ArgumentException("请选择实际的 sky.exe，支持游戏退出后选择文件部署。");
        string root = Path.GetDirectoryName(Path.GetFullPath(exe))!;
        SafePath(root, Path.GetFileName(exe));
        return root;
    }
    internal static string SafePath(string root, string relative)
    {
        if (Path.IsPathRooted(relative)) throw new IOException("部署清单不能使用绝对路径。");
        string result = Path.GetFullPath(Path.Combine(root, relative));
        if (!result.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && !result.Equals(root, StringComparison.OrdinalIgnoreCase))
            throw new IOException("部署路径离开游戏目录。");
        for (string? p = result; p != null && p.Length >= root.Length; p = Path.GetDirectoryName(p))
            if ((Directory.Exists(p) || File.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) throw new IOException("部署路径包含链接，拒绝修改。");
        return result;
    }
    private static string ReadAddonPath(string root)
    {
        string text = File.Exists(Path.Combine(root, "ReShade.ini")) ? File.ReadAllText(Path.Combine(root, "ReShade.ini")) : "";
        string path = GetIni(text, "ADDON", "AddonPath") ?? ".";
        if (path.Contains(',') || Path.IsPathRooted(path)) throw new IOException("多目录或外置 AddonPath 请按官方说明手动集成。");
        SafePath(root, path);
        return path.TrimEnd('\\', '/') is "" or "." ? "." : path;
    }
    private static string ValidatePreset(string root)
    {
        string text = File.Exists(Path.Combine(root, "ReShade.ini")) ? File.ReadAllText(Path.Combine(root, "ReShade.ini")) : "";
        string preset = GetIni(text, "GENERAL", "PresetPath") ?? "ReShadePreset.ini";
        return SafePath(root, Path.IsPathRooted(preset) ? Path.GetRelativePath(root, preset) : preset);
    }
    private static void PreserveSkyCamera(string root, string oldAddonPath)
    {
        if (oldAddonPath == ".") return;
        string folder = SafePath(root, oldAddonPath);
        if (!Directory.Exists(folder)) return;
        foreach (string name in new[] { "SkyCamera.ReShade.addon64", "SkyCamera.ReShade.addon" }) {
            string source = Path.Combine(folder, name), target = Path.Combine(root, name);
            if (!File.Exists(source)) continue;
            if (File.Exists(target) && FileTransaction.Hash(target) != FileTransaction.Hash(source)) throw new IOException("根目录已有不同 SkyCamera Add-on，拒绝覆盖。");
            File.Copy(source, target, true);
        }
        string presets = Path.Combine(folder, "SkyCamera", "Presets");
        if (Directory.Exists(presets)) foreach (string file in Directory.EnumerateFiles(presets, "*.ini")) {
            string destination = SafePath(root, "SkyCamera/Presets/" + Path.GetFileName(file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.Copy(file, destination, true);
        }
    }
    private static void PreserveSilentConfiguration(string root)
    {
        string path = SafePath(root, "ReShade.ini"), text = File.ReadAllText(path);
        foreach (string key in new[] { "KeyOverlay", "KeyEffects", "KeyScreenshot" }) text = SetIni(text, "INPUT", key, "0,0,0,0");
        text = SetIni(text, "OVERLAY", "TutorialProgress", "4");
        text = SetIni(text, "OVERLAY", "ShowPresetTransitionMessage", "0");
        File.WriteAllText(path, text);
    }
    internal static string? GetIni(string text, string section, string key)
    {
        string active = "";
        foreach (string raw in text.Replace("\r", "").Split('\n')) {
            string line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) active = line[1..^1];
            else if (active.Equals(section, StringComparison.OrdinalIgnoreCase) && line.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)) return line[(key.Length + 1)..].Trim();
        }
        return null;
    }
    internal static string SetIni(string text, string section, string key, string value)
    {
        var lines = text.Replace("\r", "").Split('\n').ToList();
        int start = lines.FindIndex(l => l.Trim().Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase));
        if (start < 0) { lines.Add("[" + section + "]"); lines.Add(key + "=" + value); }
        else {
            int end = lines.FindIndex(start + 1, l => l.Trim().StartsWith('[')); if (end < 0) end = lines.Count;
            int item = lines.FindIndex(start + 1, end - start - 1, l => l.Trim().StartsWith(key + "=", StringComparison.OrdinalIgnoreCase));
            if (item < 0) lines.Insert(end, key + "=" + value); else lines[item] = key + "=" + value;
        }
        return string.Join("\r\n", lines);
    }
    private static void EnsureStopped(string exe)
    {
        foreach (var process in Process.GetProcessesByName("Sky")) {
            using (process) {
                string path;
                try { path = process.MainModule?.FileName ?? throw new IOException(); }
                catch { throw new IOException("检测到 sky.exe 正在运行或无法确认其目录。请正常退出游戏所有窗口后重试。"); }
                if (Path.GetFullPath(path).Equals(Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("请先正常退出此目录的全部游戏进程，再部署或卸载；不会强制结束游戏。");
            }
        }
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice info, uint flags);
    public static string[] GpuNames()
    {
        var result = new List<string>();
        for (uint i = 0; i < 64; i++) {
            var item = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevices(null, i, ref item, 0)) break;
            result.Add(item.Description);
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}

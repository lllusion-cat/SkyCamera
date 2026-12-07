using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;

namespace Sky.Camera.ReShade;

public sealed record ReShadeInstallProgress(string Message, bool CanCancel = true);
public sealed record ReShadeInstallResult(string Message, string BackupDirectory);
public sealed record ReShadeDownload(string Name, string Url, string Sha256);

/// <summary>由启用确认触发。后台下载官方固定版本，验证后调用官方安装器，不向运行中的游戏注入模块。</summary>
public sealed class ReShadeDependencyInstaller
{
    public const string RuntimeVersion = "6.8.0";
    private const string Runtime64Sha256 = "0CEE63F9C9F13F3AC909C5B4903F4DBB4B719A7AB3B4F13B0DEAF83C814B94F7";
    public static string DefaultCacheDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkySaki", "ReShade", RuntimeVersion);
    public static IReadOnlyList<ReShadeDownload> Downloads { get; } = Array.AsReadOnly(new[] {
        new ReShadeDownload("ReShade_Setup_6.8.0_Addon.exe", "https://reshade.me/downloads/ReShade_Setup_6.8.0_Addon.exe", "AFE4C8F13048306307983B8B3D41D5BF00A86820440B0E57DEA10950E1176445"),
        new ReShadeDownload("SweetFX.zip", "https://api.github.com/repos/CeeJayDK/SweetFX/zipball/93ddf39b357f5da534ed6d34ba4ec8cc7dcfa361", "C3E9627E7ABCDDE634250E43F049B645FE2924732D9AF978C1296A713DD00E5A"),
        new ReShadeDownload("qUINT.zip", "https://api.github.com/repos/martymcmodding/qUINT/zipball/98fed77b26669202027f575a6d8f590426c21ebd", "2C54AE372D261C0B942970684E28CBC9F7B65EF49AA6012805B15083A0FE3068"),
        new ReShadeDownload("reshade-shaders.zip", "https://api.github.com/repos/crosire/reshade-shaders/zipball/fd0022170615ce0d8162d219bff07232fa6dd84f", "71778045120EF05340503338ACA6FA173CEAC15530B61FC69EEB369DE8983A77")
    });
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromMinutes(3) };
    private static readonly SemaphoreSlim InstallGate = new(1, 1);
    private readonly HttpClient _http;
    private readonly string _cache;
    private static readonly HashSet<string> EffectFiles = new(StringComparer.OrdinalIgnoreCase) { "LumaSharpen.fx", "Tonemap.fx", "Curves.fx", "FilmGrain.fx", "qUINT_bloom.fx" };
    internal Func<string, string, IProgress<ReShadeInstallProgress>?, Task> RunInstaller { get; set; } = RunOfficialInstallerAsync;
    internal Func<string, bool> RuntimeInstalled { get; set; } = IsRuntimeInstalled;

    public ReShadeDependencyInstaller(HttpClient? http = null, string? cacheDirectory = null) { _http = http ?? SharedHttp; _cache = cacheDirectory ?? DefaultCacheDirectory; }

    public async Task<ReShadeInstallResult> InstallAsync(string gameExecutable, string payloadDirectory,
        IProgress<ReShadeInstallProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        gameExecutable = Path.GetFullPath(gameExecutable);
        string root = ReShadeDeployment.GameRoot(gameExecutable);
        await InstallGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try {
            Directory.CreateDirectory(_cache);
            // 文件锁可跨进程且不依赖释放线程；不使用跨 await 的线程所有权 Mutex。
            using var lease = new FileStream(Path.Combine(_cache, "install.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var files = await DownloadAsync(progress, cancellationToken).ConfigureAwait(false);
            string staging = Path.Combine(_cache, "stage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try {
                foreach (var download in Downloads.Skip(1)) ExtractEffects(files[download.Name], staging, download.Name);
                ValidateEffects(staging);
                foreach (string file in new[] { "SkyCamera.ReShade.addon64", "Presets/Clear.ini", "Presets/Dream.ini", "Presets/Cinema.ini" })
                    if (!File.Exists(Path.Combine(payloadDirectory, file))) throw new FileNotFoundException("程序发布包不完整，请重新解压后安装。", file);
                cancellationToken.ThrowIfCancellationRequested();
                string backup = Path.Combine(root, "SkyCamera-ReShade-Backup", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-install-" + Guid.NewGuid().ToString("N")[..8]);
                Directory.CreateDirectory(backup);
                string configPath = Path.Combine(root, "ReShade.ini");
                if (File.Exists(configPath)) File.Copy(configPath, Path.Combine(backup, "ReShade.ini"));
                if (!RuntimeInstalled(gameExecutable)) {
                    progress?.Report(new("正在安装官方 Vulkan 运行库；请完成可能出现的 Windows 管理员确认。此步骤完成前请稍候…", false));
                    // 安装开始后不强杀官方安装器；关闭程序也必须等待它写完系统层。
                    await RunInstaller(files[Downloads[0].Name], gameExecutable, progress).ConfigureAwait(false);
                    if (!RuntimeInstalled(gameExecutable)) throw new IOException("官方安装器已结束，但 Vulkan 层或游戏登记未通过复检。请查看 ReShade 安装日志后重试。");
                }
                progress?.Report(new("正在部署效果库、Add-on 和三个预设…", false));
                string destination = Path.Combine(root, "reshade-shaders", "SkyCamera");
                ReShadeDeployment.EnsureInside(root, destination);
                foreach (string source in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories)) {
                    string relative = Path.GetRelativePath(staging, source), target = Path.Combine(destination, relative);
                    ReShadeDeployment.EnsureInside(root, target);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    if (File.Exists(target)) {
                        string old = Path.Combine(backup, "effects", relative); Directory.CreateDirectory(Path.GetDirectoryName(old)!); File.Copy(target, old);
                    }
                    File.Copy(source, target, true);
                }
                var config = ReShadeDeployment.Ini.Load(configPath);
                AppendSearchPath(config, "EffectSearchPaths", @".\reshade-shaders\SkyCamera\Shaders\**");
                AppendSearchPath(config, "TextureSearchPaths", @".\reshade-shaders\SkyCamera\Textures\**");
                config.Save(configPath);
                ReShadeDeployment.DeployAddon(gameExecutable, payloadDirectory);
                var check = ReShadeDeployment.Inspect(gameExecutable);
                if (!RuntimeInstalled(gameExecutable) || check.Missing.Any(item => !item.Contains("Vulkan 运行库"))) throw new IOException("安装后依赖复检失败：" + check.Message);
                var result = new ReShadeInstallResult("依赖安装完成。请正常退出并重启游戏，再选择新进程启用 ReShade；绿色状态才表示游戏已实际应用。备份：" + backup, backup);
                File.WriteAllText(Path.Combine(destination, "installation.json"), JsonSerializer.Serialize(new {
                    Version = RuntimeVersion, GameExecutable = gameExecutable, InstalledAtUtc = DateTime.UtcNow, BackupDirectory = backup,
                    Downloads, RequiresGameRestart = true
                }, new JsonSerializerOptions { WriteIndented = true }));
                progress?.Report(new(result.Message, false));
                return result;
            } finally {
                // staging 始终在本安装器新建的缓存子目录内，无用户数据。
                ReShadeDeployment.EnsureInside(Path.GetFullPath(_cache), Path.GetFullPath(staging));
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
        } catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) {
            throw new OperationCanceledException("已取消 Windows 管理员确认，依赖尚未安装。", ex);
        } finally { InstallGate.Release(); }
    }

    public async Task<IReadOnlyDictionary<string, string>> DownloadAsync(IProgress<ReShadeInstallProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_cache);
        var files = new Dictionary<string, string>();
        foreach (var item in Downloads) {
            cancellationToken.ThrowIfCancellationRequested();
            string target = Path.Combine(_cache, item.Name);
            if (!File.Exists(target) || !HasExpectedHash(target, item.Sha256)) {
                string partial = target + "." + Guid.NewGuid().ToString("N") + ".partial";
                try {
                    using var downloadTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    downloadTimeout.CancelAfter(TimeSpan.FromMinutes(3));
                    var downloadToken = downloadTimeout.Token;
                    using var request = new HttpRequestMessage(HttpMethod.Get, item.Url);
                    request.Headers.UserAgent.ParseAdd("SkyCamera/0.8.12 ReShadeInstaller");
                    using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, downloadToken).ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();
                    if (response.Content.Headers.ContentLength > 64 * 1024 * 1024) throw new InvalidDataException("依赖下载文件过大，已停止安装。");
                    await using var input = await response.Content.ReadAsStreamAsync(downloadToken).ConfigureAwait(false);
                    await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true)) {
                        byte[] buffer = new byte[81920]; long total = 0; int count; long previous = -1;
                        while ((count = await input.ReadAsync(buffer, downloadToken).ConfigureAwait(false)) > 0) {
                            total += count;
                            if (total > 64 * 1024 * 1024) throw new InvalidDataException("依赖下载超过大小限制，已停止安装。");
                            await output.WriteAsync(buffer.AsMemory(0, count), downloadToken).ConfigureAwait(false);
                            long percent = response.Content.Headers.ContentLength is > 0 ? total * 100 / response.Content.Headers.ContentLength.Value : total / 1024;
                            if (percent != previous) { progress?.Report(new($"正在下载 {item.Name}：{(response.Content.Headers.ContentLength is > 0 ? percent + "%" : percent + " KB" )}")); previous = percent; }
                        }
                    }
                    if (!HasExpectedHash(partial, item.Sha256)) throw new InvalidDataException(item.Name + " 的 SHA-256 校验失败，已停止安装。请稍后重试；不会运行未验证的安装器。");
                    File.Move(partial, target, true);
                } catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested) {
                    throw new IOException(item.Name + " 下载超时，请检查网络后重试。", ex);
                } finally { if (File.Exists(partial)) File.Delete(partial); }
            }
            progress?.Report(new(item.Name + " 已通过 SHA-256 校验。")); files.Add(item.Name, target);
        }
        return files;
    }

    private static bool HasExpectedHash(string file, string expected) {
        using var stream = File.OpenRead(file); return Convert.ToHexString(SHA256.HashData(stream)).Equals(expected, StringComparison.OrdinalIgnoreCase);
    }
    internal static void ExtractEffects(string archive, string staging, string package)
    {
        using var zip = ZipFile.OpenRead(archive);
        long total = 0;
        foreach (var entry in zip.Entries) {
            string path = entry.FullName.Replace('\\', '/');
            if (path.Split('/').Any(part => part is ".." or ".") || path.StartsWith('/') || path.Contains(':')) throw new InvalidDataException("效果包包含非法路径。");
            int slash = path.IndexOf('/'); if (slash < 0 || entry.Name.Length == 0) continue;
            string relative = path[(slash + 1)..];
            bool shader = relative.StartsWith("Shaders/", StringComparison.OrdinalIgnoreCase) && (EffectFiles.Contains(entry.Name) || Path.GetExtension(entry.Name).Equals(".fxh", StringComparison.OrdinalIgnoreCase));
            bool texture = relative.StartsWith("Textures/", StringComparison.OrdinalIgnoreCase);
            bool license = entry.Name.StartsWith("LICENSE", StringComparison.OrdinalIgnoreCase) || entry.Name.Equals("README.md", StringComparison.OrdinalIgnoreCase);
            if (!shader && !texture && !license) continue;
            if ((total += entry.Length) > 64 * 1024 * 1024) throw new InvalidDataException("效果包解压超过大小限制。");
            string target = Path.Combine(staging, license ? Path.Combine("Licenses", Path.GetFileNameWithoutExtension(package), entry.Name) : relative);
            ReShadeDeployment.EnsureInside(staging, target); Directory.CreateDirectory(Path.GetDirectoryName(target)!); entry.ExtractToFile(target, true);
        }
    }
    private static void ValidateEffects(string staging) {
        var names = Directory.GetFiles(staging, "*", SearchOption.AllDirectories).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string file in EffectFiles.Concat(new[] { "ReShade.fxh", "ReShadeUI.fxh", "qUINT_common.fxh" }))
            if (!names.Contains(file)) throw new InvalidDataException("效果包不完整，缺少：" + file);
    }
    private static void AppendSearchPath(ReShadeDeployment.Ini config, string key, string path) {
        string old = config.Get("GENERAL", key) ?? "";
        if (!old.Split(',', StringSplitOptions.TrimEntries).Contains(path, StringComparer.OrdinalIgnoreCase)) config.Set("GENERAL", key, string.IsNullOrWhiteSpace(old) ? path : old + "," + path);
    }
    private static async Task RunOfficialInstallerAsync(string installer, string game, IProgress<ReShadeInstallProgress>? progress)
    {
        bool admin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        var info = new ProcessStartInfo(installer) { UseShellExecute = !admin, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(installer)!, WindowStyle = ProcessWindowStyle.Hidden };
        if (!admin) info.Verb = "runas";
        info.ArgumentList.Add(game); info.ArgumentList.Add("--headless"); info.ArgumentList.Add("--api"); info.ArgumentList.Add("vulkan");
        if (File.Exists(Path.Combine(Path.GetDirectoryName(game)!, "ReShade.ini"))) { info.ArgumentList.Add("--state"); info.ArgumentList.Add("update"); }
        if (admin) { info.RedirectStandardOutput = true; info.RedirectStandardError = true; }
        using var process = Process.Start(info) ?? throw new IOException("无法启动官方 ReShade 安装器。");
        Task<string> stdout = admin ? process.StandardOutput.ReadToEndAsync() : Task.FromResult("");
        Task<string> stderr = admin ? process.StandardError.ReadToEndAsync() : Task.FromResult("");
        await process.WaitForExitAsync().ConfigureAwait(false);
        string log = await stdout.ConfigureAwait(false) + await stderr.ConfigureAwait(false);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(installer)!, "official-setup.log"), log);
        if (process.ExitCode != 0) throw new IOException("官方 ReShade 安装失败（" + process.ExitCode + "）：" + log + "。可重试安装，日志位于 " + Path.GetDirectoryName(installer));
    }

    public static bool IsRuntimeInstalled(string gameExecutable)
    {
        gameExecutable = Path.GetFullPath(gameExecutable);
        // Vulkan 层是共享运行库。磁盘有 DLL 不足以认定已安装，还要确认层注册及当前游戏在 Apps 列表中。
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser }) {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(@"SOFTWARE\Khronos\Vulkan\ImplicitLayers");
            if (key == null) continue;
            foreach (string manifest in key.GetValueNames()) {
                if (!Path.GetFileName(manifest).Equals("ReShade64.json", StringComparison.OrdinalIgnoreCase) || key.GetValue(manifest) is not int enabled || enabled != 0 || !File.Exists(manifest)) continue;
                try {
                    using var json = JsonDocument.Parse(File.ReadAllText(manifest));
                    string library = json.RootElement.GetProperty("layer").GetProperty("library_path").GetString()!;
                    string dll = Path.GetFullPath(Path.IsPathRooted(library) ? library : Path.Combine(Path.GetDirectoryName(manifest)!, library));
                    if (!File.Exists(dll) || !HasExpectedHash(dll, Runtime64Sha256)) continue;
                    var apps = ReShadeDeployment.Ini.Load(Path.Combine(Path.GetDirectoryName(manifest)!, "ReShadeApps.ini"));
                    if ((apps.Get("", "Apps") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Any(path => Path.GetFullPath(path).Equals(gameExecutable, StringComparison.OrdinalIgnoreCase))) return true;
                } catch (Exception ex) when (ex is IOException or JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException) { }
            }
        }
        return false;
    }
}

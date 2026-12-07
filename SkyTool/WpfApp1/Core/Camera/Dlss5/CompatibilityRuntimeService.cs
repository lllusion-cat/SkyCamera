using System.IO.Compression;
using System.Text.Json;

namespace Sky.Camera.Dlss5;

public sealed record CompatibilityRuntimeResult(string Path, string Sha256, string Source, string LogPath);

/// <summary>社区运行库获取独立于游戏部署。只提取 DLL，不执行社区安装器或代理模块。</summary>
public sealed class CompatibilityRuntimeService
{
    public const string SourcePage = "https://github.com/ShyVortex/dlss-unlocked/releases/tag/NR-v0.10.6";
    public const string Release = "DLSS Unlocked NR-v0.10.6（ShyVortex / 社区）";
    public const string AssetUrl = "https://github.com/ShyVortex/dlss-unlocked/releases/download/NR-v0.10.6/dlss-unlocked-standalone-NR-v0.10.6.zip";
    internal const string AssetHash = "A27B18939C27AEB4FAA592A268CB904151DDDE18CD31F35FB707AE60509AB45A";
    public const long DownloadBytes = 745343965;
    internal const long SliceOffset = 6577478, SliceBytes = 192378673, RuntimeBytes = 276162560;
    internal const string SliceHash = "3279A2A1F859D025078A65FC51EB663706EFC65F5EF1514DA6C1CAEF0FC9414A";
    internal const string RuntimeHash = "CDFA6C1EC784867182164C7836F324F087B5C9F374D0C9FE46F54999FEABF3ED";
    public const string Notice = "社区来源，非 NVIDIA 或 Feeder 官方运行库。作者宣称适配 RTX 20 / 30 / 40，但其集成主要面向 DX12；本程序尚未验证该 DLL 在光遇 Vulkan + Feeder 中的兼容性及画面效果。优先只下载运行库压缩数据，约 183 MiB（减少约 74%），分别校验压缩数据与 DLL 的固定 SHA-256；服务器不支持时回退约 711 MiB 整包并校验。只提取 nvngx_dlssnr.dll，不运行集成包中的安装器或部署其代理 DLL。格式、摘要校验不证明代码安全性或渲染兼容性。下载后需另行确认游戏部署。";
    private readonly string _cache;
    internal string RuntimeDigest = RuntimeHash;
    internal Func<string, string, string, long, long?, IProgress<DeploymentProgress>?, CancellationToken, Task> Download =
        new VerifiedAssetDownloader().DownloadAsync;
    internal Func<string, string, string, long, long, long, IProgress<DeploymentProgress>?, CancellationToken, Task<bool>> DownloadSlice =
        new VerifiedAssetDownloader().DownloadSliceAsync;
    public CompatibilityRuntimeService(string? cache = null) => _cache = cache ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkySaki", "SkyCamera", "DLSS5", "community");

    public async Task<CompatibilityRuntimeResult> AcquireAsync(IProgress<DeploymentProgress>? progress = null, CancellationToken token = default)
    {
        var cached = await FindCachedAsync(token).ConfigureAwait(false);
        if (cached != null) {
            progress?.Report(new("缓存摘要复检通过，已复用兼容运行库。", false, "已就绪", LogPath: cached.LogPath));
            return cached;
        }
        string directory = Path.Combine(_cache, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string zip = Path.Combine(directory, "dlss-unlocked-standalone-NR-v0.10.6.zip");
        string slice = Path.Combine(directory, "runtime.deflate");
        string log = Path.Combine(directory, "download.log");
        await File.WriteAllTextAsync(log, $"UTC: {DateTime.UtcNow:O}\nSource: {SourcePage}\nAsset: {AssetUrl}\nSHA-256: {AssetHash}\nSlice: {SliceOffset}+{SliceBytes}\nSlice SHA-256: {SliceHash}\nDLL SHA-256: {RuntimeHash}\n{Notice}\n", token).ConfigureAwait(false);
        // 用包装进度携带固定日志路径，UI 不在下载时打开被写入的日志。
        var forwarded = new InlineProgress(p => progress?.Report(p with { LogPath = log }));
        try {
            forwarded.Report(new("正在连接社区发布资产…", true, "连接"));
            bool sliced = await DownloadSlice(AssetUrl, slice, SliceHash, SliceBytes, SliceOffset, DownloadBytes, forwarded, token).ConfigureAwait(false);
            if (!sliced) await Download(AssetUrl, zip, AssetHash, DownloadBytes, DownloadBytes, forwarded, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            forwarded.Report(new("校验通过，正在提取神经运行库…", true, "提取"));
            string dll = sliced ? await ExtractSliceAsync(slice, directory, token).ConfigureAwait(false) : await ExtractAsync(zip, directory, token).ConfigureAwait(false);
            string hash = DeploymentService.ValidateNeuralRuntime(dll);
            if (!hash.Equals(RuntimeDigest, StringComparison.OrdinalIgnoreCase)) throw new IOException("神经运行库固定摘要不匹配，拒绝使用。");
            var result = new CompatibilityRuntimeResult(dll, hash, Release, log);
            await File.WriteAllTextAsync(Path.Combine(directory, "source.json"), JsonSerializer.Serialize(result), token).ConfigureAwait(false);
            await File.AppendAllTextAsync(log, "Extracted DLL SHA-256: " + hash + "\nCompleted; GPU compatibility is unverified.\n", token).ConfigureAwait(false);
            forwarded.Report(new("兼容运行库已下载并选用；游戏文件尚未修改。", false, "已就绪"));
            return result;
        } catch (Exception ex) {
            // 保留日志，删除半成品；取消或失败不能把路径交给部署程序。
            string dll = Path.Combine(directory, "nvngx_dlssnr.dll");
            if (File.Exists(dll)) File.Delete(dll);
            await File.AppendAllTextAsync(log, ex.ToString()).ConfigureAwait(false);
            var failure = new IOException((ex is OperationCanceledException ? "兼容运行库下载已取消。" : "兼容运行库获取失败：" + ex.Message) + "\n日志：" + log, ex);
            failure.Data["LogPath"] = log;
            throw failure;
        } finally { if (File.Exists(zip)) File.Delete(zip); if (File.Exists(slice)) File.Delete(slice); }
    }

    private async Task<CompatibilityRuntimeResult?> FindCachedAsync(CancellationToken token)
    {
        if (!Directory.Exists(_cache)) return null;
        foreach (string directory in Directory.EnumerateDirectories(_cache).Take(128)) {
            token.ThrowIfCancellationRequested();
            try {
                string metadata = Path.Combine(directory, "source.json"), dll = Path.Combine(directory, "nvngx_dlssnr.dll");
                if (!File.Exists(metadata) || new FileInfo(metadata).Length > 16384 || !File.Exists(dll)) continue;
                var result = JsonSerializer.Deserialize<CompatibilityRuntimeResult>(await File.ReadAllTextAsync(metadata, token).ConfigureAwait(false));
                if (result?.Source == Release && Path.GetFullPath(result.Path).Equals(Path.GetFullPath(dll), StringComparison.OrdinalIgnoreCase) &&
                    result.Sha256.Equals(RuntimeDigest, StringComparison.OrdinalIgnoreCase) &&
                    DeploymentService.ValidateNeuralRuntime(dll).Equals(RuntimeDigest, StringComparison.OrdinalIgnoreCase)) return result;
            } catch (Exception ex) when (ex is IOException or JsonException or ArgumentException or UnauthorizedAccessException) { }
        }
        return null;
    }

    internal static async Task<string> ExtractSliceAsync(string slice, string directory, CancellationToken token)
    {
        if (new FileInfo(slice).Length != SliceBytes || !FileTransaction.Hash(slice).Equals(SliceHash, StringComparison.OrdinalIgnoreCase))
            throw new IOException("运行库压缩数据摘要不匹配。");
        string target = Path.Combine(directory, "nvngx_dlssnr.dll");
        await using (var input = File.OpenRead(slice))
        await using (var compressed = new DeflateStream(input, CompressionMode.Decompress))
        await using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true)) {
            byte[] buffer = new byte[131072]; int count; long written = 0;
            while ((count = await compressed.ReadAsync(buffer, token).ConfigureAwait(false)) > 0) {
                written += count;
                if (written > RuntimeBytes) throw new IOException("运行库解压超出固定长度。");
                await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            }
            if (written != RuntimeBytes) throw new IOException("运行库解压长度不匹配。");
        }
        if (!DeploymentService.ValidateNeuralRuntime(target).Equals(RuntimeHash, StringComparison.OrdinalIgnoreCase)) throw new IOException("运行库固定 SHA-256 不匹配。");
        return target;
    }

    public async Task<CompatibilityRuntimeResult> ImportAsync(string path, IProgress<DeploymentProgress>? progress = null, CancellationToken token = default)
    {
        string directory = Path.Combine(_cache, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        string log = Path.Combine(directory, "download.log"), dll = Path.Combine(directory, "nvngx_dlssnr.dll");
        await File.WriteAllTextAsync(log, $"UTC: {DateTime.UtcNow:O}\nUser import: {Path.GetFullPath(path)}\nNo installer executed; compatibility unverified.\n", token).ConfigureAwait(false);
        try {
            progress?.Report(new("正在导入本地运行库…", true, "导入", LogPath: log));
            if (Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                await ExtractAsync(path, directory, token, allowNested: true).ConfigureAwait(false);
            else {
                DeploymentService.ValidateNeuralRuntime(path);
                await using var source = File.OpenRead(path);
                await using var target = new FileStream(dll, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true);
                await source.CopyToAsync(target, token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            var result = new CompatibilityRuntimeResult(dll, DeploymentService.ValidateNeuralRuntime(dll), "用户导入（Swapper / 兼容运行库，未验证来源）", log);
            await File.WriteAllTextAsync(Path.Combine(directory, "source.json"), JsonSerializer.Serialize(result), token).ConfigureAwait(false);
            await File.AppendAllTextAsync(log, "DLL SHA-256: " + result.Sha256 + "\n", token).ConfigureAwait(false);
            return result;
        } catch (Exception ex) {
            if (File.Exists(dll)) File.Delete(dll);
            await File.AppendAllTextAsync(log, ex.ToString()).ConfigureAwait(false);
            var failure = new IOException("运行库导入失败：" + ex.Message + "\n日志：" + log, ex); failure.Data["LogPath"] = log; throw failure;
        }
    }

    internal static async Task<string> ExtractAsync(string zip, string directory, CancellationToken token, bool allowNested = false)
    {
        using var archive = ZipFile.OpenRead(zip);
        var entries = archive.Entries.Where(e => (allowNested ? e.FullName.Replace('\\', '/').Split('/').Last() : e.FullName.Replace('\\', '/'))
            .Equals("nvngx_dlssnr.dll", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (entries.Length != 1) throw new IOException("压缩包必须包含唯一的 nvngx_dlssnr.dll；多个版本请解压后手动选择所需 DLL。");
        var entry = entries[0];
        const long limit = 384L * 1024 * 1024;
        if (entry.Length < 128 || entry.Length > limit) throw new IOException("压缩包内神经运行库大小异常。");
        string target = Path.Combine(directory, "nvngx_dlssnr.dll");
        await using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
        await using (var input = entry.Open()) {
            byte[] buffer = new byte[131072]; int count; long written = 0;
            while ((count = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0) {
                written += count;
                if (written > entry.Length || written > limit) throw new IOException("解压大小超过声明值。");
                await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            }
            if (written != entry.Length) throw new IOException("运行库解压不完整。");
        }
        // 从不按条目路径解压整个包，因此 ../、代理 DLL 和安装脚本均不会落盘。
        DeploymentService.ValidateNeuralRuntime(target);
        return target;
    }
}

internal sealed class InlineProgress(Action<DeploymentProgress> report) : IProgress<DeploymentProgress>
{
    public void Report(DeploymentProgress value) => report(value);
}

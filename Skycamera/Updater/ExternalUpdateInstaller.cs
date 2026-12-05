using System.Diagnostics;
using System.IO.Compression;
using SkyCamera.Update;
namespace SkyCamera.Updater;

public interface IPackageVerifier { ReleaseManifest Verify(string folder); }
public interface ICandidateHealthCheck { Task CheckAsync(string folder, string root, string transactionId, CancellationToken cancellation); }
public interface IExternalUpdateInstaller { Task<string> InstallAsync(string package, string root, CancellationToken cancellation = default); }
public sealed class PackageVerifier : IPackageVerifier { public ReleaseManifest Verify(string folder) => ReleaseVerifier.Verify(folder); }
public sealed class CandidateHealthCheck : ICandidateHealthCheck
{
    public async Task CheckAsync(string folder, string root, string transactionId, CancellationToken cancellation)
    {
        var info = new ProcessStartInfo(Path.Combine(folder, "SkyCamera.HealthCheck.exe")) { UseShellExecute = false, WorkingDirectory = folder };
        info.ArgumentList.Add("--update-health"); info.ArgumentList.Add(root); info.ArgumentList.Add(transactionId);
        using var process = Process.Start(info) ?? throw new IOException("无法启动候选版本。");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation); timeout.CancelAfter(TimeSpan.FromSeconds(40));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { throw new IOException("候选版本健康检查超时；旧版仍保持激活，请关闭候选版本后重试。"); }
        string health = SafePath.Under(root, ".updates/" + transactionId + "/health.json");
        if (process.ExitCode != 0 || !File.Exists(health) || UpdateJson.Read<string>(health) != transactionId)
            throw new InvalidDataException("候选版本未完成无注入启动检查。");
    }
}
public sealed class ExternalUpdateInstaller(IPackageVerifier verifier, ICandidateHealthCheck healthCheck, Action<string>? progress = null) : IExternalUpdateInstaller
{
    public async Task<string> InstallAsync(string package, string root, CancellationToken cancellation = default)
        => await InstallCoreAsync(root, (staging, token) => Extract(package, staging, token), null, cancellation);

    public async Task<string> InstallPreparedAsync(string preparedPath, string root, CancellationToken cancellation = default)
    {
        root = Path.GetFullPath(root);
        string relative = Path.GetRelativePath(root, Path.GetFullPath(preparedPath)).Replace('\\', '/');
        if (!relative.StartsWith(".updates/downloads/", StringComparison.Ordinal) || !relative.EndsWith("/prepared.json", StringComparison.Ordinal))
            throw new InvalidDataException("增量任务必须位于本安装的下载暂存目录。");
        preparedPath = SafePath.Under(root, relative);
        var prepared = UpdateJson.Read<PreparedIncrementalUpdate>(preparedPath); prepared.Validate();
        string downloaded = Path.GetDirectoryName(preparedPath)!;
        string original = SafePath.Under(root, "releases/" + prepared.BaseReleaseId);
        return await InstallCoreAsync(root, (staging, token) =>
        {
            var supplied = prepared.DownloadedFiles.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in prepared.Release.Files)
            {
                token.ThrowIfCancellationRequested();
                string source = supplied.Contains(file.Path) ? SafePath.Under(downloaded, "payload/" + file.Path) : SafePath.Under(original, file.Path);
                string destination = SafePath.Under(staging, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                // Copy only target files. Removed files never enter the newly activated graph.
                File.Copy(source, destination, false);
            }
            UpdateJson.WriteAtomic(Path.Combine(staging, "release.json"), prepared.Release);
        }, prepared.BaseReleaseId, cancellation);
    }

    private async Task<string> InstallCoreAsync(string root, Action<string, CancellationToken> stage, string? expectedBase, CancellationToken cancellation)
    {
        root = Path.GetFullPath(root); Directory.CreateDirectory(root);
        string transactionId = Guid.NewGuid().ToString("N");
        string transaction = SafePath.Under(root, ".updates/" + transactionId);
        string staging = Path.Combine(transaction, "candidate"); Directory.CreateDirectory(staging);
        string journal = Path.Combine(transaction, "journal.json");
        ActiveRelease? previous = null; ReleaseManifest? manifest = null;
        FileStream? gate = null;
        bool committed = false;
        try
        {
            progress?.Invoke(expectedBase is null ? "正在展开并校验完整更新包…" : "正在组装并校验增量更新…");
            stage(staging, cancellation);
            manifest = verifier.Verify(staging);
            gate = InstallationGate.Enter(root, TimeSpan.FromSeconds(15));
            string active = SafePath.Under(root, "active.json");
            if (File.Exists(active)) previous = UpdateJson.Read<ActiveRelease>(active);
            if (expectedBase is not null && previous?.ReleaseId != expectedBase)
                throw new IOException("下载后基础版本已改变，请重新检查更新；不会关闭主程序。");
            if (previous is not null && System.Version.Parse(manifest.Version) < System.Version.Parse(previous.Version))
                throw new InvalidDataException("不支持降级安装；请使用相同或更新版本的整包。");
            UpdateJson.WriteAtomic(journal, new UpdateJournal(transactionId, "Staged", previous?.ReleaseId, manifest.ReleaseId));
            progress?.Invoke("正在等待各账号恢复相机控制并退出…");
            await ReleaseHosts(root, transactionId, cancellation);
            cancellation.ThrowIfCancellationRequested();
            string destination = SafePath.Under(root, "releases/" + manifest.ReleaseId);
            if (Directory.Exists(destination)) throw new IOException("该发布目录已存在；不会覆盖已发布文件。");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!); Directory.Move(staging, destination);
            UpdateJson.WriteAtomic(journal, new UpdateJournal(transactionId, "Checking", previous?.ReleaseId, manifest.ReleaseId));
            progress?.Invoke("正在检查新版启动、WPF 资源与模块依赖，不连接游戏…");
            await healthCheck.CheckAsync(destination, root, transactionId, cancellation);
            // Recheck the complete immutable graph after health loading, before activation.
            verifier.Verify(destination); cancellation.ThrowIfCancellationRequested();
            UpdateJson.WriteAtomic(journal, new UpdateJournal(transactionId, "Committing", previous?.ReleaseId, manifest.ReleaseId));
            UpdateJson.WriteAtomic(active, new ActiveRelease(1, manifest.ReleaseId, manifest.Version));
            committed = true;
            UpdateJson.WriteAtomic(journal, new UpdateJournal(transactionId, "Completed", previous?.ReleaseId, manifest.ReleaseId));
            try { ReleaseRetention.Prune(root, 3); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            { progress?.Invoke("更新已完成；历史版本暂未清理：" + ex.Message); }
            progress?.Invoke("安装完成，已切换到 " + manifest.Version + "。用户配置保持原路径。");
            return destination;
        }
        catch (Exception ex)
        {
            // No DLL or EXE in a published release is ever replaced or deleted.
            if (manifest is not null)
            {
                string active = SafePath.Under(root, "active.json");
                if (committed && File.Exists(active) && UpdateJson.Read<ActiveRelease>(active).ReleaseId == manifest.ReleaseId)
                {
                    if (previous is not null) UpdateJson.WriteAtomic(active, previous);
                    else File.Delete(active);
                }
                UpdateJson.WriteAtomic(journal, new UpdateJournal(transactionId, "Failed", previous?.ReleaseId, manifest.ReleaseId, ex.ToString()));
            }
            throw;
        }
        finally
        {
            gate?.Dispose();
            // Remove only this transaction's graceful-close requests. Hosts that failed restoration stay alive.
            string requests = SafePath.Under(root, ".updates/requests");
            if (Directory.Exists(requests)) foreach (string request in Directory.EnumerateFiles(requests, "*.json"))
                try { if (UpdateJson.Read<ShutdownRequest>(request).TransactionId == transactionId) File.Delete(request); } catch (IOException) { }
        }
    }
    public static void Extract(string package, string destination, CancellationToken cancellation)
    {
        using var archive = ZipFile.OpenRead(package);
        if (archive.Entries.Count is < 1 or > 8000) throw new InvalidDataException("压缩包文件数量超出限制。");
        long total = 0; var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            cancellation.ThrowIfCancellationRequested();
            string name = entry.FullName;
            if (name.EndsWith('/')) { SafePath.Under(destination, name.TrimEnd('/')); continue; }
            string file = SafePath.Under(destination, name);
            if (!names.Add(name) || ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 || entry.Length > 1024L * 1024 * 1024)
                throw new InvalidDataException("压缩包存在重复文件、链接或超大文件。");
            total = checked(total + entry.Length); if (total > 3L * 1024 * 1024 * 1024) throw new InvalidDataException("压缩包展开体积超出限制。");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var input = entry.Open(); using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
            byte[] buffer = new byte[81920]; long written = 0; int count;
            while ((count = input.Read(buffer)) != 0)
            { cancellation.ThrowIfCancellationRequested(); written += count; if (written > entry.Length) throw new InvalidDataException("解压大小与目录不符。"); output.Write(buffer, 0, count); }
            if (written != entry.Length) throw new InvalidDataException("压缩包内容不完整。");
        }
    }
    private static async Task ReleaseHosts(string root, string transactionId, CancellationToken cancellation)
    {
        string running = SafePath.Under(root, ".updates/running");
        var instances = Directory.Exists(running) ? Directory.EnumerateFiles(running, "*.json").Select(UpdateJson.Read<RunningInstance>).Where(InstallationGate.IsAlive).ToArray() : [];
        var known = instances.Select(i => (i.ProcessId, i.CreatedUtcTicks)).ToHashSet();
        // Directly started hosts without a registration must not be silently ignored.
        foreach (var process in Process.GetProcessesByName("SkyCamera"))
        {
            using (process)
            {
                if (process.HasExited) continue;
                string? image = ProcessImagePath.Read(process.Id);
                if (image is null || !image.StartsWith(Path.Combine(root, "releases") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                if (!known.Contains((process.Id, process.StartTime.ToUniversalTime().Ticks)))
                    throw new IOException("存在未注册的 SkyCamera 实例，请正常关闭后重试：" + process.Id);
            }
        }
        foreach (var instance in instances)
            UpdateJson.WriteAtomic(SafePath.Under(root, ".updates/requests/" + instance.SessionId + ".json"), new ShutdownRequest(transactionId));
        var clock = Stopwatch.StartNew();
        while (instances.Any(InstallationGate.IsAlive))
        {
            cancellation.ThrowIfCancellationRequested();
            if (clock.Elapsed > TimeSpan.FromSeconds(90)) throw new IOException("旧程序尚未安全退出；可能正在恢复相机。未切换版本，请处理原窗口提示后重试。");
            await Task.Delay(150, cancellation);
        }
        foreach (var instance in instances)
        {
            string path = SafePath.Under(root, ".updates/receipts/" + instance.SessionId + ".json");
            if (!File.Exists(path)) throw new IOException("旧程序未提供资源释放凭据，已取消更新。");
            var receipt = UpdateJson.Read<ReleaseReceipt>(path);
            if (!receipt.Released || receipt.TransactionId != transactionId || receipt.Instance != instance) throw new IOException("旧程序的释放凭据不匹配，已取消更新。");
        }
    }
}

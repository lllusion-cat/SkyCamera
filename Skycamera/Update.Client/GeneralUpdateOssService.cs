using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using GeneralUpdate.Core.Download.Executors;
using GeneralUpdate.Core.Download.Models;
using GeneralUpdate.Core.Download.Sources;
using SkyCamera.Update;
namespace SkyCamera.Update.Client;

public sealed record OnlineUpdatePlan(ActiveRelease Local, OssReleaseMetadata Target, RemoteFile[] Changed, string[] Removed)
{
    public long DownloadBytes => Changed.Sum(f => f.Length);
    public string? PreferredProxyPrefix { get; init; }
}
public sealed record UpdateProgress(string Message, int CompletedFiles = 0, int TotalFiles = 0);
public interface IUpdateCheckService
{
    Task<OnlineUpdatePlan?> CheckAsync(string root, UpdateSourceOptions options, CancellationToken cancellation = default);
    Task<string> DownloadAsync(string root, OnlineUpdatePlan plan, UpdateSourceOptions options,
        IProgress<UpdateProgress>? progress = null, CancellationToken cancellation = default);
}

// Only source discovery and file transfer run in the host. Installation belongs to Updater.
public sealed class GeneralUpdateOssService(HttpClient http) : IUpdateCheckService
{
    public async Task<OnlineUpdatePlan?> CheckAsync(string root, UpdateSourceOptions options, CancellationToken cancellation = default)
    {
        options.Validate();
        var local = UpdateJson.Read<ActiveRelease>(SafePath.Under(root, "active.json"));
        string localFolder = SafePath.Under(root, "releases/" + local.ReleaseId);
        var localManifest = UpdateJson.Read<ReleaseManifest>(SafePath.Under(localFolder, "release.json")); localManifest.Validate();
        if (localManifest.ReleaseId != local.ReleaseId || localManifest.Version != local.Version) throw new InvalidDataException("本地激活版本与文件清单不符。");
        var routes = await UpdateRouteSelector.MeasureAsync(options, options.ManifestUrl,
            TimeSpan.FromSeconds(options.ManifestTimeoutSeconds), async (url, token) =>
        {
                using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > 8 * 1024 * 1024) throw new InvalidDataException("版本清单过大。");
                await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                using var bytes = new MemoryStream(); byte[] buffer = new byte[16384]; int read;
                while ((read = await stream.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
                {
                    if (bytes.Length + read > 8 * 1024 * 1024) throw new InvalidDataException("版本清单过大。");
                    bytes.Write(buffer, 0, read);
                }
                byte[] json = bytes.ToArray();
                // GeneralUpdate consumes its native OSS records from exactly the bytes checked below.
                using var replay = new HttpClient(new ManifestReplay(json));
                var source = await new OssDownloadSource(replay, options.ManifestUrl).ListAsync(token).ConfigureAwait(false);
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() > 100)
                    throw new InvalidDataException("version.json 必须是 GeneralUpdate OSS 版本记录数组。");
                var releases = new List<(OssReleaseMetadata Meta, DateTime PubTime)>();
                foreach (var record in document.RootElement.EnumerateArray())
                {
                    var meta = record.GetProperty("SkyCamera").Deserialize<OssReleaseMetadata>(UpdateJson.Options)
                        ?? throw new InvalidDataException("清单缺少 SkyCamera 文件索引。");
                    meta.Validate();
                    string version = record.GetProperty("Version").GetString()!;
                    string assetUrl = record.GetProperty("Url").GetString()!;
                    string hash = record.GetProperty("Hash").GetString()!;
                    GitHubReleaseUrl.ValidateAsset(assetUrl);
                    if (meta.Version != version || hash is null || hash.Length != 64 || !hash.All(Uri.IsHexDigit)
                        || !source.Assets.Any(a => a.Version == version && a.Url == assetUrl && a.SHA256 == hash))
                        throw new InvalidDataException("OSS 版本与应用文件索引不一致。");
                    releases.Add((meta, record.GetProperty("PubTime").GetDateTime()));
                }
                return releases.OrderByDescending(r => ProductVersion(r.Meta.Version)).ThenByDescending(r => r.PubTime).FirstOrDefault();
        }, cancellation).ConfigureAwait(false);
        // A fast stale proxy must not hide a newer valid release on another route.
        var best = routes.Where(r => r.Error is null && r.Value.Meta is not null)
            .OrderByDescending(r => ProductVersion(r.Value.Meta.Version)).ThenByDescending(r => r.Value.PubTime)
            .ThenBy(r => r.Seconds).FirstOrDefault();
        if (best is null)
        {
            if (routes.Any(r => r.Error is not null))
                throw new IOException("所有更新来源均失败，请稍后重试。", new AggregateException(routes.Where(r => r.Error is not null).Select(r => r.Error!)));
            return null;
        }
        var target = best.Value.Meta;
        string successfulPrefix = best.Prefix;
        // Build identities isolate installations; only a higher product version offers an update.
        if (ProductVersion(target.Version) <= ProductVersion(local.Version) || target.ReleaseId == local.ReleaseId) return null;
        var changed = new List<RemoteFile>();
        foreach (var file in target.Files)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!await MatchesAsync(SafePath.Under(localFolder, file.Path), file.Length, file.Sha256, cancellation).ConfigureAwait(false)) changed.Add(file);
        }
        var keep = target.Files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new(local, target, changed.ToArray(), localManifest.Files.Where(f => !keep.Contains(f.Path)).Select(f => f.Path).ToArray()) { PreferredProxyPrefix = successfulPrefix };
    }

    private static Version ProductVersion(string value)
    {
        var version = Version.Parse(value);
        // Historical three-part releases are equivalent to an explicit trailing zero.
        return new Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
    }

    public async Task<string> DownloadAsync(string root, OnlineUpdatePlan plan, UpdateSourceOptions options,
        IProgress<UpdateProgress>? progress = null, CancellationToken cancellation = default)
    {
        options.Validate(); plan.Target.Validate();
        if (UpdateJson.Read<ActiveRelease>(SafePath.Under(root, "active.json")) != plan.Local) throw new IOException("本地版本已改变，请重新检查更新。");
        string transaction = SafePath.Under(root, ".updates/downloads/" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(transaction);
        try
        {
            int completed = 0; string? preferredPrefix = null;
            string[] rankedPrefixes = [];
            if (plan.Changed.Length != 0)
            {
                progress?.Report(new("正在比较下载速度并选择最佳线路…", 0, plan.Changed.Length));
                rankedPrefixes = await UpdateRouteSelector.RankDownloadsAsync(http, options,
                    plan.Changed.MaxBy(f => f.Length)!, cancellation).ConfigureAwait(false);
            }
            foreach (var file in plan.Changed)
            {
                string destination = SafePath.Under(transaction, "payload/" + file.Path);
                string partial = SafePath.Under(transaction, "incoming-" + Guid.NewGuid().ToString("N") + ".part");
                var failures = new List<string>(); bool downloaded = false;
                foreach (string url in rankedPrefixes.OrderBy(p => p == preferredPrefix ? 0 : 1).Select(p => p + file.Url))
                {
                    cancellation.ThrowIfCancellationRequested();
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                    timeout.CancelAfter(TimeSpan.FromSeconds(options.FileTimeoutSeconds));
                    try
                    {
                        progress?.Report(new("正在下载 " + file.Path, completed, plan.Changed.Length));
                        var asset = new DownloadAsset(file.Path, url, file.Length, file.Sha256, plan.Target.Version);
                        using var bounded = new HttpClient(new BoundedDownloadHandler(http, file.Length)) { Timeout = Timeout.InfiniteTimeSpan };
                        var result = await new OssDownloadExecutor(bounded).ExecuteAsync(asset, partial, token: timeout.Token).ConfigureAwait(false);
                        if (!result.Success) throw new IOException(result.ErrorMessage ?? "OSS 文件下载失败。");
                        if (!await MatchesAsync(partial, file.Length, file.Sha256, timeout.Token).ConfigureAwait(false)) throw new InvalidDataException("文件长度或 SHA-256 不符。");
                        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                        File.Move(partial, destination, true); downloaded = true;
                        preferredPrefix = url[..^file.Url.Length]; break;
                    }
                    catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException)
                    { if (cancellation.IsCancellationRequested) throw; failures.Add(new Uri(url).Host + ": " + ex.Message); }
                    finally { if (File.Exists(partial)) File.Delete(partial); }
                }
                if (!downloaded) throw new IOException(file.Path + " 下载失败，请稍后重试。", new IOException(string.Join("；", failures)));
                progress?.Report(new("已校验 " + file.Path, ++completed, plan.Changed.Length));
            }
            cancellation.ThrowIfCancellationRequested();
            var prepared = new PreparedIncrementalUpdate(1, plan.Local.ReleaseId, plan.Target.Manifest, plan.Changed.Select(f => f.Path).ToArray());
            prepared.Validate();
            string path = Path.Combine(transaction, "prepared.json"); UpdateJson.WriteAtomic(path, prepared);
            return path;
        }
        catch { Directory.Delete(transaction, true); throw; }
    }
    public static async Task<bool> MatchesAsync(string path, long length, string hash, CancellationToken cancellation)
    {
        if (!File.Exists(path)) return false;
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        return stream.Length == length && Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellation).ConfigureAwait(false)).Equals(hash, StringComparison.OrdinalIgnoreCase);
    }
    private sealed class ManifestReplay(byte[] json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(json) });
    }
}

using System.Diagnostics;
using System.Net.Http;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace Sky.Camera.Dlss5;

/// <summary>仅接收调用方固定的资产地址；重定向、大小和 SHA-256 均受约束。</summary>
internal sealed class VerifiedAssetDownloader
{
    private static readonly HttpClient Shared = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(30) };
    private readonly HttpClient _http;
    private readonly long _parallelThreshold;
    internal VerifiedAssetDownloader(HttpClient? http = null, long parallelThreshold = 16 * 1024 * 1024)
    { _http = http ?? Shared; _parallelThreshold = parallelThreshold; }

    internal async Task DownloadAsync(string url, string path, string hash, long limit, long? expectedLength,
        IProgress<DeploymentProgress>? progress, CancellationToken token)
    {
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) throw new IOException("下载资产缺少固定校验摘要。");
        var current = new Uri(url);
        // 起始地址必须是 GitHub release。具体仓库和版本由上层固定，禁止 UI 任意 URL。
        if (current.Host != "github.com" || !current.AbsolutePath.Contains("/releases/download/", StringComparison.Ordinal))
            throw new IOException("拒绝非 GitHub Release 资产来源。");
        if (File.Exists(path)) throw new IOException("下载目标已存在，拒绝覆盖。");
        if (expectedLength.HasValue && (expectedLength <= 0 || expectedLength > limit))
            throw new InvalidDataException("发布资产大小超出允许范围。");
        if (expectedLength >= _parallelThreshold &&
            await TryParallelAsync(current, path, hash, expectedLength.Value, progress, token).ConfigureAwait(false)) return;
        bool created = false;
        long received = 0; long? knownLength = expectedLength;
        var watch = Stopwatch.StartNew();
        for (int attempt = 0; ; attempt++) {
        current = new Uri(url);
        try {
            for (int redirect = 0; redirect < 6; redirect++) {
                if (!IsAllowed(current)) throw new InvalidDataException("下载重定向离开允许的 GitHub 资产域名。");
                using var request = new HttpRequestMessage(HttpMethod.Get, current);
                request.Headers.UserAgent.ParseAdd("SkyCamera-DLSS5/0.8");
                // GitHub 的 release 路由可能拒绝 Range；只向取得的资产 CDN 发送续传请求。
                if (received > 0 && current.Host != "github.com") request.Headers.Range = new RangeHeaderValue(received, null);
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                if ((int)response.StatusCode is >= 300 and <= 399) {
                    current = new Uri(current, response.Headers.Location ?? throw new IOException("下载重定向无目标地址。")); continue;
                }
                if (received > 0 && response.StatusCode is HttpStatusCode.NotImplemented or HttpStatusCode.RequestedRangeNotSatisfiable) {
                    received = 0;
                    progress?.Report(new("下载源不支持续传，正在重新下载…", true, "重连", 0, knownLength));
                    continue;
                }
                response.EnsureSuccessStatusCode();
                long? length = response.Content.Headers.ContentLength;
                if (response.StatusCode == HttpStatusCode.PartialContent) {
                    var range = response.Content.Headers.ContentRange;
                    if (range == null || range.Unit != "bytes" || range.From != received || !range.Length.HasValue ||
                        (knownLength.HasValue && range.Length != knownLength) || range.Length > limit)
                        throw new InvalidDataException("续传响应的范围或总大小不匹配。");
                    knownLength = range.Length;
                } else {
                    received = 0; // 服务器不支持 Range 时，从头下载，不能把完整响应追加到半成品。
                    if (length > limit || (length.HasValue && knownLength.HasValue && length != knownLength))
                        throw new InvalidDataException("下载文件大小与固定发布资产不符。");
                    knownLength ??= length;
                }
                long? total = knownLength; long lastReport = -200;
                await using (var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
                await using (var target = new FileStream(path, created ? FileMode.Open : FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true)) {
                    created = true;
                    target.SetLength(received); target.Position = received;
                    byte[] buffer = new byte[131072]; int count;
                    progress?.Report(new("正在下载 " + Path.GetFileName(path), true, "下载", received, total));
                    while ((count = await source.ReadAsync(buffer, token).ConfigureAwait(false)) > 0) {
                        received += count;
                        if (received > limit || received > total) throw new InvalidDataException("下载文件超过预期大小。");
                        await target.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                        if (watch.ElapsedMilliseconds - lastReport >= 150) {
                            lastReport = watch.ElapsedMilliseconds;
                            progress?.Report(new("正在下载 " + Path.GetFileName(path), true, "下载", received, total,
                                received / Math.Max(0.001, watch.Elapsed.TotalSeconds)));
                        }
                    }
                }
                if (total.HasValue && received != total) throw new IOException("下载未完成，文件长度不匹配，请重试。");
                progress?.Report(new("下载完成，正在校验 SHA-256…", true, "校验", received, total));
                await using var stream = File.OpenRead(path);
                string actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
                if (!actual.Equals(hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("下载 SHA-256 不匹配，拒绝使用该文件。");
                return;
            }
            throw new IOException("下载重定向次数过多。");
        } catch (Exception ex) when (attempt < 2 && !token.IsCancellationRequested && IsTransient(ex)) {
            received = created && File.Exists(path) ? new FileInfo(path).Length : 0;
            progress?.Report(new($"网络中断，正在重新连接（{attempt + 1}/2）…", true, "重连", received, knownLength));
            try { await Task.Delay(500, token).ConfigureAwait(false); }
            catch { if (created && File.Exists(path)) File.Delete(path); throw; }
        } catch {
            if (created && File.Exists(path)) File.Delete(path);
            throw;
        }
        }
    }

    private sealed class RangeUnsupportedException : IOException;

    private async Task<Uri?> ResolveAssetAsync(Uri original, CancellationToken token)
    {
        var current = original;
        for (int i = 0; i < 6; i++) {
            if (!IsAllowed(current)) throw new InvalidDataException("下载重定向离开允许的 GitHub 资产域名。");
            using var request = new HttpRequestMessage(HttpMethod.Head, current);
            request.Headers.UserAgent.ParseAdd("SkyCamera-DLSS5/0.8");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and <= 399) {
                current = new Uri(current, response.Headers.Location ?? throw new IOException("下载重定向无目标地址。")); continue;
            }
            if (response.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented) return null;
            response.EnsureSuccessStatusCode();
            return current.Host == "github.com" ? null : current;
        }
        throw new IOException("下载重定向次数过多。");
    }

    internal async Task<bool> DownloadSliceAsync(string url, string path, string hash, long length, long offset, long assetLength,
        IProgress<DeploymentProgress>? progress, CancellationToken token)
    {
        var original = new Uri(url);
        if (!IsAllowed(original) || original.Host != "github.com" || !original.AbsolutePath.Contains("/releases/download/", StringComparison.Ordinal) ||
            hash.Length != 64 || !hash.All(Uri.IsHexDigit) || length <= 0 || length > 384L * 1024 * 1024 || offset < 0 || offset > assetLength - length)
            throw new InvalidDataException("运行库分段来源、摘要或大小异常。");
        if (File.Exists(path)) throw new IOException("下载目标已存在，拒绝覆盖。");
        return await TryParallelAsync(original, path, hash, length, progress, token, offset, assetLength).ConfigureAwait(false);
    }

    private async Task<bool> TryParallelAsync(Uri original, string path, string hash, long total,
        IProgress<DeploymentProgress>? progress, CancellationToken token, long offset = 0, long? assetLength = null)
    {
        long remoteTotal = assetLength ?? total;
        var endpoint = await ResolveAssetAsync(original, token).ConfigureAwait(false);
        if (endpoint == null) return false;
        // 先做一字节探测；不支持分段时回退普通下载，不能把四个完整响应拼在一起。
        using (var probe = new HttpRequestMessage(HttpMethod.Get, endpoint)) {
            probe.Headers.Range = new RangeHeaderValue(offset, offset);
            probe.Headers.UserAgent.ParseAdd("SkyCamera-DLSS5/0.8");
            using var response = await _http.SendAsync(probe, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.NotImplemented or HttpStatusCode.RequestedRangeNotSatisfiable) return false;
            response.EnsureSuccessStatusCode(); ValidateRange(response, offset, offset, remoteTotal);
        }
        bool created = false;
        try {
            await using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true)) {
                created = true; target.SetLength(total);
                using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
                var watch = Stopwatch.StartNew(); var gate = new object(); long received = 0, lastReport = -200;
                void Report(bool force = false) {
                    lock (gate) {
                        if (!force && watch.ElapsedMilliseconds - lastReport < 150) return;
                        lastReport = watch.ElapsedMilliseconds;
                        long count = Interlocked.Read(ref received);
                        progress?.Report(new("正在并行下载（4 连接）…", true, "下载", count, total,
                            count / Math.Max(0.001, watch.Elapsed.TotalSeconds)));
                    }
                }
                async Task Part(long first, long last) {
                    long position = first;
                    try {
                        for (int attempt = 0; position <= last; attempt++) {
                            try {
                                // 签名地址失效或连接断开时重新获取 CDN 地址，不硬编码临时签名。
                                var address = attempt == 0 ? endpoint : await ResolveAssetAsync(original, cancellation.Token).ConfigureAwait(false);
                                if (address == null) throw new RangeUnsupportedException();
                                using var request = new HttpRequestMessage(HttpMethod.Get, address);
                                request.Headers.UserAgent.ParseAdd("SkyCamera-DLSS5/0.8");
                                request.Headers.Range = new RangeHeaderValue(offset + position, offset + last);
                                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation.Token).ConfigureAwait(false);
                                if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.NotImplemented or HttpStatusCode.RequestedRangeNotSatisfiable)
                                    throw new RangeUnsupportedException();
                                response.EnsureSuccessStatusCode(); ValidateRange(response, offset + position, offset + last, remoteTotal);
                                await using var source = await response.Content.ReadAsStreamAsync(cancellation.Token).ConfigureAwait(false);
                                byte[] buffer = new byte[131072]; int count;
                                while ((count = await source.ReadAsync(buffer, cancellation.Token).ConfigureAwait(false)) > 0) {
                                    if (count > last - position + 1) throw new InvalidDataException("分段响应超过请求范围。");
                                    await RandomAccess.WriteAsync(target.SafeFileHandle, buffer.AsMemory(0, count), position, cancellation.Token).ConfigureAwait(false);
                                    position += count; Interlocked.Add(ref received, count); Report();
                                }
                                if (position <= last) throw new IOException("分段下载中断。");
                            } catch (Exception ex) when (ex is not RangeUnsupportedException && attempt < 2 &&
                                !cancellation.IsCancellationRequested && (IsTransient(ex) || ex is HttpRequestException { StatusCode: HttpStatusCode.Forbidden })) {
                                progress?.Report(new("分段连接中断，正在续传…", true, "重连", Interlocked.Read(ref received), total));
                                await Task.Delay(500, cancellation.Token).ConfigureAwait(false);
                            }
                        }
                    } catch { cancellation.Cancel(); throw; }
                }
                var parts = Enumerable.Range(0, 4).Select(i => Part(total * i / 4, total * (i + 1) / 4 - 1)).ToArray();
                try { await Task.WhenAll(parts).ConfigureAwait(false); }
                catch {
                    // 所有写入都结束后才关闭/删除文件；取消不能留下继续写盘的后台分段。
                    token.ThrowIfCancellationRequested();
                    var failures = parts.Where(p => p.IsFaulted).SelectMany(p => p.Exception!.Flatten().InnerExceptions).ToArray();
                    if (failures.Any(e => e is InvalidDataException)) throw new InvalidDataException("分段范围校验失败。", failures.First(e => e is InvalidDataException));
                    if (failures.Any(e => e is RangeUnsupportedException)) throw new RangeUnsupportedException();
                    throw;
                }
                Report(true);
            }
            progress?.Report(new("下载完成，正在校验 SHA-256…", true, "校验", total, total));
            await using var stream = File.OpenRead(path);
            if (!Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false)).Equals(hash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("下载 SHA-256 不匹配，拒绝使用该文件。");
            return true;
        } catch (RangeUnsupportedException) {
            if (created) File.Delete(path);
            progress?.Report(new("下载源不支持分段，已切换单连接下载。", true, "连接")); return false;
        } catch { if (created) File.Delete(path); throw; }
    }

    private static void ValidateRange(HttpResponseMessage response, long first, long last, long total)
    {
        var range = response.Content.Headers.ContentRange;
        if (response.StatusCode != HttpStatusCode.PartialContent || range == null || range.Unit != "bytes" ||
            range.From != first || range.To != last || range.Length != total ||
            (response.Content.Headers.ContentLength.HasValue && response.Content.Headers.ContentLength != last - first + 1))
            throw new InvalidDataException("分段响应的范围或总大小不匹配。");
    }

    private static bool IsTransient(Exception ex) => ex switch {
        InvalidDataException => false,
        HttpRequestException http => http.StatusCode == null || (int)http.StatusCode >= 500 || (int)http.StatusCode == 429,
        IOException => true,
        TaskCanceledException => true,
        _ => false
    };

    internal static bool IsAllowed(Uri uri) => uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 && uri.Port == 443 &&
        uri.Host is "github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com";
}

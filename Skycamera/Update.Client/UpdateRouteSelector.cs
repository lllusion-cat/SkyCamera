using System.Diagnostics;
using System.Text.Json;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using SkyCamera.Update;

namespace SkyCamera.Update.Client;

// Measurements live only for one operation: a previously fast mirror may be slow next time.
internal static class UpdateRouteSelector
{
    internal const int SampleBytes = 256 * 1024;
    internal sealed record Measurement<T>(string Prefix, T? Value, double Seconds, Exception? Error);

    internal static async Task<Measurement<T>[]> MeasureAsync<T>(UpdateSourceOptions options, string url,
        TimeSpan timeout, Func<string, CancellationToken, Task<T>> measure, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var tasks = options.Candidates(url).Select(async candidate =>
        {
            cancellation.ThrowIfCancellationRequested();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(timeout);
            var watch = Stopwatch.StartNew();
            try
            {
                T value = await measure(candidate, deadline.Token).ConfigureAwait(false);
                deadline.Token.ThrowIfCancellationRequested();
                return new Measurement<T>(candidate[..^url.Length], value, watch.Elapsed.TotalSeconds, null);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or JsonException or InvalidOperationException
                or KeyNotFoundException or FormatException or OperationCanceledException)
            {
                cancellation.ThrowIfCancellationRequested();
                return new Measurement<T>(candidate[..^url.Length], default, watch.Elapsed.TotalSeconds, ex);
            }
        }).ToArray();
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        return results;
    }

    internal static async Task<string[]> RankDownloadsAsync(HttpClient http, UpdateSourceOptions options,
        RemoteFile sample, CancellationToken cancellation)
    {
        var results = await MeasureAsync(options, sample.Url, TimeSpan.FromSeconds(4), async (url, token) =>
        {
            int count = (int)Math.Min(SampleBytes, sample.Length);
            // Empty files have no meaningful transfer speed; avoid an invalid bytes=0--1 range.
            if (count == 0) return 0;
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new RangeHeaderValue(0, count - 1);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                var range = response.Content.Headers.ContentRange;
                if (range is null || range.Unit != "bytes" || range.From != 0 || range.To != count - 1 || range.Length != sample.Length)
                    throw new InvalidDataException("测速响应范围与文件清单不符。");
            }
            else if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentLength is long length && length != sample.Length)
                throw new InvalidDataException("测速响应长度与文件清单不符。");
            if (response.Content.Headers.ContentType?.MediaType?.Contains("html", StringComparison.OrdinalIgnoreCase) == true)
                throw new InvalidDataException("测速来源返回网页。");
            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            byte[] bytes = new byte[count];
            await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
            if (sample.Length <= SampleBytes && !Convert.ToHexString(SHA256.HashData(bytes)).Equals(sample.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("测速文件 SHA-256 不符。");
            // Even if Range is ignored, dispose after this bounded sample, never buffer the full asset.
            return count;
        }, cancellation).ConfigureAwait(false);
        // Every successful route used the same asset and byte count; shorter elapsed time wins.
        // Failed/Range-incompatible routes remain last as ordinary GET fallbacks.
        return results.OrderBy(r => r.Error is null ? 0 : 1).ThenBy(r => r.Error is null ? r.Seconds : double.MaxValue)
            .Select(r => r.Prefix).ToArray();
    }
}

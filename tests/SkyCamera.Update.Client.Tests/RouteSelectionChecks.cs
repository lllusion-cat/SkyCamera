using System.Collections.Concurrent;
using System.Net;
using System.Text;
using SkyCamera.Update;
using SkyCamera.Update.Client;

internal static partial class Program
{
    private static async Task RouteSelectionChecks(string testRoot, string workspace)
    {
        string xaml = File.ReadAllText(Path.Combine(workspace, "Skycamera/WpfApp1/CameraSettingsPage.xaml"));
        Check(!new[] { "OnlineManifestUrl", "OnlineProxyPrefixes", "OnlineDirectFirst", "SaveOnlineSourceButton" }.Any(xaml.Contains),
            "settings contain no manifest URL, proxy editor, ordering toggle or source-save control");
        Check(new[] { "CheckOnlineUpdateButton", "DownloadOnlineUpdateButton", "CancelOnlineUpdateButton" }.All(xaml.Contains), "update actions remain visible");
        string root = Path.Combine(testRoot, "route-ranking");
        WriteRelease(root, "base", new Dictionary<string, string> { ["SkyCamera.exe"] = "old" });
        var local = new ActiveRelease(1, "base", "0.8.7");
        UpdateJson.WriteAtomic(Path.Combine(root, "active.json"), local);
        byte[] payload = Enumerable.Range(0, 600 * 1024).Select(i => (byte)(i % 251)).ToArray();
        var file = new RemoteFile("SkyCamera.exe", payload.Length, Hash(payload), Canonical + "host.bin");
        var meta = new OssReleaseMetadata(1, "SkyCamera", "ranked", "0.8.8", "SkyCamera.exe", 1, [file]);
        var options = new UpdateSourceOptions { ManifestUrl = Canonical + "version.json", ProxyPrefixes = ["https://fast.example/", "https://medium.example/", "https://offline.example/"], ManifestTimeoutSeconds = 2 };
        var calls = new ConcurrentQueue<(string Host, bool Probe)>();
        var samples = new ConcurrentBag<CountingStream>();
        bool staleFast = false, corruptFastDownload = false, directFast = false, noRange = false;
        using var http = new HttpClient(new Handler(async (request, token) =>
        {
            string host = request.RequestUri!.Host;
            bool probe = request.Headers.Range is not null;
            calls.Enqueue((host, probe));
            if (host == "offline.example") return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            int delay = host == "fast.example" ? 20 : host == "medium.example" ? 90 : 220;
            if (directFast && host == "github.com") delay = 1;
            await Task.Delay(delay, token);
            if (request.RequestUri.AbsoluteUri.EndsWith("version.json"))
                return Response(Feed(staleFast && host == "fast.example" ? meta with { Version = "0.8.7", ReleaseId = "stale" } : meta, new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc)));
            if (probe)
            {
                if (request.Headers.Range!.Ranges.Single().From != 0 || request.Headers.Range.Ranges.Single().To != 256 * 1024 - 1)
                    throw new Exception("speed test must request a bounded 256 KiB range");
                if (noRange) return new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable);
                var stream = new CountingStream(payload); samples.Add(stream);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) };
            }
            return Response(corruptFastDownload && host == "fast.example" ? new byte[payload.Length] : payload);
        }));
        var service = new GeneralUpdateOssService(http);
        var plan = await service.CheckAsync(root, options) ?? throw new Exception("missing ranked plan");
        Check(calls.Count == 4 && plan.PreferredProxyPrefix == "https://fast.example/", "four manifests are measured concurrently and fastest validated route wins");
        calls.Clear();
        var messages = new ConcurrentQueue<string>();
        string prepared = await service.DownloadAsync(root, plan, options, new InlineProgress(p => messages.Enqueue(p.Message)));
        Check(calls.Count(c => c.Probe) == 4 && calls.Where(c => !c.Probe).Single().Host == "fast.example", "all four asset routes are compared before fastest-route download");
        Check(samples.All(s => s.BytesRead == 256 * 1024 && s.Disposed), "ignored Range responses are read only to the sample limit and disposed");
        Check(File.Exists(prepared) && messages.Any(m => m.Contains("比较下载速度")) && !messages.Any(m => m.Contains("example") || m.Contains("github.com")), "progress hides source addresses and downloaded bytes pass SHA-256");
        using (var partialHttp = new HttpClient(new Handler((request, token) =>
        {
            if (request.Headers.Range is not null)
            {
                int count = 256 * 1024;
                var response = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(payload[..count]) };
                response.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(0, count - 1, payload.Length);
                return Task.FromResult(response);
            }
            return Task.FromResult(Response(payload));
        })))
            Check(File.Exists(await new GeneralUpdateOssService(partialHttp).DownloadAsync(root, plan, options)), "valid HTTP 206 samples are accepted before complete hash-verified download");
        int timedOut = 0;
        using (var stalledHttp = new HttpClient(new Handler(async (request, token) =>
        {
            if (request.RequestUri!.Host != "fast.example")
            {
                try { await Task.Delay(Timeout.Infinite, token); }
                finally { Interlocked.Increment(ref timedOut); }
            }
            return Response(payload);
        })))
        {
            Check(File.Exists(await new GeneralUpdateOssService(stalledHttp).DownloadAsync(root, plan, options)), "a working asset route survives other routes stalling in the speed test");
            Check(timedOut == 3, "all stalled asset probes expire at the bounded speed-test deadline");
        }
        staleFast = true;
        Check((await service.CheckAsync(root, options))?.Target.Version == "0.8.8", "fast stale proxy cannot hide a newer release");
        staleFast = false; directFast = true; calls.Clear();
        await service.DownloadAsync(root, plan, options);
        Check(calls.Where(c => !c.Probe).Single().Host == "github.com", "direct GitHub wins when measured fastest even after a proxy won the manifest");
        directFast = false; corruptFastDownload = true; calls.Clear();
        await service.DownloadAsync(root, plan, options);
        Check(calls.Where(c => !c.Probe).Select(c => c.Host).SequenceEqual(new[] { "fast.example", "medium.example" }), "hash failure falls back to the next measured route");
        corruptFastDownload = false; noRange = true; calls.Clear();
        await service.DownloadAsync(root, plan, options);
        Check(calls.Count(c => c.Probe) == 4 && calls.Where(c => !c.Probe).Single().Host == "github.com", "servers rejecting Range remain available through ordinary GET fallback");
        noRange = false;
        int disposed = 0;
        using (var cancel = new CancellationTokenSource())
        using (var cancelHttp = new HttpClient(new Handler(async (request, token) =>
        {
            try { await Task.Delay(Timeout.Infinite, token); return Response([]); }
            finally { Interlocked.Increment(ref disposed); }
        })))
        {
            var running = new GeneralUpdateOssService(cancelHttp).DownloadAsync(root, plan, options, cancellation: cancel.Token);
            cancel.CancelAfter(50);
            await Reject(() => running, "cancellation interrupts every simultaneous speed test");
            Check(disposed == 4, "all in-flight route tests settle before cancellation returns");
        }
        using (var failedHttp = new HttpClient(new Handler((request, token) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)))))
        {
            var failed = new GeneralUpdateOssService(failedHttp);
            await Reject(() => failed.CheckAsync(root, options), "all failed manifests return a bounded failure");
            await Reject(() => failed.DownloadAsync(root, plan, options), "all failed samples and downloads cannot prepare an update");
        }
    }

    private sealed class InlineProgress(Action<UpdateProgress> report) : IProgress<UpdateProgress>
    { public void Report(UpdateProgress value) => report(value); }

    private sealed class CountingStream(byte[] bytes) : MemoryStream(bytes)
    {
        public int BytesRead; public bool Disposed;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellation = default)
        { int count = await base.ReadAsync(buffer, cancellation); BytesRead += count; return count; }
        protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
    }
}

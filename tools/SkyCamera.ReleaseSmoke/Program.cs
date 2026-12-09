using System.Collections.Concurrent;
using System.Diagnostics;
using SkyCamera.Update;
using SkyCamera.Update.Client;

if (args.Length != 5 || args[0] is not ("download" or "current"))
    throw new ArgumentException("Usage: download|current INSTALL_ROOT REPORT_PATH VERSION latest|TAG");
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
using var handler = new AuditHandler();
using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
http.DefaultRequestHeaders.UserAgent.ParseAdd("SkyCamera-Public-Multiversion-Smoke/1.0");
var options = new UpdateSourceOptions();
if (args[4] != "latest") options.ManifestUrl = "https://github.com/lllusion-cat/SkyCamera-Update/releases/download/" + args[4] + "/version.json";
var service = new GeneralUpdateOssService(http);
try
{
    var plan = await service.CheckAsync(args[1], options, timeout.Token);
    if (args[0] == "current")
    {
        if (plan is not null) throw new Exception("Same-version installation still offers an update.");
        UpdateJson.WriteAtomic(args[2], new { Passed = true, Current = true, Requests = handler.Requests.ToArray() });
        Console.WriteLine("PASS same-version public Latest check");
        return;
    }
    if (plan is null || plan.Target.Version != args[3]) throw new Exception("Expected target version update was not found.");
    Console.WriteLine($"Discovered {plan.Target.ReleaseId}: {plan.Changed.Length}/{plan.Target.Files.Length} files, {plan.DownloadBytes} bytes");
    var messages = new ConcurrentQueue<string>();
    var progress = new ImmediateProgress<UpdateProgress>(p => { messages.Enqueue(p.Message); Console.WriteLine($"{p.CompletedFiles}/{p.TotalFiles} {p.Message}"); });
    string prepared = await service.DownloadAsync(args[1], plan, options, progress, timeout.Token);
    if (messages.Any(m => m.Contains("https://", StringComparison.OrdinalIgnoreCase))) throw new Exception("Progress exposes route URL.");
    UpdateJson.WriteAtomic(args[2], new {
        Passed = true, plan.Target.Version, plan.Target.ReleaseId, TotalFiles = plan.Target.Files.Length,
        ChangedFiles = plan.Changed.Length, RemovedFiles = plan.Removed.Length, plan.DownloadBytes,
        PreparedPath = prepared, Requests = handler.Requests.ToArray(), Messages = messages.ToArray()
    });
    Console.WriteLine("PASS public route selection, incremental downloads and hashes");
}
catch (Exception ex)
{
    UpdateJson.WriteAtomic(args[2], new { Passed = false, Error = ex.ToString(), Requests = handler.Requests.ToArray() });
    throw;
}

sealed class ImmediateProgress<T>(Action<T> action) : IProgress<T> { public void Report(T value) => action(value); }
sealed class AuditHandler() : DelegatingHandler(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10), AllowAutoRedirect = true })
{
    public ConcurrentQueue<object> Requests { get; } = new();
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        var url = request.RequestUri!.ToString();
        bool probe = request.Headers.Range is not null;
        try
        {
            var response = await base.SendAsync(request, token);
            Requests.Enqueue(new { Url = url, Probe = probe, Status = (int)response.StatusCode, Seconds = watch.Elapsed.TotalSeconds });
            return response;
        }
        catch (Exception ex)
        {
            Requests.Enqueue(new { Url = url, Probe = probe, Error = ex.Message, Seconds = watch.Elapsed.TotalSeconds });
            throw;
        }
    }
}

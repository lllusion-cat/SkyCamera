using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SkyCamera.Update;
using SkyCamera.Update.Client;
using SkyCamera.Updater;

internal static partial class Program
{
    private static int _checks;
    private const string Canonical = "https://github.com/sky-example/camera/releases/download/vtest/";
    private static void Check(bool value, string name) { if (!value) throw new Exception(name); Console.WriteLine("PASS " + name); ++_checks; }
    private static async Task Reject(Func<Task> action, string name)
    { bool failed = false; try { await action(); } catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException) { failed = true; } Check(failed, name); }
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static ReleaseManifest WriteRelease(string root, string id, IDictionary<string, string> files, string version = "0.8.7")
    {
        string folder = Path.Combine(root, "releases", id); Directory.CreateDirectory(folder);
        foreach (var file in files) { string path = Path.Combine(folder, file.Key); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, file.Value); }
        var manifest = new ReleaseManifest(1, id, version, "SkyCamera.exe", files.Select(f => new PackageFile(f.Key, Encoding.UTF8.GetByteCount(f.Value), Hash(Encoding.UTF8.GetBytes(f.Value)))).ToArray());
        UpdateJson.WriteAtomic(Path.Combine(folder, "release.json"), manifest);
        return manifest;
    }
    private static byte[] Feed(OssReleaseMetadata metadata, DateTime? pub = null) => JsonSerializer.SerializeToUtf8Bytes(new[] { new
    { PubTime = pub ?? DateTime.UtcNow, PacketName = metadata.ReleaseId, Hash = new string('A', 64), Version = metadata.Version, Url = Canonical + "full.zip", SkyCamera = metadata } });
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 4 && args[0] == "--prepare-release") return await PrepareRelease(args[1], args[2], args[3]);
        string workspace = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        string fixtureBase = Environment.GetEnvironmentVariable("SKYCAMERA_TEST_ROOT") ?? Path.Combine(workspace, "Skycamera/.build-temp");
        string testRoot = Path.Combine(fixtureBase, "oss-tests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(testRoot);
        try
        {
            var defaults = new UpdateSourceOptions(); defaults.Validate();
            Check(defaults.ManifestUrl == "https://github.com/lllusion-cat/SkyCamera-Update/releases/latest/download/version.json", "default update source uses the public binary repository");
            Check(defaults.ProxyPrefixes.SequenceEqual(new[] { "https://gh-proxy.com/", "https://ghproxy.net/", "https://ghproxy.homeboyc.cn/" }), "three supplied public proxies are configured in order");
            Check(defaults.Candidates(defaults.ManifestUrl).SequenceEqual(new[] { defaults.ManifestUrl }.Concat(defaults.ProxyPrefixes.Select(p => p + defaults.ManifestUrl))), "default candidates prepend proxies to the complete canonical GitHub URL");
            defaults.ProxyPrefixes[0] = "https://changed.example/";
            Check(new UpdateSourceOptions().ProxyPrefixes[0] == "https://gh-proxy.com/", "editing one source configuration does not mutate another");
            var shipped = UpdateJson.Read<UpdateSourceOptions>(Path.Combine(workspace, "Skycamera/updates/update-source.example.json")); shipped.Validate();
            Check(shipped.ManifestUrl == UpdateSourceOptions.DefaultManifestUrl && shipped.ProxyPrefixes.SequenceEqual(UpdateSourceOptions.DefaultProxyPrefixes), "packaged settings template matches runtime defaults");
            var placeholder = new UpdateSourceOptions { ManifestUrl = "https://github.com/OWNER/REPO/releases/latest/download/version.json", ProxyPrefixes = ["https://proxy-a.example/"] };
            Check(placeholder.UpgradePlaceholderSource() && placeholder.ManifestUrl == UpdateSourceOptions.DefaultManifestUrl && placeholder.ProxyPrefixes.SequenceEqual(UpdateSourceOptions.DefaultProxyPrefixes), "old placeholder settings upgrade to the real feed and public proxies");
            var custom = new UpdateSourceOptions { ManifestUrl = Canonical + "version.json", ProxyPrefixes = [], DirectFirst = false, FileTimeoutSeconds = 500 };
            Check(!custom.UpgradePlaceholderSource() && custom.ManifestUrl == Canonical + "version.json" && custom.ProxyPrefixes.Length == 0 && !custom.DirectFirst && custom.FileTimeoutSeconds == 500, "saved custom source and explicit direct-only configuration stay unchanged");
            await VersionEligibilityChecks(testRoot);
            await RouteSelectionChecks(testRoot, workspace);
            var oldFiles = new Dictionary<string, string> { ["SkyCamera.exe"] = "old host", ["keep.dll"] = "unchanged", ["removed.dll"] = "obsolete" };
            var targetFiles = new Dictionary<string, string> { ["SkyCamera.exe"] = "new host", ["keep.dll"] = "unchanged", ["sub/new.dll"] = "new module", ["odd.part"] = "collision safe" };
            string root = Path.Combine(testRoot, "install"); WriteRelease(root, "old", oldFiles);
            UpdateJson.WriteAtomic(Path.Combine(root, "active.json"), new ActiveRelease(1, "old", "0.8.7"));
            var remote = targetFiles.Select(f => new RemoteFile(f.Key, Encoding.UTF8.GetByteCount(f.Value), Hash(Encoding.UTF8.GetBytes(f.Value)), Canonical + Uri.EscapeDataString(f.Key))).ToArray();
            var metadata = new OssReleaseMetadata(1, "SkyCamera", "next", "0.8.8", "SkyCamera.exe", 1, remote);
            byte[] feed = Feed(metadata);
            var requests = new List<string>();
            var options = new UpdateSourceOptions { ManifestUrl = Canonical + "version.json", ProxyPrefixes = ["https://broken.example/", "https://working.example/"], ManifestTimeoutSeconds = 2 };
            using var http = new HttpClient(new Handler((request, token) =>
            {
                string url = request.RequestUri!.AbsoluteUri; requests.Add(url);
                if (url.StartsWith(Canonical)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                if (url.StartsWith("https://broken.example/")) return Task.FromResult(Response(url.EndsWith("version.json") ? Encoding.UTF8.GetBytes("invalid json") : new byte[8]));
                if (url.EndsWith("version.json")) return Task.FromResult(Response(feed));
                var file = remote.Single(f => url.EndsWith(f.Url)); return Task.FromResult(Response(Encoding.UTF8.GetBytes(targetFiles[file.Path])));
            }));
            var service = new GeneralUpdateOssService(http);
            var plan = await service.CheckAsync(root, options) ?? throw new Exception("No update plan");
            Check(requests.Count == 3 && requests.Last().StartsWith("https://working.example/"), "manifest falls back from direct error and invalid proxy JSON");
            Check(plan.PreferredProxyPrefix == "https://working.example/", "update plan remembers the successful manifest route");
            Check(plan.Changed.Length == 3 && plan.Changed.All(f => f.Path != "keep.dll"), "SHA256 plan downloads only changed or added files");
            Check(plan.Removed.SequenceEqual(new[] { "removed.dll" }), "removed files derived from complete target manifest");
            Check(plan.DownloadBytes == plan.Changed.Sum(f => f.Length), "download total excludes unchanged files");
            requests.Clear();
            string prepared = await service.DownloadAsync(root, plan, options);
            Check(!requests.Any(r => r.EndsWith("keep.dll")), "unchanged runtime never requested over network");
            Check(!requests.Any(r => r.EndsWith("full.zip")), "incremental transfer never downloads whole package");
            Check(requests.Count == plan.Changed.Length + 3 && requests.Skip(3).All(r => r.StartsWith("https://working.example/")), "one bounded speed comparison selects the working route for all changed files");
            Check(File.Exists(prepared) && !Directory.GetFiles(Path.GetDirectoryName(prepared)!, "incoming-*.part").Any(), "prepared task published only after download verification; partial files cleared");
            var rerouteRequests = new List<string>();
            using (var rerouteHttp = new HttpClient(new Handler((request, token) =>
            {
                string url = request.RequestUri!.AbsoluteUri; rerouteRequests.Add(url);
                if (url.StartsWith(Canonical)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                var file = remote.Single(f => url.EndsWith(f.Url));
                return Task.FromResult(Response(url.StartsWith("https://working.example/") ? new byte[(int)file.Length] : Encoding.UTF8.GetBytes(targetFiles[file.Path])));
            })))
            {
                var rerouteService = new GeneralUpdateOssService(rerouteHttp);
                string rerouted = await rerouteService.DownloadAsync(root, plan, options);
                Check(File.Exists(rerouted) && rerouteRequests.Take(3).Select(r => new Uri(r).Host).Distinct().Count() == 3, "download remeasures every route instead of trusting the previous manifest winner");
                Check(rerouteRequests.Count == plan.Changed.Length + 3 && rerouteRequests.Skip(3).All(r => r.StartsWith("https://broken.example/")), "corrupt sample and failed direct route are ranked below the valid replacement");
            }
            var timeoutRequests = new List<string>();
            using (var timeoutHttp = new HttpClient(new Handler(async (request, token) =>
            {
                string url = request.RequestUri!.AbsoluteUri; timeoutRequests.Add(url);
                if (url.StartsWith(Canonical)) await Task.Delay(Timeout.Infinite, token);
                return Response(feed);
            })))
            {
                var timed = new GeneralUpdateOssService(timeoutHttp);
                var timedPlan = await timed.CheckAsync(root, new UpdateSourceOptions { ManifestUrl = Canonical + "version.json", ProxyPrefixes = ["https://working.example/"], ManifestTimeoutSeconds = 2 });
                Check(timedPlan?.PreferredProxyPrefix == "https://working.example/" && timeoutRequests.Count == 2, "a hanging direct manifest request times out and falls back to a proxy");
            }
            using (var midCancel = new CancellationTokenSource())
            {
                int midCancelRequests = 0;
                using var cancelHttp = new HttpClient(new Handler((request, token) => { ++midCancelRequests; midCancel.Cancel(); token.ThrowIfCancellationRequested(); return Task.FromResult(Response([])); }));
                await Reject(() => new GeneralUpdateOssService(cancelHttp).DownloadAsync(root, plan, options, cancellation: midCancel.Token), "cancellation during preferred-route download stops fallback");
                Check(midCancelRequests == 1, "user cancellation never starts another proxy request");
            }
            Check(options.Candidates(Canonical + "a", "https://removed.example/").SequenceEqual(options.Candidates(Canonical + "a")), "a removed preferred proxy is not reused");
            var installer = new ExternalUpdateInstaller(new PackageVerifier(), new Health());
            string installed = await installer.InstallPreparedAsync(prepared, root);
            Check(ReleaseVerifier.Verify(installed).ReleaseId == "next", "updater assembles and verifies complete candidate graph");
            Check(File.ReadAllText(Path.Combine(installed, "keep.dll")) == "unchanged", "unchanged file copied locally into candidate");
            Check(!File.Exists(Path.Combine(installed, "removed.dll")), "obsolete file deleted from active version");
            Check(File.ReadAllText(Path.Combine(root, "releases/old/SkyCamera.exe")) == "old host", "rollback version exe never overwritten");
            Check(UpdateJson.Read<ActiveRelease>(Path.Combine(root, "active.json")).ReleaseId == "next", "healthy candidate activated atomically");
            await Reject(() => installer.InstallPreparedAsync(prepared, root), "stale base rejected without closing hosts");
            Check(await service.CheckAsync(root, options) == null, "same release does not offer repeated update");
            File.WriteAllText(Path.Combine(installed, "keep.dll"), "corrupted");
            var repairMeta = metadata with { ReleaseId = "repair", Version = "0.8.9.0" }; feed = Feed(repairMeta);
            var repair = await service.CheckAsync(root, options) ?? throw new Exception("No repair plan");
            Check(repair.Changed.Length == 1 && repair.Changed[0].Path == "keep.dll", "newer release detects local corruption using bytes rather than old manifest alone");
            string repairPrepared = await service.DownloadAsync(root, repair, options);
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(repairPrepared)!, "payload/keep.dll"), "tampered");
            await Reject(() => installer.InstallPreparedAsync(repairPrepared, root), "post-download tampering fails independent updater verification");
            Check(UpdateJson.Read<ActiveRelease>(Path.Combine(root, "active.json")).ReleaseId == "next", "failed integrity check preserves active version");
            File.WriteAllText(Path.Combine(installed, "keep.dll"), "unchanged");
            string healthyPrepared = await service.DownloadAsync(root, repair, options);
            var failingInstaller = new ExternalUpdateInstaller(new PackageVerifier(), new Health { Fail = true });
            await Reject(() => failingInstaller.InstallPreparedAsync(healthyPrepared, root), "candidate startup failure blocks incremental activation");
            Check(UpdateJson.Read<ActiveRelease>(Path.Combine(root, "active.json")).ReleaseId == "next", "health failure preserves previous active pointer");
            feed = Feed(metadata with { Version = "0.8.6", ReleaseId = "older" });
            Check(await service.CheckAsync(root, options) == null, "older feed cannot downgrade installed app");
            feed = Feed(metadata with { Schema = 99 });
            await Reject(() => service.CheckAsync(root, options), "future manifest schema fails with bounded fallback");
            feed = Feed(metadata with { Files = [remote[0] with { Path = "../escape" }] });
            await Reject(() => service.CheckAsync(root, options), "traversal in remote inventory rejected before staging");
            feed = Feed(metadata with { MinimumUpdaterProtocol = 99 });
            await Reject(() => service.CheckAsync(root, options), "future updater requirement rejected");
            feed = Feed(metadata with { Files = [remote[0] with { Url = "http://github.com/sky-example/camera/releases/download/vtest/host" }] });
            await Reject(() => service.CheckAsync(root, options), "insecure file URL rejected");
            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel(); await Reject(() => service.CheckAsync(root, options, cancelled.Token), "user cancellation stops fallback immediately");
                await Reject(() => service.DownloadAsync(root, repair, options, cancellation: cancelled.Token), "cancelled download cannot publish prepared task");
            }
            options.DirectFirst = false;
            Check(options.Candidates(Canonical + "a").SequenceEqual(new[] { "https://broken.example/" + Canonical + "a", "https://working.example/" + Canonical + "a", Canonical + "a" }), "proxy-first configuration falls back to direct last");
            foreach (string prefix in new[] { "https://proxy.example", "http://proxy.example/", "https://name:secret@proxy.example/", "https://proxy.example/?url=" })
            {
                options.ProxyPrefixes = [prefix]; bool rejected = false; try { options.Validate(); } catch (InvalidDataException) { rejected = true; }
                Check(rejected, "invalid proxy prefix rejected: " + prefix);
            }
            string retention = Path.Combine(testRoot, "retention");
            for (int i = 0; i < 5; ++i) { WriteRelease(retention, "r" + i, oldFiles); File.SetLastWriteTimeUtc(Path.Combine(retention, "releases/r" + i + "/release.json"), DateTime.UtcNow.AddMinutes(i)); }
            UpdateJson.WriteAtomic(Path.Combine(retention, "active.json"), new ActiveRelease(1, "r4", "0.8.7"));
            UpdateJson.WriteAtomic(Path.Combine(retention, ".updates/transaction/journal.json"), new UpdateJournal("transaction", "Committing", "r0", "r4"));
            using (var gate = InstallationGate.Enter(retention, TimeSpan.Zero)) ReleaseRetention.Prune(retention);
            Check(Directory.Exists(Path.Combine(retention, "releases/r0")) && Directory.GetDirectories(Path.Combine(retention, "releases")).Length == 4, "unfinished rollback reference protected during retention");
            UpdateJson.WriteAtomic(Path.Combine(retention, ".updates/transaction/journal.json"), new UpdateJournal("transaction", "Completed", "r0", "r4"));
            using (var gate = InstallationGate.Enter(retention, TimeSpan.Zero)) ReleaseRetention.Prune(retention);
            Check(Directory.GetDirectories(Path.Combine(retention, "releases")).Length == 3 && !Directory.Exists(Path.Combine(retention, "releases/r0")), "completed installation retains current plus two newest previous releases");
            Console.WriteLine($"{_checks} OSS incremental update checks passed"); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally
        {
            // Only our exact E: test directory; all test hosts are already disposed.
            if (Directory.Exists(testRoot)) Directory.Delete(testRoot, true);
        }
    }
    private static async Task VersionEligibilityChecks(string testRoot)
    {
        string root = Path.Combine(testRoot, "version-eligibility");
        var localFiles = new Dictionary<string, string> { ["SkyCamera.exe"] = "local host", ["runtime.dll"] = "local runtime", ["old-runtime.dll"] = "old runtime" };
        const string localId = "0.8.8.0-local-build";
        WriteRelease(root, localId, localFiles, "0.8.8.0");
        UpdateJson.WriteAtomic(Path.Combine(root, "active.json"), new ActiveRelease(1, localId, "0.8.8.0"));
        var targetFiles = new Dictionary<string, string> { ["SkyCamera.exe"] = "cloud host", ["runtime.dll"] = "cloud runtime" };
        var remote = targetFiles.Select(f => new RemoteFile(f.Key, Encoding.UTF8.GetByteCount(f.Value), Hash(Encoding.UTF8.GetBytes(f.Value)), Canonical + f.Key)).ToArray();
        var metadata = new OssReleaseMetadata(1, "SkyCamera", "0.8.8.0-cloud-build", "0.8.8.0", "SkyCamera.exe", 1, remote);
        byte[] feed = Feed(metadata);
        int requests = 0;
        using var http = new HttpClient(new Handler((request, token) => { requests++; return Task.FromResult(Response(feed)); }));
        var service = new GeneralUpdateOssService(http);
        var options = new UpdateSourceOptions { ManifestUrl = Canonical + "version.json", ProxyPrefixes = [] };
        Check(await service.CheckAsync(root, options) == null, "same four-part version ignores different build identities and runtime bytes");
        Check(requests == 1 && !Directory.Exists(Path.Combine(root, ".updates")), "same-version check reads only the manifest and creates no update transaction");
        File.WriteAllText(Path.Combine(root, "releases", localId, "runtime.dll"), "corrupt local runtime");
        Check(await service.CheckAsync(root, options) == null, "same version does not silently turn update checking into file repair");
        feed = Feed(metadata with { Version = "0.8.8" });
        Check(await service.CheckAsync(root, options) == null, "historical three-part version equals a four-part version ending in zero");
        string localManifestPath = Path.Combine(root, "releases", localId, "release.json");
        var localManifest = UpdateJson.Read<ReleaseManifest>(localManifestPath);
        UpdateJson.WriteAtomic(localManifestPath, localManifest with { Version = "0.8.8" });
        UpdateJson.WriteAtomic(Path.Combine(root, "active.json"), new ActiveRelease(1, localId, "0.8.8"));
        feed = Feed(metadata);
        Check(await service.CheckAsync(root, options) == null, "four-part formatting alone cannot upgrade an equal historical three-part version");
        UpdateJson.WriteAtomic(localManifestPath, localManifest);
        UpdateJson.WriteAtomic(Path.Combine(root, "active.json"), new ActiveRelease(1, localId, "0.8.8.0"));
        foreach (string version in new[] { "0.8.8.1", "0.8.9.0", "0.8.10.0" })
        {
            feed = Feed(metadata with { Version = version, ReleaseId = version + "-cloud-build" });
            var plan = await service.CheckAsync(root, options);
            Check(plan is not null && plan.Changed.Length == 2 && plan.Removed.SequenceEqual(new[] { "old-runtime.dll" }), "strictly newer numeric version retains complete file comparison: " + version);
        }
        feed = Feed(metadata with { Version = "0.8.7.99", ReleaseId = "older-cloud-build" });
        Check(await service.CheckAsync(root, options) == null, "older four-part version never offers an update despite a different build identity");
    }
    private static async Task<int> PrepareRelease(string installRoot, string feedPath, string outputPath)
    {
        try
        {
            string assets = Path.GetDirectoryName(Path.GetFullPath(feedPath))!;
            using var http = new HttpClient(new Handler((request, token) =>
            {
                string name = Path.GetFileName(Uri.UnescapeDataString(request.RequestUri!.AbsolutePath));
                string path = SafePath.Under(assets, name);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(File.OpenRead(path)) });
            }));
            var options = new UpdateSourceOptions { ManifestUrl = "https://github.com/OWNER/REPO/releases/latest/download/version.json" };
            var service = new GeneralUpdateOssService(http);
            var plan = await service.CheckAsync(installRoot, options) ?? throw new Exception("No actual release update found");
            string prepared = await service.DownloadAsync(installRoot, plan, options);
            UpdateJson.WriteAtomic(outputPath, new { PreparedPath = prepared, Changed = plan.Changed.Length, TotalFiles = plan.Target.Files.Length, Removed = plan.Removed.Length, DownloadBytes = plan.DownloadBytes, FullBytes = plan.Target.Files.Sum(f => f.Length) });
            Console.WriteLine(prepared); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static HttpResponseMessage Response(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token); }
    private sealed class Health : ICandidateHealthCheck
    {
        public bool Fail;
        public Task CheckAsync(string folder, string root, string transactionId, CancellationToken token)
        { if (Fail) throw new IOException("fixture health failure"); return Task.CompletedTask; }
    }
}

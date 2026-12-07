using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using Sky.Camera.Dlss5;

static partial class Program
{
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Task.FromResult(response(request));
    }
    private sealed class AsyncHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => response(request, token);
    }
    private static async Task CheckAcquisition()
    {
        string root = Path.Combine(Path.GetTempPath(), "SkyCamera-Acquisition-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try {
            byte[] payload = new byte[600000]; new Random(4).NextBytes(payload);
            string hash = Convert.ToHexString(SHA256.HashData(payload));
            string file = Path.Combine(root, "asset.zip");
            const string url = "https://github.com/test/fixture/releases/download/v1/fixture.zip";
            const string cdn = "https://release-assets.githubusercontent.com/fixture.zip";
            HttpResponseMessage Redirect() => new(HttpStatusCode.Redirect) { Headers = { Location = new Uri(cdn) } };
            var events = new List<DeploymentProgress>();
            using var http = new HttpClient(new Handler(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) }));
            var downloader = new VerifiedAssetDownloader(http);
            await downloader.DownloadAsync(url, file, hash, payload.Length, payload.Length, new InlineProgress(events.Add), default);
            Check(FileTransaction.Hash(file) == hash && events.Any(p => p.Percent.HasValue && p.TotalBytes == payload.Length) && events.Last().Phase == "校验",
                "verified downloads report bytes and per-file percent before hashing");
            File.Delete(file);
            int requests = 0;
            using var resumeHttp = new HttpClient(new Handler(request => {
                if (request.RequestUri!.Host == "github.com") {
                    Check(request.Headers.Range == null, "release redirect request never carries Range"); return Redirect();
                }
                if (requests++ == 0) {
                    var shortResponse = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload[..300000]) };
                    shortResponse.Content.Headers.ContentLength = payload.Length; return shortResponse;
                }
                Check(request.Headers.Range!.Ranges.Single().From == 300000, "interrupted transfer resumes from actual bytes on disk");
                var response = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(payload[300000..]) };
                response.Content.Headers.ContentRange = new(300000, payload.Length - 1, payload.Length); return response;
            }));
            await new VerifiedAssetDownloader(resumeHttp).DownloadAsync(url, file, hash, payload.Length, payload.Length, null, default);
            Check(requests == 2 && FileTransaction.Hash(file) == hash, "resumed transfer verifies complete pinned SHA-256 before use"); File.Delete(file);
            requests = 0;
            using var restartHttp = new HttpClient(new Handler(request => {
                if (request.RequestUri!.Host == "github.com") return Redirect();
                var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(requests++ == 0 ? payload[..300000] : payload) };
                response.Content.Headers.ContentLength = payload.Length; return response;
            }));
            await new VerifiedAssetDownloader(restartHttp).DownloadAsync(url, file, hash, payload.Length, payload.Length, null, default);
            Check(requests == 2 && FileTransaction.Hash(file) == hash, "server ignoring Range restarts safely rather than appending duplicate bytes"); File.Delete(file);
            requests = 0;
            using var noRangeHttp = new HttpClient(new Handler(request => {
                if (request.RequestUri!.Host == "github.com") return Redirect();
                if (++requests == 2) return new(HttpStatusCode.NotImplemented);
                var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(requests == 1 ? payload[..300000] : payload) };
                response.Content.Headers.ContentLength = payload.Length; return response;
            }));
            await new VerifiedAssetDownloader(noRangeHttp).DownloadAsync(url, file, hash, payload.Length, payload.Length, null, default);
            Check(requests == 3 && FileTransaction.Hash(file) == hash, "download source rejecting Range with 501 falls back to a full verified transfer"); File.Delete(file);
            await Reject(() => downloader.DownloadAsync(url, file, new string('0', 64), payload.Length, payload.Length, null, default), "corrupted asset SHA-256 rejected");
            Check(!File.Exists(file), "hash failure removes untrusted partial asset");
            await Reject(() => downloader.DownloadAsync(url, file, hash, payload.Length, payload.Length + 1, null, default), "release length mismatch rejected before extraction");
            Check(!File.Exists(file), "length failure leaves no asset");
            using var cancellation = new CancellationTokenSource();
            await Reject(() => downloader.DownloadAsync(url, file, hash, payload.Length, payload.Length,
                new InlineProgress(p => { if (p.BytesReceived > 0) cancellation.Cancel(); }), cancellation.Token), "cancellation interrupts download");
            Check(!File.Exists(file), "cancelled download removes partial file");
            using var redirectHttp = new HttpClient(new Handler(_ => new(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://github.com.attacker.invalid/payload") } }));
            await Reject(() => new VerifiedAssetDownloader(redirectHttp).DownloadAsync(url, file, hash, payload.Length, payload.Length, null, default), "untrusted redirect rejected");
            Check(!VerifiedAssetDownloader.IsAllowed(new Uri("http://github.com/file")) && !VerifiedAssetDownloader.IsAllowed(new Uri("https://user@github.com/file"))
                && !VerifiedAssetDownloader.IsAllowed(new Uri("https://github.com:444/file")), "HTTPS, credentials and port constrained");
            Check(new DeploymentProgress("", true, "下载", 5, 10).Percent == 50 && new DeploymentProgress("", false, "安装", 5, 10).Percent == null,
                "only measured downloads display percentages, script stages remain indeterminate");

            int active = 0, peak = 0, parts = 0; bool truncate = true;
            using var parallelHttp = new HttpClient(new AsyncHandler(async (request, token) => {
                if (request.RequestUri!.Host == "github.com") {
                    Check(request.Headers.Range == null, "parallel discovery never sends Range to github.com"); return Redirect();
                }
                if (request.Method == HttpMethod.Head) return new(HttpStatusCode.OK);
                var range = request.Headers.Range!.Ranges.Single();
                int from = (int)range.From!.Value, to = (int)range.To!.Value;
                if (to > 0) {
                    parts++; int current = Interlocked.Increment(ref active); peak = Math.Max(peak, current);
                    try { await Task.Delay(50, token); } finally { Interlocked.Decrement(ref active); }
                }
                int end = to + 1;
                if (truncate && from == 0 && to > 0) { end = 50000; truncate = false; }
                var response = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(payload[from..end]) };
                response.Content.Headers.ContentLength = to - from + 1;
                response.Content.Headers.ContentRange = new(from, to, payload.Length); return response;
            }));
            await new VerifiedAssetDownloader(parallelHttp, 1).DownloadAsync(url, file, hash, payload.Length, payload.Length, null, default);
            Check(FileTransaction.Hash(file) == hash && peak == 4 && parts == 5, "four parallel ranges plus per-part resume produce exact pinned asset"); File.Delete(file);
            bool ignoreRanges = false;
            using var rangeFallback = new HttpClient(new Handler(request => {
                if (request.RequestUri!.Host == "github.com") return Redirect();
                if (request.Method == HttpMethod.Head) return new(HttpStatusCode.OK);
                ignoreRanges |= request.Headers.Range != null;
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
            }));
            await new VerifiedAssetDownloader(rangeFallback, 1).DownloadAsync(url, file, hash, payload.Length, payload.Length, null, default);
            Check(ignoreRanges && FileTransaction.Hash(file) == hash, "range probe unsupported safely falls back to full single transfer"); File.Delete(file);
            using var badRange = new HttpClient(new Handler(request => {
                if (request.RequestUri!.Host == "github.com") return Redirect();
                if (request.Method == HttpMethod.Head) return new(HttpStatusCode.OK);
                var range = request.Headers.Range!.Ranges.Single();
                long from = range.From!.Value, to = range.To!.Value;
                var response = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(payload[(int)from..((int)to + 1)]) };
                response.Content.Headers.ContentRange = new(from, to, to == 0 ? payload.Length : payload.Length + 1); return response;
            }));
            await Reject(() => new VerifiedAssetDownloader(badRange, 1).DownloadAsync(url, file, hash, payload.Length, payload.Length, null, default), "incorrect parallel total rejected");
            Check(!File.Exists(file), "range failure waits for all workers and removes preallocated file");
            byte[] slicePayload = payload[1111..555555];
            string sliceHash = Convert.ToHexString(SHA256.HashData(slicePayload));
            using var sliceHttp = new HttpClient(new Handler(request => {
                if (request.RequestUri!.Host == "github.com") return Redirect();
                if (request.Method == HttpMethod.Head) return new(HttpStatusCode.OK);
                var range = request.Headers.Range!.Ranges.Single(); int from = (int)range.From!.Value, to = (int)range.To!.Value;
                Check(from >= 1111 && to < 555555, "runtime-only request stays inside pinned compressed DLL slice");
                var response = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(payload[from..(to + 1)]) };
                response.Content.Headers.ContentRange = new(from, to, payload.Length); return response;
            }));
            Check(await new VerifiedAssetDownloader(sliceHttp).DownloadSliceAsync(url, file, sliceHash, slicePayload.Length, 1111, payload.Length, null, default)
                && FileTransaction.Hash(file) == sliceHash, "offset ranges download only required DLL data and validate independent fixed SHA-256");
            File.Delete(file);
            Check(!await new VerifiedAssetDownloader(rangeFallback).DownloadSliceAsync(url, file, sliceHash, slicePayload.Length, 1111, payload.Length, null, default)
                && !File.Exists(file), "runtime-only range unsupported returns explicit full-package fallback without invalid output");
            await Reject(() => new VerifiedAssetDownloader(sliceHttp).DownloadSliceAsync(url, file, hash, slicePayload.Length, 1111, payload.Length, null, default), "runtime-only wrong digest rejected");
            Check(!File.Exists(file), "runtime-only digest rejection removes compressed payload");
            using var parallelCancellation = new CancellationTokenSource();
            await Reject(() => new VerifiedAssetDownloader(parallelHttp, 1).DownloadAsync(url, file, hash, payload.Length, payload.Length,
                new InlineProgress(p => { if (p.BytesReceived > 0) parallelCancellation.Cancel(); }), parallelCancellation.Token), "parallel cancellation interrupts active workers");
            Check(!File.Exists(file), "parallel cancellation leaves no writing workers or partial file");
            using var swappedHttp = new HttpClient(new Handler(request => request.RequestUri!.AbsolutePath.Contains("Coolaid003")
                ? new(HttpStatusCode.OK) { Content = new StringContent("[]") } : new(HttpStatusCode.NotFound)));
            var swapped = await new SwapperSourceService(swappedHttp).CheckAsync();
            Check(swapped.Message.Contains("暂无") && swapped.Message.Contains("404") && swapped.Message.Contains("不自动"), "preferred Swapper missing assets explained without silently selecting fallback");
            using var newReleaseHttp = new HttpClient(new Handler(_ => new(HttpStatusCode.OK) { Content = new StringContent("[{\"draft\":false,\"assets\":[{\"name\":\"swapper.zip\"}]}]") }));
            Check((await new SwapperSourceService(newReleaseHttp).CheckAsync()).Message.Contains("尚未固定审阅摘要"), "future unreviewed Swapper assets never auto-executed or trusted");

            string fixture = RuntimeFixture(root), archivePath = Path.Combine(root, "community.zip");
            await Reject(() => CompatibilityRuntimeService.ExtractSliceAsync(fixture, root, default), "untrusted runtime-only compressed data rejected before extraction");
            void MakeZip(string[] names) {
                if (File.Exists(archivePath)) File.Delete(archivePath);
                using var zip = ZipFile.Open(archivePath, ZipArchiveMode.Create);
                foreach (string name in names) zip.CreateEntryFromFile(fixture, name);
            }
            MakeZip(["nvngx_dlssnr.dll", "dxgi.dll", "../escaped.dll", "setup.exe"]);
            string destination = Path.Combine(root, "extracted"); Directory.CreateDirectory(destination);
            string extracted = await CompatibilityRuntimeService.ExtractAsync(archivePath, destination, default);
            Check(FileTransaction.Hash(extracted) == FileTransaction.Hash(fixture) && Directory.GetFiles(destination).Length == 1 && !File.Exists(Path.Combine(root, "escaped.dll")),
                "only root neural DLL extracted; proxy, installer and traversal entries ignored");
            File.Delete(extracted);
            MakeZip(["nvngx_dlssnr.dll", "NVNGX_DLSSNR.DLL"]);
            await Reject(() => CompatibilityRuntimeService.ExtractAsync(archivePath, destination, default), "ambiguous duplicate neural DLL rejected");
            MakeZip(["nested/nvngx_dlssnr.dll"]);
            await Reject(() => CompatibilityRuntimeService.ExtractAsync(archivePath, destination, default), "unexpected archive layout rejected");
            MakeZip(["nvngx_dlssnr.dll"]);
            var service = new CompatibilityRuntimeService(Path.Combine(root, "cache")) {
                RuntimeDigest = FileTransaction.Hash(fixture),
                DownloadSlice = (_, _, _, _, _, _, _, _) => Task.FromResult(false),
                Download = (address, path, digest, limit, length, progress, token) => {
                    Check(address == CompatibilityRuntimeService.AssetUrl && digest == CompatibilityRuntimeService.AssetHash && length == CompatibilityRuntimeService.DownloadBytes,
                        "community acquisition pins reviewed owner, tag, asset size and hash");
                    File.Copy(archivePath, path); return Task.CompletedTask;
                }
            };
            var result = await service.AcquireAsync();
            Check(File.Exists(result.Path) && File.Exists(result.LogPath) && !Directory.GetFiles(Path.GetDirectoryName(result.Path)!, "*.zip").Any(),
                "successful acquisition keeps source evidence and DLL, deletes large archive");
            service.Download = (_, _, _, _, _, _, _) => throw new Exception("cache hit must not download");
            Check((await service.AcquireAsync()).Path == result.Path, "cached runtime SHA-256 revalidated and avoids duplicate large downloads");
            File.WriteAllText(result.Path, "corrupt");
            service.Download = (_, path, _, _, _, _, _) => { File.WriteAllText(path, "partial"); throw new IOException("fixture failure"); };
            await Reject(() => service.AcquireAsync(), "acquisition errors remain readable");
            Check(!Directory.GetFiles(Path.Combine(root, "cache"), "*.zip", SearchOption.AllDirectories).Any(), "failed acquisition removes archive but retains log");
            MakeZip(["Swapper/payload/nvngx_dlssnr.dll", "../proxy.dll", "install.exe"]);
            var imported = await service.ImportAsync(archivePath);
            Check(FileTransaction.Hash(imported.Path) == FileTransaction.Hash(fixture) && Directory.GetFiles(Path.GetDirectoryName(imported.Path)!, "*.dll").Length == 1,
                "Swapper nested ZIP imports unique runtime without unpacking installers or archive paths");
            MakeZip(["a/nvngx_dlssnr.dll", "b/nvngx_dlssnr.dll"]);
            await Reject(() => service.ImportAsync(archivePath), "Swapper multiple runtime versions require explicit DLL choice");
            var localImport = await service.ImportAsync(fixture);
            Check(FileTransaction.Hash(localImport.Path) == FileTransaction.Hash(fixture), "local DLL import copies and validates without changing original");
            string largeRuntime = RuntimeFixture(Path.Combine(root, "large"));
            using (var sparse = new FileStream(largeRuntime, FileMode.Open, FileAccess.Write)) sparse.SetLength(276162560);
            Check(DeploymentService.ValidateNeuralRuntime(largeRuntime).Length == 64, "actual 263 MiB community runtime accepted by bounded x64 validation");
            string log = Path.Combine(root, "install.log");
            File.WriteAllText(log, "[FAIL] nvngx_dlssnr.dll: download failed.");
            Check(DeploymentService.InstallerFailure(log, 1).Contains("下载兼容运行库"), "missing neural dependency points user to recovery action");
            File.WriteAllText(log, "[FAIL] Vulkan: cannot add the game to ReShadeApps.ini without administrator rights (-NoElevate).");
            Check(DeploymentService.InstallerFailure(log, 1).Contains("修复依赖"), "Vulkan registration failure explains repair action");
            string script = Path.Combine(root, "output.ps1"), liveLog = Path.Combine(root, "live.log");
            File.WriteAllText(script, "Write-Output 'downloads start'; Start-Sleep -Milliseconds 800; [Console]::Error.WriteLine('stderr drained'); exit 0");
            File.WriteAllText(liveLog, "");
            var start = new System.Diagnostics.ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
            foreach (string argument in new[] { "-NoProfile", "-NonInteractive", "-File", script }) start.ArgumentList.Add(argument);
            var first = new TaskCompletionSource<DeploymentProgress>(TaskCreationOptions.RunContinuationsAsynchronously);
            var running = DeploymentService.RunPowerShell(start, liveLog, new InlineProgress(p => first.TrySetResult(p)));
            try {
                var firstProgress = await first.Task.WaitAsync(TimeSpan.FromSeconds(10));
                string live;
                using (var read = new StreamReader(new FileStream(liveLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) live = read.ReadToEnd();
                Check(!running.IsCompleted && !firstProgress.CanCancel && live.Contains("downloads start"),
                    "installer progress and flushed logs arrive before process exit without permitting forced cancellation");
                Check(await running == 0 && File.ReadAllText(liveLog).Contains("stderr drained"), "installer drains both pipes and preserves readable final log");
            } finally { await running; }
        } finally { Directory.Delete(root, true); }
    }
}

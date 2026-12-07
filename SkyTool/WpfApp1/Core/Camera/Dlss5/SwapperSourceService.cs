using System.Net;
using System.Text.Json;

namespace Sky.Camera.Dlss5;

public sealed record SwapperSourceReport(string Message, string SourcePage, string LogPath = "");

/// <summary>优先核对用户指定的 Swapper 来源；发布元数据不作为执行未审阅二进制的许可。</summary>
public sealed class SwapperSourceService
{
    public const string SourcePage = "https://github.com/Coolaid003/DLSS5-Swapper";
    private static readonly HttpClient Shared = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
    private readonly HttpClient _http;
    private readonly string _logs;
    internal SwapperSourceService(HttpClient? http = null, string? logs = null)
    { _http = http ?? Shared; _logs = logs ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkySaki", "SkyCamera", "DLSS5", "logs"); }

    public async Task<SwapperSourceReport> CheckAsync(CancellationToken token = default)
    {
        var messages = new List<string>();
        foreach (string owner in new[] { "Coolaid003", "rakanki911" }) {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{owner}/DLSS5-Swapper/releases?per_page=5");
            request.Headers.UserAgent.ParseAdd("SkyCamera-DLSS5/0.8");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            try {
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound) { messages.Add(owner + "：仓库或发布页不可用（404）。"); continue; }
                response.EnsureSuccessStatusCode();
                // 限制元数据大小，不跟随第三方下载链接，不执行仓库脚本。
                await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                using var buffer = new MemoryStream(); byte[] block = new byte[8192]; int count;
                while ((count = await source.ReadAsync(block, token).ConfigureAwait(false)) > 0) {
                    if (buffer.Length + count > 2 * 1024 * 1024) throw new IOException("发布信息超出大小限制。");
                    buffer.Write(block, 0, count);
                }
                using var data = JsonDocument.Parse(buffer.ToArray());
                if (data.RootElement.ValueKind != JsonValueKind.Array) throw new IOException("发布信息格式异常。");
                bool assets = data.RootElement.EnumerateArray().Any(r =>
                    r.TryGetProperty("draft", out var draft) && !draft.GetBoolean() &&
                    r.TryGetProperty("assets", out var items) && items.GetArrayLength() > 0);
                messages.Add(owner + (assets ? "：存在发布资产，尚未固定审阅摘要；可从来源页自行取得 ZIP / DLL 后导入。" : "：暂无可下载的 Release 资产；源码 ZIP 不包含运行库。"));
            } catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested) {
                messages.Add(owner + "：检查失败（" + ex.Message + "），无法确认是否有发布包。");
            }
        }
        string message = string.Join("\n", messages) + "\n不自动改用其他社区来源。也可导入已取得的 Swapper ZIP 或 DLL，继续使用 Feeder Vulkan 层部署。";
        Directory.CreateDirectory(_logs); string log = Path.Combine(_logs, "swapper-source-" + Guid.NewGuid().ToString("N") + ".log");
        await File.WriteAllTextAsync(log, $"UTC: {DateTime.UtcNow:O}\n{SourcePage}\nhttps://github.com/rakanki911/DLSS5-Swapper\n{message}\n", token).ConfigureAwait(false);
        return new(message, SourcePage, log);
    }
}

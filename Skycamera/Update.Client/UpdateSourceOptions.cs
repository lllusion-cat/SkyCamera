using SkyCamera.Update;
namespace SkyCamera.Update.Client;

public sealed class UpdateSourceOptions
{
    public const string DefaultRepository = "lllusion-cat/SkyCamera-Update";
    public const string DefaultManifestUrl = "https://github.com/" + DefaultRepository + "/releases/latest/download/version.json";
    public static string[] DefaultProxyPrefixes => ["https://gh-proxy.com/", "https://ghproxy.net/", "https://ghproxy.homeboyc.cn/"];
    public string ManifestUrl { get; set; } = DefaultManifestUrl;
    public string[] ProxyPrefixes { get; set; } = DefaultProxyPrefixes;
    public bool DirectFirst { get; set; } = true;
    public int ManifestTimeoutSeconds { get; set; } = 15;
    public int FileTimeoutSeconds { get; set; } = 300;
    public void Validate()
    {
        GitHubReleaseUrl.ValidateAsset(ManifestUrl, allowLatest: true);
        if (ProxyPrefixes is null || ProxyPrefixes.Length > 5 || ManifestTimeoutSeconds is < 2 or > 120 || FileTimeoutSeconds is < 5 or > 1800)
            throw new InvalidDataException("更新代理或超时配置无效。");
        foreach (string prefix in ProxyPrefixes)
            if (!Uri.TryCreate(prefix, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.UserInfo.Length != 0
                || uri.Query.Length != 0 || uri.Fragment.Length != 0 || !prefix.EndsWith('/'))
                throw new InvalidDataException("代理前缀需为以 / 结尾的 HTTPS 地址。");
    }
    public bool UpgradePlaceholderSource()
    {
        if (!string.IsNullOrWhiteSpace(ManifestUrl) && !ManifestUrl.StartsWith("https://github.com/OWNER/REPO/releases/", StringComparison.OrdinalIgnoreCase)) return false;
        ManifestUrl = DefaultManifestUrl;
        if (ProxyPrefixes is null || ProxyPrefixes.Length == 0 || ProxyPrefixes.All(p => Uri.TryCreate(p, UriKind.Absolute, out var uri) && uri.Host.EndsWith(".example", StringComparison.OrdinalIgnoreCase)))
            ProxyPrefixes = DefaultProxyPrefixes;
        return true;
    }
    public IEnumerable<string> Candidates(string canonicalUrl, string? preferredPrefix = null)
    {
        var routes = DirectFirst ? new[] { "" }.Concat(ProxyPrefixes) : ProxyPrefixes.Concat(new[] { "" });
        string[] prefixes = routes.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (preferredPrefix is not null && prefixes.Contains(preferredPrefix, StringComparer.OrdinalIgnoreCase)) yield return preferredPrefix + canonicalUrl;
        foreach (string prefix in prefixes)
            if (!string.Equals(prefix, preferredPrefix, StringComparison.OrdinalIgnoreCase)) yield return prefix + canonicalUrl;
    }
}

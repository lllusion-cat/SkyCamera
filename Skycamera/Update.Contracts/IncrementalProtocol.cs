namespace SkyCamera.Update;

public sealed record RemoteFile(string Path, long Length, string Sha256, string Url);

// Application extension inside a standard GeneralUpdate OSS version record.
public sealed record OssReleaseMetadata(int Schema, string ApplicationId, string ReleaseId, string Version,
    string EntryPoint, int MinimumUpdaterProtocol, RemoteFile[] Files)
{
    public const int Protocol = 1;
    public ReleaseManifest Manifest => new(1, ReleaseId, Version, EntryPoint,
        Files.Select(f => new PackageFile(f.Path, f.Length, f.Sha256)).ToArray());
    public void Validate()
    {
        if (Schema != 1 || ApplicationId != "SkyCamera" || MinimumUpdaterProtocol is < 1 or > Protocol || Files is null)
            throw new InvalidDataException("在线更新协议不兼容，请下载完整安装包。");
        if (Files.Any(f => f is null)) throw new InvalidDataException("在线更新包含空文件项。");
        Manifest.Validate();
        foreach (var file in Files) GitHubReleaseUrl.ValidateAsset(file.Url);
    }
}

public static class GitHubReleaseUrl
{
    public static Uri ValidateAsset(string url, bool allowLatest = false)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != "github.com"
            || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidDataException("更新来源必须是 GitHub 公开 Release 的 HTTPS 下载地址。");
        string[] parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 6 || parts[2] != "releases" || (parts[3] != "download" && !(allowLatest && parts[3] == "latest" && parts[4] == "download")))
            throw new InvalidDataException("更新地址必须指向 Release 附件。");
        return uri;
    }
}

public sealed record PreparedIncrementalUpdate(int Schema, string BaseReleaseId, ReleaseManifest Release, string[] DownloadedFiles)
{
    public void Validate()
    {
        if (Schema != 1 || Release is null || DownloadedFiles is null || string.IsNullOrWhiteSpace(BaseReleaseId))
            throw new InvalidDataException("增量更新任务无效。");
        SafePath.ValidateRelative(BaseReleaseId);
        if (BaseReleaseId.Contains('/')) throw new InvalidDataException("基础版本标识无效。");
        Release.Validate();
        var names = Release.Files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in DownloadedFiles)
            if (!names.Contains(path) || !seen.Add(path)) throw new InvalidDataException("增量文件不在目标清单中或重复。");
    }
}

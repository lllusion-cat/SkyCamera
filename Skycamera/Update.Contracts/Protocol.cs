using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
namespace SkyCamera.Update;

public sealed record PackageFile(string Path, long Length, string Sha256);
public sealed record ReleaseManifest(int Schema, string ReleaseId, string Version, string EntryPoint, PackageFile[] Files)
{
    public const int SupportedSchema = 1;
    public void Validate()
    {
        if (Schema != SupportedSchema) throw new InvalidDataException("更新包协议不兼容，请使用新版安装程序。");
        if (string.IsNullOrWhiteSpace(ReleaseId) || ReleaseId.Length > 100 || ReleaseId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_' and not '.'))
            throw new InvalidDataException("发布标识无效。");
        if (ReleaseId is "." or ".." || !System.Version.TryParse(Version, out _)) throw new InvalidDataException("版本信息无效。");
        if (EntryPoint != "SkyCamera.exe" || Files is null || Files.Length is < 1 or > 6000) throw new InvalidDataException("更新包入口或文件数量无效。");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var file in Files)
        {
            if (file is null) throw new InvalidDataException("更新清单包含空文件项。");
            SafePath.ValidateRelative(file.Path);
            if (file.Path.Equals("release.json", StringComparison.OrdinalIgnoreCase) || !names.Add(file.Path.Replace('\\', '/'))
                || file.Length < 0 || file.Length > 1024L * 1024 * 1024 || file.Sha256 is null || file.Sha256.Length != 64 || !file.Sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException("更新包文件清单无效或包含重复文件。");
            total = checked(total + file.Length);
        }
        foreach (string name in names)
        {
            int separator = name.LastIndexOf('/');
            while (separator >= 0)
            {
                if (names.Contains(name[..separator])) throw new InvalidDataException("更新清单存在文件与文件夹路径冲突。");
                separator = name.LastIndexOf('/', separator - 1);
            }
        }
        if (total > 3L * 1024 * 1024 * 1024 || !names.Contains(EntryPoint)) throw new InvalidDataException("更新包体积或入口无效。");
    }
}
public sealed record ActiveRelease(int Schema, string ReleaseId, string Version);
public sealed record RunningInstance(int ProcessId, long CreatedUtcTicks, string ImagePath, string SessionId);
public sealed record ShutdownRequest(string TransactionId);
public sealed record ReleaseReceipt(string TransactionId, RunningInstance Instance, bool Released);
public sealed record UpdateJournal(string TransactionId, string Stage, string? PreviousRelease, string CandidateRelease, string? Error = null);

public static class UpdateJson
{
    public static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? throw new InvalidDataException("更新文件为空：" + path);
    public static void WriteAtomic<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            { JsonSerializer.Serialize(stream, value, Options); stream.Flush(true); }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
public static class SafePath
{
    public static void ValidateRelative(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.Contains(':') || path.Contains('\\') || path.Contains('\0'))
            throw new InvalidDataException("更新路径无效。");
        foreach (string part in path.Split('/'))
        {
            string stem = part.Split('.')[0];
            if (part is "" or "." or ".." || part.EndsWith('.') || part.EndsWith(' ') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" }.Contains(stem, StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("更新路径包含不允许的目录或文件名。");
        }
    }
    public static string Under(string root, string relative)
    {
        ValidateRelative(relative);
        string fullRoot = Path.GetFullPath(root);
        string result = Path.GetFullPath(Path.Combine(fullRoot, relative));
        if (!result.StartsWith(fullRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("更新路径越界。");
        for (string? current = result; current is not null; current = Path.GetDirectoryName(current))
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("更新目录不能包含重解析点：" + current);
        return result;
    }
}
public static class ReleaseVerifier
{
    public static ReleaseManifest Verify(string folder)
    {
        var manifest = UpdateJson.Read<ReleaseManifest>(SafePath.Under(folder, "release.json")); manifest.Validate();
        var expected = manifest.Files.Select(f => f.Path).Append("release.json").ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(folder, path).Replace('\\', '/');
            SafePath.Under(folder, relative);
            if (!Directory.Exists(path) && !expected.Contains(relative)) throw new InvalidDataException("存在未列入清单的文件：" + relative);
        }
        foreach (var file in manifest.Files)
        {
            string path = SafePath.Under(folder, file.Path);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length != file.Length || !Convert.ToHexString(SHA256.HashData(stream)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新文件校验失败：" + file.Path);
        }
        return manifest;
    }
}
public static class InstallationGate
{
    public static FileStream Enter(string root, TimeSpan timeout)
    {
        string path = SafePath.Under(root, ".updates/install.lock"); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var clock = Stopwatch.StartNew();
        while (true)
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (clock.Elapsed < timeout) { Thread.Sleep(100); }
        }
    }
    public static bool IsAlive(RunningInstance instance)
    {
        try
        {
            using var process = Process.GetProcessById(instance.ProcessId);
            return !process.HasExited && process.StartTime.ToUniversalTime().Ticks == instance.CreatedUtcTicks
                && string.Equals(ProcessImagePath.Read(instance.ProcessId), instance.ImagePath, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        // An inaccessible process must block installation, not be assumed dead.
    }
}

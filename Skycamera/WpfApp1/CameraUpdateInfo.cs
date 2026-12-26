using System.IO;
using System.Text.Json;
using System.Windows;

namespace WpfApp1;

internal sealed class CameraUpdateNoticeStore(string file = null)
{
    private readonly string _file = file ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SkySaki", "SkyCamera", "updates.json");
    private HashSet<string> Read()
    {
        try { return JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(_file)) ?? new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { SkyCameraDebug.Exception("updates.read-failed", ex); return new(); }
    }
    internal bool HasSeen(string version) => Read().Contains(version);
    internal void MarkSeen(string version)
    {
        var versions = Read(); versions.Add(version);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_file)));
        string temporary = _file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(versions));
            File.Move(temporary, _file, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

internal static class CameraUpdateInfo
{
    internal static string Changelog
    {
        get
        {
            using var resource = typeof(CameraUpdateInfo).Assembly.GetManifestResourceStream("SkyCamera.CHANGELOG.md")
                ?? throw new InvalidDataException("未找到程序内置更新日志。");
            using var reader = new StreamReader(resource);
            // 窗口只展示最近三次更新；完整历史继续随程序打包。
            int entries = 0;
            return string.Join("\n", reader.ReadToEnd().Replace("{{VERSION}}", AppInformation.Version).Split('\n')
                .TakeWhile(line => !line.StartsWith("## ") || ++entries <= 3)).TrimEnd();
        }
    }
    internal static bool Show(Window owner, bool onlyIfNew = false, CameraUpdateNoticeStore store = null)
    {
        store ??= new();
        if (onlyIfNew && store.HasSeen(AppInformation.Version)) return false;
        var window = new UpdateInformationWindow(store) { Owner = owner };
        SkyCameraDebug.Record("updates.opened", new { Version = AppInformation.Version, Automatic = onlyIfNew });
        window.ShowDialog();
        return true;
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace InfiniteEnergy.Camera;

internal sealed class CameraMediaPathStore(string file = null)
{
    private readonly string _file = file ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SkySaki", "SkyCamera", "media-paths.json");
    internal string Error { get; private set; } = "";
    private sealed class Settings
    {
        public string LastInstallation { get; set; } = "";
        public Dictionary<string, CameraMediaPaths> Installations { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
    internal string LastInstallation => Read().LastInstallation;
    internal CameraMediaPaths Load(string installation) => Read().Installations.GetValueOrDefault(Key(installation)) ?? new();
    internal CameraMediaPaths Save(string installation, CameraMediaPaths paths)
    {
        string key = Key(installation);
        var normalized = new CameraMediaPaths(Normalize(paths.Photos), Normalize(paths.Videos));
        var settings = Read(strict: true);
        settings.Installations[key] = normalized; settings.LastInstallation = key;
        string parent = Path.GetDirectoryName(Path.GetFullPath(_file));
        Directory.CreateDirectory(parent);
        string temporary = _file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, _file, true); Error = "";
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return normalized;
    }
    private Settings Read(bool strict = false)
    {
        try
        {
            if (!File.Exists(_file)) { Error = ""; return new(); }
            var value = JsonSerializer.Deserialize<Settings>(File.ReadAllText(_file));
            if (value?.Installations == null || value.LastInstallation == null)
                throw new InvalidDataException("媒体路径设置内容无效。");
            value.Installations = new(value.Installations, StringComparer.OrdinalIgnoreCase);
            value.LastInstallation = Key(value.LastInstallation);
            foreach (var pair in value.Installations)
            {
                Key(pair.Key);
                if (pair.Value == null) throw new InvalidDataException("媒体路径设置内容无效。");
                Normalize(pair.Value.Photos); Normalize(pair.Value.Videos);
            }
            Error = ""; return value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            Error = ex.Message;
            if (strict) throw new InvalidDataException("无法读取原有媒体路径设置，未覆盖文件：" + ex.Message, ex);
            return new();
        }
    }
    private static string Key(string installation) => string.IsNullOrWhiteSpace(installation) ? "" : Normalize(installation);
    private static string Normalize(string value)
    {
        value = (value ?? "").Trim().Trim('"');
        if (value.Length == 0) return "";
        if (!Path.IsPathFullyQualified(value) || value.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            throw new ArgumentException("请填写完整的文件夹路径，例如 D:\\Sky\\images；也可以留空。");
        return Path.GetFullPath(value);
    }
}

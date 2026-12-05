using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace InfiniteEnergy.Camera;

// Virtual key codes keep saved preferences independent of the UI framework.
internal sealed record CameraKeyChord(int Key, int Modifiers)
{
    internal void Validate()
    {
        if (Key is < 8 or > 254 || Modifiers is < 0 or > 7
            || Key is 16 or 17 or 18 or 27 or 91 or 92 or 93 or >= 160 and <= 165)
            throw new InvalidDataException("此按键不能设置；修饰键需与其他键组合，Esc 用于取消录入。");
        if ((Modifiers & 2) != 0 && Key is 9 or 115
            || (Modifiers & 1) != 0 && (Key == 27 || (Modifiers & 2) != 0 && Key == 46))
            throw new InvalidDataException("不能使用系统保留的组合键。");
    }
    internal uint Packed => (uint)(Key | Modifiers << 8);
}

internal sealed class CameraHotkeyStore(string file = null)
{
    private readonly string _file = file ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SkySaki", "SkyCamera", "hotkeys.json");
    internal string Error { get; private set; } = "";
    private sealed record Settings(int Version, Dictionary<string, CameraKeyChord> Bindings);
    internal Dictionary<string, CameraKeyChord> Load()
    {
        try
        {
            if (!File.Exists(_file)) { Error = ""; return new(StringComparer.Ordinal); }
            if (new FileInfo(_file).Length > 131072) throw new InvalidDataException("快捷键设置文件过大。");
            var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(_file));
            if (settings?.Version != 1 || settings.Bindings == null) throw new InvalidDataException("快捷键设置格式无效。");
            Validate(settings.Bindings); Error = "";
            return new(settings.Bindings, StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
        { Error = ex.Message; return new(StringComparer.Ordinal); }
    }
    internal void Save(IReadOnlyDictionary<string, CameraKeyChord> bindings)
    {
        // Never overwrite an unreadable preference file with a partial/default map.
        Load();
        if (Error.Length > 0) throw new InvalidDataException("原有快捷键读取失败，未覆盖文件：" + Error);
        Validate(bindings);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_file))!);
        string temporary = _file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new Settings(1, new(bindings)), new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, _file, true); Error = "";
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private static void Validate(IReadOnlyDictionary<string, CameraKeyChord> bindings)
    {
        if (bindings.Count > 256) throw new InvalidDataException("快捷键数量超过限制。");
        foreach (var pair in bindings)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Length > 100 || pair.Value == null)
                throw new InvalidDataException("快捷键设置内容无效。");
            pair.Value.Validate();
        }
        if (bindings.Values.Distinct().Count() != bindings.Count) throw new InvalidDataException("快捷键存在重复绑定。");
    }
}

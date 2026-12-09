using System.IO;
using System.Text;

namespace Sky.Camera.ReShade;

/// <summary>仅部署本程序的 Add-on 与预设。官方 Vulkan 运行库和效果库由官方安装器安装。</summary>
public static class ReShadeDeployment
{
    public const int SupportedApiVersion = 20;
    public const string OfficialDownloadPage = "https://reshade.me/#download";
    private static IEnumerable<string> Presets => ReShadePresets.FileNames;
    private static IEnumerable<string> Effects => ReShadePresets.RequiredEffectFiles;

    public static string DescribeMissingDependencies(string gameExecutable)
        => Inspect(gameExecutable).Message;

    public static ReShadeDependencies Inspect(string gameExecutable)
    {
        string root = GameRoot(gameExecutable);
        var config = Ini.Load(Path.Combine(root, "ReShade.ini"));
        string addon = Resolve(root, config.Get("ADDON", "AddonPath") ?? ".");
        var missing = new List<string>();
        bool runtime = ReShadeDependencyInstaller.IsRuntimeInstalled(gameExecutable);
        if (!runtime) missing.Add("ReShade 6.8.0 完整支持版 Vulkan 运行库");
        if (!File.Exists(Path.Combine(root, "ReShade.ini"))) missing.Add("ReShade 安装配置");
        if (!File.Exists(Path.Combine(addon, "SkyCamera.ReShade.addon64")) && !File.Exists(Path.Combine(addon, "SkyCamera.ReShade.addon"))) missing.Add("SkyCamera Add-on");
        if (Presets.Any(name => !File.Exists(Path.Combine(addon, "SkyCamera", "Presets", name)))) missing.Add("七个滤镜预设");
        var searchPaths = (config.Get("GENERAL", "EffectSearchPaths") ?? @".\reshade-shaders\Shaders\**")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var search in searchPaths) {
            string directory = Resolve(root, search.Replace("**", "").TrimEnd('\\', '/'));
            if (!Directory.Exists(directory)) continue;
            foreach (string effect in Effects)
                if (Directory.EnumerateFiles(directory, effect, new EnumerationOptions { RecurseSubdirectories = search.Contains("**"), IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Any()) found.Add(effect);
        }
        if (Effects.Any(effect => !found.Contains(effect)) || !found.Contains("ReShade.fxh") || !found.Contains("ReShadeUI.fxh") || !found.Contains("qUINT_common.fxh")) missing.Add("SweetFX / qUINT 效果库及公共头文件");
        return new(missing.ToArray(), runtime, missing.Count == 0
            ? "依赖已安装；当前游戏若尚未连接，请重启游戏加载 Vulkan ReShade 和 Add-on。"
            : "缺少：" + string.Join("、", missing) + "。启用时可确认自动下载安装；安装后须重启游戏。");
    }

    public static string DeployAddon(string gameExecutable, string payloadDirectory)
    {
        string root = GameRoot(gameExecutable);
        string configPath = Path.Combine(root, "ReShade.ini");
        var config = Ini.Load(configPath);
        string addonPath = config.Get("ADDON", "AddonPath") ?? @".\addons";
        string destination = Resolve(root, addonPath);
        // 只维护所选游戏目录。外置/链接目录需要用户按自己的安装方式手动复制。
        EnsureInside(root, destination);
        string source = Path.Combine(payloadDirectory, "SkyCamera.ReShade.addon64");
        foreach (string path in new[] { source }.Concat(Presets.Select(name => Path.Combine(payloadDirectory, "Presets", name))))
            if (!File.Exists(path)) throw new FileNotFoundException("发布包缺少 ReShade 部署文件，请重新完整解压程序。", path);
        string bundled = Path.Combine(payloadDirectory, "Effects");
        var bundledFiles = Directory.Exists(bundled) ? Directory.GetFiles(bundled,"*",SearchOption.AllDirectories) : Array.Empty<string>();
        foreach(string name in Effects)
            if(!bundledFiles.Any(file=>Path.GetFileName(file).Equals(name,StringComparison.OrdinalIgnoreCase)))
                throw new FileNotFoundException("发布包缺少内置滤镜效果，请重新完整解压程序。",name);
        string backup = Path.Combine(root, "SkyCamera-ReShade-Backup", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(backup);
        if (File.Exists(configPath)) File.Copy(configPath, Path.Combine(backup, "ReShade.ini"));
        Directory.CreateDirectory(destination);
        foreach (string name in new[] { "SkyCamera.ReShade.addon64", "SkyCamera.ReShade.addon" }) {
            string old = Path.Combine(destination, name);
            if (File.Exists(old)) File.Copy(old, Path.Combine(backup, name));
        }
        string presets = Path.Combine(destination, "SkyCamera", "Presets");
        EnsureInside(root, presets);
        Directory.CreateDirectory(presets);
        foreach (string name in Presets) {
            string target = Path.Combine(presets, name);
            if (File.Exists(target)) File.Copy(target, Path.Combine(backup, name));
            File.Copy(Path.Combine(payloadDirectory, "Presets", name), target, true);
        }
        // 着色器随程序离线提供，既有用户不必再次下载效果库。
        string effectRoot=Path.Combine(root,"reshade-shaders","SkyCamera");
        foreach(string file in bundledFiles) {
            string relative=Path.GetRelativePath(bundled,file),target=Path.Combine(effectRoot,relative);
            EnsureInside(root,target);Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if(File.Exists(target)) {
                string old=Path.Combine(backup,"effects",relative);Directory.CreateDirectory(Path.GetDirectoryName(old)!);File.Copy(target,old);
            }
            File.Copy(file,target,true);
        }
        File.Copy(source, Path.Combine(destination, "SkyCamera.ReShade.addon64"), true);
        // 同一 Add-on 的两个后缀不能同时被 ReShade 加载，重复版本移入备份。
        string duplicate = Path.Combine(destination, "SkyCamera.ReShade.addon");
        if (File.Exists(duplicate)) File.Move(duplicate, Path.Combine(backup, "duplicate.addon"));
        config.Set("ADDON", "AddonPath", addonPath);
        config.Set("GENERAL", "PerformanceMode", "0");
        config.Set("GENERAL", "LoadOnlyEnabledEffects", "0");
        string effectSearch=config.Get("GENERAL","EffectSearchPaths")??"";
        const string bundledSearch=@".\reshade-shaders\SkyCamera\Shaders\**";
        if(!effectSearch.Split(',',StringSplitOptions.TrimEntries).Contains(bundledSearch,StringComparer.OrdinalIgnoreCase))
            config.Set("GENERAL","EffectSearchPaths",string.IsNullOrWhiteSpace(effectSearch)?bundledSearch:effectSearch+","+bundledSearch);
        foreach (string key in new[] { "KeyOverlay", "KeyEffects", "KeyScreenshot" }) config.Set("INPUT", key, "0,0,0,0");
        // 外部控制无需首次教程。只禁用热键会让“按空键开始教程”横幅永久保留。
        config.Set("OVERLAY", "TutorialProgress", "4");
        config.Set("OVERLAY", "ShowPresetTransitionMessage", "0");
        config.Save(configPath);
        return "已部署 API 20 Add-on、七个预设、内置效果库和无叠加层配置，原文件已备份至：" + backup
            + "。这一步不安装 ReShade 运行库。请通过官方完整 Add-on 支持版为 Sky.exe 安装 Vulkan、SweetFX 和 qUINT，然后重启游戏。";
    }

    internal static string GameRoot(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !Path.GetFileName(path).Equals("Sky.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            throw new ArgumentException("请先选择实际运行的 Sky.exe。");
        return Path.GetDirectoryName(Path.GetFullPath(path))!;
    }
    private static string Resolve(string root, string path) => Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(root, path));
    internal static void EnsureInside(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar)) throw new IOException("Add-on 路径在游戏目录外，请按部署说明手动复制。");
        for (string? current = path; current != null && current.Length >= root.Length; current = Path.GetDirectoryName(current))
            if (Directory.Exists(current) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new IOException("部署目录包含链接，请按部署说明手动复制。");
    }

    internal sealed class Ini(List<string> lines)
    {
        public static Ini Load(string path) => new(File.Exists(path) ? File.ReadAllLines(path).ToList() : new());
        public string? Get(string section, string key)
        {
            string current = "";
            foreach (string line in lines) {
                string text = line.Trim();
                if (text.StartsWith('[') && text.EndsWith(']')) current = text[1..^1];
                else if (current.Equals(section, StringComparison.OrdinalIgnoreCase)) {
                    int equal = text.IndexOf('=');
                    if (equal >= 0 && text[..equal].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) return text[(equal + 1)..].Trim();
                }
            }
            return null;
        }
        public void Set(string section, string key, string value)
        {
            int start = lines.FindIndex(line => line.Trim().Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase));
            if (start < 0) { lines.Add(""); lines.Add("[" + section + "]"); start = lines.Count - 1; }
            int end = start + 1;
            while (end < lines.Count && !lines[end].TrimStart().StartsWith('[')) end++;
            bool replaced = false;
            for (int i = end - 1; i > start; i--) {
                string text = lines[i].Trim(); int equal = text.IndexOf('=');
                if (equal < 0 || !text[..equal].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
                if (replaced) lines.RemoveAt(i); else { lines[i] = key + "=" + value; replaced = true; }
            }
            if (!replaced) lines.Insert(end, key + "=" + value);
        }
        public void Save(string path) => File.WriteAllLines(path, lines, new UTF8Encoding(false));
    }
}

public sealed record ReShadeDependencies(string[] Missing, bool RuntimeInstalled, string Message)
{
    public bool Ready => Missing.Length == 0;
}

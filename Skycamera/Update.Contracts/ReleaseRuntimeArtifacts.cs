using System.Globalization;
using System.Text.RegularExpressions;

namespace SkyCamera.Update;

public static class ReleaseRuntimeArtifacts
{
    // 修复旧版 ORT 在只读发布目录生成日志的历史问题。仅迁出顶层已知日志，
    // 文件校验仍严格执行；不放行 DLL、任意 JSON 或子目录中的未知文件。
    public static int QuarantineLegacyOnnxProfiles(string release, string quarantine)
    {
        var manifest = UpdateJson.Read<ReleaseManifest>(SafePath.Under(release, "release.json"));
        manifest.Validate();
        var expected = manifest.Files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int count = 0;
        foreach (string file in Directory.EnumerateFiles(release, "onnxruntime_profile*.json", SearchOption.TopDirectoryOnly))
        {
            string name = Path.GetFileName(file);
            var match = Regex.Match(name, @"\Aonnxruntime_profile_+(?<stamp>\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2})\.json\z",
                RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            if (!match.Success || expected.Contains(name)
                || !DateTime.TryParseExact(match.Groups["stamp"].Value, "yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) continue;
            string source = SafePath.Under(release, name);
            string target = SafePath.Under(quarantine, manifest.ReleaseId + "/" + Guid.NewGuid().ToString("N") + "/" + name);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(source, target); // 原样保存日志，便于追查，不覆盖已有文件。
            count++;
        }
        return count;
    }
}

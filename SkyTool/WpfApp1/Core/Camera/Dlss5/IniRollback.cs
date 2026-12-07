using System.Text;

namespace Sky.Camera.Dlss5;

/// <summary>仅撤销安装器改过且当前仍等于安装值的键；用户之后修改的值、注释及其他段落保留。</summary>
internal static class IniRollback
{
    private sealed record Entry(string Section, string Key, string Value, int Line);
    internal sealed record Result(byte[] Bytes, string[] Preserved);

    internal static Result Merge(byte[] before, byte[] installed, byte[] current)
    {
        var original = Parse(Decode(before).Text);
        var deployed = Parse(Decode(installed).Text);
        var decoded = Decode(current);
        var live = Parse(decoded.Text);
        var lines = decoded.Text.Replace("\r\n", "\n").Split('\n').ToList();
        var edits = new Dictionary<int, string?>();
        var additions = new List<Entry>();
        var preserved = new List<string>();
        foreach (string id in original.Keys.Union(deployed.Keys, StringComparer.OrdinalIgnoreCase)) {
            original.TryGetValue(id, out var old);
            deployed.TryGetValue(id, out var added);
            live.TryGetValue(id, out var now);
            if (old?.Value == added?.Value || now?.Value == old?.Value) continue;
            if (now?.Value != added?.Value) {
                preserved.Add($"[{(old ?? added)!.Section}] {(old ?? added)!.Key}");
                continue;
            }
            if (now != null) {
                edits[now.Line] = old == null ? null : lines[now.Line][..(lines[now.Line].IndexOf('=') + 1)] + old.Value;
            } else if (old != null) additions.Add(old);
        }
        foreach (var edit in edits.OrderByDescending(e => e.Key)) {
            if (edit.Value == null) lines.RemoveAt(edit.Key); else lines[edit.Key] = edit.Value;
        }
        foreach (var entry in additions) {
            int start = entry.Section.Length == 0 ? -1 : lines.FindIndex(l => l.Trim().Equals("[" + entry.Section + "]", StringComparison.OrdinalIgnoreCase));
            if (start < 0 && entry.Section.Length > 0) {
                lines.Add("[" + entry.Section + "]"); lines.Add(entry.Key + "=" + entry.Value);
            } else {
                int end = lines.FindIndex(start + 1, l => l.Trim().StartsWith('['));
                lines.Insert(end < 0 ? lines.Count : end, entry.Key + "=" + entry.Value);
            }
        }
        if (edits.Count == 0 && additions.Count == 0) return new(current, preserved.ToArray());
        string text = string.Join(decoded.Text.Contains("\r\n") ? "\r\n" : "\n", lines);
        return new(decoded.Encoding.GetPreamble().Concat(decoded.Encoding.GetBytes(text)).ToArray(), preserved.ToArray());
    }

    private static Dictionary<string, Entry> Parse(string text)
    {
        var result = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        var sections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string section = "";
        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++) {
            string line = lines[i].Trim();
            if (line.Contains('\0')) throw new IOException("INI 包含无效空字符，无法安全合并。");
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#')) continue;
            if (line.StartsWith('[') && line.EndsWith(']')) {
                section = line[1..^1].Trim();
                if (section.Length == 0 || !sections.Add(section)) throw new IOException("INI 存在空段或重复段，无法安全合并。");
                continue;
            }
            int equals = line.IndexOf('=');
            if (equals <= 0 || line.Contains('\0')) throw new IOException("INI 存在无法识别的行，无法安全合并。");
            string key = line[..equals].Trim(), id = section + "\0" + key;
            if (!result.TryAdd(id, new(section, key, line[(equals + 1)..].Trim(), i))) throw new IOException("INI 存在重复键，无法安全合并：" + key);
        }
        return result;
    }

    private static (string Text, Encoding Encoding) Decode(byte[] bytes)
    {
        if (bytes.Length > 4 * 1024 * 1024) throw new IOException("INI 超过安全合并大小上限。");
        Encoding encoding = new UTF8Encoding(false, true); int offset = 0;
        if (bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) { encoding = new UTF8Encoding(true, true); offset = 3; }
        else if (bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE })) { encoding = new UnicodeEncoding(false, true, true); offset = 2; }
        else if (bytes.AsSpan().StartsWith(new byte[] { 0xFE, 0xFF })) { encoding = new UnicodeEncoding(true, true, true); offset = 2; }
        try { return (encoding.GetString(bytes, offset, bytes.Length - offset), encoding); }
        catch (DecoderFallbackException ex) { throw new IOException("INI 编码无法安全识别，请保留备份手动恢复。", ex); }
    }
}

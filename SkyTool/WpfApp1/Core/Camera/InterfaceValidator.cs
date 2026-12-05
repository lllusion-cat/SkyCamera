using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace InfiniteEnergy.Camera;

internal sealed record InterfaceCheckResult(string Id, string Name, bool Passed, string Reason);
internal sealed record InterfaceCheckProgress(int Completed, int Total, string Id, string Name, InterfaceCheckResult Result = null);
internal sealed record CompatibilityReport(string VersionHint, InterfaceCheckResult[] Interfaces)
{
    public bool Passed => Interfaces.Length > 0 && Interfaces.All(item => item.Passed);
    public string Summary => Passed ? "已适配" : "当前游戏版本暂不适配";
    public string Details => string.Join(Environment.NewLine, Interfaces.Select(item =>
        $"{(item.Passed ? "通过" : "失败")} · {item.Name}：{item.Reason}"));
    internal void RequirePassed() { if (!Passed) throw new CompatibilityException(this); }
}
internal sealed class CompatibilityException(CompatibilityReport report) : InvalidOperationException(
    report.Summary + Environment.NewLine + string.Join(Environment.NewLine,
        report.Interfaces.Where(item => !item.Passed).Select(item => item.Name + "：" + item.Reason)))
{
    internal CompatibilityReport Report { get; } = report;
}
internal interface ICameraCompatibilitySource { CompatibilityReport Compatibility { get; } }
internal sealed record InterfaceCheck(string Id, string Name, Action<CancellationToken> Validate);
[AttributeUsage(AttributeTargets.Method)]
internal sealed class CameraInterfaceAttribute(string id, string name) : Attribute
{
    internal string Id { get; } = id;
    internal string Name { get; } = name;
}

// A check is read-only. A matching prologue alone never proves a native ABI.
// Every registered check must confirm its instruction/data/owner anchors too.
internal sealed class InterfaceValidator
{
    private readonly InterfaceCheck[] _checks;
    internal InterfaceValidator(IEnumerable<InterfaceCheck> checks)
    {
        _checks = checks.ToArray();
        if (_checks.Length == 0 || _checks.Any(c => string.IsNullOrWhiteSpace(c.Id) || c.Validate == null)
            || _checks.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != _checks.Length)
            throw new ArgumentException("关键接口注册无效或存在重复标识。");
    }
    internal CompatibilityReport Validate(string versionHint, CancellationToken token = default,
        IProgress<InterfaceCheckProgress> progress = null)
    {
        var results = new List<InterfaceCheckResult>();
        foreach (var check in _checks)
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new(results.Count, _checks.Length, check.Id, check.Name));
            try { check.Validate(token); results.Add(new(check.Id, check.Name, true, "定位、权限及接口锚点校验通过")); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex) { results.Add(new(check.Id, check.Name, false, ex.Message)); }
            progress?.Report(new(results.Count, _checks.Length, check.Id, check.Name, results[^1]));
        }
        token.ThrowIfCancellationRequested();
        return new(versionHint, results.ToArray());
    }
}

internal sealed class AobPattern
{
    private readonly byte[] _bytes, _mask;
    internal int Length => _bytes.Length;
    internal AobPattern(string text)
    {
        var parts = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 4 or > 4096) throw new ArgumentException("AOB 长度须为 4～4096 字节。");
        _bytes = new byte[parts.Length]; _mask = new byte[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i] == "?" ? "??" : parts[i];
            if (part.Length != 2) throw new FormatException("AOB 使用两位十六进制或 ? 通配符。");
            for (int nibble = 0; nibble < 2; nibble++)
            {
                _bytes[i] <<= 4; _mask[i] <<= 4;
                if (part[nibble] == '?') continue;
                if (!Uri.IsHexDigit(part[nibble])) throw new FormatException("AOB 包含无效字符。");
                _bytes[i] |= Convert.ToByte(part[nibble].ToString(), 16); _mask[i] |= 15;
            }
        }
        if (_mask.All(m => m == 0)) throw new ArgumentException("不能使用全通配符签名。");
    }
    internal bool Matches(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < Length) return false;
        for (int i = 0; i < Length; i++) if ((bytes[i] & _mask[i]) != _bytes[i]) return false;
        return true;
    }
}
internal readonly record struct InterfaceMemoryRange(long Address, int Length);
internal static class AobScanner
{
    // Caller supplies only committed, readable module/section ranges. Never
    // concatenate separate ranges, or a signature could span an unmapped gap.
    internal static long FindUnique(Func<long, int, byte[]> read, IEnumerable<InterfaceMemoryRange> ranges,
        AobPattern pattern, CancellationToken token = default, int blockBytes = 64 * 1024)
    {
        if (blockBytes < pattern.Length || blockBytes > 1024 * 1024) throw new ArgumentOutOfRangeException(nameof(blockBytes));
        long? found = null;
        foreach (var range in ranges.OrderBy(r => r.Address))
        {
            if (range.Address < 0x10000 || range.Length < 0 || range.Address > 0x00007FFFFFFFFFFF - range.Length)
                throw new InvalidDataException("AOB 扫描范围无效。");
            for (int start = 0; start <= range.Length - pattern.Length;)
            {
                token.ThrowIfCancellationRequested();
                int length = Math.Min(blockBytes, range.Length - start);
                byte[] block = read(checked(range.Address + start), length);
                if (block == null || block.Length != length) throw new IOException("AOB 扫描读取不完整，无法确认唯一性。");
                for (int offset = 0; offset <= length - pattern.Length; offset++)
                {
                    if ((offset & 4095) == 0) token.ThrowIfCancellationRequested();
                    if (!pattern.Matches(block.AsSpan(offset))) continue;
                    long address = checked(range.Address + start + offset);
                    if (found == address) continue;
                    if (found != null) throw new InvalidDataException($"AOB 匹配不唯一：0x{found:X}、0x{address:X}。");
                    found = address;
                }
                start = checked(start + length - pattern.Length + 1);
            }
        }
        token.ThrowIfCancellationRequested();
        return found ?? throw new InvalidDataException("未找到 AOB 签名。");
    }
}

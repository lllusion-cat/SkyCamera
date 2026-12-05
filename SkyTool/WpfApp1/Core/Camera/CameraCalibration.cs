using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace InfiniteEnergy.Camera;

internal enum CameraPose { Unequipped, Backpack, Held, Widest, Telephoto }

// Diagnostic observations never constitute a writable profile or unlock token.
internal sealed record CameraField(string Area, int Offset, string Fingerprint, float? FloatValue);
internal sealed record CameraSample(CameraPose Pose, int ProcessId, long CreatedFileTime,
    string ImageSha256, string OwnerToken, string Map, DateTimeOffset CapturedAt, CameraField[] Fields);
internal sealed record CameraCandidate(string Area, int Offset, string[] Fingerprints, float?[] Values);
internal sealed record CameraComparison(CameraCandidate[] EquipmentCandidates, CameraCandidate[] LensCandidates,
    int EquipmentCandidateCount, int LensCandidateCount, string Notice);

internal sealed class CameraCalibration
{
    private Dictionary<CameraPose, CameraSample> _samples = new();
    internal int Count => Volatile.Read(ref _samples).Count;
    internal string DirectoryPath { get; }
    internal CameraCalibration(string directory) { DirectoryPath = Path.GetFullPath(directory); }
    internal bool Contains(CameraPose pose) => Volatile.Read(ref _samples).ContainsKey(pose);
    internal void Save(CameraSample sample, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(sample.Pose)) throw new InvalidDataException("未知校准步骤");
        var current = Volatile.Read(ref _samples);
        if (current.Count > 0) RequireSameSession(current.Values.First(), sample);
        var next = new Dictionary<CameraPose, CameraSample>(current) { [sample.Pose] = sample };
        // Atomic bundle prevents an old report surviving recapture of a step.
        CameraComparison report = next.Count == 5 ? Compare(next) : null;
        cancellation.ThrowIfCancellationRequested();
        Directory.CreateDirectory(DirectoryPath);
        string file = Path.Combine(DirectoryPath, "calibration.json"), temp = file + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(new { Schema = 1, VerifiedForWrites = false,
                Samples = next.Values.OrderBy(s => s.Pose).ToArray(), Comparison = report },
                new JsonSerializerOptions { WriteIndented = false }));
            cancellation.ThrowIfCancellationRequested();
            File.Move(temp, file, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        Volatile.Write(ref _samples, next);
    }
    internal static void RequireSameSession(CameraSample first, CameraSample next)
    {
        if (first.ProcessId != next.ProcessId || first.CreatedFileTime != next.CreatedFileTime
            || first.ImageSha256 != next.ImageSha256 || first.OwnerToken != next.OwnerToken || first.Map != next.Map)
            throw new InvalidDataException("游戏、地图或本地角色已变化，请新建校准后重新采样");
    }
    internal static CameraComparison Compare(IReadOnlyDictionary<CameraPose, CameraSample> samples)
    {
        var ordered = Enum.GetValues<CameraPose>().Select(p => samples[p]).ToArray();
        foreach (var sample in ordered) RequireSameSession(ordered[0], sample);
        var lookups = ordered.Select(s => s.Fields.ToDictionary(f => (f.Area, f.Offset))).ToArray();
        var equipment = new List<CameraCandidate>(); var lens = new List<CameraCandidate>();
        foreach (var field in ordered[0].Fields)
        {
            var key = (field.Area, field.Offset);
            if (lookups.Any(d => !d.ContainsKey(key))) continue;
            var fields = lookups.Select(d => d[key]).ToArray();
            var hashes = fields.Select(f => f.Fingerprint).ToArray();
            var values = fields.Select(f => f.FloatValue).ToArray();
            var candidate = new CameraCandidate(field.Area, field.Offset, hashes, values);
            if (field.Area != "Module" && hashes[0] != hashes[1] && hashes.Skip(1).All(h => h == hashes[1]))
                equipment.Add(candidate);
            if (values[3].HasValue && values[4].HasValue && Math.Abs(values[3].Value - values[4].Value) > 0.01f)
                lens.Add(candidate);
        }
        return new(equipment.Take(500).ToArray(), lens.Take(500).ToArray(), equipment.Count, lens.Count,
            "差异仅供定位；动作、动画和时间也会改变数值。装备语义、镜头对象、视野单位和恢复方式尚未验证，不能据此启用写入。");
    }
}

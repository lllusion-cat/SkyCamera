namespace SkyCamera.Update;

public static class ReleaseRetention
{
    // Caller holds InstallationGate. Never traverse unverified directories, junctions or live releases.
    public static string[] Prune(string root, int keep = 3)
    {
        if (keep < 3) throw new ArgumentOutOfRangeException(nameof(keep));
        var active = UpdateJson.Read<ActiveRelease>(SafePath.Under(root, "active.json"));
        string folder = SafePath.Under(root, "releases");
        var releases = new List<(string Path, string Id, DateTime Time)>();
        foreach (string directory in Directory.EnumerateDirectories(folder))
        {
            SafePath.Under(root, Path.GetRelativePath(root, directory).Replace('\\', '/'));
            string manifestPath = Path.Combine(directory, "release.json");
            if (!File.Exists(manifestPath)) continue;
            var manifest = UpdateJson.Read<ReleaseManifest>(manifestPath); manifest.Validate();
            if (Path.GetFileName(directory) != manifest.ReleaseId) continue;
            releases.Add((directory, manifest.ReleaseId, File.GetLastWriteTimeUtc(manifestPath)));
        }
        var protect = releases.Where(r => r.Id != active.ReleaseId).OrderByDescending(r => r.Time).Take(keep - 1)
            .Select(r => r.Id).Append(active.ReleaseId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string running = SafePath.Under(root, ".updates/running");
        if (Directory.Exists(running))
            foreach (string file in Directory.EnumerateFiles(running, "*.json"))
            {
                var instance = UpdateJson.Read<RunningInstance>(file);
                if (!InstallationGate.IsAlive(instance)) continue;
                foreach (var release in releases)
                    if (instance.ImagePath.StartsWith(release.Path + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) protect.Add(release.Id);
            }
        string updates = SafePath.Under(root, ".updates");
        if (Directory.Exists(updates))
            foreach (string transaction in Directory.EnumerateDirectories(updates))
            {
                string journal = SafePath.Under(transaction, "journal.json");
                if (!File.Exists(journal)) continue;
                var state = UpdateJson.Read<UpdateJournal>(journal);
                if (state.Stage is "Committing" or "Checking" or "Staged")
                { protect.Add(state.CandidateRelease); if (state.PreviousRelease is not null) protect.Add(state.PreviousRelease); }
            }
        var removed = new List<string>();
        foreach (var release in releases.Where(r => !protect.Contains(r.Id)))
        {
            ReleaseVerifier.Verify(release.Path);
            Directory.Delete(release.Path, true); removed.Add(release.Id);
        }
        return removed.ToArray();
    }
}

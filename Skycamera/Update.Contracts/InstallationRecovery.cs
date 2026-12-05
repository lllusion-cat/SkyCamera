using SkyCamera.Update;
namespace SkyCamera.Update;

public static class InstallationRecovery
{
    // Called with the installation gate held, before a new host can launch.
    public static void Recover(string root)
    {
        string updates = SafePath.Under(root, ".updates"); if (!Directory.Exists(updates)) return;
        foreach (string folder in Directory.EnumerateDirectories(updates))
        {
            string path = SafePath.Under(folder, "journal.json"); if (!File.Exists(path)) continue;
            var journal = UpdateJson.Read<UpdateJournal>(path);
            if (journal.Stage != "Committing") continue;
            string activePath = SafePath.Under(root, "active.json");
            var active = File.Exists(activePath) ? UpdateJson.Read<ActiveRelease>(activePath) : null;
            if (active?.ReleaseId == journal.CandidateRelease)
            {
                if (journal.PreviousRelease is null) throw new IOException("首次安装事务未完成，请重新安装完整包。");
                var old = ReleaseVerifier.Verify(SafePath.Under(root, "releases/" + journal.PreviousRelease));
                UpdateJson.WriteAtomic(activePath, new ActiveRelease(1, old.ReleaseId, old.Version));
            }
            UpdateJson.WriteAtomic(path, journal with { Stage = "Recovered", Error = "上次提交中断，已保留或恢复原激活版本。" });
        }
    }
}

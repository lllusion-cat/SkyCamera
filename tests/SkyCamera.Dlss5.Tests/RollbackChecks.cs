using System.Text;
using System.Text.Json;
using Sky.Camera.Dlss5;

static partial class Program
{
    static void CheckRecoveryCopy(string gameRoot, string migratedManifest)
    {
        string fixture = Fixture();
        try {
            var journal = JsonSerializer.Deserialize<DeploymentJournal>(File.ReadAllText(migratedManifest))!;
            foreach (var write in journal.Writes) {
                string source = DeploymentService.SafePath(gameRoot, write.Path), destination = DeploymentService.SafePath(fixture, write.Path);
                if (File.Exists(source)) { Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.Copy(source, destination, true); }
                if (write.Before != null) {
                    string relative = journal.Backup + "/files/" + write.Path;
                    destination = DeploymentService.SafePath(fixture, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(DeploymentService.SafePath(gameRoot, relative), destination);
                }
            }
            string snapshot = DeploymentService.SafePath(fixture, journal.Backup + "/installed/ReShade.ini");
            Directory.CreateDirectory(Path.GetDirectoryName(snapshot)!);
            File.Copy(Path.Combine(Path.GetDirectoryName(migratedManifest)!, "reconstructed-installed-ReShade.ini"), snapshot);
            string preservedAddon = "addons/SkyCamera.ReShade.addon64";
            File.Copy(DeploymentService.SafePath(gameRoot, preservedAddon), DeploymentService.SafePath(fixture, preservedAddon), true);
            string addonHash = FileTransaction.Hash(DeploymentService.SafePath(fixture, preservedAddon));
            journal.Root = fixture;
            File.WriteAllText(FileTransaction.ManifestPath(fixture), JsonSerializer.Serialize(journal));
            FileTransaction.Open(fixture).Restore(() => { });
            string text = File.ReadAllText(Path.Combine(fixture, "ReShade.ini"));
            string original = File.ReadAllText(Path.Combine(fixture, journal.Backup, "files/ReShade.ini"));
            foreach (var key in new[] { ("ADDON", "AddonPath"), ("GENERAL", "EffectSearchPaths"), ("GENERAL", "TextureSearchPaths") })
                Check(DeploymentService.GetIni(text, key.Item1, key.Item2) == DeploymentService.GetIni(original, key.Item1, key.Item2), "actual config copy restores " + key.Item2);
            Check(DeploymentService.GetIni(text, "RenoDX.DLSS5", "NRResolutionScale") == "0.5", "actual config copy preserves runtime-only section");
            Check(DeploymentService.Required.All(p => !File.Exists(DeploymentService.SafePath(fixture, p))), "actual deployment copy removes all Feeder payload entries");
            Check(FileTransaction.Hash(DeploymentService.SafePath(fixture, preservedAddon)) == addonHash, "actual deployment copy preserves existing camera addon");
            Check(!File.Exists(FileTransaction.ManifestPath(fixture)), "actual deployment copy finishes rollback without active manifest");
            Console.WriteLine($"{checks} actual-copy recovery checks passed; original game files untouched.");
        } finally { Directory.Delete(fixture, true); }
    }

    static void CheckRollback()
    {
        var roots = new List<string>();
        string NewRoot() { string path = Fixture(); roots.Add(path); return path; }
        (string Root, FileTransaction Transaction) Installed() {
            string path = NewRoot();
            var transaction = FileTransaction.Begin(path, "hash", "fixture.log");
            File.WriteAllText(Path.Combine(path, "ReShade.ini"), "[ADDON]\nAddonPath=.\\\n[GENERAL]\nPresetPath=ReShadePreset.ini\n[Installed]\nFlag=1\n");
            File.WriteAllText(Path.Combine(path, "dlss5-feed.addon64"), "fixture addon");
            transaction.Seal("Installed");
            return (path, transaction);
        }
        static string Ini(string root) => Path.Combine(root, "ReShade.ini");
        static string Addon(string root) => Path.Combine(root, "dlss5-feed.addon64");
        try {
            var (root, transaction) = Installed();
            var journal = FileTransaction.Load(root);
            Check(journal.Schema == 2 && journal.IniSnapshots.Contains("ReShade.ini"), "new deployment stores verified installed INI snapshot");
            File.AppendAllText(Ini(root), "; 游戏运行时新增\n[RenoDX.DLSS5]\nNRResolutionScale=0.5\n");
            transaction.Restore(() => { });
            string text = File.ReadAllText(Ini(root));
            Check(text.Contains("AddonPath=addons") && !text.Contains("Flag=1"), "INI rollback restores changed keys and removes installed keys");
            Check(text.Contains("NRResolutionScale=0.5") && text.Contains("; 游戏运行时新增"), "runtime sections and comments survive config rollback");
            Check(!File.Exists(Addon(root)), "runtime config changes do not block addon removal");
            string archive = Path.Combine(root, journal.Backup, "restored.json");
            var restored = JsonSerializer.Deserialize<DeploymentJournal>(File.ReadAllText(archive))!;
            Check(restored.RestorePlan?.Count == journal.Writes.Count && restored.State == "Restored", "complete rollback plan is archived for audit");
            Check(File.Exists(Path.Combine(root, journal.Backup, "restore", restored.RestoreId!, "inputs", "ReShade.ini")), "rollback preserves pre-uninstall config bytes");

            (root, transaction) = Installed();
            File.WriteAllText(Ini(root), File.ReadAllText(Ini(root)).Replace("AddonPath=.\\", "AddonPath=user-addons") + "[User]\nColor=0.4\n");
            transaction.Restore(() => { });
            Check(File.ReadAllText(Ini(root)).Contains("AddonPath=user-addons") && File.ReadAllText(Ini(root)).Contains("Color=0.4"), "same-key user edits and unrelated settings are retained");
            Check(transaction.PreservedSettings.Single().Contains("AddonPath"), "same-key preservation is recorded explicitly");

            byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);
            var result = IniRollback.Merge(Bytes("[A]\nDeleted=original\n"), Bytes("[A]\n"), Bytes("[A]\nRuntime=keep\n"));
            Check(Encoding.UTF8.GetString(result.Bytes).Contains("Deleted=original") && Encoding.UTF8.GetString(result.Bytes).Contains("Runtime=keep"), "installer-deleted key restored when still absent");
            result = IniRollback.Merge(Bytes("[A]\nDeleted=original\n"), Bytes("[A]\n"), Bytes("[A]\nDeleted=user\n"));
            Check(Encoding.UTF8.GetString(result.Bytes).Contains("Deleted=user"), "installer-deleted key subsequently recreated by user is preserved");
            var encoding = new UnicodeEncoding(false, true, true);
            byte[] unicode = encoding.GetPreamble().Concat(encoding.GetBytes("[A]\r\nValue=after\r\n; 用户\r\n")).ToArray();
            result = IniRollback.Merge(Bytes("[A]\nValue=before\n"), Bytes("[A]\nValue=after\n"), unicode);
            Check(result.Bytes.AsSpan().StartsWith(encoding.GetPreamble()) && encoding.GetString(result.Bytes).Contains("Value=before\r\n; 用户"), "merged config retains UTF16 BOM, line endings and comments");
            Throws<IOException>(() => IniRollback.Merge(Bytes("[A]\nX=1"), Bytes("[A]\nX=2"), Bytes("[A]\nX=2\nX=3")), "duplicate INI keys rejected instead of guessing");
            Throws<IOException>(() => IniRollback.Merge([], [], Bytes("[A]\nX=2\n[A]\nY=3")), "duplicate INI sections rejected");
            Throws<IOException>(() => IniRollback.Merge([], [], new byte[] { 0xFF, 0xFF, 0xFF }), "unknown config encoding rejected");

            (root, transaction) = Installed();
            journal = FileTransaction.Load(root);
            File.AppendAllText(Ini(root), "[Runtime]\nKeep=1\n");
            File.AppendAllText(Path.Combine(root, journal.Backup, "installed/ReShade.ini"), "; tampered");
            Throws<IOException>(() => transaction.Restore(() => { }), "corrupt installed snapshot blocks all restore writes");
            Check(File.Exists(Addon(root)) && File.Exists(FileTransaction.ManifestPath(root)), "snapshot rejection retains payload and active manifest");

            (root, transaction) = Installed();
            journal = FileTransaction.Load(root);
            File.AppendAllText(Path.Combine(root, journal.Backup, "files/ReShade.ini"), "; tampered");
            Throws<IOException>(() => transaction.Restore(() => { }), "corrupt original backup blocks rollback");

            (root, transaction) = Installed();
            File.AppendAllText(Ini(root), "[Runtime]\nKeep=1\n");
            File.AppendAllText(Addon(root), "unknown binary modification");
            string original = File.ReadAllText(Ini(root));
            Throws<IOException>(() => transaction.Restore(() => { }), "unknown binary edits still block complete rollback");
            Check(File.ReadAllText(Ini(root)) == original, "binary conflict does not partially merge INI");

            (root, transaction) = Installed();
            journal = FileTransaction.Load(root);
            journal.Schema = 1; journal.IniSnapshots.Clear();
            File.WriteAllText(FileTransaction.ManifestPath(root), JsonSerializer.Serialize(journal));
            File.AppendAllText(Ini(root), "; legacy runtime edit");
            Throws<IOException>(() => FileTransaction.Open(root).Restore(() => { }), "legacy deployment without snapshot does not trust current config");

            (root, transaction) = Installed();
            File.AppendAllText(Ini(root), "[Runtime]\nKeep=1\n");
            Throws<IOException>(() => transaction.Restore(() => {
                if (File.ReadAllText(Ini(root)).Contains("AddonPath=addons")) throw new IOException("simulated restart");
            }), "game restart interrupts rollback after first committed file");
            journal = FileTransaction.Load(root);
            Check(journal.RestorePlan != null && journal.State == "Restoring" && File.Exists(Addon(root)), "interrupted merged restore persists fixed plan before deleting payload");
            FileTransaction.Open(root).Restore(() => { });
            Check(!File.Exists(Addon(root)) && File.ReadAllText(Ini(root)).Contains("Keep=1"), "reopened rollback completes fixed plan preserving runtime settings");

            (root, transaction) = Installed();
            File.AppendAllText(Ini(root), "[Runtime]\nKeep=1\n");
            Throws<IOException>(() => transaction.Restore(() => {
                if (File.ReadAllText(Ini(root)).Contains("AddonPath=addons")) throw new IOException("simulated restart");
            }), "second interrupted fixture prepared");
            File.AppendAllText(Ini(root), "; modified after interruption");
            Throws<IOException>(() => FileTransaction.Open(root).Restore(() => { }), "retry rejects new edits rather than silently recomputing rollback");
            Check(File.Exists(Addon(root)), "retry conflict preflight protects unprocessed payload");

            root = NewRoot();
            transaction = FileTransaction.Begin(root, "hash", "fixture.log");
            string custom = Path.Combine(root, "new-preset.ini");
            File.WriteAllText(custom, "[Installed]\nFlag=1\n"); transaction.Seal("Installed");
            File.AppendAllText(custom, "[User]\nKeep=1\n"); transaction.Restore(() => { });
            Check(File.Exists(custom) && File.ReadAllText(custom).Contains("Keep=1") && !File.ReadAllText(custom).Contains("Flag=1"), "new INI containing user data is retained after installed keys are removed");
        } finally {
            foreach (string root in roots) Directory.Delete(root, true);
        }
    }
}

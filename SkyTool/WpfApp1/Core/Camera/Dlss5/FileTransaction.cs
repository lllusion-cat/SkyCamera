using System.Security.Cryptography;
using System.Text.Json;

namespace Sky.Camera.Dlss5;

internal sealed record FileStamp(string Path, string? Before, string? After);
internal sealed record RestoreStamp(string Path, string? Current, string? Result);
internal sealed class DeploymentJournal
{
    public int Schema { get; set; } = 1;
    public string Root { get; set; } = "";
    public string State { get; set; } = "Installing";
    public string Backup { get; set; } = "";
    public string ExecutableHash { get; set; } = "";
    public string Log { get; set; } = "";
    public string? CustomNeuralRuntimeHash { get; set; }
    public Dictionary<string, string> Before { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<FileStamp> Writes { get; set; } = new();
    public List<string> IniSnapshots { get; set; } = new();
    public string? RestoreId { get; set; }
    public List<RestoreStamp>? RestorePlan { get; set; }
    public List<string> PreservedSettings { get; set; } = new();
}

/// <summary>只记录经审阅安装器涉及的根目录文件及插件目录，不备份或改写游戏本体、资源和用户照片。</summary>
internal sealed class FileTransaction
{
    private static readonly string[] Directories = ["addons", "reshade-shaders", "layer", "host64", "SkyCamera"];
    private const string JournalName = "SkyCamera-DLSS5-deployment.json";
    private const string LockName = ".SkyCamera-DLSS5.lock";
    private readonly string root;
    private readonly DeploymentJournal journal;
    private FileTransaction(string root, DeploymentJournal journal) { this.root = root; this.journal = journal; }
    internal static string ManifestPath(string root) => DeploymentService.SafePath(root, JournalName);
    internal static FileStream Lock(string root) {
        try { return new FileStream(DeploymentService.SafePath(root, LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) { throw new IOException("此游戏目录已有部署 / 回滚操作，或目录没有写入权限。", ex); }
    }
    internal static string Hash(string path) {
        using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream));
    }
    private static Dictionary<string, string> Inventory(string root)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        long total = 0; int count = 0;
        void Add(string path) {
            string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            DeploymentService.SafePath(root, relative);
            long length = new FileInfo(path).Length;
            total += length;
            if (total > 512L * 1024 * 1024 || ++count > 10000) throw new IOException("现有插件 / 配置超过自动备份上限，请手动集成，避免占用大量磁盘。");
            result.Add(relative, Hash(path));
        }
        foreach (string path in Directory.EnumerateFiles(root)) {
            string name = Path.GetFileName(path);
            if (name.Equals(JournalName, StringComparison.OrdinalIgnoreCase) || name.Equals(LockName, StringComparison.OrdinalIgnoreCase)) continue;
            string ext = Path.GetExtension(path);
            if (new[] { ".dll", ".addon64", ".addon", ".addon32", ".ini", ".cfg", ".json", ".ps1", ".txt", ".log", ".disabled-by-installer" }.Contains(ext, StringComparer.OrdinalIgnoreCase)
                || name.Contains(".bak-", StringComparison.OrdinalIgnoreCase)) Add(path);
        }
        foreach (string relative in Directories) {
            string directory = DeploymentService.SafePath(root, relative);
            if (!Directory.Exists(directory)) continue;
            Walk(directory);
        }
        void Walk(string directory) {
            DeploymentService.SafePath(root, Path.GetRelativePath(root, directory));
            foreach (string path in Directory.EnumerateFiles(directory)) Add(path);
            foreach (string child in Directory.EnumerateDirectories(directory)) Walk(child);
        }
        return result;
    }
    internal static FileTransaction Begin(string root, string executableHash, string log, string? customNeuralRuntimeHash = null)
    {
        if (File.Exists(ManifestPath(root))) throw new IOException("部署清单已存在，请先回滚。");
        var journal = new DeploymentJournal { Root = root, Backup = "SkyCamera-DLSS5-Backup/" + Guid.NewGuid().ToString("N"), ExecutableHash = executableHash, Log = log, CustomNeuralRuntimeHash = customNeuralRuntimeHash };
        journal.Before = Inventory(root);
        foreach (var file in journal.Before) {
            string destination = BackupPath(root, journal, file.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(DeploymentService.SafePath(root, file.Key), destination);
            if (Hash(destination) != file.Value) throw new IOException("备份校验失败：" + file.Key);
        }
        var result = new FileTransaction(root, journal);
        result.Save(); return result;
    }
    internal static DeploymentJournal Load(string root)
    {
        string path = ManifestPath(root);
        if (new FileInfo(path).Length > 8 * 1024 * 1024) throw new IOException("部署清单大小异常。");
        var journal = JsonSerializer.Deserialize<DeploymentJournal>(File.ReadAllText(path)) ?? throw new IOException("部署清单损坏。");
        if (journal.Schema is not (1 or 2) || !Path.GetFullPath(journal.Root).Equals(root, StringComparison.OrdinalIgnoreCase) ||
            !journal.Backup.StartsWith("SkyCamera-DLSS5-Backup/", StringComparison.Ordinal) || journal.Backup.Split('/').Length != 2 ||
            !Guid.TryParseExact(journal.Backup.Split('/')[1], "N", out _)) throw new IOException("部署清单身份或备份路径无效。");
        foreach (string relative in journal.Before.Keys.Concat(journal.Writes.Select(w => w.Path))) {
            DeploymentService.SafePath(root, relative);
            BackupPath(root, journal, relative);
        }
        if (journal.Writes.Select(w => w.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != journal.Writes.Count ||
            journal.IniSnapshots.Distinct(StringComparer.OrdinalIgnoreCase).Count() != journal.IniSnapshots.Count ||
            journal.IniSnapshots.Any(p => !IsIni(p) || !journal.Writes.Any(w => w.Path == p && w.After != null)) ||
            (journal.RestorePlan == null) != (journal.RestoreId == null) ||
            (journal.RestoreId != null && !Guid.TryParseExact(journal.RestoreId, "N", out _))) throw new IOException("部署清单恢复记录无效。");
        if (journal.RestorePlan != null && (journal.State != "Restoring" ||
            !journal.Writes.Select(w => w.Path).Order(StringComparer.Ordinal).SequenceEqual(journal.RestorePlan.Select(p => p.Path).Order(StringComparer.Ordinal))))
            throw new IOException("部署清单恢复计划不完整。");
        return journal;
    }
    internal static FileTransaction Open(string root) => new(root, Load(root));
    internal void Seal(string state)
    {
        var after = Inventory(root);
        journal.Writes = journal.Before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase).Select(path =>
            new FileStamp(path, journal.Before.GetValueOrDefault(path), after.GetValueOrDefault(path))).Where(s => s.Before != s.After).ToList();
        journal.Schema = 2;
        journal.IniSnapshots.Clear();
        // 安装后的实际字节是三方回退依据，不能用运行过的当前配置冒充。
        foreach (var file in journal.Writes.Where(w => IsIni(w.Path) && w.After != null)) {
            string snapshot = SnapshotPath("installed", file.Path);
            CopyVerified(DeploymentService.SafePath(root, file.Path), snapshot, file.After!);
            journal.IniSnapshots.Add(file.Path);
        }
        journal.State = state; Save();
    }
    internal IReadOnlyList<string> PreservedSettings => journal.PreservedSettings;
    internal void Restore(Action requireStopped)
    {
        if (journal.State == "Installing") throw new IOException("安装被异常中断，缺少写后校验。请保留并按备份目录手动恢复：" + DeploymentService.SafePath(root, journal.Backup));
        requireStopped();
        if (journal.RestorePlan == null) PrepareRestore();
        ValidateRestore();
        foreach (var file in journal.RestorePlan!) {
            requireStopped();
            string target = DeploymentService.SafePath(root, file.Path);
            string? current = CurrentHash(target);
            if (current == file.Result) continue;
            if (current != file.Current) throw new IOException("恢复期间文件再次改变：" + file.Path);
            if (file.Result != null) {
                string source = SnapshotPath("restore/" + journal.RestoreId + "/results", file.Path);
                if (Hash(source) != file.Result) throw new IOException("恢复文件校验失败：" + file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                // 同目录原子替换；中断后目标只可能是旧文件或完整恢复文件。
                string temporary = target + ".SkyCamera-restore-" + journal.RestoreId;
                DeploymentService.SafePath(root, Path.GetRelativePath(root, temporary));
                try {
                    CopyVerified(source, temporary, file.Result);
                    requireStopped();
                    if (CurrentHash(target) != file.Current) throw new IOException("恢复期间文件再次改变：" + file.Path);
                    File.Move(temporary, target, true);
                } finally { if (File.Exists(temporary)) File.Delete(temporary); }
            } else if (File.Exists(target)) File.Delete(target);
        }
        // 全部目标读回成功后才移除活动清单。
        foreach (var file in journal.RestorePlan!)
            if (CurrentHash(DeploymentService.SafePath(root, file.Path)) != file.Result) throw new IOException("恢复后文件校验失败：" + file.Path);
        journal.State = "Restored";
        string archive = DeploymentService.SafePath(root, journal.Backup + "/restored.json");
        Directory.CreateDirectory(Path.GetDirectoryName(archive)!);
        File.WriteAllText(archive, JsonSerializer.Serialize(journal, new JsonSerializerOptions { WriteIndented = true }));
        File.Delete(ManifestPath(root));
    }
    private void PrepareRestore()
    {
        var plan = new List<RestoreStamp>();
        var results = new Dictionary<string, byte[]>();
        var notes = new List<string>();
        foreach (var file in journal.Writes) {
            string target = DeploymentService.SafePath(root, file.Path);
            string? current = CurrentHash(target);
            if (file.Before != null && Hash(BackupPath(root, journal, file.Path)) != file.Before) throw new IOException("原文件备份校验失败：" + file.Path);
            bool hasSnapshot = journal.IniSnapshots.Contains(file.Path, StringComparer.OrdinalIgnoreCase);
            if (hasSnapshot && Hash(SnapshotPath("installed", file.Path)) != file.After) throw new IOException("安装后配置快照校验失败：" + file.Path);
            byte[]? result;
            if (current == file.Before) result = current == null ? null : File.ReadAllBytes(target);
            else if (current == file.After) result = file.Before == null ? null : File.ReadAllBytes(BackupPath(root, journal, file.Path));
            else if (hasSnapshot && current != null) {
                var merged = IniRollback.Merge(file.Before == null ? [] : File.ReadAllBytes(BackupPath(root, journal, file.Path)),
                    File.ReadAllBytes(SnapshotPath("installed", file.Path)), File.ReadAllBytes(target));
                result = merged.Bytes;
                notes.AddRange(merged.Preserved.Select(k => file.Path + ": " + k));
            } else throw new IOException("文件在部署后被其他程序改写，停止回滚并保留备份：" + file.Path);
            string? hash = result == null ? null : Convert.ToHexString(SHA256.HashData(result));
            plan.Add(new(file.Path, current, hash));
            if (result != null) results.Add(file.Path, result);
        }
        string id = Guid.NewGuid().ToString("N");
        // 完整预检后保存回滚前文件和结果；计划落盘后才允许改写目标，便于断电或退出后重试。
        foreach (var file in plan) {
            if (file.Current != null) CopyVerified(DeploymentService.SafePath(root, file.Path), SnapshotPath("restore/" + id + "/inputs", file.Path), file.Current);
            if (file.Result != null) {
                string path = SnapshotPath("restore/" + id + "/results", file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, results[file.Path]);
                if (Hash(path) != file.Result) throw new IOException("恢复计划写入失败：" + file.Path);
            }
        }
        journal.RestorePlan = plan; journal.RestoreId = id; journal.PreservedSettings = notes;
        journal.State = "Restoring"; Save();
    }
    private void ValidateRestore()
    {
        foreach (var file in journal.RestorePlan!) {
            string target = DeploymentService.SafePath(root, file.Path);
            if (file.Current != null && Hash(SnapshotPath("restore/" + journal.RestoreId + "/inputs", file.Path)) != file.Current) throw new IOException("回滚前备份校验失败：" + file.Path);
            if (file.Result != null && Hash(SnapshotPath("restore/" + journal.RestoreId + "/results", file.Path)) != file.Result) throw new IOException("恢复结果备份校验失败：" + file.Path);
            string? current = CurrentHash(target);
            if (current != file.Current && current != file.Result) throw new IOException("恢复期间文件再次改变：" + file.Path);
        }
    }
    private static bool IsIni(string path) => Path.GetExtension(path).Equals(".ini", StringComparison.OrdinalIgnoreCase);
    private static string? CurrentHash(string path) => File.Exists(path) ? Hash(path) : null;
    private string SnapshotPath(string area, string relative) => DeploymentService.SafePath(root, journal.Backup + "/" + area + "/" + relative);
    private static void CopyVerified(string source, string target, string expected)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, true);
        if (Hash(target) != expected) throw new IOException("备份或快照校验失败：" + Path.GetFileName(source));
    }
    private static string BackupPath(string root, DeploymentJournal journal, string relative) =>
        DeploymentService.SafePath(root, journal.Backup + "/files/" + relative);
    private void Save()
    {
        string path = ManifestPath(root), temporary = path + ".new";
        DeploymentService.SafePath(root, Path.GetFileName(temporary));
        File.WriteAllText(temporary, JsonSerializer.Serialize(journal, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, path, true);
    }
}

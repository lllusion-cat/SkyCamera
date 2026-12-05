using System.Diagnostics;
namespace SkyCamera.Update;

// Holds a lease for the complete host lifetime, before any game resources exist.
public sealed class HostUpdateSession : IDisposable
{
    public string Root { get; }
    public RunningInstance Instance { get; }
    private readonly FileStream _lease;
    private string? _transaction;
    private HostUpdateSession(string root, RunningInstance instance, FileStream lease) { Root = root; Instance = instance; _lease = lease; }
    public static HostUpdateSession Register(string root, string executable)
    {
        root = Path.GetFullPath(root);
        using var gate = InstallationGate.Enter(root, TimeSpan.FromSeconds(20));
        var active = UpdateJson.Read<ActiveRelease>(SafePath.Under(root, "active.json"));
        string release = SafePath.Under(root, "releases/" + active.ReleaseId);
        if (!Path.GetFullPath(executable).Equals(Path.Combine(release, "SkyCamera.exe"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("版本已切换，请通过安装目录的 SkyCamera.exe 重新启动。");
        using var process = Process.GetCurrentProcess();
        string id = Environment.ProcessId + "-" + process.StartTime.ToUniversalTime().Ticks;
        var instance = new RunningInstance(Environment.ProcessId, process.StartTime.ToUniversalTime().Ticks, Path.GetFullPath(executable), id);
        string file = SafePath.Under(root, ".updates/running/" + id + ".json");
        UpdateJson.WriteAtomic(file, instance);
        var lease = new FileStream(file + ".lease", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        return new(root, instance, lease);
    }
    public bool IsShutdownRequested()
    {
        string path = SafePath.Under(Root, ".updates/requests/" + Instance.SessionId + ".json");
        if (!File.Exists(path)) return false;
        _transaction = UpdateJson.Read<ShutdownRequest>(path).TransactionId;
        return true;
    }
    // Called only after every participant restored successfully on its original dispatcher.
    public void ConfirmReleased()
    {
        if (_transaction is null) return;
        UpdateJson.WriteAtomic(SafePath.Under(Root, ".updates/receipts/" + Instance.SessionId + ".json"), new ReleaseReceipt(_transaction, Instance, true));
    }
    public void Dispose() => _lease.Dispose();
}

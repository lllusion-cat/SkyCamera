using Sky.Camera.Contracts;
namespace Sky.Camera.Application;

public sealed class ShutdownCoordinator(IEnumerable<IShutdownParticipant> participants) : IShutdownCoordinator
{
    private readonly IShutdownParticipant[] _participants = participants.ToArray();
    private bool _busy;
    public async Task<ShutdownResult> StopAsync()
    {
        if (_busy) return new(false, ["恢复正在进行"]);
        _busy = true;
        try
        {
            var failures = new List<string>();
            // Preserve the caller's synchronization context and continue releasing independent accounts.
            foreach (var participant in _participants)
                try { if (!await participant.StopAsync()) failures.Add(participant.Name); }
                catch (Exception ex) { failures.Add(participant.Name + "：" + ex.Message); }
            return new(failures.Count == 0, failures.ToArray());
        }
        finally { _busy = false; }
    }
}

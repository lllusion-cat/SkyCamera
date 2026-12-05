namespace Sky.Camera.Contracts;

// Invoked on the owning dispatcher. A failed restoration must remain retryable.
public interface IShutdownParticipant
{
    string Name { get; }
    Task<bool> StopAsync();
}
public interface IShutdownCoordinator
{
    Task<ShutdownResult> StopAsync();
}
public sealed record ShutdownResult(bool Released, string[] Failures);

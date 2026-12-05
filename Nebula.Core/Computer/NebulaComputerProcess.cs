namespace Nebula.Core.Computer;

public enum NebulaComputerProcessState
{
    Running = 0,
    Completed = 1,
    Failed = 2,
    TimedOut = 3,
    Cancelled = 4,
    QuotaExceeded = 5
}

public sealed record NebulaComputerProcessRequest(
    string Command,
    string? WorkingDirectory = null,
    int TimeoutSeconds = 0);

public sealed record NebulaComputerProcessResult(
    Guid ProcessId,
    string Command,
    string WorkingDirectory,
    NebulaComputerProcessState State,
    int ExitCode,
    string StandardOutput,
    string StandardError,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt);

public sealed record NebulaComputerProcessInfo(
    Guid ProcessId,
    Guid ComputerId,
    string UserId,
    string Command,
    string WorkingDirectory,
    NebulaComputerProcessState State,
    DateTimeOffset StartedAt);

/// <summary>
/// Runs and supervises processes for a Nebula computer. Implementations must
/// enforce the profile capabilities (execution, working-directory containment)
/// and must never fall back to the host current directory.
/// </summary>
public interface INebulaComputerProcessSupervisor
{
    Task<NebulaComputerProcessResult> RunAsync(
        NebulaComputer computer,
        NebulaComputerProcessRequest request,
        CancellationToken cancellationToken = default);

    IReadOnlyList<NebulaComputerProcessInfo> GetRunning(Guid computerId);

    Task StopAsync(Guid processId);
}

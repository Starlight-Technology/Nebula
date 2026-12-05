using System.Collections.Concurrent;

using Nebula.Core.Computer;
using Nebula.Core.Safety;

namespace Nebula.Runner;

/// <summary>
/// Supervises processes for the virtual Nebula computer. It enforces execution
/// capability, keeps the working directory inside the computer home or an
/// explicitly mounted host workspace, bounds concurrent processes and supports
/// cancellation/timeout without falling back to the process current directory.
/// </summary>
public sealed class NebulaComputerProcessSupervisor(
    ShellExecutor? shellExecutor = null,
    TimeProvider? timeProvider = null) : INebulaComputerProcessSupervisor
{
    private readonly ShellExecutor shellExecutor = shellExecutor ?? new ShellExecutor();
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly ConcurrentDictionary<Guid, RunningProcess> running = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> gates = new();

    public async Task<NebulaComputerProcessResult> RunAsync(
        NebulaComputer computer,
        NebulaComputerProcessRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(computer);
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Command))
        {
            throw new ArgumentException("A command is required.", nameof(request));
        }

        if (!computer.Capabilities.CanExecute)
        {
            throw new UnauthorizedAccessException(
                $"The '{computer.Profile}' profile does not allow process execution.");
        }

        var workingDirectory = ResolveWorkingDirectory(computer, request.WorkingDirectory);
        var processId = Guid.NewGuid();
        var startedAt = clock.GetUtcNow();
        var gate = gates.GetOrAdd(computer.Id, _ => CreateGate(computer));
        await gate.WaitAsync(cancellationToken);
        try
        {
            var quotaFailure = CheckDiskQuota(computer);
            if (quotaFailure is not null)
            {
                return new NebulaComputerProcessResult(
                    processId,
                    request.Command,
                    workingDirectory,
                    NebulaComputerProcessState.QuotaExceeded,
                    -1,
                    string.Empty,
                    quotaFailure,
                    startedAt,
                    clock.GetUtcNow());
            }

            using var timeoutSource = request.TimeoutSeconds > 0
                ? new CancellationTokenSource(TimeSpan.FromSeconds(request.TimeoutSeconds))
                : null;
            using var linked = timeoutSource is null
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                : CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    timeoutSource.Token);
            var runningProcess = new RunningProcess(
                new NebulaComputerProcessInfo(
                    processId,
                    computer.Id,
                    computer.UserId,
                    request.Command,
                    workingDirectory,
                    NebulaComputerProcessState.Running,
                    startedAt),
                linked);
            running[processId] = runningProcess;

            try
            {
                var result = await shellExecutor.RunCommandDetailedAsync(
                    request.Command,
                    workingDirectory,
                    linked.Token);

                var postRunQuotaFailure = CheckDiskQuota(computer);
                return new NebulaComputerProcessResult(
                    processId,
                    request.Command,
                    workingDirectory,
                    postRunQuotaFailure is not null
                        ? NebulaComputerProcessState.QuotaExceeded
                        : result.ExitCode == 0
                            ? NebulaComputerProcessState.Completed
                            : NebulaComputerProcessState.Failed,
                    postRunQuotaFailure is not null ? -1 : result.ExitCode,
                    result.StandardOutput,
                    postRunQuotaFailure is null
                        ? result.StandardError
                        : string.IsNullOrWhiteSpace(result.StandardError)
                            ? postRunQuotaFailure
                            : $"{result.StandardError}{Environment.NewLine}{postRunQuotaFailure}",
                    startedAt,
                    clock.GetUtcNow());
            }
            catch (OperationCanceledException)
            {
                var timedOut = timeoutSource?.IsCancellationRequested == true
                    && !cancellationToken.IsCancellationRequested;
                var state = timedOut
                    ? NebulaComputerProcessState.TimedOut
                    : NebulaComputerProcessState.Cancelled;
                var message = timedOut
                    ? $"O comando excedeu o timeout de {request.TimeoutSeconds}s e foi encerrado."
                    : "O comando foi cancelado.";
                return new NebulaComputerProcessResult(
                    processId,
                    request.Command,
                    workingDirectory,
                    state,
                    -1,
                    string.Empty,
                    message,
                    startedAt,
                    clock.GetUtcNow());
            }
            finally
            {
                running.TryRemove(processId, out _);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public IReadOnlyList<NebulaComputerProcessInfo> GetRunning(Guid computerId) =>
        running.Values
            .Where(process => process.Info.ComputerId == computerId)
            .Select(process => process.Info)
            .OrderBy(process => process.StartedAt)
            .ToArray();

    public Task StopAsync(Guid processId)
    {
        if (running.TryGetValue(processId, out var process))
        {
            try
            {
                process.Cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The process finished between the lookup and the cancellation.
            }
        }

        return Task.CompletedTask;
    }

    private static string? CheckDiskQuota(NebulaComputer computer)
    {
        if (computer.Limits.MaxDiskMb <= 0)
        {
            return null;
        }

        var limitBytes = computer.Limits.MaxDiskMb * 1024L * 1024L;
        var usedBytes = GetDirectorySize(computer.HomeRoot);
        if (usedBytes < limitBytes)
        {
            return null;
        }

        return $"O computador do Nebula excedeu a quota de disco de " +
            $"{computer.Limits.MaxDiskMb} MB (uso atual: {usedBytes / (1024L * 1024L)} MB).";
    }

    private static long GetDirectorySize(string root)
    {
        if (!Directory.Exists(root))
        {
            return 0;
        }

        long total = 0;
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            };
            foreach (var file in Directory.EnumerateFiles(root, "*", options))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch (IOException)
                {
                    // A file can disappear while the quota is being measured.
                }
                catch (UnauthorizedAccessException)
                {
                    // Ignore files the current process cannot inspect.
                }
            }
        }
        catch (IOException)
        {
            // The computer root can be removed concurrently.
        }
        catch (UnauthorizedAccessException)
        {
            // Ignore inaccessible roots and fall back to the measured total.
        }

        return total;
    }

    private static SemaphoreSlim CreateGate(NebulaComputer computer)
    {
        var maxProcesses = computer.Limits.MaxProcesses > 0
            ? computer.Limits.MaxProcesses
            : 1;
        return new SemaphoreSlim(maxProcesses, maxProcesses);
    }

    private static string ResolveWorkingDirectory(
        NebulaComputer computer,
        string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested))
        {
            return computer.ProjectsRoot;
        }

        if (requested.Any(char.IsControl))
        {
            throw new ArgumentException(
                "The working directory contains control characters.",
                nameof(requested));
        }

        var candidate = Path.GetFullPath(
            Path.IsPathRooted(requested)
                ? requested
                : Path.Combine(computer.HomeRoot, requested));

        if (PathContainment.IsUnder(candidate, computer.HomeRoot))
        {
            return candidate;
        }

        if (computer.Capabilities.CanReadHostWorkspace
            && !string.IsNullOrWhiteSpace(computer.HostWorkspaceRoot)
            && PathContainment.IsUnder(candidate, computer.HostWorkspaceRoot))
        {
            return candidate;
        }

        throw new UnauthorizedAccessException(
            "The working directory is outside the Nebula computer and its mounted workspaces.");
    }

    private sealed record RunningProcess(
        NebulaComputerProcessInfo Info,
        CancellationTokenSource Cancellation);
}

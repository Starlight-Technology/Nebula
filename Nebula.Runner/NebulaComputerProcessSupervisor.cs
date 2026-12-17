using System.Collections.Concurrent;

using Nebula.Core.Commands;
using Nebula.Core.Configuration;
using Nebula.Core.Computer;
using Nebula.Core.Execution;
using Nebula.Core.Safety;

namespace Nebula.Runner;

/// <summary>
/// Supervises processes for the virtual Nebula computer. It enforces execution
/// capability, keeps the working directory inside the computer home or an
/// explicitly mounted host workspace, bounds concurrent processes and supports
/// cancellation/timeout without falling back to the process current directory.
/// </summary>
public sealed class NebulaComputerProcessSupervisor(
    IComputerAwareCommandSandbox sandbox,
    IRuntimeCommandEnvironmentDetector? environmentDetector = null,
    TimeProvider? timeProvider = null) : INebulaComputerProcessSupervisor
{
    private const int DefaultTimeoutSeconds = 300;
    private const int MaximumTimeoutSeconds = 3600;
    private readonly IComputerAwareCommandSandbox isolatedSandbox =
        sandbox ?? throw new ArgumentNullException(nameof(sandbox));
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly IRuntimeCommandEnvironmentDetector commandEnvironmentDetector =
        environmentDetector ?? new RuntimeCommandEnvironmentDetector();
    private readonly ConcurrentDictionary<Guid, RunningProcess> running = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> gates = new();

    public async Task<NebulaComputerProcessResult> RunAsync(
        NebulaComputer computer,
        NebulaComputerProcessRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(computer);
        ArgumentNullException.ThrowIfNull(request);
        computer = NormalizeProfile(computer);
        if (string.IsNullOrWhiteSpace(request.Command))
        {
            throw new ArgumentException("A command is required.", nameof(request));
        }

        if (!computer.Capabilities.CanExecute)
        {
            throw new UnauthorizedAccessException(
                $"The '{computer.Profile}' profile does not allow process execution.");
        }

        if (!PathContainment.IsUnder(computer.ProjectsRoot, computer.HomeRoot))
        {
            throw new UnauthorizedAccessException(
                "The computer projects directory is outside its home mount.");
        }

        var workingDirectory = ResolveWorkingDirectory(computer, request.WorkingDirectory);
        var processId = Guid.NewGuid();
        var startedAt = clock.GetUtcNow();
        var gate = gates.GetOrAdd(computer.Id, _ => CreateGate(computer));
        await gate.WaitAsync(cancellationToken);
        try
        {
            var quotaPaths = new[] { computer.HomeRoot };
            var quotaFailure = DiskQuotaMonitor.Check(
                quotaPaths,
                computer.Limits.MaxDiskMb);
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

            var timeoutSeconds = request.TimeoutSeconds > 0
                ? Math.Min(request.TimeoutSeconds, MaximumTimeoutSeconds)
                : DefaultTimeoutSeconds;
            using var timeoutSource = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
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
                ShellCommandResult? result = null;
                var runtimeQuotaFailure = await DiskQuotaMonitor.RunAsync(
                    async token => result = await RunSandboxedAsync(computer, request.Command,
                        workingDirectory, token),
                    quotaPaths,
                    computer.Limits.MaxDiskMb,
                    linked.Token);
                if (runtimeQuotaFailure is not null)
                {
                    return new NebulaComputerProcessResult(
                        processId,
                        request.Command,
                        workingDirectory,
                        NebulaComputerProcessState.QuotaExceeded,
                        -1,
                        result?.StandardOutput ?? string.Empty,
                        result is null || string.IsNullOrWhiteSpace(result.StandardError)
                            ? runtimeQuotaFailure
                            : $"{result.StandardError.TrimEnd()}{Environment.NewLine}{runtimeQuotaFailure}",
                        startedAt,
                        clock.GetUtcNow());
                }

                var postRunQuotaFailure = DiskQuotaMonitor.Check(
                    quotaPaths,
                    computer.Limits.MaxDiskMb);
                var completed = result!;
                return new NebulaComputerProcessResult(
                    processId,
                    request.Command,
                    workingDirectory,
                    postRunQuotaFailure is not null
                        ? NebulaComputerProcessState.QuotaExceeded
                        : completed.ExitCode == 0
                            ? NebulaComputerProcessState.Completed
                            : NebulaComputerProcessState.Failed,
                    postRunQuotaFailure is not null ? -1 : completed.ExitCode,
                    completed.StandardOutput,
                    postRunQuotaFailure is null
                        ? completed.StandardError
                        : string.IsNullOrWhiteSpace(completed.StandardError)
                            ? postRunQuotaFailure
                            : $"{completed.StandardError}{Environment.NewLine}{postRunQuotaFailure}",
                    startedAt,
                    clock.GetUtcNow());
            }
            catch (OperationCanceledException)
            {
                var timedOut = timeoutSource.IsCancellationRequested &&
                               !cancellationToken.IsCancellationRequested;
                var state = timedOut
                    ? NebulaComputerProcessState.TimedOut
                    : NebulaComputerProcessState.Cancelled;
                var message = timedOut
                    ? $"O comando excedeu o timeout de {timeoutSeconds}s e foi encerrado."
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

    private static SemaphoreSlim CreateGate(NebulaComputer computer)
    {
        var maxProcesses = computer.Limits.MaxProcesses > 0
            ? computer.Limits.MaxProcesses
            : 1;
        return new SemaphoreSlim(maxProcesses, maxProcesses);
    }

    private Task<ShellCommandResult> RunSandboxedAsync(
        NebulaComputer computer,
        string commandText,
        string workingDirectory,
        CancellationToken cancellationToken)
    {
        var environment = commandEnvironmentDetector.Detect(workingDirectory);
        var shellKind = environment.Shell;
        if (!isolatedSandbox.IsEligible(shellKind) || shellKind is not (ShellKind.Bash or ShellKind.Sh or ShellKind.PowerShell))
        {
            throw new InvalidOperationException($"No isolated command backend supports shell '{shellKind}'.");
        }

        var resolved = CreateShellCommand(shellKind, commandText, workingDirectory);
        var mounts = BuildAllowedMounts(computer);
        var workingMount = mounts
            .Where(mount => PathContainment.IsUnder(workingDirectory, mount.Source))
            .OrderByDescending(mount => mount.Source.Length)
            .FirstOrDefault() ?? throw new UnauthorizedAccessException(
                "The command working directory has no explicit computer mount.");
        var relativeWorkingDirectory = Path.GetRelativePath(
            workingMount.Source,
            workingDirectory);
        var containerWorkingDirectory = workingMount.ContainerPath.TrimEnd('/');
        if (relativeWorkingDirectory != ".")
        {
            containerWorkingDirectory += "/" + relativeWorkingDirectory.Replace('\\', '/');
        }

        var options = new SandboxExecutionOptions(
            mounts,
            containerWorkingDirectory,
            computer.Limits.MaxMemoryMb,
            computer.Limits.MaxCpuPercent / 100d,
            computer.Capabilities.NetworkEnabled,
            computer.Limits.MaxDiskMb,
            computer.Limits.MaxProcesses);
        return isolatedSandbox.RunSandboxedAsync(
            shellKind,
            resolved,
            workingDirectory,
            options,
            cancellationToken);
    }

    private static NebulaComputer NormalizeProfile(NebulaComputer computer)
    {
        var profileCapabilities = NebulaComputerCapabilities.For(computer.Profile);
        var requestedCapabilities = computer.Capabilities;
        var limits = computer.Limits;
        var profileLimits = NebulaComputerLimits.DefaultFor(computer.Profile);
        return computer with
        {
            Capabilities = new NebulaComputerCapabilities(
                profileCapabilities.CanReadHostWorkspace && requestedCapabilities.CanReadHostWorkspace,
                profileCapabilities.CanWriteHostWorkspace && requestedCapabilities.CanWriteHostWorkspace,
                profileCapabilities.CanExecute && requestedCapabilities.CanExecute,
                profileCapabilities.NetworkEnabled && requestedCapabilities.NetworkEnabled,
                profileCapabilities.RequiresApproval || requestedCapabilities.RequiresApproval),
            Limits = new NebulaComputerLimits(
                Clamp(limits.MaxDiskMb, profileLimits.MaxDiskMb),
                Clamp(limits.MaxMemoryMb, profileLimits.MaxMemoryMb),
                Clamp(limits.MaxCpuPercent, profileLimits.MaxCpuPercent),
                (int)Clamp(limits.MaxProcesses, profileLimits.MaxProcesses))
        };
    }

    private static long Clamp(long requested, long profileMaximum) =>
        profileMaximum <= 0
            ? 0
            : requested <= 0
                ? profileMaximum
                : Math.Min(requested, profileMaximum);

    private static double Clamp(double requested, double profileMaximum) =>
        profileMaximum <= 0
            ? 0
            : !double.IsFinite(requested) || requested <= 0
                ? profileMaximum
                : Math.Min(requested, profileMaximum);

    private static IReadOnlyList<SandboxWorkspaceMount> BuildAllowedMounts(
        NebulaComputer computer)
    {
        var mounts = new List<SandboxWorkspaceMount>
        {
            new(computer.HomeRoot, computer.HomeRoot, "/home/nebula")
        };
        if ((computer.Profile is NebulaComputerProfile.AuthorizedWorkspace or NebulaComputerProfile.ExternalOperation) &&
            computer.Capabilities.CanReadHostWorkspace &&
            !string.IsNullOrWhiteSpace(computer.HostWorkspaceRoot))
        {
            var hostWorkspace = Path.GetFullPath(computer.HostWorkspaceRoot);
            if (!Directory.Exists(hostWorkspace))
            {
                throw new DirectoryNotFoundException("The authorized host workspace mount no longer exists.");
            }

            mounts.Add(new SandboxWorkspaceMount(
                hostWorkspace,
                hostWorkspace,
                "/workspace",
                ReadOnly: !computer.Capabilities.CanWriteHostWorkspace));
        }

        return mounts;
    }

    private static ResolvedCommand CreateShellCommand(
        ShellKind shellKind,
        string command,
        string workingDirectory)
    {
        var escaped = command.Replace("\"", "\\\"", StringComparison.Ordinal);
        return shellKind switch
        {
            ShellKind.Bash => new ResolvedCommand(
                "/bin/bash", $"-c \"{escaped}\"", command, workingDirectory, []),
            ShellKind.Sh => new ResolvedCommand(
                "/bin/sh", $"-c \"{escaped}\"", command, workingDirectory, []),
            ShellKind.PowerShell => new ResolvedCommand(
                "pwsh", $"-NoProfile -NonInteractive -Command \"{escaped}\"",
                command, workingDirectory, []),
            _ => throw new InvalidOperationException($"Unsupported shell '{shellKind}'.")
        };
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

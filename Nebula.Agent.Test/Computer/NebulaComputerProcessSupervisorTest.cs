using Nebula.Core.Commands;
using Nebula.Core.Computer;
using Nebula.Core.Execution;
using Nebula.Runner;
using Nebula.Services.Computer;

namespace Nebula.Agent.Test.Computer;

public sealed class NebulaComputerProcessSupervisorTest : IDisposable
{
    private readonly string tempRoot = Path.Combine(
        Path.GetTempPath(),
        $"nebula-computer-process-test-{Guid.NewGuid():N}");

    private readonly NebulaComputerService computers;
    private readonly RecordingComputerSandbox sandbox = new();
    private readonly NebulaComputerProcessSupervisor supervisor;

    public NebulaComputerProcessSupervisorTest()
    {
        computers = new NebulaComputerService(new NebulaComputerOptions
        {
            RootPath = tempRoot
        });
        supervisor = new NebulaComputerProcessSupervisor(
            sandbox,
            new RuntimeCommandEnvironmentDetector());
    }

    [Fact]
    public async Task readonly_computer_rejects_process_execution()
    {
        var computer = await computers.GetOrCreateAsync(
            "user-1",
            profile: NebulaComputerProfile.ReadOnly);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => supervisor.RunAsync(
                computer,
                new NebulaComputerProcessRequest("echo hello")));
    }

    [Fact]
    public async Task isolated_lab_must_pass_network_and_resource_limits_to_sandbox_backend()
    {
        var computer = await computers.GetOrCreateAsync(
            "user-1",
            profile: NebulaComputerProfile.IsolatedLab);
        var profileLimits = NebulaComputerLimits.DefaultFor(NebulaComputerProfile.IsolatedLab);
        computer = computer with
        {
            HostWorkspaceRoot = "/etc",
            Mounts = [new NebulaComputerMount("/etc", "/etc", ReadOnly: false)],
            Capabilities = computer.Capabilities with
            {
                CanReadHostWorkspace = true,
                CanWriteHostWorkspace = true,
                NetworkEnabled = true
            },
            Limits = new NebulaComputerLimits(100_000, 100_000, 5_000, 10_000)
        };

        var result = await supervisor.RunAsync(
            computer,
            new NebulaComputerProcessRequest("pwd"));

        Assert.Equal(NebulaComputerProcessState.Completed, result.State);
        Assert.Equal(computer.ProjectsRoot, result.WorkingDirectory);
        Assert.Contains(
            Path.GetFileName(computer.ProjectsRoot),
            result.StandardOutput,
            StringComparison.Ordinal);
        Assert.NotNull(sandbox.LastOptions);
        Assert.False(sandbox.LastOptions.NetworkEnabled);
        Assert.Equal(profileLimits.MaxMemoryMb, sandbox.LastOptions.MemoryLimitMb);
        Assert.Equal(profileLimits.MaxCpuPercent / 100d, sandbox.LastOptions.CpuLimit);
        Assert.Equal(profileLimits.MaxDiskMb, sandbox.LastOptions.MaxDiskMb);
        Assert.Equal(profileLimits.MaxProcesses, sandbox.LastOptions.MaxProcesses);
        Assert.Equal(computer.HomeRoot, Assert.Single(sandbox.LastOptions.Mounts).Source);
    }

    [Fact]
    public void process_supervisor_must_require_a_computer_aware_sandbox_backend()
    {
        Assert.Throws<ArgumentNullException>(() => new NebulaComputerProcessSupervisor(
            null!, new RuntimeCommandEnvironmentDetector()));
    }

    [Fact]
    public async Task working_directory_cannot_escape_the_computer()
    {
        var computer = await computers.GetOrCreateAsync(
            "user-1",
            profile: NebulaComputerProfile.IsolatedLab);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => supervisor.RunAsync(
                computer,
                new NebulaComputerProcessRequest("pwd", "../escape")));
    }

    [Fact]
    public async Task process_execution_must_be_cancelled_when_timeout_expires()
    {
        var computer = await computers.GetOrCreateAsync(
            "user-timeout",
            profile: NebulaComputerProfile.IsolatedLab);
        sandbox.WaitUntilCancelled = true;

        var result = await supervisor.RunAsync(
            computer,
            new NebulaComputerProcessRequest("wait-forever", TimeoutSeconds: 1));

        Assert.Equal(NebulaComputerProcessState.TimedOut, result.State);
        Assert.Contains("1s", result.StandardError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task authorized_workspace_allows_its_mounted_host_directory()
    {
        var hostWorkspace = Path.Combine(tempRoot, "host-workspace");
        Directory.CreateDirectory(hostWorkspace);
        var computer = await computers.GetOrCreateAsync(
            "user-1",
            hostWorkspace,
            NebulaComputerProfile.AuthorizedWorkspace);

        var result = await supervisor.RunAsync(
            computer,
            new NebulaComputerProcessRequest("pwd", hostWorkspace));

        Assert.Equal(NebulaComputerProcessState.Completed, result.State);
        Assert.Equal(hostWorkspace, result.WorkingDirectory);
    }

    [Fact]
    public async Task disk_quota_blocks_execution_before_starting_a_process()
    {
        var computer = await computers.GetOrCreateAsync(
            "user-1",
            profile: NebulaComputerProfile.IsolatedLab);
        computer = computer with
        {
            Limits = new NebulaComputerLimits(
                MaxDiskMb: 1,
                MaxMemoryMb: 0,
                MaxCpuPercent: 0,
                MaxProcesses: 1)
        };
        var oversized = Path.Combine(computer.HomeRoot, "oversized.bin");
        await File.WriteAllBytesAsync(oversized, new byte[2 * 1024 * 1024]);

        var result = await supervisor.RunAsync(
            computer,
            new NebulaComputerProcessRequest("pwd"));

        Assert.Equal(NebulaComputerProcessState.QuotaExceeded, result.State);
        Assert.Equal(-1, result.ExitCode);
        Assert.Contains("quota", result.StandardError, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    private sealed class RecordingComputerSandbox : IComputerAwareCommandSandbox
    {
        public SandboxExecutionOptions? LastOptions { get; private set; }
        public bool WaitUntilCancelled { get; set; }

        public SandboxMode Mode => SandboxMode.Disabled;

        public bool IsEligible(ShellKind shellKind) =>
            shellKind is ShellKind.Bash or ShellKind.Sh or ShellKind.PowerShell;

        public Task<ShellCommandResult> RunSandboxedAsync(
            ShellKind shellKind,
            ResolvedCommand command,
            string workingDirectory,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Computer-aware sandbox options are required.");

        public async Task<ShellCommandResult> RunSandboxedAsync(
            ShellKind shellKind,
            ResolvedCommand command,
            string workingDirectory,
            SandboxExecutionOptions options,
            CancellationToken cancellationToken)
        {
            LastOptions = options;
            if (WaitUntilCancelled)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            return new ShellCommandResult
            {
                Command = command.DisplayCommand,
                WorkingDirectory = workingDirectory,
                StandardOutput = workingDirectory,
                ExitCode = 0
            };
        }
    }
}

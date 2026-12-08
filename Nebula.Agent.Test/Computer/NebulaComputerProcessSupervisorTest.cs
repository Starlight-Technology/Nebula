using Nebula.Core.Computer;
using Nebula.Runner;
using Nebula.Services.Computer;

namespace Nebula.Agent.Test.Computer;

public sealed class NebulaComputerProcessSupervisorTest : IDisposable
{
    private readonly string tempRoot = Path.Combine(
        Path.GetTempPath(),
        $"nebula-computer-process-test-{Guid.NewGuid():N}");

    private readonly NebulaComputerService computers;
    private readonly NebulaComputerProcessSupervisor supervisor = new();

    public NebulaComputerProcessSupervisorTest()
    {
        computers = new NebulaComputerService(new NebulaComputerOptions
        {
            RootPath = tempRoot
        });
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
    public async Task isolated_lab_runs_inside_its_own_projects_directory()
    {
        var computer = await computers.GetOrCreateAsync(
            "user-1",
            profile: NebulaComputerProfile.IsolatedLab);

        var result = await supervisor.RunAsync(
            computer,
            new NebulaComputerProcessRequest("pwd"));

        Assert.Equal(NebulaComputerProcessState.Completed, result.State);
        Assert.Equal(computer.ProjectsRoot, result.WorkingDirectory);
        Assert.Contains(
            Path.GetFileName(computer.ProjectsRoot),
            result.StandardOutput,
            StringComparison.Ordinal);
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
}

using Nebula.Core.Computer;
using Nebula.Services.Computer;

namespace Nebula.Agent.Test.Computer;

public sealed class NebulaComputerServiceTest : IDisposable
{
    private readonly string tempRoot = Path.Combine(
        Path.GetTempPath(),
        $"nebula-computer-test-{Guid.NewGuid():N}");

    private NebulaComputerService CreateService() => new(new NebulaComputerOptions
    {
        RootPath = tempRoot
    });

    [Fact]
    public async Task isolated_lab_has_own_home_and_no_host_workspace_mount()
    {
        var service = CreateService();
        var hostWorkspace = CreateDirectory("host-workspace");

        var computer = await service.GetOrCreateAsync(
            "user-1",
            hostWorkspace,
            NebulaComputerProfile.IsolatedLab);

        Assert.True(Directory.Exists(computer.HomeRoot));
        Assert.True(Directory.Exists(computer.ProjectsRoot));
        Assert.True(Directory.Exists(computer.TempRoot));
        Assert.True(Directory.Exists(computer.ConfigRoot));
        Assert.Null(computer.HostWorkspaceRoot);
        Assert.DoesNotContain(
            computer.Mounts,
            mount => mount.HostPath == hostWorkspace);
        Assert.False(computer.CanUseNetwork);
        Assert.False(computer.Capabilities.CanWriteHostWorkspace);
    }

    [Fact]
    public async Task authorized_workspace_mounts_host_workspace_read_write()
    {
        var service = CreateService();
        var hostWorkspace = CreateDirectory("host-workspace");

        var computer = await service.GetOrCreateAsync(
            "user-1",
            hostWorkspace,
            NebulaComputerProfile.AuthorizedWorkspace);

        Assert.Equal(hostWorkspace, computer.HostWorkspaceRoot);
        var mount = Assert.Single(
            computer.Mounts,
            candidate => candidate.HostPath == hostWorkspace);
        Assert.Equal("/workspace", mount.ContainerPath);
        Assert.False(mount.ReadOnly);
        Assert.True(computer.Capabilities.CanWriteHostWorkspace);
    }

    [Fact]
    public async Task readonly_profile_mounts_workspace_read_only_and_cannot_execute()
    {
        var service = CreateService();
        var hostWorkspace = CreateDirectory("host-workspace");

        var computer = await service.GetOrCreateAsync(
            "user-1",
            hostWorkspace,
            NebulaComputerProfile.ReadOnly);

        var mount = Assert.Single(
            computer.Mounts,
            candidate => candidate.HostPath == hostWorkspace);
        Assert.True(mount.ReadOnly);
        Assert.False(computer.Capabilities.CanExecute);
        Assert.True(computer.IsReadOnly);
    }

    [Fact]
    public async Task external_operation_enables_network_but_requires_approval()
    {
        var service = CreateService();

        var computer = await service.GetOrCreateAsync(
            "user-1",
            profile: NebulaComputerProfile.ExternalOperation);

        Assert.True(computer.CanUseNetwork);
        Assert.True(computer.Capabilities.RequiresApproval);
    }

    [Fact]
    public async Task default_profile_comes_from_options_when_not_specified()
    {
        var service = new NebulaComputerService(new NebulaComputerOptions
        {
            RootPath = tempRoot,
            DefaultProfile = NebulaComputerProfile.ReadOnly
        });

        var computer = await service.GetOrCreateAsync("user-1");

        Assert.Equal(NebulaComputerProfile.ReadOnly, computer.Profile);
        Assert.False(computer.Capabilities.CanExecute);
    }

    [Fact]
    public async Task same_user_gets_a_stable_computer_identity()
    {
        var service = CreateService();

        var first = await service.GetOrCreateAsync("user-1");
        var second = await service.GetOrCreateAsync("user-1");

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.HomeRoot, second.HomeRoot);
    }

    [Fact]
    public async Task resolve_inside_computer_blocks_traversal_and_rooted_paths()
    {
        var service = CreateService();
        var computer = await service.GetOrCreateAsync("user-1");

        Assert.Equal(
            Path.Combine(computer.HomeRoot, "projects", "app"),
            service.ResolveInsideComputer(computer, "projects/app"));
        Assert.Throws<UnauthorizedAccessException>(
            () => service.ResolveInsideComputer(computer, "../escape"));
        Assert.Throws<ArgumentException>(
            () => service.ResolveInsideComputer(computer, Path.GetTempPath()));
    }

    [Fact]
    public async Task users_get_isolated_homes_and_cannot_resolve_each_other()
    {
        var service = CreateService();
        var first = await service.GetOrCreateAsync("user-1");
        var second = await service.GetOrCreateAsync("user-2");

        Assert.NotEqual(first.HomeRoot, second.HomeRoot);
        Assert.False(service.IsInsideComputer(first, second.HomeRoot));
        Assert.False(service.IsInsideComputer(second, first.HomeRoot));
        Assert.Throws<ArgumentException>(
            () => service.ResolveInsideComputer(first, second.HomeRoot));
    }

    [Fact]
    public async Task delete_removes_only_the_user_computer()
    {
        var service = CreateService();
        var computer = await service.GetOrCreateAsync("user-1");
        var other = await service.GetOrCreateAsync("user-2");

        await service.DeleteAsync("user-1");

        Assert.False(Directory.Exists(computer.HomeRoot));
        Assert.True(Directory.Exists(other.HomeRoot));
    }

    [Fact]
    public void root_cannot_be_the_filesystem_root()
    {
        var root = Path.GetPathRoot(Path.GetTempPath())!;

        Assert.Throws<InvalidOperationException>(
            () => new NebulaComputerService(new NebulaComputerOptions { RootPath = root }));
    }

    private string CreateDirectory(string name)
    {
        var path = Path.Combine(tempRoot, name);
        Directory.CreateDirectory(path);
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }
}

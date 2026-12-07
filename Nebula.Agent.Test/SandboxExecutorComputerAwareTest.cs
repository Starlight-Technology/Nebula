using Moq;

using Nebula.Core.Commands;
using Nebula.Core.Configuration;
using Nebula.Core.Sandbox;
using Nebula.Runner;
using Nebula.Sandbox;

namespace Nebula.Agent.Test;

public sealed class SandboxExecutorComputerAwareTest : IDisposable
{
    private readonly string hostRoot = Path.Combine(
        Path.GetTempPath(),
        "nebula-sidecar-tests",
        Guid.NewGuid().ToString("N"));
    private readonly string containerRoot = "/tmp";

    [Fact]
    public async Task computer_mounts_are_mapped_and_limits_are_applied()
    {
        var token = Guid.NewGuid().ToString("N");
        var containerSource = $"{containerRoot}/nebula-sidecar-{token}";
        var hostSource = Path.Combine(hostRoot, $"nebula-sidecar-{token}");
        Directory.CreateDirectory(hostSource);
        ResolvedCommand? captured = null;
        var executor = new Mock<IResolvedCommandExecutor>();
        executor
            .Setup(value => value.RunCommandDetailedAsync(
                It.IsAny<ResolvedCommand>(),
                It.IsAny<CancellationToken>()))
            .Callback<ResolvedCommand, CancellationToken>((command, _) =>
                captured = command)
            .ReturnsAsync(new ShellCommandResult
            {
                Command = "echo oi",
                WorkingDirectory = hostSource,
                StandardOutput = "ok",
                ExitCode = 0
            });
        var sandbox = new SandboxExecutor(
            new SandboxOptions
            {
                HostTempRoot = hostRoot,
                ContainerTempRoot = containerRoot,
                Runtime = SandboxContainerRuntime.Docker,
                MaxTimeoutSeconds = 10
            },
            new FakeRuntimeLocator(),
            executor.Object);
        var request = new SandboxRunRequest(
            ShellKind.Bash,
            new SandboxCommandRequest(
                "bash",
                "-c \"echo oi\"",
                "echo oi",
                containerSource),
            containerSource,
            "alpine",
            128,
            0.5,
            5,
            Mounts:
            [
                new SandboxMountRequest(
                    containerSource,
                    containerSource,
                    "/home/nebula")
            ],
            ContainerWorkingDirectory: "/home/nebula",
            NetworkEnabled: true,
            MaxDiskMb: 64,
            MaxProcesses: 8);

        var response = await sandbox.RunAsync(request, CancellationToken.None);

        Assert.Equal(0, response.ExitCode);
        Assert.NotNull(captured);
        Assert.Contains($"\"{hostSource}:/home/nebula:rw\"", captured!.Arguments);
        Assert.Contains("-w /home/nebula", captured.Arguments);
        Assert.Contains("--memory 128m", captured.Arguments);
        Assert.Contains("--cpus 0.5", captured.Arguments);
        Assert.Contains("--pids-limit 8", captured.Arguments);
        Assert.DoesNotContain("--network none", captured.Arguments);
        Assert.Contains("/home/nebula", captured.Arguments);
    }

    [Fact]
    public async Task computer_disk_quota_is_checked_before_runtime()
    {
        var token = Guid.NewGuid().ToString("N");
        var containerSource = $"{containerRoot}/nebula-sidecar-{token}";
        var hostSource = Path.Combine(hostRoot, $"nebula-sidecar-{token}");
        Directory.CreateDirectory(hostSource);
        await File.WriteAllBytesAsync(
            Path.Combine(hostSource, "large.bin"),
            new byte[2 * 1024 * 1024]);
        var executor = new Mock<IResolvedCommandExecutor>();
        var sandbox = new SandboxExecutor(
            new SandboxOptions
            {
                HostTempRoot = hostRoot,
                ContainerTempRoot = containerRoot,
                Runtime = SandboxContainerRuntime.Docker
            },
            new FakeRuntimeLocator(),
            executor.Object);
        var request = new SandboxRunRequest(
            ShellKind.Bash,
            new SandboxCommandRequest("bash", "-c \"echo oi\"", "echo oi", containerSource),
            containerSource,
            "alpine",
            0,
            0,
            5,
            Mounts:
            [
                new SandboxMountRequest(containerSource, containerSource, "/home/nebula")
            ],
            ContainerWorkingDirectory: "/home/nebula",
            MaxDiskMb: 1);

        var response = await sandbox.RunAsync(request, CancellationToken.None);

        Assert.Equal(-1, response.ExitCode);
        Assert.Contains("disk quota", response.StandardError, StringComparison.OrdinalIgnoreCase);
        executor.Verify(
            value => value.RunCommandDetailedAsync(
                It.IsAny<ResolvedCommand>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    public void Dispose()
    {
        if (Directory.Exists(hostRoot))
        {
            Directory.Delete(hostRoot, recursive: true);
        }
    }

    private sealed class FakeRuntimeLocator : ISandboxRuntimeLocator
    {
        public SandboxRuntimeInfo? Locate(SandboxContainerRuntime preference) =>
            new("docker", "docker", RelabelWorkspace: false);
    }
}

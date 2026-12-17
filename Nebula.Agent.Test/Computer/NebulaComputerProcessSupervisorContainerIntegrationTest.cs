using Nebula.Core.Computer;
using Nebula.Core.Configuration;
using Nebula.Core.Execution;
using Nebula.Runner;
using Nebula.Services.Computer;

namespace Nebula.Agent.Test.Computer;

public sealed class NebulaComputerProcessSupervisorContainerIntegrationTest : IDisposable
{
    private const string ImageVariable = "NEBULA_TEST_COMPUTER_SANDBOX_IMAGE";
    private readonly string tempRoot = Path.Combine(
        Path.GetTempPath(),
        $"nebula-computer-container-test-{Guid.NewGuid():N}");

    [ComputerContainerFact]
    public async Task isolated_lab_command_runs_in_a_real_container_and_returns_file_evidence()
    {
        var image = Environment.GetEnvironmentVariable(ImageVariable)!;
        var runtime = NebulaRuntimeSettings.ParseSandboxRuntime(
            Environment.GetEnvironmentVariable("NEBULA_TEST_COMPUTER_SANDBOX_RUNTIME"));
        var computers = new NebulaComputerService(new NebulaComputerOptions
        {
            RootPath = tempRoot
        });
        var computer = await computers.GetOrCreateAsync(
            "container-integration-test",
            profile: NebulaComputerProfile.IsolatedLab);
        var settings = new NebulaRuntimeSettings
        {
            SandboxImage = image,
            SandboxRuntime = runtime
        };
        var sandbox = new DockerCommandSandbox(
            new ShellExecutor(),
            settings,
            new SandboxRuntimeLocator());
        var supervisor = new NebulaComputerProcessSupervisor(sandbox);
        const string marker = "NEBULA-COMPUTER-CONTAINER-001";

        var result = await supervisor.RunAsync(
            computer,
            new NebulaComputerProcessRequest(
                $"printf '%s' {marker} > /home/nebula/projects/result.txt && cat /home/nebula/projects/result.txt",
                computer.ProjectsRoot,
                TimeoutSeconds: 120));

        Assert.Equal(NebulaComputerProcessState.Completed, result.State);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(marker, result.StandardOutput.Trim());
        Assert.Equal(marker, await File.ReadAllTextAsync(
            Path.Combine(computer.ProjectsRoot, "result.txt")));
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }
}

internal sealed class ComputerContainerFactAttribute : FactAttribute
{
    public ComputerContainerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(
                Environment.GetEnvironmentVariable("NEBULA_TEST_COMPUTER_SANDBOX_IMAGE")))
        {
            Skip = "Set NEBULA_TEST_COMPUTER_SANDBOX_IMAGE to an available local SDK image to run the container integration test.";
        }
    }
}

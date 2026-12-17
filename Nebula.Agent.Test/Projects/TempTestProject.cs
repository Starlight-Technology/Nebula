using System.Diagnostics;

using Nebula.Core.Projects;
using Nebula.Services.Projects;

namespace Nebula.Agent.Test.Projects;

internal sealed class TempTestProject : IDisposable
{
    private readonly TempTestWorkspace workspace = new();

    public string Path => workspace.Path;

    public async Task<ProjectScaffoldResult> ScaffoldDotNetConsoleAsync(
        CancellationToken cancellationToken = default)
        => await ScaffoldAsync("dotnet-console", cancellationToken);

    public async Task<ProjectScaffoldResult> ScaffoldAsync(
        string templateId,
        CancellationToken cancellationToken = default)
    {
        var scaffolder = new ProjectScaffolder(
            new ProjectTemplateCatalog(),
            workspaceRoot: Path);

        return await scaffolder.ScaffoldAsync(
            new ProjectScaffoldRequest(templateId, Path),
            cancellationToken);
    }

    public async Task<(int ExitCode, string Output)> BuildApplicationAsync(
        CancellationToken cancellationToken = default)
    {
        return await RunDotNetAsync(
            [
                "build",
                "src/App/App.csproj",
                "--nologo",
                "--verbosity",
                "quiet",
                "-p:RestoreIgnoreFailedSources=true"
            ],
            cancellationToken);
    }

    public async Task<(int ExitCode, string Output)> RunGeneratedTestsAsync(
        CancellationToken cancellationToken = default)
    {
        return await RunDotNetAsync(
            [
                "test",
                "tests/App.Tests/App.Tests.csproj",
                "--nologo",
                "--verbosity",
                "quiet",
                "-p:RestoreIgnoreFailedSources=true"
            ],
            cancellationToken);
    }

    public async Task<(int ExitCode, string Output)> RunApplicationAsync(
        CancellationToken cancellationToken = default)
    {
        return await RunDotNetAsync(
            [
                "run",
                "--project",
                "src/App/App.csproj",
                "--no-build",
                "--no-restore",
                "--",
                "Nebula"
            ],
            cancellationToken);
    }

    public async Task<(int ExitCode, string Output)> RunGeneratedApiTestsAsync(
        CancellationToken cancellationToken = default)
    {
        return await RunDotNetAsync(
            [
                "test",
                "tests/Api.Tests/Api.Tests.csproj",
                "--nologo",
                "--verbosity",
                "quiet",
                "-p:RestoreIgnoreFailedSources=true"
            ],
            cancellationToken);
    }

    public async Task<(int ExitCode, string Output)> CompilePythonScriptAsync(
        CancellationToken cancellationToken = default)
    {
        return await RunProcessAsync(
            "python3",
            ["-m", "py_compile", "main.py"],
            cancellationToken);
    }

    public async Task<(int ExitCode, string Output)> RunPythonPackageSmokeAsync(
        CancellationToken cancellationToken = default)
    {
        return await RunProcessAsync(
            "python3",
            [
                "-c",
                "import sys, tomllib; sys.path.insert(0, 'src'); from package.core import greet; assert greet('Nebula') == 'Hello, Nebula!'; assert any(dep.startswith('pytest') for dep in tomllib.load(open('pyproject.toml', 'rb'))['project']['optional-dependencies']['test'])"
            ],
            cancellationToken);
    }

    private async Task<(int ExitCode, string Output)> RunDotNetAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken) =>
        await RunProcessAsync("dotnet", arguments, cancellationToken);

    private async Task<(int ExitCode, string Output)> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                WorkingDirectory = Path,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        foreach (var argument in arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        if (!process.Start())
        {
            throw new InvalidOperationException("Could not start dotnet build for the temporary project.");
        }

        var standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var standardError = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            if (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("Building the temporary .NET project exceeded two minutes.");
            }

            throw;
        }

        return (process.ExitCode, $"{await standardOutput}{await standardError}");
    }

    public void Dispose() => workspace.Dispose();
}

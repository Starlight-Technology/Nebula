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
    {
        var scaffolder = new ProjectScaffolder(
            new ProjectTemplateCatalog(),
            workspaceRoot: Path);

        return await scaffolder.ScaffoldAsync(
            new ProjectScaffoldRequest("dotnet-console", Path),
            cancellationToken);
    }

    public async Task<(int ExitCode, string Output)> BuildApplicationAsync(
        CancellationToken cancellationToken = default)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "dotnet",
                WorkingDirectory = Path,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        process.StartInfo.ArgumentList.Add("build");
        process.StartInfo.ArgumentList.Add("src/App/App.csproj");
        process.StartInfo.ArgumentList.Add("--nologo");
        process.StartInfo.ArgumentList.Add("--verbosity");
        process.StartInfo.ArgumentList.Add("quiet");
        process.StartInfo.ArgumentList.Add("-p:RestoreIgnoreFailedSources=true");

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

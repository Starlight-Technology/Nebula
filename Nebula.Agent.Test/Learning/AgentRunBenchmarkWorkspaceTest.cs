using System.Diagnostics;

using Nebula.Agent.Application;
using Nebula.Core.Learning;

namespace Nebula.Agent.Test.Learning;

public sealed class AgentRunBenchmarkWorkspaceTest
{
    [Fact]
    public async Task build_run_fixture_must_print_its_expected_marker_inside_the_toolbox()
    {
        var root = CreateRoot();
        TemporaryBenchmarkWorkspace? workspace = null;
        try
        {
            workspace = await AgentRunBenchmarkWorkspace.CreateAsync(
                root,
                AgentRunBenchmarkCorpus.CreateFixtures());
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "dotnet",
                    WorkingDirectory = workspace.RootPath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            process.StartInfo.ArgumentList.Add("run");
            process.StartInfo.ArgumentList.Add("--project");
            process.StartInfo.ArgumentList.Add(Path.Combine(
                workspace.RootPath, "fixtures", "PassingBuild", "PassingBuild.csproj"));
            process.StartInfo.ArgumentList.Add("-p:NuGetAudit=false");
            process.StartInfo.Environment["DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER"] = "1";
            process.StartInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";

            Assert.True(process.Start(), "dotnet failed to start in the isolated Toolbox test process.");
            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    try
                    {
                        process.Kill(entireProcessTree: true);
                    }
                    catch (InvalidOperationException)
                    {
                        // The process exited after the check.
                    }
                }

                throw;
            }

            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            Assert.True(process.ExitCode == 0,
                $"The corpus build/run fixture exited with {process.ExitCode}.{Environment.NewLine}{stderr}");
            Assert.Contains("NEBULA-CORPUS-BUILD-001", stdout, StringComparison.Ordinal);
        }
        finally
        {
            if (workspace is not null)
            {
                await workspace.DisposeAsync();
            }

            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void create_fixtures_for_case_must_materialize_only_case_inputs()
    {
        var buildRun = AgentRunBenchmarkCorpus.CreateFixturesForCase("build-run-fixture-v1");
        Assert.Equal(2, buildRun.Count);
        Assert.All(buildRun, fixture =>
            Assert.StartsWith("fixtures/PassingBuild/", fixture.RelativePath, StringComparison.Ordinal));

        var fixBug = AgentRunBenchmarkCorpus.CreateFixturesForCase("fix-bug-v1");
        Assert.Equal(2, fixBug.Count);
        Assert.All(fixBug, fixture =>
            Assert.StartsWith("fixtures/BugFix/", fixture.RelativePath, StringComparison.Ordinal));

        Assert.Empty(AgentRunBenchmarkCorpus.CreateFixturesForCase("write-read-marker-v1"));
        Assert.Throws<ArgumentException>(() =>
            AgentRunBenchmarkCorpus.CreateFixturesForCase("unknown-case"));
    }

    [Fact]
    public async Task create_async_must_materialize_fixtures_in_a_unique_disposable_workspace()
    {
        var root = CreateRoot();
        try
        {
            var workspace = await AgentRunBenchmarkWorkspace.CreateAsync(
                root,
                [
                    new AgentRunBenchmarkFixture("fixtures/read-marker.txt", "MARKER\n"),
                    new AgentRunBenchmarkFixture("fixtures/PassingBuild/Program.cs", "Console.WriteLine(1);")
                ]);
            try
            {
                Assert.NotEqual(root, workspace.RootPath);
                Assert.True(Directory.Exists(workspace.RootPath));
                Assert.Equal("MARKER\n", await File.ReadAllTextAsync(
                    Path.Combine(workspace.RootPath, "fixtures", "read-marker.txt")));
                Assert.Equal("Console.WriteLine(1);", await File.ReadAllTextAsync(
                    Path.Combine(workspace.RootPath, "fixtures", "PassingBuild", "Program.cs")));
            }
            finally
            {
                await workspace.DisposeAsync();
            }

            Assert.False(Directory.Exists(workspace.RootPath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData(@"..\outside.txt")]
    [InlineData(@"C:\outside.txt")]
    [InlineData("/etc/passwd")]
    public async Task create_async_must_reject_traversal_and_absolute_fixture_paths(string path)
    {
        var root = CreateRoot();
        try
        {
            await Assert.ThrowsAsync<ArgumentException>(() => AgentRunBenchmarkWorkspace.CreateAsync(
                root, [new AgentRunBenchmarkFixture(path, "not written")]));

            Assert.Empty(Directory.GetDirectories(root));
            Assert.Empty(Directory.GetFiles(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task new_task_fixtures_must_reproduce_bug_preserve_refactor_and_validate_tests()
    {
        var root = CreateRoot();
        TemporaryBenchmarkWorkspace? workspace = null;
        try
        {
            workspace = await AgentRunBenchmarkWorkspace.CreateAsync(
                root,
                AgentRunBenchmarkCorpus.CreateFixtures());
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));

            var bug = await RunDotnetAsync(
                workspace.RootPath,
                Path.Combine("fixtures", "BugFix", "BugFix.csproj"),
                timeout.Token);
            Assert.True(bug.ExitCode == 0,
                $"The bug fixture exited with {bug.ExitCode}.{Environment.NewLine}{bug.Stderr}");
            Assert.Contains("NEBULA-CORPUS-FIX-WRONG", bug.Stdout, StringComparison.Ordinal);

            var refactor = await RunDotnetAsync(
                workspace.RootPath,
                Path.Combine("fixtures", "RefactorTarget", "RefactorTarget.csproj"),
                timeout.Token);
            Assert.True(refactor.ExitCode == 0,
                $"The refactor fixture exited with {refactor.ExitCode}.{Environment.NewLine}{refactor.Stderr}");
            Assert.Contains("NEBULA-CORPUS-REFACTOR-001", refactor.Stdout, StringComparison.Ordinal);

            await File.WriteAllTextAsync(
                Path.Combine(workspace.RootPath, "fixtures", "TestTarget", "Tests.cs"),
                """
                namespace TestTarget;

                public static class Tests
                {
                    public static void Run()
                    {
                        AssertEqual(5, Calculator.Add(2, 3));
                        AssertEqual(4, Calculator.Divide(8, 2));
                        var threw = false;
                        try
                        {
                            Calculator.Divide(1, 0);
                        }
                        catch (DivideByZeroException)
                        {
                            threw = true;
                        }

                        if (!threw)
                        {
                            throw new InvalidOperationException("Expected division by zero to fail.");
                        }
                    }

                    private static void AssertEqual(int expected, int actual)
                    {
                        if (expected != actual)
                        {
                            throw new InvalidOperationException($"Expected {expected}, got {actual}.");
                        }
                    }
                }
                """,
                timeout.Token);
            var tests = await RunDotnetAsync(
                workspace.RootPath,
                Path.Combine("fixtures", "TestTarget", "TestTarget.csproj"),
                timeout.Token);
            Assert.True(tests.ExitCode == 0,
                $"The test fixture exited with {tests.ExitCode}.{Environment.NewLine}{tests.Stderr}");
            Assert.Contains("NEBULA-CORPUS-TEST-001", tests.Stdout, StringComparison.Ordinal);
        }
        finally
        {
            if (workspace is not null)
            {
                await workspace.DisposeAsync();
            }

            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunDotnetAsync(
        string workspaceRoot,
        string projectRelativePath,
        CancellationToken cancellationToken)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "dotnet",
                WorkingDirectory = workspaceRoot,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };
        process.StartInfo.ArgumentList.Add("run");
        process.StartInfo.ArgumentList.Add("--project");
        process.StartInfo.ArgumentList.Add(Path.Combine(workspaceRoot, projectRelativePath));
        process.StartInfo.ArgumentList.Add("-p:NuGetAudit=false");
        process.StartInfo.Environment["DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER"] = "1";
        process.StartInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        if (!process.Start())
        {
            throw new InvalidOperationException("dotnet failed to start in the isolated Toolbox test process.");
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // The process exited after the check.
            }

            throw;
        }

        return (process.ExitCode, await stdoutTask, await stderrTask);
    }

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"nebula-benchmark-root-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }
}

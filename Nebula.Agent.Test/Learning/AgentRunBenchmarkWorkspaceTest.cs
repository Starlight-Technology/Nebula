using Nebula.Agent.Application;
using Nebula.Core.Learning;

namespace Nebula.Agent.Test.Learning;

public sealed class AgentRunBenchmarkWorkspaceTest
{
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

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"nebula-benchmark-root-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }
}

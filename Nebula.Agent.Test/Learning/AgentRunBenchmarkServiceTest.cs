using System.Text.Json;

using Moq;

using Nebula.Agent.Application;
using Nebula.Core.Agent;
using Nebula.Core.Interactions;
using Nebula.Core.Learning;

namespace Nebula.Agent.Test.Learning;

public sealed class AgentRunBenchmarkServiceTest
{
    [Fact]
    public async Task evaluate_async_must_save_versioned_report_without_persisting_run_response()
    {
        var root = CreateWorkspace();
        try
        {
            var id = Guid.NewGuid();
            const string sensitiveResponse = "verified output with private-run-detail";
            var run = CreateRun(id, root, sensitiveResponse);
            var store = new Mock<IAgentRunStore>();
            store.Setup(value => value.GetRunAsync(id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(run);
            var service = new AgentRunBenchmarkService(store.Object);

            var report = await service.EvaluateAsync(
                root,
                [new AgentRunBenchmarkCase("read", "Read file", [Nebula.Core.Operations.OperationKind.FileRead],
                    ["verified output"])],
                [new AgentRunBenchmarkSelection("read", id)]);

            Assert.Equal(1, report.SchemaVersion);
            Assert.True(report.Summary.Results.Single().Passed);
            var files = Directory.GetFiles(Path.Combine(root, ".nebula", "benchmarks", "agent-runs"), "*.json");
            var saved = await File.ReadAllTextAsync(Assert.Single(files));
            Assert.Contains(report.Id.ToString(), saved);
            Assert.DoesNotContain(sensitiveResponse, saved, StringComparison.Ordinal);
            var restored = JsonSerializer.Deserialize<AgentRunBenchmarkReport>(saved);
            Assert.NotNull(restored);
            Assert.Equal(report.SchemaVersion, restored.SchemaVersion);
            Assert.Equal(report.Id, restored.Id);
            Assert.Equal(report.Summary.Results.Single().Passed, restored.Summary.Results.Single().Passed);
            store.Verify(value => value.GetRunAsync(id, It.IsAny<CancellationToken>()), Times.Once);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task evaluate_and_persist_async_must_keep_report_out_of_disposable_source_workspace()
    {
        var sourceRoot = CreateWorkspace();
        var reportRoot = CreateWorkspace();
        try
        {
            var id = Guid.NewGuid();
            var run = CreateRun(id, sourceRoot, "verified output");
            var store = new Mock<IAgentRunStore>();
            store.Setup(value => value.GetRunAsync(id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(run);
            var service = new AgentRunBenchmarkService(store.Object);

            var report = await service.EvaluateAndPersistAsync(
                sourceRoot,
                reportRoot,
                [new AgentRunBenchmarkCase("read", "Read file", [Nebula.Core.Operations.OperationKind.FileRead],
                    ["verified output"])],
                [new AgentRunBenchmarkSelection("read", id)]);

            Assert.True(report.Summary.Results.Single().Passed);
            Assert.False(Directory.Exists(Path.Combine(sourceRoot, ".nebula")));
            var files = Directory.GetFiles(Path.Combine(reportRoot, ".nebula", "benchmarks", "agent-runs"), "*.json");
            Assert.Equal(report.Id.ToString("N"), Path.GetFileNameWithoutExtension(Assert.Single(files)));
        }
        finally
        {
            Directory.Delete(sourceRoot, recursive: true);
            Directory.Delete(reportRoot, recursive: true);
        }
    }

    [Fact]
    public async Task evaluate_async_must_reject_runs_from_another_workspace_before_writing()
    {
        var selectedRoot = CreateWorkspace();
        var otherRoot = CreateWorkspace();
        try
        {
            var id = Guid.NewGuid();
            var store = new Mock<IAgentRunStore>();
            store.Setup(value => value.GetRunAsync(id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(CreateRun(id, otherRoot, "response"));
            var service = new AgentRunBenchmarkService(store.Object);

            await Assert.ThrowsAsync<InvalidOperationException>(() => service.EvaluateAsync(
                selectedRoot,
                [new AgentRunBenchmarkCase("read", "Read file")],
                [new AgentRunBenchmarkSelection("read", id)]));

            Assert.False(Directory.Exists(Path.Combine(selectedRoot, ".nebula")));
        }
        finally
        {
            Directory.Delete(selectedRoot, recursive: true);
            Directory.Delete(otherRoot, recursive: true);
        }
    }

    [Fact]
    public async Task evaluate_async_must_reject_duplicate_run_ids_without_loading_them()
    {
        var root = CreateWorkspace();
        try
        {
            var id = Guid.NewGuid();
            var store = new Mock<IAgentRunStore>();
            var service = new AgentRunBenchmarkService(store.Object);
            var selections = new[]
            {
                new AgentRunBenchmarkSelection("read", id),
                new AgentRunBenchmarkSelection("write", id)
            };

            await Assert.ThrowsAsync<ArgumentException>(() => service.EvaluateAsync(
                root,
                [new AgentRunBenchmarkCase("read", "Read file"),
                 new AgentRunBenchmarkCase("write", "Write file")],
                selections));

            store.Verify(value => value.GetRunAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            Assert.False(Directory.Exists(Path.Combine(root, ".nebula")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateWorkspace()
    {
        var path = Path.Combine(Path.GetTempPath(), $"nebula-benchmark-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static AgentRun CreateRun(Guid id, string workspace, string response) =>
        new(id, Guid.NewGuid(), Guid.NewGuid(), "Read file", "local-model", "Completed",
            DateTimeOffset.UtcNow.AddSeconds(-1), DateTimeOffset.UtcNow, response, false,
            [new AgentStepRecord(Guid.NewGuid(), id, 1, 1, Nebula.Core.Operations.OperationKind.FileRead,
                "read target", "read-file", null, "/workspace/input.txt", 0, true,
                DateTimeOffset.UtcNow, "verified output", null)],
            WorkspaceRoot: workspace,
            Mode: InteractionMode.Agent);
}

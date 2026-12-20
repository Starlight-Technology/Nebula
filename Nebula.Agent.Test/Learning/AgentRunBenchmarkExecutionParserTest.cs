using Nebula.Agent.Application;
using Nebula.Core.Learning;

namespace Nebula.Agent.Test.Learning;

public sealed class AgentRunBenchmarkExecutionParserTest
{
    private static readonly IReadOnlyList<AgentRunBenchmarkCase> Cases =
    [
        new AgentRunBenchmarkCase("read-marker-v1", "Read marker"),
        new AgentRunBenchmarkCase("write-marker-v1", "Write marker")
    ];

    [Fact]
    public void parse_must_return_workspace_model_and_unique_case_ids()
    {
        var command = AgentRunBenchmarkExecutionParser.Parse(
            ["/tmp/results", "qwen2.5-coder:3b", "read-marker-v1", "write-marker-v1"],
            Cases);

        Assert.Equal("/tmp/results", command.ReportWorkspaceRoot);
        Assert.Equal("qwen2.5-coder:3b", command.ModelName);
        Assert.Equal(["read-marker-v1", "write-marker-v1"], command.CaseIds);
    }

    [Theory]
    [InlineData("read-marker-v1", "")]
    [InlineData("read-marker-v1", "unknown-case")]
    [InlineData("read-marker-v1", "read-marker-v1")]
    public void parse_must_reject_missing_unknown_or_duplicate_case_ids(params string[] caseIds)
    {
        var values = new[] { "/tmp/results", "model" }.Concat(caseIds);

        Assert.Throws<ArgumentException>(() =>
            AgentRunBenchmarkExecutionParser.Parse(values, Cases));
    }

    [Theory]
    [InlineData("", "model", "read-marker-v1")]
    [InlineData("/tmp/results", "", "read-marker-v1")]
    [InlineData("/tmp/results", "bad\nmodel", "read-marker-v1")]
    public void parse_must_reject_empty_workspace_or_invalid_model(params string[] values)
    {
        Assert.Throws<ArgumentException>(() =>
            AgentRunBenchmarkExecutionParser.Parse(values, Cases));
    }

    [Fact]
    public void parse_must_reject_missing_arguments_and_duplicate_case_definitions()
    {
        Assert.Throws<ArgumentException>(() =>
            AgentRunBenchmarkExecutionParser.Parse(["/tmp/results", "model"], Cases));

        var duplicateCases = new[]
        {
            new AgentRunBenchmarkCase("duplicate", "First prompt"),
            new AgentRunBenchmarkCase("duplicate", "Second prompt")
        };
        Assert.Throws<ArgumentException>(() =>
            AgentRunBenchmarkExecutionParser.Parse(
                ["/tmp/results", "model", "duplicate"], duplicateCases));
    }
}

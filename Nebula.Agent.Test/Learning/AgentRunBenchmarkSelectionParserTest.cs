using Nebula.Agent.Application;
using Nebula.Core.Learning;

namespace Nebula.Agent.Test.Learning;

public sealed class AgentRunBenchmarkSelectionParserTest
{
    private static readonly IReadOnlyList<AgentRunBenchmarkCase> Cases =
    [
        new AgentRunBenchmarkCase("read-marker-v1", "Read marker"),
        new AgentRunBenchmarkCase("write-marker-v1", "Write marker")
    ];

    [Fact]
    public void parse_must_return_explicit_case_and_run_pairs()
    {
        var runId = Guid.NewGuid();

        var selections = AgentRunBenchmarkSelectionParser.Parse(
            [$"read-marker-v1={runId}"],
            Cases);

        Assert.Equal([new AgentRunBenchmarkSelection("read-marker-v1", runId)], selections);
    }

    [Theory]
    [InlineData("unknown-case=ee31f4ad-8318-4c4c-9c8c-47f600fd1757")]
    [InlineData("read-marker-v1=not-a-guid")]
    [InlineData("read-marker-v1=00000000-0000-0000-0000-000000000000")]
    [InlineData("missing-separator")]
    public void parse_must_reject_invalid_case_or_run_values(string value)
    {
        Assert.Throws<ArgumentException>(() =>
            AgentRunBenchmarkSelectionParser.Parse([value], Cases));
    }

    [Fact]
    public void parse_must_reject_reusing_a_run_for_multiple_cases()
    {
        var runId = Guid.NewGuid();

        var exception = Assert.Throws<ArgumentException>(() =>
            AgentRunBenchmarkSelectionParser.Parse(
                [$"read-marker-v1={runId}", $"write-marker-v1={runId}"],
                Cases));

        Assert.Contains("only once", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void parse_must_reject_empty_selections()
    {
        Assert.Throws<ArgumentException>(() =>
            AgentRunBenchmarkSelectionParser.Parse([], Cases));
    }

    [Fact]
    public void parse_must_reject_duplicate_case_definitions()
    {
        var duplicateCases = new[]
        {
            new AgentRunBenchmarkCase("duplicate", "First prompt"),
            new AgentRunBenchmarkCase("duplicate", "Second prompt")
        };

        Assert.Throws<ArgumentException>(() =>
            AgentRunBenchmarkSelectionParser.Parse(
                ["duplicate=ee31f4ad-8318-4c4c-9c8c-47f600fd1757"],
                duplicateCases));
    }
}

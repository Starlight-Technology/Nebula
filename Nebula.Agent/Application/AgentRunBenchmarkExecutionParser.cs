using Nebula.Core.Learning;

namespace Nebula.Agent.Application;

public sealed record AgentRunBenchmarkExecutionCommand(
    string ReportWorkspaceRoot,
    string ModelName,
    IReadOnlyList<string> CaseIds);

public static class AgentRunBenchmarkExecutionParser
{
    public static AgentRunBenchmarkExecutionCommand Parse(
        IEnumerable<string> values,
        IReadOnlyList<AgentRunBenchmarkCase> cases)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(cases);

        var knownCaseIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var benchmarkCase in cases)
        {
            ArgumentNullException.ThrowIfNull(benchmarkCase);
            ArgumentException.ThrowIfNullOrWhiteSpace(benchmarkCase.Id);
            if (!knownCaseIds.Add(benchmarkCase.Id))
            {
                throw new ArgumentException(
                    $"Duplicate benchmark case ID: {benchmarkCase.Id}.", nameof(cases));
            }
        }

        var arguments = values.ToArray();
        if (arguments.Length < 3)
        {
            throw new ArgumentException(
                "Provide a results workspace, a model name and at least one benchmark case ID.",
                nameof(values));
        }

        var reportWorkspaceRoot = arguments[0]?.Trim() ?? string.Empty;
        var modelName = arguments[1]?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(reportWorkspaceRoot))
        {
            throw new ArgumentException("Results workspace is required.", nameof(values));
        }

        if (string.IsNullOrWhiteSpace(modelName) ||
            modelName.Length > 200 ||
            modelName.Any(char.IsControl))
        {
            throw new ArgumentException("Model name is required and must not contain control characters.", nameof(values));
        }

        var selectedCaseIds = new List<string>(arguments.Length - 2);
        var selected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawCaseId in arguments.Skip(2))
        {
            var caseId = rawCaseId?.Trim() ?? string.Empty;
            if (!knownCaseIds.Contains(caseId))
            {
                throw new ArgumentException(
                    $"Unknown benchmark case ID: '{rawCaseId}'.", nameof(values));
            }

            if (!selected.Add(caseId))
            {
                throw new ArgumentException(
                    $"Benchmark case {caseId} may be executed only once per selection.", nameof(values));
            }

            selectedCaseIds.Add(caseId);
        }

        return new AgentRunBenchmarkExecutionCommand(
            reportWorkspaceRoot,
            modelName,
            selectedCaseIds);
    }
}

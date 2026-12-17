using Nebula.Core.Learning;

namespace Nebula.Agent.Application;

/// <summary>
/// Parses explicit benchmark case/run selections before any persistence access.
/// </summary>
public static class AgentRunBenchmarkSelectionParser
{
    public static IReadOnlyList<AgentRunBenchmarkSelection> Parse(
        IEnumerable<string> values,
        IReadOnlyList<AgentRunBenchmarkCase> cases)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(cases);

        var caseIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var benchmarkCase in cases)
        {
            ArgumentNullException.ThrowIfNull(benchmarkCase);
            ArgumentException.ThrowIfNullOrWhiteSpace(benchmarkCase.Id);
            if (!caseIds.Add(benchmarkCase.Id))
            {
                throw new ArgumentException(
                    $"Duplicate benchmark case ID: {benchmarkCase.Id}.", nameof(cases));
            }
        }

        var selections = new List<AgentRunBenchmarkSelection>();
        var runIds = new HashSet<Guid>();
        foreach (var value in values)
        {
            var separator = value?.IndexOf('=') ?? -1;
            var caseId = separator > 0 ? value![..separator] : string.Empty;
            if (separator <= 0 || separator == value!.Length - 1 ||
                !caseIds.Contains(caseId) ||
                !Guid.TryParse(value[(separator + 1)..], out var runId) ||
                runId == Guid.Empty)
            {
                throw new ArgumentException(
                    $"Invalid benchmark selection: '{value}'. Use a known case ID and run GUID.",
                    nameof(values));
            }

            if (!runIds.Add(runId))
            {
                throw new ArgumentException(
                    $"Run {runId} may be evaluated only once per report.", nameof(values));
            }

            selections.Add(new AgentRunBenchmarkSelection(caseId, runId));
        }

        if (selections.Count == 0)
        {
            throw new ArgumentException("At least one benchmark selection is required.", nameof(values));
        }

        return selections;
    }
}

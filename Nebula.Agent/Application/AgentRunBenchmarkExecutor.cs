using Nebula.Agent;
using Nebula.Core.Configuration;
using Nebula.Agent.Data;
using Nebula.Core.Agent;
using Nebula.Core.Interactions;
using Nebula.Core.Learning;
using Nebula.Llama.Client;

namespace Nebula.Agent.Application;

public sealed class AgentRunBenchmarkExecutor(
    ILlamaClient llamaClient,
    IAgentRunOrchestrator orchestrator,
    IAgentRunBenchmarkService benchmarkService,
    IAgentRunBenchmarkSuiteService suiteService,
    IPromptRequestRepository promptRequests,
    NebulaRuntimeSettings? runtimeSettings = null) : IAgentRunBenchmarkExecutor
{
    private static readonly HashSet<string> TerminalStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Completed",
        "Failed",
        "Cancelled",
        "Blocked",
        "Unsafe",
        "AwaitingApproval"
    };

    public async Task<AgentRunBenchmarkExecutionResult> ExecuteAsync(
        string reportWorkspaceRoot,
        IReadOnlyList<string> caseIds,
        AgentRunBenchmarkExecutionOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caseIds);
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(reportWorkspaceRoot) || !Directory.Exists(reportWorkspaceRoot))
        {
            throw new ArgumentException("Report workspace root must be an existing directory.", nameof(reportWorkspaceRoot));
        }

        if (caseIds.Count is 0 or > 100)
        {
            throw new ArgumentException("Select between 1 and 100 benchmark cases.", nameof(caseIds));
        }

        var casesById = AgentRunBenchmarkCorpus.CreateCases()
            .ToDictionary(benchmarkCase => benchmarkCase.Id, StringComparer.Ordinal);
        var selectedCases = new List<AgentRunBenchmarkCase>(caseIds.Count);
        var selectedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawCaseId in caseIds)
        {
            var caseId = rawCaseId?.Trim() ?? string.Empty;
            if (!casesById.TryGetValue(caseId, out var benchmarkCase))
            {
                throw new ArgumentException($"Unknown benchmark case ID: '{rawCaseId}'.", nameof(caseIds));
            }

            if (!selectedIds.Add(caseId))
            {
                throw new ArgumentException(
                    $"Benchmark case {caseId} may be executed only once per selection.", nameof(caseIds));
            }

            selectedCases.Add(benchmarkCase);
        }

        if (string.IsNullOrWhiteSpace(options.ModelName) ||
            options.ModelName.Length > 200 ||
            options.ModelName.Any(char.IsControl))
        {
            throw new ArgumentException("A valid model name is required.", nameof(options));
        }

        if (options.MaxSteps is < 1 or > 50)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxSteps must be between 1 and 50.");
        }

        if (options.MaxRetriesPerStep is < 0 or > 5)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxRetriesPerStep must be between 0 and 5.");
        }

        var runTimeout = options.RunTimeout ?? AgentRunBenchmarkExecutionOptions.DefaultRunTimeout;
        var settleTimeout = options.SettleTimeout ?? AgentRunBenchmarkExecutionOptions.DefaultSettleTimeout;
        var pollInterval = options.PollInterval ?? AgentRunBenchmarkExecutionOptions.DefaultPollInterval;
        if (runTimeout <= TimeSpan.Zero || runTimeout > TimeSpan.FromHours(24))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "RunTimeout must be positive and at most 24 hours.");
        }

        if (settleTimeout <= TimeSpan.Zero || settleTimeout > TimeSpan.FromMinutes(1))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "SettleTimeout must be positive and at most one minute.");
        }

        if (pollInterval < TimeSpan.FromMilliseconds(10) || pollInterval > TimeSpan.FromSeconds(30))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "PollInterval must be between 10 ms and 30 seconds.");
        }

        var normalizedReportRoot = Path.GetFullPath(reportWorkspaceRoot);
        var resolvedModel = await SelectModelAsync(options.ModelName, cancellationToken);
        var reports = new List<AgentRunBenchmarkReport>(selectedCases.Count);
        foreach (var benchmarkCase in selectedCases)
        {
            cancellationToken.ThrowIfCancellationRequested();
            reports.Add(await ExecuteCaseAsync(
                benchmarkCase,
                normalizedReportRoot,
                resolvedModel,
                options,
                runTimeout,
                settleTimeout,
                pollInterval,
                cancellationToken));
        }

        var suite = await suiteService.SummarizeAsync(normalizedReportRoot, cancellationToken);
        return new AgentRunBenchmarkExecutionResult(reports, suite);
    }

    private async Task<string> SelectModelAsync(string requestedModel, CancellationToken cancellationToken)
    {
        var selected = await llamaClient.SelectModelAsync(requestedModel, cancellationToken);
        if (!selected)
        {
            throw new InvalidOperationException(
                $"Benchmark model '{requestedModel}' is not installed in the configured Ollama server.");
        }

        var resolved = llamaClient.SelectedModel?.Trim() ?? string.Empty;
        if (resolved.Length == 0)
        {
            throw new InvalidOperationException("The LLM client did not report a selected model.");
        }

        return resolved;
    }

    private async Task<AgentRunBenchmarkReport> ExecuteCaseAsync(
        AgentRunBenchmarkCase benchmarkCase,
        string reportWorkspaceRoot,
        string modelName,
        AgentRunBenchmarkExecutionOptions options,
        TimeSpan runTimeout,
        TimeSpan settleTimeout,
        TimeSpan pollInterval,
        CancellationToken cancellationToken)
    {
        var workspace = await AgentRunBenchmarkWorkspace.CreateAsync(
            Path.GetTempPath(),
            AgentRunBenchmarkCorpus.CreateFixturesForCase(benchmarkCase.Id),
            cancellationToken);
        var preserveWorkspace = false;
        var previousWorkspaceRoot = runtimeSettings?.WorkspaceRoot;
        if (runtimeSettings is not null)
        {
            runtimeSettings.WorkspaceRoot = workspace.RootPath;
        }

        try
        {
            var request = new AgentActionRunRequest
            {
                ConversationId = Guid.NewGuid(),
                RequestId = Guid.NewGuid(),
                Prompt = benchmarkCase.Prompt,
                Mode = InteractionMode.Agent,
                ModelName = modelName,
                MaxSteps = options.MaxSteps,
                MaxRetriesPerStep = options.MaxRetriesPerStep,
                WorkspaceRoot = workspace.RootPath
            };

            Guid runId;
            try
            {
                await promptRequests.SaveAsync(new PromptRequest
                {
                    Id = request.RequestId,
                    Prompt = request.Prompt,
                    Mode = InteractionMode.Agent,
                    Classification = InteractionMode.Agent.ToString()
                }, cancellationToken);
                runId = await orchestrator.RunAsync(request, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                preserveWorkspace = true;
                throw new OperationCanceledException(
                    $"Benchmark case {benchmarkCase.Id} was cancelled while starting; workspace retained at {workspace.RootPath}.",
                    cancellationToken);
            }
            catch (Exception exception)
            {
                preserveWorkspace = true;
                throw new InvalidOperationException(
                    $"Benchmark case {benchmarkCase.Id} could not be started safely; workspace retained at {workspace.RootPath}: {exception.Message}",
                    exception);
            }

            AgentRunStatus? status;
            try
            {
                status = await WaitForTerminalAsync(runId, runTimeout, pollInterval, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                bool settled;
                try
                {
                    settled = await TryCancelAndWaitAsync(runId, settleTimeout, pollInterval);
                }
                catch (Exception exception)
                {
                    preserveWorkspace = true;
                    throw new InvalidOperationException(
                        $"Benchmark case {benchmarkCase.Id} was cancelled but run {runId} cancellation could not be confirmed; workspace retained at {workspace.RootPath}: {exception.Message}",
                        exception);
                }

                preserveWorkspace = !settled;
                throw new OperationCanceledException(
                    preserveWorkspace
                        ? $"Benchmark case {benchmarkCase.Id} was cancelled and run {runId} did not settle; workspace retained at {workspace.RootPath}."
                        : $"Benchmark case {benchmarkCase.Id} was cancelled and run {runId} stopped.",
                    cancellationToken);
            }
            catch (Exception exception)
            {
                preserveWorkspace = true;
                throw new InvalidOperationException(
                    $"Benchmark case {benchmarkCase.Id} run {runId} status could not be confirmed; workspace retained at {workspace.RootPath}: {exception.Message}",
                    exception);
            }

            if (status is null)
            {
                try
                {
                    await orchestrator.CancelAsync(runId);
                    status = await WaitForTerminalAsync(runId, settleTimeout, pollInterval, CancellationToken.None);
                }
                catch (Exception exception)
                {
                    preserveWorkspace = true;
                    throw new InvalidOperationException(
                        $"Benchmark run {runId} timed out and cancellation could not be confirmed; workspace retained at {workspace.RootPath}: {exception.Message}",
                        exception);
                }

                if (status is null)
                {
                    preserveWorkspace = true;
                    throw new InvalidOperationException(
                        $"Benchmark run {runId} did not stop within the settle timeout; workspace retained at {workspace.RootPath}.");
                }
            }

            if (string.Equals(status.Status, "AwaitingApproval", StringComparison.OrdinalIgnoreCase))
            {
                preserveWorkspace = true;
                throw new InvalidOperationException(
                    $"Benchmark run {runId} requested approval; workspace retained at {workspace.RootPath}.");
            }

            return await benchmarkService.EvaluateAndPersistAsync(
                workspace.RootPath,
                reportWorkspaceRoot,
                [benchmarkCase],
                [new AgentRunBenchmarkSelection(benchmarkCase.Id, runId)],
                cancellationToken);
        }
        finally
        {
            if (runtimeSettings is not null)
            {
                runtimeSettings.WorkspaceRoot = previousWorkspaceRoot ?? string.Empty;
            }

            if (!preserveWorkspace)
            {
                await workspace.DisposeAsync();
            }
        }
    }

    private async Task<bool> TryCancelAndWaitAsync(
        Guid runId,
        TimeSpan settleTimeout,
        TimeSpan pollInterval)
    {
        await orchestrator.CancelAsync(runId);
        var status = await WaitForTerminalAsync(
            runId, settleTimeout, pollInterval, CancellationToken.None);
        return status is not null &&
               !string.Equals(status.Status, "AwaitingApproval", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<AgentRunStatus?> WaitForTerminalAsync(
        Guid runId,
        TimeSpan timeout,
        TimeSpan pollInterval,
        CancellationToken cancellationToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var status = await orchestrator.GetStatusAsync(runId);
            if (IsTerminal(status))
            {
                return status;
            }

            try
            {
                await Task.Delay(pollInterval, timeoutSource.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return null;
            }
        }
    }

    private static bool IsTerminal(AgentRunStatus? status) =>
        status is not null &&
        status.FinishedAt is not null &&
        !string.IsNullOrWhiteSpace(status.Status) &&
        TerminalStatuses.Contains(status.Status);
}

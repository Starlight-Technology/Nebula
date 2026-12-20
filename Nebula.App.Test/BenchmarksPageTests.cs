using Bunit;

using Microsoft.Extensions.DependencyInjection;

using Moq;

using Nebula.Agent.Application;
using Nebula.App.Shared.Pages;
using Nebula.Core.Learning;
using Nebula.Llama.Client;

namespace Nebula.App.Test;

public sealed class BenchmarksPageTests : HomePageTestContext
{
    [Fact]
    public void benchmarks_page_renders_latest_suite_metrics_and_pending_review()
    {
        var suiteService = RegisterPage(out var suite);
        suiteService
            .Setup(service => service.GetLatestAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(suite);

        var component = Render<Benchmarks>();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Qualidade deterministica do agente", component.Markup);
            Assert.Contains("read-marker-v1", component.Markup);
            Assert.Contains("qwen2.5-coder:3b", component.Markup);
            Assert.Contains("Required response term was missing", component.Markup);
            Assert.Contains("Revisar resposta", component.Markup);
            Assert.Contains("50%", component.Markup);
        });
        suiteService.Verify(
            service => service.GetLatestAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public void benchmarks_page_can_generate_suite_when_none_is_persisted()
    {
        var suiteService = RegisterPage(out var suite);
        suiteService
            .Setup(service => service.GetLatestAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((AgentRunBenchmarkSuiteReport?)null);
        suiteService
            .Setup(service => service.SummarizeAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(suite);

        var component = Render<Benchmarks>();
        component.WaitForAssertion(() =>
        {
            Assert.Contains("Nenhuma suite de benchmark persistida", component.Markup);
        });

        component.FindAll("button")
            .Single(button => button.TextContent.Contains("Gerar suite", StringComparison.Ordinal))
            .Click();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Suite agregada e persistida com sucesso", component.Markup);
            Assert.Contains("read-marker-v1", component.Markup);
        });
        suiteService.Verify(
            service => service.SummarizeAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public void benchmarks_page_compares_latest_suite_with_previous_history_entry()
    {
        var suiteService = RegisterPage(out var suite);
        var previous = new AgentRunBenchmarkSuiteHistoryEntry(
            Guid.Parse("00000099-0000-0000-0000-000000000099"),
            suite.CreatedAt.AddHours(-1),
            2,
            1,
            suite.Metrics with
            {
                PassedRuns = suite.Metrics.TotalRuns,
                PassRate = 1,
                AverageQualityScore = 1,
                AverageRetryCount = 1,
                AverageDuration = TimeSpan.FromMinutes(2)
            },
            [],
            []);
        var current = new AgentRunBenchmarkSuiteHistoryEntry(
            suite.Id,
            suite.CreatedAt,
            suite.SourceReportCount,
            suite.DuplicateEvaluationCount,
            suite.Metrics,
            suite.Cases,
            suite.Models);
        suiteService
            .Setup(service => service.GetLatestAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(suite);
        suiteService
            .Setup(service => service.ListRecentAsync(
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([current, previous]);

        var component = Render<Benchmarks>();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Comparacao com a suite anterior", component.Markup);
            Assert.Contains("-50 p.p.", component.Markup);
            Assert.Contains("-90 s", component.Markup);
            Assert.Contains("Suite 00000099", component.Markup);
            Assert.Contains("00000099", component.Markup);
        });
        suiteService.Verify(
            service => service.ListRecentAsync(
                It.IsAny<string>(),
                8,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public void benchmarks_page_compares_per_case_and_model_history_with_new_and_removed_entries()
    {
        var suiteService = RegisterPage(out var suite);
        var previousCaseMetrics = suite.Cases[0].Metrics with
        {
            PassedRuns = 0,
            PassRate = 0,
            AverageQualityScore = 0.25
        };
        var previousModelMetrics = suite.Models[0].Metrics with
        {
            PassedRuns = 0,
            PassRate = 0,
            AverageQualityScore = 0.25
        };
        suite = suite with
        {
            Cases =
            [
                .. suite.Cases,
                new AgentRunBenchmarkCaseSuiteMetrics("new-case-v1", suite.Cases[0].Metrics)
            ],
            Models =
            [
                .. suite.Models,
                new AgentRunBenchmarkModelSuiteMetrics("new-model", suite.Models[0].Metrics)
            ]
        };
        var previous = new AgentRunBenchmarkSuiteHistoryEntry(
            Guid.Parse("00000099-0000-0000-0000-000000000099"),
            suite.CreatedAt.AddHours(-1),
            1,
            0,
            suite.Metrics with
            {
                PassedRuns = 0,
                PassRate = 0,
                AverageQualityScore = 0.25
            },
            [
                new AgentRunBenchmarkCaseSuiteMetrics("read-marker-v1", previousCaseMetrics),
                new AgentRunBenchmarkCaseSuiteMetrics("removed-case-v1", previousCaseMetrics)
            ],
            [
                new AgentRunBenchmarkModelSuiteMetrics(suite.Models[0].ModelName, previousModelMetrics),
                new AgentRunBenchmarkModelSuiteMetrics("removed-model", previousModelMetrics)
            ]);
        var current = new AgentRunBenchmarkSuiteHistoryEntry(
            suite.Id,
            suite.CreatedAt,
            suite.SourceReportCount,
            suite.DuplicateEvaluationCount,
            suite.Metrics,
            suite.Cases,
            suite.Models);
        suiteService
            .Setup(service => service.GetLatestAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(suite);
        suiteService
            .Setup(service => service.ListRecentAsync(
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([current, previous]);

        var component = Render<Benchmarks>();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Comparacao por caso", component.Markup);
            Assert.Contains("Comparacao por modelo", component.Markup);
            Assert.Contains("Novo", component.Markup);
            Assert.Contains("Removido", component.Markup);
            Assert.Contains("new-case-v1", component.Markup);
            Assert.Contains("new-model", component.Markup);
            Assert.Contains("removed-case-v1", component.Markup);
            Assert.Contains("removed-model", component.Markup);
            Assert.Contains("+25 p.p.", component.Markup);
            Assert.Contains("anterior:", component.Markup);
        });
    }

    private Mock<IAgentRunBenchmarkSuiteService> RegisterPage(
        out AgentRunBenchmarkSuiteReport suite)
    {
        var manager = new Mock<Nebula.Agent.IManager>().Object;
        var llama = new Mock<ILlamaClient>();
        llama.SetupGet(client => client.SelectedModel).Returns("test-model");
        llama.Setup(client => client.GetInstalledModelsAsync(
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        RegisterPageServices(manager, llama.Object);

        var started = DateTimeOffset.Parse("2026-12-18T10:00:00Z");
        var runId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var result = new AgentRunBenchmarkResult(
            "read-marker-v1",
            runId,
            "qwen2.5-coder:3b",
            true,
            false,
            0.5,
            2,
            0,
            0,
            0,
            TimeSpan.FromSeconds(30),
            ["Required response term was missing: OK"],
            ["Revisar resposta"],
            true);
        var report = new AgentRunBenchmarkReport(
            AgentRunBenchmarkSuiteEvaluator.SchemaVersion,
            Guid.NewGuid(),
            started,
            AgentRunBenchmarkEvaluator.Summarize([result]));
        suite = AgentRunBenchmarkSuiteEvaluator.Summarize(
            [report], Guid.NewGuid(), started.AddMinutes(1));

        var suiteService = new Mock<IAgentRunBenchmarkSuiteService>();
        suiteService
            .Setup(service => service.ListRecentAsync(
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        Services.AddSingleton(suiteService.Object);
        return suiteService;
    }
}

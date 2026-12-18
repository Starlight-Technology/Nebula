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
        Services.AddSingleton(suiteService.Object);
        return suiteService;
    }
}

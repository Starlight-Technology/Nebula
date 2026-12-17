using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;

using Nebula.Agent.Infrastructure.Events;
using Nebula.Agent.Infrastructure.Execution;
using Nebula.App.Web.Health;

namespace Nebula.App.Web.Test;

public sealed class AgentRunWorkerHealthCheckTest
{
    [Fact]
    public async Task check_reports_running_worker_and_detects_stopped_worker()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        using var events = new ChannelAgentRunEventPublisher();
        var worker = new AgentRunBackgroundService(
            services,
            events,
            NullLogger<AgentRunBackgroundService>.Instance);
        var healthCheck = new AgentRunWorkerHealthCheck(worker);
        var context = new HealthCheckContext
        {
            Registration = new HealthCheckRegistration(
                "agent-worker", healthCheck, HealthStatus.Unhealthy, [])
        };

        Assert.Equal(HealthStatus.Unhealthy,
            (await healthCheck.CheckHealthAsync(context)).Status);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            Assert.Equal(HealthStatus.Healthy,
                (await healthCheck.CheckHealthAsync(context)).Status);
        }
        finally
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await worker.StopAsync(timeout.Token);
        }

        Assert.Equal(HealthStatus.Unhealthy,
            (await healthCheck.CheckHealthAsync(context)).Status);
    }
}

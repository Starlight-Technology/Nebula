using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

using Nebula.Llama.Client;
using Nebula.Postgres.Context;

namespace Nebula.App.Web.Health;

public static class NebulaHealthEndpoints
{
    public static IEndpointRouteBuilder MapNebulaHealthEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/health/live", () => Results.Ok(new { status = "ok" }))
            .AllowAnonymous();

        endpoints.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains("ready"),
            ResponseWriter = WriteSanitizedResponseAsync
        }).AllowAnonymous();

        return endpoints;
    }

    private static Task WriteSanitizedResponseAsync(
        HttpContext httpContext,
        HealthReport report) =>
        httpContext.Response.WriteAsJsonAsync(new
        {
            status = report.Status.ToString(),
            checks = report.Entries.ToDictionary(
                entry => entry.Key,
                entry => entry.Value.Status.ToString(),
                StringComparer.Ordinal)
        });
}

public sealed class PostgresReadinessHealthCheck(PostgresContext database) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await database.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("PostgreSQL is not reachable.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return HealthCheckResult.Unhealthy("PostgreSQL is not reachable.");
        }
    }
}

public sealed class OllamaReadinessHealthCheck(ILlamaClient llamaClient) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var version = await llamaClient.GetServerVersionAsync(cancellationToken);
            return string.IsNullOrWhiteSpace(version)
                ? HealthCheckResult.Unhealthy("Ollama is not reachable.")
                : HealthCheckResult.Healthy();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return HealthCheckResult.Unhealthy("Ollama is not reachable.");
        }
    }
}

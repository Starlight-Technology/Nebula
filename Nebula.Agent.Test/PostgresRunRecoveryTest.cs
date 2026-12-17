using Microsoft.EntityFrameworkCore;
using Nebula.Core.Agent;
using Nebula.Postgres.Context;

namespace Nebula.Agent.Test;

[Collection(nameof(PostgresTestDatabase))]
public sealed class PostgresRunRecoveryTest
{
    [PostgresFact]
    public async Task uncertain_action_marker_must_survive_postgres_restart_round_trip()
    {
        var options = new DbContextOptionsBuilder<PostgresContext>()
            .UseNpgsql(PostgresTestDatabase.ConnectionString).Options;
        var runId = Guid.NewGuid();
        var run = new AgentRun(
            runId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Recover safely",
            "local",
            "Executing",
            DateTimeOffset.UtcNow.AddMinutes(-1),
            null,
            null,
            false,
            [new AgentStepRecord(
                Guid.NewGuid(), runId, 1, 1, Nebula.Core.Operations.OperationKind.WebRequest,
                "Submit form", "POST https://example.test", null, null, null, false,
                DateTimeOffset.UtcNow, null, null, OutcomeUnknown: true, ToolIdempotent: false)]);

        await using (var saveContext = new PostgresContext(options))
        {
            await saveContext.Database.MigrateAsync();
            await new PostgresAgentRunStore(saveContext).SaveRunAsync(run);
        }

        await using var readContext = new PostgresContext(options);
        var recovered = await new PostgresAgentRunStore(readContext).GetRunAsync(runId);

        var step = Assert.Single(recovered!.Steps);
        Assert.True(step.OutcomeUnknown);
        Assert.False(step.ToolIdempotent);
    }

    [PostgresFact]
    public async Task another_worker_recovers_only_abandoned_runs_and_fences_late_writes()
    {
        var options = new DbContextOptionsBuilder<PostgresContext>()
            .UseNpgsql(PostgresTestDatabase.ConnectionString).Options;
        await using var ownerContext = new PostgresContext(options);
        await ownerContext.Database.MigrateAsync();
        await using var observerContext = new PostgresContext(options);
        var owner = new PostgresAgentRunStore(ownerContext);
        var observer = new PostgresAgentRunStore(observerContext);
        var now = DateTimeOffset.UtcNow;
        AgentRun Create(string status) => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "Test run", "local", status, now.AddHours(-2), null, null, false, []);
        var running = Create("Executing");
        var queued = Create("Running");
        var approval = Create("AwaitingApproval");
        var orphan = Create("Running") with { StartedAt = now, ParentRunId = approval.Id };
        var finished = Create("Completed") with { FinishedAt = now, Response = "Done" };
        var runs = new[] { running, queued, approval, orphan, finished };
        foreach (var run in runs)
            await owner.SaveRunAsync(run);

        var token = CancellationToken.None;
        // A reused disposable database may contain stale rows from earlier runs.
        await observer.FailAbandonedRunsAsync(token);
        foreach (var run in runs)
            Assert.Equal(run.Status, (await observer.GetRunAsync(run.Id))!.Status);
        var ids = runs.Select(run => run.Id).ToArray();
        await observerContext.AgentRuns.Where(row => ids.Contains(row.Id))
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.LastHeartbeatAt, now.AddMinutes(-5)));
        Assert.Equal(2, await owner.RefreshRunsAsync([running.Id, queued.Id, approval.Id, finished.Id], token));
        Assert.Equal(1, await observer.FailAbandonedRunsAsync(token));
        Assert.Equal(0, await observer.FailAbandonedRunsAsync(token));
        Assert.Equal(0, await owner.RefreshRunsAsync([orphan.Id], token));
        var recovered = await observer.GetRunAsync(orphan.Id);
        Assert.Equal("Failed", recovered!.Status);
        Assert.NotNull(recovered.FinishedAt);
        Assert.Equal(approval.Id, recovered.ParentRunId);
        foreach (var run in new[] { running, queued, approval, finished })
            Assert.Equal(run.Status, (await observer.GetRunAsync(run.Id))!.Status);

        var late = orphan with { Status = "Completed", Response = "Late result", FinishedAt = now };
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => owner.SaveRunAsync(late));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => observer.SaveRunAsync(late));
        Assert.Equal("Failed", (await observer.GetRunAsync(orphan.Id))!.Status);
    }
}

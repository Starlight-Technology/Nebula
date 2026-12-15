using Microsoft.EntityFrameworkCore;
using Nebula.Core.Autonomy;
using Nebula.Core.Identity;

namespace Nebula.Postgres.Context;

public sealed class PostgresAutonomyObjectiveRecovery(PostgresContext context) : IAutonomyObjectiveRecovery
{
    public Task<int> ReconcileAsync(
        string userId,
        DateTimeOffset finishedBefore,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        // Repair only an unambiguous terminal result. Never enqueue or replay a run.
        return context.Database.ExecuteSqlAsync($"""
            UPDATE nebula_objectives AS o
            SET "Status" = CASE j."Status"
                WHEN {(int)NebulaAutonomyJobStatus.Completed} THEN {(int)NebulaObjectiveStatus.Completed}
                WHEN {(int)NebulaAutonomyJobStatus.Failed} THEN {(int)NebulaObjectiveStatus.Failed}
                ELSE {(int)NebulaObjectiveStatus.Paused}
                END,
                "Version" = gen_random_uuid()
            FROM nebula_autonomy_jobs AS j
            WHERE o."UserId" = {userId} AND o."Status" = {(int)NebulaObjectiveStatus.Running}
              AND j."UserId" = o."UserId" AND j."ObjectiveId" = o."Id"
              AND j."RunId" = o."LastRunId" AND j."FinishedAt" < {finishedBefore}
              AND j."Status" IN ({(int)NebulaAutonomyJobStatus.Completed},
                  {(int)NebulaAutonomyJobStatus.Failed}, {(int)NebulaAutonomyJobStatus.Cancelled})
              AND NOT EXISTS (
                  SELECT 1 FROM nebula_autonomy_jobs AS other
                  WHERE other."ObjectiveId" = o."Id" AND other."Id" <> j."Id"
                    AND (other."CreatedAt" >= j."CreatedAt" OR other."FinishedAt" IS NULL))
            """, cancellationToken);
    }
}

using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Nebula.Core.Autonomy;
using Nebula.Postgres.Context.Entities;

namespace Nebula.Postgres.Context;

public sealed class PostgresAutonomyJobStore(PostgresContext context) : IAutonomyJobStore
{
    public async Task<NebulaAutonomyJob> EnqueueAsync(
        NebulaAutonomyJob job,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (!job.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(job));
        }

        var existing = await context.NebulaAutonomyJobs.AsNoTracking()
            .Where(candidate => candidate.DeduplicationKey == job.DeduplicationKey
                && !TerminalStatuses.Contains(candidate.Status))
            .OrderByDescending(candidate => candidate.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            return Map(existing);
        }

        var entity = Map(job);
        context.NebulaAutonomyJobs.Add(entity);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            context.Entry(entity).State = EntityState.Detached;
            return Map(entity);
        }
        catch (DbUpdateException)
        {
            context.Entry(entity).State = EntityState.Detached;
            existing = await context.NebulaAutonomyJobs.AsNoTracking()
                .Where(candidate => candidate.DeduplicationKey == job.DeduplicationKey
                    && !TerminalStatuses.Contains(candidate.Status))
                .OrderByDescending(candidate => candidate.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);
            if (existing is not null)
            {
                return Map(existing);
            }

            throw;
        }
    }

    public async Task<NebulaAutonomyJob?> ClaimNextAsync(
        string userId,
        string workerId,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(workerId);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = """
                UPDATE nebula_autonomy_jobs
                SET "Status" = @leased,
                    "LeaseOwner" = @owner,
                    "LeaseExpiresAt" = @expires,
                    "HeartbeatAt" = @now,
                    "StartedAt" = COALESCE("StartedAt", @now)
                WHERE "Id" = (
                    SELECT "Id" FROM nebula_autonomy_jobs
                    WHERE "UserId" = @userId AND "Status" = @queued AND "AvailableAt" <= @now
                    ORDER BY "Priority" DESC, "CreatedAt"
                    LIMIT 1
                    FOR UPDATE SKIP LOCKED)
                RETURNING "Id";
                """;
            AddParameter(command, "leased", (int)NebulaAutonomyJobStatus.Leased);
            AddParameter(command, "owner", workerId);
            AddParameter(command, "expires", now + leaseDuration);
            AddParameter(command, "now", now);
            AddParameter(command, "queued", (int)NebulaAutonomyJobStatus.Queued);
            AddParameter(command, "userId", userId);

            var result = await command.ExecuteScalarAsync(cancellationToken);
            if (result is not Guid jobId)
            {
                await transaction.RollbackAsync(cancellationToken);
                return null;
            }

            var entity = await context.NebulaAutonomyJobs.AsNoTracking()
                .SingleAsync(candidate => candidate.Id == jobId, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            context.ChangeTracker.Clear();
            return Map(entity);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<bool> HeartbeatAsync(
        Guid jobId,
        string workerId,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        NebulaJobUsage? usage = null,
        CancellationToken cancellationToken = default)
    {
        var owned = context.NebulaAutonomyJobs.Where(job =>
            job.Id == jobId && job.LeaseOwner == workerId && job.LeaseExpiresAt > now
            && !TerminalStatuses.Contains(job.Status));
        return await owned.ExecuteUpdateAsync(setters =>
        {
            setters.SetProperty(job => job.HeartbeatAt, now)
                .SetProperty(job => job.LeaseExpiresAt, now + leaseDuration);
            if (usage is not null)
            {
                setters.SetProperty(job => job.PromptTokens, usage.PromptTokens)
                    .SetProperty(job => job.CompletionTokens, usage.CompletionTokens)
                    .SetProperty(job => job.NetworkBytes, usage.NetworkBytes)
                    .SetProperty(job => job.ToolCalls, usage.ToolCalls)
                    .SetProperty(job => job.Steps, usage.Steps)
                    .SetProperty(job => job.ElapsedMilliseconds, usage.ElapsedMilliseconds);
            }
        }, cancellationToken) == 1;
    }

    public async Task<NebulaAutonomyJob?> GetAsync(
        Guid jobId,
        CancellationToken cancellationToken = default)
    {
        var entity = await context.NebulaAutonomyJobs.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == jobId, cancellationToken);
        return entity is null ? null : Map(entity);
    }

    public async Task<IReadOnlyList<NebulaAutonomyJob>> GetRecentAsync(
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var entities = await context.NebulaAutonomyJobs.AsNoTracking()
            .OrderByDescending(job => job.CreatedAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);
        return entities.Select(Map).ToList();
    }

    public async Task<IReadOnlyList<NebulaAutonomyJob>> GetActiveAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        var entities = await context.NebulaAutonomyJobs.AsNoTracking()
            .Where(job => job.UserId == userId && !TerminalStatuses.Contains(job.Status))
            .OrderByDescending(job => job.Priority)
            .ThenBy(job => job.CreatedAt)
            .ToListAsync(cancellationToken);
        return entities.Select(Map).ToList();
    }

    public async Task<IReadOnlyList<NebulaAutonomyJob>> GetByObjectiveAsync(
        Guid objectiveId,
        CancellationToken cancellationToken = default)
    {
        var entities = await context.NebulaAutonomyJobs.AsNoTracking()
            .Where(job => job.ObjectiveId == objectiveId)
            .OrderByDescending(job => job.CreatedAt)
            .ToListAsync(cancellationToken);
        return entities.Select(Map).ToList();
    }

    public async Task<IReadOnlyList<NebulaAutonomyJob>> GetByStatusAsync(
        string userId,
        NebulaAutonomyJobStatus status,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var entities = await context.NebulaAutonomyJobs.AsNoTracking()
            .Where(job => job.UserId == userId && job.Status == (int)status)
            .OrderByDescending(job => job.CreatedAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);
        return entities.Select(Map).ToList();
    }

    public async Task<NebulaAutonomyJob?> UpdateAsync(
        NebulaAutonomyJob job,
        string? expectedLeaseOwner = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (!job.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(job));
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var entity = await context.NebulaAutonomyJobs
            .FromSql($"SELECT * FROM nebula_autonomy_jobs WHERE \"Id\" = {job.Id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (entity is null)
        {
            return null;
        }

        if (TerminalStatuses.Contains(entity.Status)
            || (expectedLeaseOwner is not null && entity.LeaseOwner != expectedLeaseOwner))
        {
            context.Entry(entity).State = EntityState.Detached;
            return null;
        }

        entity.ObjectiveId = job.ObjectiveId;
        entity.UserId = job.UserId;
        entity.Workspace = job.Workspace;
        entity.Status = (int)job.Status;
        entity.Priority = job.Priority;
        entity.Attempt = job.Attempt;
        entity.LeaseOwner = job.LeaseOwner;
        entity.LeaseExpiresAt = job.LeaseExpiresAt;
        entity.HeartbeatAt = job.HeartbeatAt;
        entity.AvailableAt = job.AvailableAt;
        entity.DeduplicationKey = job.DeduplicationKey;
        entity.RunId = job.RunId;
        entity.LastError = job.LastError;
        ApplyBudget(entity, job.Budget);
        ApplyUsage(entity, job.Usage);
        entity.CreatedAt = job.CreatedAt;
        entity.StartedAt = job.StartedAt;
        entity.FinishedAt = job.FinishedAt;

        await context.SaveChangesAsync(cancellationToken);
        context.Entry(entity).State = EntityState.Detached;
        await transaction.CommitAsync(cancellationToken);
        return Map(entity);
    }

    public async Task<IReadOnlyList<NebulaAutonomyJob>> RecoverExpiredLeasesAsync(
        string userId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var expired = await context.NebulaAutonomyJobs.FromSql($"""
            SELECT * FROM nebula_autonomy_jobs
            WHERE "UserId" = {userId}
              AND "Status" IN ({(int)NebulaAutonomyJobStatus.Leased}, {(int)NebulaAutonomyJobStatus.Running})
              AND "LeaseExpiresAt" <= {now}
            FOR UPDATE SKIP LOCKED
            """).ToListAsync(cancellationToken);

        foreach (var job in expired)
        {
            job.Status = (int)NebulaAutonomyJobStatus.Abandoned;
            job.LeaseOwner = null;
            job.LeaseExpiresAt = null;
            job.FinishedAt = now;
            job.LastError = "The worker lease expired before the job completed.";
        }

        if (expired.Count > 0)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        foreach (var job in expired)
        {
            context.Entry(job).State = EntityState.Detached;
        }

        return expired.Select(Map).ToList();
    }

    public Task<int> CountStartedSinceAsync(
        string userId,
        DateTimeOffset since,
        CancellationToken cancellationToken = default) =>
        context.NebulaAutonomyJobs.CountAsync(
            job => job.UserId == userId
                && job.StartedAt != null
                && job.StartedAt >= since,
            cancellationToken);

    public Task<int> CountActiveAsync(
        string userId,
        CancellationToken cancellationToken = default) =>
        context.NebulaAutonomyJobs.CountAsync(
            job => job.UserId == userId && ActiveStatuses.Contains(job.Status),
            cancellationToken);

    public Task<int> DeleteFinishedBeforeAsync(
        DateTimeOffset cutoff,
        CancellationToken cancellationToken = default) =>
        context.NebulaAutonomyJobs
            .Where(job => TerminalStatuses.Contains(job.Status)
                && job.FinishedAt != null
                && job.FinishedAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);

    private static readonly int[] ActiveStatuses =
    [
        (int)NebulaAutonomyJobStatus.Leased,
        (int)NebulaAutonomyJobStatus.Running,
        (int)NebulaAutonomyJobStatus.WaitingApproval
    ];

    private static readonly int[] TerminalStatuses =
    [
        (int)NebulaAutonomyJobStatus.Completed,
        (int)NebulaAutonomyJobStatus.Failed,
        (int)NebulaAutonomyJobStatus.Cancelled,
        (int)NebulaAutonomyJobStatus.Abandoned
    ];

    private static void AddParameter(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private static void ApplyBudget(NebulaAutonomyJobEntity entity, NebulaBudget budget)
    {
        entity.MaxDurationSeconds = budget.MaxDurationSeconds;
        entity.MaxSteps = budget.MaxSteps;
        entity.MaxToolCalls = budget.MaxToolCalls;
        entity.MaxTokens = budget.MaxTokens;
        entity.MaxCpuPercent = budget.MaxCpuPercent;
        entity.MaxMemoryMb = budget.MaxMemoryMb;
        entity.MaxNetworkBytes = budget.MaxNetworkBytes;
        entity.MaxConcurrentJobs = budget.MaxConcurrentJobs;
    }

    private static void ApplyUsage(NebulaAutonomyJobEntity entity, NebulaJobUsage usage)
    {
        entity.PromptTokens = usage.PromptTokens;
        entity.CompletionTokens = usage.CompletionTokens;
        entity.NetworkBytes = usage.NetworkBytes;
        entity.ToolCalls = usage.ToolCalls;
        entity.Steps = usage.Steps;
        entity.ElapsedMilliseconds = usage.ElapsedMilliseconds;
    }

    private static NebulaAutonomyJobEntity Map(NebulaAutonomyJob job) => new()
    {
        Id = job.Id,
        ObjectiveId = job.ObjectiveId,
        UserId = job.UserId,
        Workspace = job.Workspace,
        Status = (int)job.Status,
        Priority = job.Priority,
        Attempt = job.Attempt,
        LeaseOwner = job.LeaseOwner,
        LeaseExpiresAt = job.LeaseExpiresAt,
        HeartbeatAt = job.HeartbeatAt,
        AvailableAt = job.AvailableAt,
        DeduplicationKey = job.DeduplicationKey,
        RunId = job.RunId,
        LastError = job.LastError,
        MaxDurationSeconds = job.Budget.MaxDurationSeconds,
        MaxSteps = job.Budget.MaxSteps,
        MaxToolCalls = job.Budget.MaxToolCalls,
        MaxTokens = job.Budget.MaxTokens,
        MaxCpuPercent = job.Budget.MaxCpuPercent,
        MaxMemoryMb = job.Budget.MaxMemoryMb,
        MaxNetworkBytes = job.Budget.MaxNetworkBytes,
        MaxConcurrentJobs = job.Budget.MaxConcurrentJobs,
        PromptTokens = job.Usage.PromptTokens,
        CompletionTokens = job.Usage.CompletionTokens,
        NetworkBytes = job.Usage.NetworkBytes,
        ToolCalls = job.Usage.ToolCalls,
        Steps = job.Usage.Steps,
        ElapsedMilliseconds = job.Usage.ElapsedMilliseconds,
        CreatedAt = job.CreatedAt,
        StartedAt = job.StartedAt,
        FinishedAt = job.FinishedAt
    };

    private static NebulaAutonomyJob Map(NebulaAutonomyJobEntity entity) => new(
        entity.Id,
        entity.ObjectiveId,
        entity.UserId,
        entity.Workspace,
        (NebulaAutonomyJobStatus)entity.Status,
        entity.Priority,
        entity.Attempt,
        entity.LeaseOwner,
        entity.LeaseExpiresAt,
        entity.HeartbeatAt,
        entity.AvailableAt,
        entity.DeduplicationKey,
        entity.RunId,
        entity.LastError,
        new NebulaBudget(
            entity.MaxDurationSeconds,
            entity.MaxSteps,
            entity.MaxToolCalls,
            entity.MaxTokens,
            entity.MaxCpuPercent,
            entity.MaxMemoryMb,
            entity.MaxNetworkBytes,
            entity.MaxConcurrentJobs),
        new NebulaJobUsage(
            entity.PromptTokens,
            entity.CompletionTokens,
            entity.NetworkBytes,
            entity.ToolCalls,
            entity.Steps,
            entity.ElapsedMilliseconds),
        entity.CreatedAt,
        entity.StartedAt,
        entity.FinishedAt);
}

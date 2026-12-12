using Microsoft.EntityFrameworkCore;

using Nebula.Core.Learning;
using Nebula.Postgres.Context.Entities;

namespace Nebula.Postgres.Context;

public sealed class PostgresNebulaFeedbackStore(PostgresContext context)
    : INebulaFeedbackStore
{
    public async Task AddAsync(
        NebulaFeedbackEntry entry,
        CancellationToken cancellationToken = default)
    {
        context.NebulaFeedback.Add(Map(entry));
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<NebulaFeedbackEntry>> GetRecentAsync(
        string userId,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var entities = await context.NebulaFeedback.AsNoTracking()
            .Where(entry => entry.UserId == userId)
            .OrderByDescending(entry => entry.CreatedAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);
        return entities.Select(Map).ToList();
    }

    public async Task<int> DeleteAllAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        return await context.NebulaFeedback
            .Where(entry => entry.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);
    }

    private static NebulaFeedbackEntity Map(NebulaFeedbackEntry entry) =>
        new()
        {
            Id = entry.Id,
            UserId = entry.UserId,
            TargetKind = entry.TargetKind,
            TargetId = entry.TargetId,
            Action = entry.Action,
            Comment = entry.Comment,
            Correction = entry.Correction,
            CreatedAt = entry.CreatedAt,
            AppliedEffect = entry.AppliedEffect
        };

    private static NebulaFeedbackEntry Map(NebulaFeedbackEntity entity) =>
        new(
            entity.Id,
            entity.UserId,
            entity.TargetKind,
            entity.TargetId,
            entity.Action,
            entity.Comment,
            entity.Correction,
            entity.CreatedAt,
            entity.AppliedEffect);
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nebula.Core.Identity;
using Nebula.Postgres.Context.Entities;

namespace Nebula.Postgres.Context;

public sealed class PostgresNebulaEpisodeStore(PostgresContext context) : INebulaEpisodeStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<NebulaAutobiographicalEpisode?> GetAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var entity = await context.NebulaEpisodes.AsNoTracking()
            .SingleOrDefaultAsync(value => value.Id == episodeId && value.UserId == userId
                && (value.ExpiresAt == null || value.ExpiresAt > now), cancellationToken);
        return entity is null ? null : Map(entity);
    }

    public async Task<IReadOnlyList<NebulaAutobiographicalEpisode>> GetRecentAsync(
        string userId,
        Guid? conversationId = null,
        string? workspace = null,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var query = context.NebulaEpisodes.AsNoTracking()
            .Where(value => value.UserId == userId && (value.ExpiresAt == null || value.ExpiresAt > now));
        if (conversationId is { } conversation)
        {
            query = query.Where(value => value.ConversationId == conversation);
        }

        if (workspace is not null)
        {
            query = query.Where(value => value.Workspace == workspace);
        }

        var entities = await query.OrderByDescending(value => value.OccurredAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);
        return entities.Select(Map).ToList();
    }

    public async Task<NebulaAutobiographicalEpisode> SaveIfAbsentAsync(
        NebulaAutobiographicalEpisode episode,
        CancellationToken cancellationToken = default)
    {
        if (!episode.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(episode));
        }

        var existing = await context.NebulaEpisodes.AsNoTracking()
            .SingleOrDefaultAsync(value => value.Id == episode.Id && value.UserId == episode.UserId, cancellationToken);
        if (existing is not null)
        {
            return Map(existing);
        }

        var entity = Map(episode);
        context.NebulaEpisodes.Add(entity);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return Map(entity);
        }
        catch (DbUpdateException)
        {
            context.Entry(entity).State = EntityState.Detached;
            existing = await context.NebulaEpisodes.AsNoTracking()
                .SingleOrDefaultAsync(value => value.Id == episode.Id, cancellationToken);
            if (existing is not null)
            {
                return Map(existing);
            }

            var idOwnerExists = await context.NebulaEpisodes.AsNoTracking()
                .AnyAsync(value => value.Id == episode.Id, cancellationToken);
            if (idOwnerExists)
            {
                throw new InvalidOperationException("Episode id is already assigned to another user.");
            }

            throw;
        }
    }

    public async Task<NebulaAutobiographicalEpisode?> UpdateAsync(
        NebulaAutobiographicalEpisode episode,
        CancellationToken cancellationToken = default)
    {
        if (!episode.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(episode));
        }

        var now = DateTimeOffset.UtcNow;
        var entity = await context.NebulaEpisodes.SingleOrDefaultAsync(value =>
            value.Id == episode.Id && value.UserId == episode.UserId
            && (value.ExpiresAt == null || value.ExpiresAt > now), cancellationToken);
        if (entity is null)
        {
            return null;
        }

        entity.Objective = episode.Objective;
        entity.Action = episode.Action;
        entity.Observation = episode.Observation;
        entity.Outcome = episode.Outcome;
        entity.ParticipantsJson = JsonSerializer.Serialize(episode.Participants, JsonOptions);
        entity.EvidenceJson = JsonSerializer.Serialize(episode.Evidence, JsonOptions);
        entity.Confidence = episode.Confidence;
        entity.Provenance = episode.Provenance;
        entity.ExpiresAt = episode.ExpiresAt;
        await context.SaveChangesAsync(cancellationToken);
        return Map(entity);
    }

    public async Task<bool> DeleteAsync(string userId, Guid episodeId, CancellationToken cancellationToken = default) =>
        await context.NebulaEpisodes.Where(value => value.UserId == userId && value.Id == episodeId)
            .ExecuteDeleteAsync(cancellationToken) > 0;

    public Task<int> DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default) =>
        context.NebulaEpisodes.Where(value => value.ExpiresAt != null && value.ExpiresAt <= now)
            .ExecuteDeleteAsync(cancellationToken);

    public Task<int> DeleteAllAsync(string userId, CancellationToken cancellationToken = default) =>
        context.NebulaEpisodes.Where(value => value.UserId == userId).ExecuteDeleteAsync(cancellationToken);

    private static NebulaEpisodeEntity Map(NebulaAutobiographicalEpisode episode) => new()
    {
        Id = episode.Id,
        UserId = episode.UserId,
        ConversationId = episode.ConversationId,
        RunId = episode.RunId,
        OccurredAt = episode.OccurredAt,
        Workspace = episode.Workspace,
        Objective = episode.Objective,
        Action = episode.Action,
        Observation = episode.Observation,
        Outcome = episode.Outcome,
        ParticipantsJson = JsonSerializer.Serialize(episode.Participants, JsonOptions),
        EvidenceJson = JsonSerializer.Serialize(episode.Evidence, JsonOptions),
        Confidence = episode.Confidence,
        Provenance = episode.Provenance,
        ExpiresAt = episode.ExpiresAt
    };

    private static NebulaAutobiographicalEpisode Map(NebulaEpisodeEntity entity) => new(
        entity.Id,
        entity.UserId,
        entity.ConversationId,
        entity.RunId,
        entity.OccurredAt,
        entity.Workspace,
        entity.Objective,
        entity.Action,
        entity.Observation,
        entity.Outcome,
        JsonSerializer.Deserialize<string[]>(entity.ParticipantsJson, JsonOptions) ?? [],
        JsonSerializer.Deserialize<string[]>(entity.EvidenceJson, JsonOptions) ?? [],
        entity.Confidence,
        entity.Provenance,
        entity.ExpiresAt);
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nebula.Core.Identity;
using Nebula.Postgres.Context.Entities;

namespace Nebula.Postgres.Context;

public sealed class PostgresNebulaEpisodeCorrectionStore(PostgresContext context) : INebulaEpisodeCorrectionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<NebulaEpisodeCorrection> AddAsync(
        NebulaEpisodeCorrection correction,
        CancellationToken cancellationToken = default)
    {
        if (!correction.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(correction));
        }

        context.NebulaEpisodeCorrections.Add(Map(correction));
        await context.SaveChangesAsync(cancellationToken);
        return correction;
    }

    public async Task<IReadOnlyList<NebulaEpisodeCorrection>> GetForEpisodeAsync(
        string userId,
        Guid episodeId,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var entities = await context.NebulaEpisodeCorrections.AsNoTracking()
            .Where(value => value.UserId == userId && value.EpisodeId == episodeId)
            .OrderByDescending(value => value.Version)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(cancellationToken);
        return entities.Select(Map).ToList();
    }

    public async Task<IReadOnlyList<NebulaEpisodeCorrection>> GetForUserAsync(
        string userId,
        int limit = 500,
        CancellationToken cancellationToken = default)
    {
        var entities = await context.NebulaEpisodeCorrections.AsNoTracking()
            .Where(value => value.UserId == userId)
            .OrderByDescending(value => value.CorrectedAt)
            .Take(Math.Clamp(limit, 1, 5000))
            .ToListAsync(cancellationToken);
        return entities.Select(Map).ToList();
    }

    public Task<int> DeleteByEpisodeAsync(
        string userId,
        Guid episodeId,
        CancellationToken cancellationToken = default) =>
        context.NebulaEpisodeCorrections
            .Where(value => value.UserId == userId && value.EpisodeId == episodeId)
            .ExecuteDeleteAsync(cancellationToken);

    public Task<int> DeleteAllAsync(string userId, CancellationToken cancellationToken = default) =>
        context.NebulaEpisodeCorrections.Where(value => value.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);

    private static NebulaEpisodeCorrectionEntity Map(NebulaEpisodeCorrection correction) => new()
    {
        Id = correction.Id,
        UserId = correction.UserId,
        EpisodeId = correction.EpisodeId,
        Version = correction.Version,
        PreviousAction = correction.PreviousAction,
        PreviousOutcome = correction.PreviousOutcome,
        PreviousProvenance = correction.PreviousProvenance,
        CorrectedAction = correction.CorrectedAction,
        CorrectedOutcome = correction.CorrectedOutcome,
        CorrectedProvenance = correction.CorrectedProvenance,
        CorrectedAt = correction.CorrectedAt,
        Source = correction.Source,
        InvalidatedMemoriesJson = JsonSerializer.Serialize(correction.InvalidatedMemories ?? [], JsonOptions)
    };

    private static NebulaEpisodeCorrection Map(NebulaEpisodeCorrectionEntity entity) => new(
        entity.Id,
        entity.UserId,
        entity.EpisodeId,
        entity.Version,
        entity.PreviousAction,
        entity.PreviousOutcome,
        entity.PreviousProvenance,
        entity.CorrectedAction,
        entity.CorrectedOutcome,
        entity.CorrectedProvenance,
        entity.CorrectedAt,
        entity.Source,
        JsonSerializer.Deserialize<NebulaInvalidatedMemory[]>(entity.InvalidatedMemoriesJson, JsonOptions) ?? []);
}

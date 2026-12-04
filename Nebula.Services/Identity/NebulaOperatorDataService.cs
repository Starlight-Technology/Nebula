using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;
using System.Text;
using Nebula.Core.Identity;
using Nebula.Core.Memory;

namespace Nebula.Services.Identity;

public sealed record NebulaOperatorDataExport(
    int SchemaVersion,
    DateTimeOffset ExportedAt,
    NebulaIdentityManifest? Identity,
    NebulaPresenceState? Presence,
    IReadOnlyList<UserMemoryEntry> UserPreferences,
    IReadOnlyList<NebulaStateAuditEvent>? Audit = null,
    IReadOnlyList<NebulaAutobiographicalEpisode>? Episodes = null,
    IReadOnlyList<NebulaSemanticMemoryFact>? SemanticMemories = null,
    IReadOnlyList<NebulaProceduralMemory>? ProceduralMemories = null,
    IReadOnlyList<NebulaEpisodeCorrection>? EpisodeCorrections = null);

public sealed class NebulaOperatorDataService(
    NebulaIdentityService identityService,
    IUserMemoryStore userMemoryStore,
    INebulaEpisodeStore? episodeStore = null,
    INebulaSemanticMemoryStore? semanticMemoryStore = null,
    INebulaProceduralMemoryStore? proceduralMemoryStore = null,
    INebulaEpisodeCorrectionStore? episodeCorrectionStore = null,
    INebulaPresenceStore? presenceStore = null)
{
    public const int CurrentExportVersion = 1;
    private const int MaximumExportCharacters = 1_000_000;
    private const int MaximumPreferenceEntries = 200;

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public async Task<NebulaOperatorDataExport> ReviewAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        var identity = await identityService.GetIdentityAsync(cancellationToken);
        var presence = await identityService.GetPresenceAsync(cancellationToken);
        var preferences = await userMemoryStore.GetRecentAsync(
            userId,
            limit: MaximumPreferenceEntries,
            cancellationToken);
        var audit = await identityService.GetRecentAuditAsync(limit: 100, cancellationToken);
        var episodes = episodeStore is null
            ? Array.Empty<NebulaAutobiographicalEpisode>()
            : await episodeStore.GetRecentAsync(userId, limit: 200, cancellationToken: cancellationToken);
        var semanticMemories = semanticMemoryStore is null
            ? Array.Empty<NebulaSemanticMemoryFact>()
            : await semanticMemoryStore.GetRecentAsync(userId, limit: 200, cancellationToken: cancellationToken);
        var proceduralMemories = proceduralMemoryStore is null
            ? Array.Empty<NebulaProceduralMemory>()
            : await proceduralMemoryStore.GetRecentAsync(userId, limit: 200, cancellationToken: cancellationToken);
        var episodeCorrections = episodeCorrectionStore is null
            ? Array.Empty<NebulaEpisodeCorrection>()
            : await episodeCorrectionStore.GetForUserAsync(userId, limit: 500, cancellationToken: cancellationToken);
        return new NebulaOperatorDataExport(
            CurrentExportVersion,
            DateTimeOffset.UtcNow,
            identity,
            presence,
            preferences,
            audit,
            episodes,
            semanticMemories,
            proceduralMemories,
            episodeCorrections);
    }

    public async Task<string> ExportJsonAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        var review = await ReviewAsync(userId, cancellationToken);
        return JsonSerializer.Serialize(review with { Audit = [] }, JsonOptions);
    }

    public async Task ImportJsonAsync(
        string userId,
        string json,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new ArgumentException("A user id is required.", nameof(userId));
        }

        if (string.IsNullOrWhiteSpace(json) || json.Length > MaximumExportCharacters)
        {
            throw new ArgumentException($"Import data must contain at most {MaximumExportCharacters} characters.", nameof(json));
        }

        NebulaOperatorDataExport import;
        try
        {
            import = JsonSerializer.Deserialize<NebulaOperatorDataExport>(json, JsonOptions)
                ?? throw new JsonException("The export document is empty.");
        }
        catch (JsonException exception)
        {
            throw new ArgumentException("The import file is not a valid Nebula data export.", nameof(json), exception);
        }

        if (import.SchemaVersion != CurrentExportVersion)
        {
            throw new ArgumentException($"Unsupported export schema version: {import.SchemaVersion}.", nameof(json));
        }

        if (import.Identity is not null && !import.Identity.IsValid(out var identityError))
        {
            throw new ArgumentException($"Imported identity is invalid: {identityError}", nameof(json));
        }

        if (import.Presence is not null && !import.Presence.IsValid(out var presenceError))
        {
            throw new ArgumentException($"Imported presence is invalid: {presenceError}", nameof(json));
        }

        var importedPreferences = ValidateAndReassignPreferences(userId, import.UserPreferences);
        var importedEpisodes = ValidateAndReassignEpisodes(userId, import.Episodes);
        var episodeIdMap = (import.Episodes ?? [])
            .Zip(importedEpisodes)
            .ToDictionary(pair => pair.First.Id, pair => pair.Second.Id);
        var importedSemantic = ValidateAndReassignSemanticMemories(userId, import.SemanticMemories, episodeIdMap);
        var importedProcedural = ValidateAndReassignProceduralMemories(userId, import.ProceduralMemories, episodeIdMap);
        var importedCorrections = ValidateAndReassignEpisodeCorrections(userId, import.EpisodeCorrections, episodeIdMap);

        if ((importedEpisodes.Count > 0 && episodeStore is null)
            || (importedSemantic.Count > 0 && (episodeStore is null || semanticMemoryStore is null))
            || (importedProcedural.Count > 0 && (episodeStore is null || proceduralMemoryStore is null))
            || (importedCorrections.Count > 0 && (episodeStore is null || episodeCorrectionStore is null)))
        {
            throw new InvalidOperationException("Episode and memory stores are required to import this backup.");
        }

        var importedEpisodeIds = importedEpisodes.Select(episode => episode.Id).ToHashSet();
        foreach (var fact in importedSemantic)
        {
            if (!importedEpisodeIds.Contains(fact.SourceEpisodeId)
                && await episodeStore!.GetAsync(userId, fact.SourceEpisodeId, cancellationToken) is null)
            {
                throw new ArgumentException("An imported semantic memory refers to a missing source episode.", nameof(json));
            }
        }

        foreach (var procedure in importedProcedural)
        {
            foreach (var sourceEpisodeId in procedure.SourceEpisodeIds)
            {
                if (!importedEpisodeIds.Contains(sourceEpisodeId)
                    && await episodeStore!.GetAsync(userId, sourceEpisodeId, cancellationToken) is null)
                {
                    throw new ArgumentException("An imported procedure refers to a missing source episode.", nameof(json));
                }
            }
        }

        foreach (var correction in importedCorrections)
        {
            if (!importedEpisodeIds.Contains(correction.EpisodeId)
                && await episodeStore!.GetAsync(userId, correction.EpisodeId, cancellationToken) is null)
            {
                throw new ArgumentException("An imported correction refers to a missing episode.", nameof(json));
            }
        }

        if (import.Identity is not null)
        {
            await identityService.SaveIdentityAsync(
                import.Identity with { UpdatedAt = DateTimeOffset.UtcNow },
                cancellationToken,
                source: "operator-import");
        }

        if (import.Presence is not null)
        {
            await identityService.SavePresenceAsync(
                import.Presence,
                cancellationToken,
                source: "operator-import");
        }

        foreach (var episode in importedEpisodes)
        {
            await episodeStore!.SaveIfAbsentAsync(episode, cancellationToken);
        }

        if (importedCorrections.Count > 0)
        {
            var existingCorrectionIds = (await episodeCorrectionStore!.GetForUserAsync(
                userId, limit: 5000, cancellationToken: cancellationToken))
                .Select(correction => correction.Id)
                .ToHashSet();
            foreach (var correction in importedCorrections)
            {
                if (existingCorrectionIds.Add(correction.Id))
                {
                    await episodeCorrectionStore.AddAsync(correction, cancellationToken);
                }
            }
        }

        foreach (var fact in importedSemantic)
        {
            // Imported claims always return to review; prior confirmation does not transfer across backups.
            await semanticMemoryStore!.SaveProposalIfAbsentAsync(fact with
            {
                Status = NebulaSemanticMemoryStatus.Proposed,
                LastValidatedAt = null
            }, cancellationToken);
        }

        foreach (var procedure in importedProcedural)
        {
            await proceduralMemoryStore!.SaveProposalIfAbsentAsync(procedure with
            {
                Status = NebulaProceduralMemoryStatus.Proposed,
                LastValidatedAt = null
            }, cancellationToken);
        }

        await userMemoryStore.ReplaceAllAsync(userId, importedPreferences, cancellationToken);
    }

    public async Task DeleteOperatorDataAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new ArgumentException("A user id is required.", nameof(userId));
        }

        await userMemoryStore.DeleteAllAsync(userId, cancellationToken);
        if (episodeCorrectionStore is not null)
        {
            await episodeCorrectionStore.DeleteAllAsync(userId, cancellationToken);
        }

        if (episodeStore is not null)
        {
            await episodeStore.DeleteAllAsync(userId, cancellationToken);
        }

        if (semanticMemoryStore is not null)
        {
            await semanticMemoryStore.DeleteAllAsync(userId, cancellationToken);
        }

        if (proceduralMemoryStore is not null)
        {
            await proceduralMemoryStore.DeleteAllAsync(userId, cancellationToken);
        }

        if (presenceStore is not null)
        {
            var records = await presenceStore.GetAllAsync(cancellationToken);
            foreach (var record in records.Where(candidate => string.Equals(
                candidate.Scope.UserId,
                userId,
                StringComparison.OrdinalIgnoreCase)))
            {
                await presenceStore.DeleteAsync(record.Scope, cancellationToken, source: "operator-delete");
            }
        }

        await identityService.DeleteIdentityAndPresenceAsync(cancellationToken);
    }

    private static IReadOnlyList<UserMemoryEntry> ValidateAndReassignPreferences(
        string userId,
        IReadOnlyList<UserMemoryEntry>? entries)
    {
        if (entries is null || entries.Count > MaximumPreferenceEntries)
        {
            throw new ArgumentException($"Export may contain at most {MaximumPreferenceEntries} user preference entries.");
        }

        if (entries.Any(entry =>
                entry is null
                || !Enum.IsDefined(entry.Kind)
                || string.IsNullOrWhiteSpace(entry.Key)
                || string.IsNullOrWhiteSpace(entry.Value)
                || entry.Key.Length > 256
                || entry.Value.Length > 4000))
        {
            throw new ArgumentException("The export contains an invalid user preference entry.");
        }

        var duplicateKeys = entries
            .GroupBy(entry => (entry.Kind, entry.Key), new PreferenceKeyComparer())
            .Any(group => group.Count() > 1);
        if (duplicateKeys)
        {
            throw new ArgumentException("The export contains duplicate user preference entries.");
        }

        return entries.Select(entry => entry with
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            UpdatedAt = DateTimeOffset.UtcNow
        }).ToList();
    }

    private static IReadOnlyList<NebulaAutobiographicalEpisode> ValidateAndReassignEpisodes(
        string userId,
        IReadOnlyList<NebulaAutobiographicalEpisode>? entries)
    {
        entries ??= [];
        if (entries.Count > 200)
        {
            throw new ArgumentException("Export may contain at most 200 autobiographical episodes.");
        }

        if (entries.Any(episode => episode is null || !episode.IsValid(out _)))
        {
            throw new ArgumentException("The export contains an invalid autobiographical episode.");
        }

        if (entries.Select(episode => episode.Id).Distinct().Count() != entries.Count)
        {
            throw new ArgumentException("The export contains duplicate episode ids.");
        }

        return entries.Select(episode => episode with
        {
            Id = GetImportId(userId, "episode", episode.Id),
            UserId = userId
        }).ToList();
    }

    private static IReadOnlyList<NebulaSemanticMemoryFact> ValidateAndReassignSemanticMemories(
        string userId,
        IReadOnlyList<NebulaSemanticMemoryFact>? entries,
        IReadOnlyDictionary<Guid, Guid> episodeIdMap)
    {
        entries ??= [];
        if (entries.Count > 200)
        {
            throw new ArgumentException("Export may contain at most 200 semantic memories.");
        }

        if (entries.Any(fact => fact is null || !fact.IsValid(out _)))
        {
            throw new ArgumentException("The export contains an invalid semantic memory.");
        }

        if (entries.Select(fact => (fact.Scope, fact.Key)).Distinct().Count() != entries.Count)
        {
            throw new ArgumentException("The export contains duplicate semantic memory keys.");
        }

        return entries.Select(fact => fact with
        {
            Id = GetImportId(userId, "semantic", fact.Id),
            UserId = userId,
            SourceEpisodeId = episodeIdMap.TryGetValue(fact.SourceEpisodeId, out var mappedEpisodeId)
                ? mappedEpisodeId
                : fact.SourceEpisodeId,
            SourceEpisodeIds = fact.EffectiveSourceEpisodeIds
                .Select(sourceId => episodeIdMap.TryGetValue(sourceId, out var mappedId) ? mappedId : sourceId)
                .Distinct()
                .ToList()
        }).ToList();
    }

    private static IReadOnlyList<NebulaProceduralMemory> ValidateAndReassignProceduralMemories(
        string userId,
        IReadOnlyList<NebulaProceduralMemory>? entries,
        IReadOnlyDictionary<Guid, Guid> episodeIdMap)
    {
        entries ??= [];
        if (entries.Count > 200)
        {
            throw new ArgumentException("Export may contain at most 200 procedural memories.");
        }

        if (entries.Any(procedure => procedure is null || !procedure.IsValid(out _)))
        {
            throw new ArgumentException("The export contains an invalid procedural memory.");
        }

        if (entries.Select(procedure => (procedure.Workspace, procedure.Key)).Distinct().Count() != entries.Count
            || entries.Select(procedure => procedure.Id).Distinct().Count() != entries.Count)
        {
            throw new ArgumentException("The export contains duplicate procedural memory ids or keys.");
        }

        return entries.Select(procedure => procedure with
        {
            Id = GetImportId(userId, "procedure", procedure.Id),
            UserId = userId,
            SourceEpisodeIds = procedure.SourceEpisodeIds.Select(sourceId =>
                episodeIdMap.TryGetValue(sourceId, out var mappedId) ? mappedId : sourceId).ToList()
        }).ToList();
    }

    private static IReadOnlyList<NebulaEpisodeCorrection> ValidateAndReassignEpisodeCorrections(
        string userId,
        IReadOnlyList<NebulaEpisodeCorrection>? entries,
        IReadOnlyDictionary<Guid, Guid> episodeIdMap)
    {
        entries ??= [];
        if (entries.Count > 500)
        {
            throw new ArgumentException("Export may contain at most 500 episode corrections.");
        }

        if (entries.Any(correction => correction is null || !correction.IsValid(out _)))
        {
            throw new ArgumentException("The export contains an invalid episode correction.");
        }

        if (entries.Select(correction => correction.Id).Distinct().Count() != entries.Count
            || entries.Select(correction => (correction.EpisodeId, correction.Version)).Distinct().Count() != entries.Count)
        {
            throw new ArgumentException("The export contains duplicate episode correction ids or versions.");
        }

        return entries.Select(correction => correction with
        {
            Id = GetImportId(userId, "correction", correction.Id),
            UserId = userId,
            EpisodeId = episodeIdMap.TryGetValue(correction.EpisodeId, out var mappedEpisodeId)
                ? mappedEpisodeId
                : correction.EpisodeId,
            InvalidatedMemories = (correction.InvalidatedMemories ?? [])
                .Select(memory => memory with
                {
                    Id = memory.Kind switch
                    {
                        "semantic" => GetImportId(userId, "semantic", memory.Id),
                        "procedural" => GetImportId(userId, "procedure", memory.Id),
                        _ => memory.Id
                    }
                })
                .ToList()
        }).ToList();
    }

    private static Guid GetImportId(string userId, string kind, Guid originalId)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{CurrentExportVersion}|{userId}|{kind}|{originalId:N}"));
        return new Guid(bytes.AsSpan(0, 16));
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
            MaxDepth = 32
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed class PreferenceKeyComparer : IEqualityComparer<(UserMemoryKind Kind, string Key)>
    {
        public bool Equals((UserMemoryKind Kind, string Key) left, (UserMemoryKind Kind, string Key) right) =>
            left.Kind == right.Kind && string.Equals(left.Key, right.Key, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((UserMemoryKind Kind, string Key) value) =>
            HashCode.Combine(value.Kind, StringComparer.OrdinalIgnoreCase.GetHashCode(value.Key));
    }
}

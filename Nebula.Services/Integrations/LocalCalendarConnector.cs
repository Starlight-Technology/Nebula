using System.Text.Json;

using Nebula.Core.Computer;
using Nebula.Core.Integrations;

namespace Nebula.Services.Integrations;

/// <summary>
/// Local-only calendar connector backed by a JSON file inside the user's
/// Nebula computer. It never contacts an external calendar service.
/// </summary>
public sealed class LocalCalendarConnector(
    INebulaComputerService computerService,
    NebulaCalendarOptions options,
    TimeProvider? timeProvider = null,
    LocalCalendarAccessStore? accessStore = null) : ICalendarConnector
{
    private const int MaxTitleLength = 200;
    private const int MaxDescriptionLength = 4000;
    private const int MaxLocationLength = 256;
    private const int MaxEventsPerQuery = 10_000;

    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web)
        {
            WriteIndented = true
        };

    private static readonly object FileGate = new();

    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly LocalCalendarAccessStore accessStore =
        accessStore ?? new LocalCalendarAccessStore(computerService, timeProvider);

    public bool Enabled => options.Enabled;

    public IReadOnlyList<string> GrantedScopes => options.Scopes;

    public async Task<IReadOnlyList<NebulaCalendarEvent>> ListAsync(
        string userId,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken = default)
    {
        await EnsureCanReadAsync(userId, cancellationToken);
        if (to <= from)
        {
            throw new ArgumentException(
                "Calendar range end must be after its start.",
                nameof(to));
        }

        var document = await LoadAsync(userId, cancellationToken);
        return document.Events
            .Where(item => item.StartsAt < to && item.EndsAt > from)
            .OrderBy(item => item.StartsAt)
            .Take(MaxEventsPerQuery)
            .ToArray();
    }

    public async Task<NebulaCalendarEvent> CreateAsync(
        string userId,
        NebulaCalendarEventRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureCanWriteAsync(userId, cancellationToken);
        var title = NormalizeText(request.Title, MaxTitleLength, "title");
        var description = NormalizeOptionalText(
            request.Description,
            MaxDescriptionLength,
            "description");
        var location = NormalizeOptionalText(
            request.Location,
            MaxLocationLength,
            "location");
        if (request.EndsAt <= request.StartsAt)
        {
            throw new ArgumentException(
                "Calendar event end must be after its start.",
                nameof(request));
        }

        var calendarEvent = new NebulaCalendarEvent(
            Guid.NewGuid(),
            NormalizeUserId(userId),
            title,
            description,
            request.StartsAt,
            request.EndsAt,
            request.AllDay,
            location,
            clock.GetUtcNow());

        var path = await ResolveCalendarPathAsync(userId, cancellationToken);
        lock (FileGate)
        {
            var document = ReadDocument(path);
            document.Events.Add(calendarEvent);
            WriteDocument(path, document);
        }

        return calendarEvent;
    }

    public async Task DeleteAsync(
        string userId,
        Guid eventId,
        CancellationToken cancellationToken = default)
    {
        await EnsureCanWriteAsync(userId, cancellationToken);
        var path = await ResolveCalendarPathAsync(userId, cancellationToken);
        lock (FileGate)
        {
            var document = ReadDocument(path);
            document.Events.RemoveAll(item => item.Id == eventId);
            WriteDocument(path, document);
        }
    }

    public Task<NebulaCalendarAccessState> GetAccessAsync(
        string userId,
        CancellationToken cancellationToken = default) =>
        accessStore.GetAsync(userId, cancellationToken);

    public Task RevokeAsync(
        string userId,
        string? reason = null,
        CancellationToken cancellationToken = default) =>
        accessStore.RevokeAsync(userId, reason, cancellationToken);

    public Task RestoreAsync(
        string userId,
        CancellationToken cancellationToken = default) =>
        accessStore.RestoreAsync(userId, cancellationToken);

    private async Task EnsureCanReadAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        EnsureEnabled();
        await EnsureNotRevokedAsync(userId, cancellationToken);
        if (!options.CanRead)
        {
            throw new UnauthorizedAccessException(
                $"The local calendar connector is missing the '{NebulaCalendarOptions.ReadScope}' scope.");
        }
    }

    private async Task EnsureCanWriteAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        EnsureEnabled();
        await EnsureNotRevokedAsync(userId, cancellationToken);
        if (!options.CanWrite)
        {
            throw new UnauthorizedAccessException(
                $"The local calendar connector is missing the '{NebulaCalendarOptions.WriteScope}' scope.");
        }
    }

    private void EnsureEnabled()
    {
        if (!options.Enabled)
        {
            throw new InvalidOperationException(
                "The local calendar connector is disabled. Enable Nebula:Integrations:Calendar:Enabled.");
        }
    }

    private async Task EnsureNotRevokedAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        var access = await accessStore.GetAsync(userId, cancellationToken);
        if (access.Revoked)
        {
            throw new UnauthorizedAccessException(
                "O acesso ao calendario local foi revogado. Restaure-o em /capabilities.");
        }
    }

    private async Task<CalendarDocument> LoadAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        var path = await ResolveCalendarPathAsync(userId, cancellationToken);
        lock (FileGate)
        {
            return ReadDocument(path);
        }
    }

    private async Task<string> ResolveCalendarPathAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        var computer = await computerService.GetOrCreateAsync(
            userId,
            profile: NebulaComputerProfile.ReadOnly,
            cancellationToken: cancellationToken);
        return Path.Combine(computer.ConfigRoot, "calendar", "events.json");
    }

    private static CalendarDocument ReadDocument(string path)
    {
        if (!File.Exists(path))
        {
            return new CalendarDocument();
        }

        try
        {
            return JsonSerializer.Deserialize<CalendarDocument>(
                File.ReadAllText(path),
                JsonOptions) ?? new CalendarDocument();
        }
        catch (JsonException)
        {
            return new CalendarDocument();
        }
    }

    private static void WriteDocument(string path, CalendarDocument document)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new InvalidOperationException("Calendar storage path is invalid.");
        }

        Directory.CreateDirectory(directory);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(document, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }

    private static string NormalizeUserId(string? userId)
    {
        var value = userId?.Trim() ?? string.Empty;
        if (value.Length is 0 or > 128 || value.Any(char.IsControl))
        {
            throw new ArgumentException(
                "A calendar event requires a user id of at most 128 characters.",
                nameof(userId));
        }

        return value;
    }

    private static string NormalizeText(
        string? value,
        int maxLength,
        string name)
    {
        var normalized = value?.Trim() ?? string.Empty;
        if (normalized.Length is 0 || normalized.Length > maxLength
            || normalized.Any(char.IsControl))
        {
            throw new ArgumentException(
                $"Calendar {name} must contain 1 to {maxLength} visible characters.",
                name);
        }

        return normalized;
    }

    private static string? NormalizeOptionalText(
        string? value,
        int maxLength,
        string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return NormalizeText(value, maxLength, name);
    }

    private sealed class CalendarDocument
    {
        public int Version { get; set; } = 1;

        public List<NebulaCalendarEvent> Events { get; set; } = [];
    }
}

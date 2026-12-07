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
    TimeProvider? timeProvider = null) : ICalendarConnector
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

    public bool Enabled => options.Enabled;

    public IReadOnlyList<string> GrantedScopes => options.Scopes;

    public async Task<IReadOnlyList<NebulaCalendarEvent>> ListAsync(
        string userId,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken = default)
    {
        EnsureCanRead();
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
        EnsureCanWrite();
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
        EnsureCanWrite();
        var path = await ResolveCalendarPathAsync(userId, cancellationToken);
        lock (FileGate)
        {
            var document = ReadDocument(path);
            document.Events.RemoveAll(item => item.Id == eventId);
            WriteDocument(path, document);
        }
    }

    private void EnsureCanRead()
    {
        if (!options.Enabled)
        {
            throw new InvalidOperationException(
                "The local calendar connector is disabled. Enable Nebula:Integrations:Calendar:Enabled.");
        }

        if (!options.CanRead)
        {
            throw new UnauthorizedAccessException(
                $"The local calendar connector is missing the '{NebulaCalendarOptions.ReadScope}' scope.");
        }
    }

    private void EnsureCanWrite()
    {
        if (!options.Enabled)
        {
            throw new InvalidOperationException(
                "The local calendar connector is disabled. Enable Nebula:Integrations:Calendar:Enabled.");
        }

        if (!options.CanWrite)
        {
            throw new UnauthorizedAccessException(
                $"The local calendar connector is missing the '{NebulaCalendarOptions.WriteScope}' scope.");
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

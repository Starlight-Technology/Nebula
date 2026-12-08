namespace Nebula.Core.Integrations;

public enum NebulaConnectorKind
{
    Calendar = 0,
    Notification = 1,
    Webhook = 2
}

public sealed record NebulaCalendarEvent(
    Guid Id,
    string UserId,
    string Title,
    string? Description,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    bool AllDay,
    string? Location,
    DateTimeOffset CreatedAt);

public sealed record NebulaCalendarEventRequest(
    string Title,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    string? Description = null,
    bool AllDay = false,
    string? Location = null);

/// <summary>
/// Opt-in local calendar connector. It has no external network access and can be
/// revoked by disabling the connector or removing its scopes.
/// </summary>
public enum NebulaCalendarAction
{
    List = 0,
    Create = 1,
    Delete = 2
}

public interface ICalendarConnector
{
    bool Enabled { get; }

    IReadOnlyList<string> GrantedScopes { get; }

    Task<IReadOnlyList<NebulaCalendarEvent>> ListAsync(
        string userId,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken = default);

    Task<NebulaCalendarEvent> CreateAsync(
        string userId,
        NebulaCalendarEventRequest request,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        string userId,
        Guid eventId,
        CancellationToken cancellationToken = default);
}

public sealed record NebulaCalendarOptions(
    bool Enabled,
    IReadOnlyList<string> Scopes)
{
    public const string ReadScope = "calendar.read";
    public const string WriteScope = "calendar.write";

    public bool CanRead => Enabled && Scopes.Contains(ReadScope, StringComparer.OrdinalIgnoreCase);

    public bool CanWrite => Enabled && Scopes.Contains(WriteScope, StringComparer.OrdinalIgnoreCase);

    public static NebulaCalendarOptions FromConfiguration(
        Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var enabled = bool.TryParse(
            read("Nebula:Integrations:Calendar:Enabled")
                ?? read("NEBULA_CALENDAR_ENABLED"),
            out var parsed) && parsed;
        var scopes = (read("Nebula:Integrations:Calendar:Scopes")
                ?? read("NEBULA_CALENDAR_SCOPES")
                ?? $"{ReadScope},{WriteScope}")
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new NebulaCalendarOptions(enabled, scopes);
    }
}

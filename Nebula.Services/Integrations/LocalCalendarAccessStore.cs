using System.Text.Json;

using Nebula.Core.Computer;
using Nebula.Core.Integrations;

namespace Nebula.Services.Integrations;

/// <summary>
/// Persists the local calendar revocation state under the user's Nebula
/// computer config. Revocation is local and does not affect other users.
/// </summary>
public sealed class LocalCalendarAccessStore(
    INebulaComputerService computerService,
    TimeProvider? timeProvider = null)
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web)
        {
            WriteIndented = true
        };

    private static readonly object FileGate = new();
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

    public async Task<NebulaCalendarAccessState> GetAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        var path = await ResolvePathAsync(userId, cancellationToken);
        lock (FileGate)
        {
            return Read(path);
        }
    }

    public async Task RevokeAsync(
        string userId,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var path = await ResolvePathAsync(userId, cancellationToken);
        lock (FileGate)
        {
            Write(path, new AccessDocument
            {
                Revoked = true,
                RevokedAt = clock.GetUtcNow(),
                Reason = NormalizeReason(reason)
            });
        }
    }

    public async Task RestoreAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        var path = await ResolvePathAsync(userId, cancellationToken);
        lock (FileGate)
        {
            Write(path, new AccessDocument());
        }
    }

    private async Task<string> ResolvePathAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        var computer = await computerService.GetOrCreateAsync(
            userId,
            profile: NebulaComputerProfile.ReadOnly,
            cancellationToken: cancellationToken);
        return Path.Combine(computer.ConfigRoot, "calendar", "access.json");
    }

    private static NebulaCalendarAccessState Read(string path)
    {
        if (!File.Exists(path))
        {
            return new NebulaCalendarAccessState(false);
        }

        try
        {
            var document = JsonSerializer.Deserialize<AccessDocument>(
                File.ReadAllText(path),
                JsonOptions) ?? new AccessDocument();
            return new NebulaCalendarAccessState(
                document.Revoked,
                document.RevokedAt,
                document.Reason);
        }
        catch (JsonException)
        {
            return new NebulaCalendarAccessState(false);
        }
    }

    private static void Write(string path, AccessDocument document)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new InvalidOperationException("Calendar access path is invalid.");
        }

        Directory.CreateDirectory(directory);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(document, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }

    private static string? NormalizeReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return null;
        }

        var normalized = reason.Trim();
        return normalized.Length > 500
            ? normalized[..500]
            : normalized;
    }

    private sealed class AccessDocument
    {
        public int Version { get; set; } = 1;

        public bool Revoked { get; set; }

        public DateTimeOffset? RevokedAt { get; set; }

        public string? Reason { get; set; }
    }
}

using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Nebula.Core.Autonomy;
using Nebula.Core.Identity;
using Nebula.Services.Identity;

namespace Nebula.Autonomy;

public sealed class AutonomyWatchService(
    IWatchSubscriptionStore watchStore,
    IAutonomyNotificationStore notificationStore,
    NebulaObjectiveService objectiveService,
    ILogger<AutonomyWatchService> logger)
{
    private const int MaxDirectoryFiles = 500;
    private const int MaxRemoteBytes = 64 * 1024;

    public async Task<int> ScanAsync(
        NebulaAutonomySettings settings,
        CancellationToken cancellationToken = default)
    {
        if (!settings.WatchEnabled)
        {
            return 0;
        }

        var subscriptions = await watchStore.ListAsync(settings.UserId, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var changes = 0;
        foreach (var subscription in subscriptions)
        {
            if (!subscription.Enabled)
            {
                continue;
            }

            if (subscription.LastCheckedAt is { } lastChecked
                && lastChecked + TimeSpan.FromSeconds(Math.Max(5, subscription.PollIntervalSeconds)) > now)
            {
                continue;
            }

            string? fingerprint;
            string summary;
            try
            {
                (fingerprint, summary) = await ComputeFingerprintAsync(subscription, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(
                    exception,
                    "Autonomy watch {SubscriptionId} failed to read {Target}",
                    subscription.Id,
                    subscription.Target);
                await watchStore.SaveAsync(
                    subscription with { LastCheckedAt = now },
                    cancellationToken);
                await watchStore.AddEventAsync(
                    new NebulaWatchEvent(
                        Guid.NewGuid(),
                        subscription.Id,
                        NebulaWatchEventKind.Error,
                        "error",
                        Trim($"Watch read failed: {exception.Message}", 2000),
                        now),
                    cancellationToken);
                continue;
            }

            if (fingerprint is null)
            {
                continue;
            }

            if (string.Equals(subscription.LastFingerprint, fingerprint, StringComparison.Ordinal))
            {
                await watchStore.SaveAsync(
                    subscription with { LastCheckedAt = now },
                    cancellationToken);
                continue;
            }

            var isFirstObservation = subscription.LastFingerprint is null;
            await watchStore.SaveAsync(
                subscription with
                {
                    LastFingerprint = fingerprint,
                    LastCheckedAt = now,
                    LastTriggeredAt = isFirstObservation ? subscription.LastTriggeredAt : now
                },
                cancellationToken);

            if (isFirstObservation)
            {
                continue;
            }

            changes++;
            await watchStore.AddEventAsync(
                new NebulaWatchEvent(
                    Guid.NewGuid(),
                    subscription.Id,
                    ToEventKind(subscription.Kind),
                    fingerprint,
                    Trim(summary, 2000),
                    now),
                cancellationToken);

            await notificationStore.AddAsync(
                new NebulaAutonomyNotification(
                    Guid.NewGuid(),
                    settings.UserId,
                    subscription.Workspace,
                    NebulaNotificationKind.Discovery,
                    NebulaNotificationSeverity.Info,
                    Trim($"Watch: {subscription.Kind} changed", 256),
                    Trim($"{subscription.Target}: {summary}", 4000),
                    GroupKey: $"watch:{subscription.Id:N}",
                    ObjectiveId: null,
                    JobId: null,
                    RunId: null,
                    CreatedAt: now,
                    ReadAt: null),
                cancellationToken);

            var objective = CreateSuggestion(settings, subscription, summary, fingerprint, now);
            await objectiveService.CreateIfAbsentAsync(objective, cancellationToken);
            logger.LogInformation(
                "Autonomy watch {SubscriptionId} detected a change in {Target}",
                subscription.Id,
                subscription.Target);
        }

        return changes;
    }

    private NebulaObjective CreateSuggestion(
        NebulaAutonomySettings settings,
        NebulaWatchSubscription subscription,
        string summary,
        string fingerprint,
        DateTimeOffset now)
    {
        var workspace = string.IsNullOrWhiteSpace(subscription.Workspace)
            ? settings.Workspace
            : subscription.Workspace;
        return new NebulaObjective(
            DeterministicGuid($"watch:{subscription.Id:N}:{fingerprint}"),
            Trim($"Review watch change: {subscription.Target}", 256),
            NebulaObjectiveOrigin.SystemSuggestion,
            NebulaObjectiveStatus.Proposed,
            Trim($"Inspect the detected change and record evidence: {summary}", 1024),
            now,
            DueAt: null,
            Priority: 40,
            DependsOn: null,
            EstimatedCost: 0,
            WorkspaceRoot: workspace,
            ConversationId: null,
            InitiativeLevel: NebulaInitiativeLevel.SuggestOnly,
            RiskClass: "read-only",
            MaxAttempts: 1,
            AttemptCount: 0,
            LastRunId: null,
            ApprovedAt: null,
            ApprovedBy: null,
            Version: Guid.NewGuid(),
            UserId: settings.UserId);
    }

    private async Task<(string? Fingerprint, string Summary)> ComputeFingerprintAsync(
        NebulaWatchSubscription subscription,
        CancellationToken cancellationToken) =>
        subscription.Kind switch
        {
            NebulaWatchSourceKind.File => ComputeFileFingerprint(subscription),
            NebulaWatchSourceKind.GitRepository => await ComputeGitFingerprintAsync(subscription, cancellationToken),
            NebulaWatchSourceKind.HttpEndpoint => await ComputeHttpFingerprintAsync(subscription, cancellationToken),
            NebulaWatchSourceKind.ResearchSource => await ComputeHttpFingerprintAsync(subscription, cancellationToken),
            _ => (null, "Unsupported watch source.")
        };

    private static (string? Fingerprint, string Summary) ComputeFileFingerprint(
        NebulaWatchSubscription subscription)
    {
        if (File.Exists(subscription.Target))
        {
            using var stream = File.OpenRead(subscription.Target);
            var hash = Convert.ToHexString(SHA256.HashData(stream));
            var info = new FileInfo(subscription.Target);
            return (hash, $"{info.Length} bytes, modified {info.LastWriteTimeUtc:O}");
        }

        if (!Directory.Exists(subscription.Target))
        {
            return (null, "Path does not exist.");
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = subscription.Recursive,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        using var accumulator = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var count = 0;
        long totalBytes = 0;
        foreach (var file in Directory.EnumerateFiles(subscription.Target, "*", options)
                     .OrderBy(path => path, StringComparer.Ordinal))
        {
            if (count++ >= MaxDirectoryFiles)
            {
                break;
            }

            var info = new FileInfo(file);
            var relative = Path.GetRelativePath(subscription.Target, file);
            var bytes = Encoding.UTF8.GetBytes($"{relative}|{info.Length}|{info.LastWriteTimeUtc.Ticks}");
            accumulator.AppendData(bytes);
            totalBytes += info.Length;
        }

        return (Convert.ToHexString(accumulator.GetHashAndReset()),
            $"{count} files, {totalBytes} bytes");
    }

    private static async Task<(string? Fingerprint, string Summary)> ComputeGitFingerprintAsync(
        NebulaWatchSubscription subscription,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(subscription.Target))
        {
            return (null, "Git repository path does not exist.");
        }

        var head = await RunGitAsync(subscription.Target, "rev-parse HEAD", cancellationToken);
        if (head is null)
        {
            return (null, "Not a git repository.");
        }

        var status = await RunGitAsync(subscription.Target, "status --porcelain", cancellationToken)
            ?? string.Empty;
        var fingerprint = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes($"{head}\n{status}")));
        return (fingerprint, $"HEAD {Trim(head, 12)}, {status.Split('\n').Count(line => line.Length > 0)} pending");
    }

    private static async Task<string?> RunGitAsync(
        string workspace,
        string arguments,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = workspace,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var output = await process.StandardOutput.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            return process.ExitCode == 0 ? output.Trim() : null;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private static async Task<(string? Fingerprint, string Summary)> ComputeHttpFingerprintAsync(
        NebulaWatchSubscription subscription,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(subscription.Target, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || IsPrivateHost(uri.Host))
        {
            return (null, "Only public HTTP/HTTPS targets are supported.");
        }

        using var client = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None
        })
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("Nebula-Autonomy-Watch/1.0");
        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[MaxRemoteBytes];
        var read = await stream.ReadAsync(buffer, cancellationToken);
        var fingerprint = Convert.ToHexString(SHA256.HashData(buffer.AsSpan(0, read)));
        return (fingerprint, $"HTTP {(int)response.StatusCode}, {read} bytes sampled");
    }

    private static bool IsPrivateHost(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
        || IPAddress.TryParse(host, out var address) && IsPrivateAddress(address);

    private static bool IsPrivateAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        var bytes = address.GetAddressBytes();
        return bytes.Length switch
        {
            4 => bytes[0] == 10
                || bytes[0] == 127
                || bytes[0] == 169 && bytes[1] == 254
                || bytes[0] == 172 && bytes[1] is >= 16 and <= 31
                || bytes[0] == 192 && bytes[1] == 168,
            16 => address.IsIPv6LinkLocal || address.IsIPv6SiteLocal,
            _ => true
        };
    }

    private static NebulaWatchEventKind ToEventKind(NebulaWatchSourceKind kind) => kind switch
    {
        NebulaWatchSourceKind.GitRepository => NebulaWatchEventKind.GitChanged,
        NebulaWatchSourceKind.HttpEndpoint => NebulaWatchEventKind.EndpointChanged,
        NebulaWatchSourceKind.ResearchSource => NebulaWatchEventKind.ResearchChanged,
        _ => NebulaWatchEventKind.FileChanged
    };

    private static Guid DeterministicGuid(string value)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return new Guid(hash.AsSpan(0, 16));
    }

    private static string Trim(string value, int max) =>
        value.Length <= max ? value : value[..max];
}

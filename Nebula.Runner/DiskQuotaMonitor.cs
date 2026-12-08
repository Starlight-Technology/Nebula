using Nebula.Core.Safety;

namespace Nebula.Runner;

/// <summary>
/// Measures and monitors disk usage for bounded computer workspaces. The
/// monitor is intentionally advisory at the filesystem level: it cancels the
/// running operation when the aggregate usage exceeds the configured limit,
/// while callers still perform pre/post checks for fast failures.
/// </summary>
public static class DiskQuotaMonitor
{
    public static TimeSpan DefaultInterval { get; } =
        TimeSpan.FromMilliseconds(250);

    public static string? Check(
        IReadOnlyCollection<string> paths,
        long maxDiskMb)
    {
        if (maxDiskMb <= 0 || paths.Count == 0)
        {
            return null;
        }

        var limitBytes = maxDiskMb * 1024L * 1024L;
        var totalBytes = GetTopLevelRoots(paths).Sum(Measure);
        return totalBytes <= limitBytes
            ? null
            : $"Disk quota exceeded: used {totalBytes / (1024L * 1024L)} MB of {maxDiskMb} MB.";
    }

    /// <summary>
    /// Runs <paramref name="operation"/> while measuring the supplied paths.
    /// When the aggregate usage exceeds the limit, the operation receives a
    /// cancelled token and the quota failure message is returned. User
    /// cancellation is propagated unchanged.
    /// </summary>
    public static async Task<string?> RunAsync(
        Func<CancellationToken, Task> operation,
        IReadOnlyCollection<string> paths,
        long maxDiskMb,
        CancellationToken cancellationToken,
        TimeSpan? interval = null)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (maxDiskMb <= 0 || paths.Count == 0)
        {
            await operation(cancellationToken);
            return null;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken);
        using var monitorStop = new CancellationTokenSource();
        string? quotaFailure = null;

        var monitor = MonitorAsync(
            paths,
            maxDiskMb,
            interval ?? DefaultInterval,
            linked,
            monitorStop.Token,
            failure => quotaFailure = failure);

        try
        {
            await operation(linked.Token);
        }
        catch (OperationCanceledException)
            when (quotaFailure is not null
                && !cancellationToken.IsCancellationRequested)
        {
            // The quota monitor cancelled the operation. The failure is
            // returned below instead of surfacing as a user cancellation.
        }
        finally
        {
            monitorStop.Cancel();
            try
            {
                await monitor;
            }
            catch (OperationCanceledException)
            {
                // Expected when the monitored operation finishes first.
            }
        }

        return quotaFailure ?? Check(paths, maxDiskMb);
    }

    private static async Task MonitorAsync(
        IReadOnlyCollection<string> paths,
        long maxDiskMb,
        TimeSpan interval,
        CancellationTokenSource execution,
        CancellationToken stopToken,
        Action<string> onExceeded)
    {
        try
        {
            while (!stopToken.IsCancellationRequested)
            {
                await Task.Delay(interval, stopToken);
                var failure = Check(paths, maxDiskMb);
                if (failure is null)
                {
                    continue;
                }

                onExceeded(failure);
                execution.Cancel();
                return;
            }
        }
        catch (OperationCanceledException)
        {
            // The operation finished or the caller cancelled.
        }
    }

    private static IEnumerable<string> GetTopLevelRoots(
        IReadOnlyCollection<string> paths)
    {
        var roots = paths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return roots.Where(root => !roots.Any(other =>
            !string.Equals(root, other, StringComparison.Ordinal)
            && PathContainment.IsUnder(root, other)));
    }

    private static long Measure(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                return new FileInfo(path).Length;
            }

            if (!Directory.Exists(path))
            {
                return 0;
            }

            long total = 0;
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            };
            foreach (var file in Directory.EnumerateFiles(path, "*", options))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch (IOException)
                {
                    // A file can disappear while the quota is being measured.
                }
                catch (UnauthorizedAccessException)
                {
                    // Ignore files the current process cannot inspect.
                }
            }

            return total;
        }
        catch (IOException)
        {
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            return 0;
        }
    }
}

using Nebula.Runner;

namespace Nebula.Agent.Test;

public sealed class DiskQuotaMonitorTest
{
    [Fact]
    public async Task monitor_cancels_operation_when_quota_is_exceeded_mid_run()
    {
        var root = CreateRoot();
        try
        {
            var tokenCancelled = false;
            var failure = await DiskQuotaMonitor.RunAsync(
                async token =>
                {
                    await File.WriteAllBytesAsync(
                        Path.Combine(root, "large.bin"),
                        new byte[2 * 1024 * 1024],
                        token);
                    try
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, token);
                    }
                    catch (OperationCanceledException)
                    {
                        tokenCancelled = true;
                        throw;
                    }
                },
                [root],
                maxDiskMb: 1,
                CancellationToken.None,
                TimeSpan.FromMilliseconds(10))
                .WaitAsync(TimeSpan.FromSeconds(10));

            Assert.NotNull(failure);
            Assert.Contains("quota", failure, StringComparison.OrdinalIgnoreCase);
            Assert.True(tokenCancelled);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task post_run_check_catches_usage_that_finished_before_first_tick()
    {
        var root = CreateRoot();
        try
        {
            var failure = await DiskQuotaMonitor.RunAsync(
                async token =>
                {
                    await File.WriteAllBytesAsync(
                        Path.Combine(root, "large.bin"),
                        new byte[2 * 1024 * 1024],
                        token);
                },
                [root],
                maxDiskMb: 1,
                CancellationToken.None,
                TimeSpan.FromHours(1));

            Assert.NotNull(failure);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task user_cancellation_is_propagated_instead_of_reported_as_quota()
    {
        var root = CreateRoot();
        try
        {
            using var cancellation = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            {
                await DiskQuotaMonitor.RunAsync(
                    async token =>
                    {
                        cancellation.Cancel();
                        await Task.Delay(Timeout.InfiniteTimeSpan, token);
                    },
                    [root],
                    maxDiskMb: 1,
                    cancellation.Token,
                    TimeSpan.FromMilliseconds(10));
            });
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void nested_roots_are_not_counted_twice()
    {
        var root = CreateRoot();
        try
        {
            var child = Path.Combine(root, "project");
            Directory.CreateDirectory(child);
            File.WriteAllBytes(
                Path.Combine(child, "payload.bin"),
                new byte[768 * 1024]);

            var failure = DiskQuotaMonitor.Check([root, child], maxDiskMb: 1);

            Assert.Null(failure);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    private static string CreateRoot()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            $"nebula-quota-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private static void DeleteRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

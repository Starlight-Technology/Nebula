namespace Nebula.Core.Autonomy;

public static class NetworkUsageTracking
{
    private static readonly AsyncLocal<Scope?> Current = new();

    public static bool IsActive => Current.Value is not null;

    public static IDisposable Begin(Action<long>? report)
    {
        if (report is null)
        {
            return NoopScope.Instance;
        }

        var previous = Current.Value;
        Current.Value = new Scope(report);
        return new RestoreScope(previous);
    }

    public static void Record(long bytes)
    {
        if (bytes <= 0)
        {
            return;
        }

        Current.Value?.Report(bytes);
    }

    private sealed class Scope(Action<long> report)
    {
        public void Report(long bytes) => report(bytes);
    }

    private sealed class RestoreScope(Scope? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }

    private sealed class NoopScope : IDisposable
    {
        public static readonly NoopScope Instance = new();

        public void Dispose()
        {
        }
    }
}

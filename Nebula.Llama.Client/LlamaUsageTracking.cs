namespace Nebula.Llama.Client;

/// <summary>
/// Ambient token/network accounting for a logical agent run. The callback is
/// invoked once per completed generation with the values reported by Ollama.
/// </summary>
public static class LlamaUsageTracking
{
    private static readonly AsyncLocal<Scope?> Current = new();

    public static IDisposable Begin(Action<long, long, long>? report)
    {
        if (report is null)
        {
            return NoopScope.Instance;
        }

        var previous = Current.Value;
        Current.Value = new Scope(report);
        return new RestoreScope(previous);
    }

    public static void Record(long promptTokens, long completionTokens, long networkBytes)
    {
        if (promptTokens <= 0 && completionTokens <= 0 && networkBytes <= 0)
        {
            return;
        }

        Current.Value?.Report(promptTokens, completionTokens, networkBytes);
    }

    private sealed class Scope(Action<long, long, long> report)
    {
        public void Report(long promptTokens, long completionTokens, long networkBytes) =>
            report(promptTokens, completionTokens, networkBytes);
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

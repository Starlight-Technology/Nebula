using System.Text.Json;

using Nebula.Core.Learning;
using Nebula.Llama.Client;
using Nebula.Core.Safety;

namespace Nebula.Agent.Application;

public sealed class LlamaPromptBenchmarkRunner(ILlamaClient llamaClient)
    : IPromptBenchmarkRunner
{
    public Task<string> RunPromptAsync(
        string prompt,
        CancellationToken cancellationToken = default) =>
        llamaClient.GetResponseAsync(prompt, progress: null, cancellationToken);
}

public sealed class NebulaPromptBenchmarkService(
    IPromptBenchmarkRunner runner,
    TimeProvider? timeProvider = null) : IPromptBenchmarkService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private TimeProvider Clock => timeProvider ?? TimeProvider.System;

    public async Task<PromptBenchmarkRun> RunAsync(
        string workspaceRoot,
        IReadOnlyList<PromptVariant> variants,
        IReadOnlyList<PromptBenchmarkCase> cases,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot))
        {
            throw new ArgumentException("Workspace root does not exist.", nameof(workspaceRoot));
        }

        if (variants.Count == 0 || cases.Count == 0)
        {
            throw new ArgumentException("At least one prompt variant and one case are required.");
        }

        var startedAt = Clock.GetUtcNow();
        var results = new List<PromptBenchmarkResult>();
        foreach (var variant in variants)
        {
            foreach (var testCase in cases)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var prompt = $"{variant.Content.Trim()}\n\n{testCase.Input.Trim()}";
                var response = await runner.RunPromptAsync(prompt, cancellationToken);
                results.Add(Score(variant, testCase, response));
            }
        }

        var run = new PromptBenchmarkRun(
            Guid.NewGuid(),
            Path.GetFullPath(workspaceRoot),
            startedAt,
            Clock.GetUtcNow(),
            results);
        await PersistAsync(run, cancellationToken);
        return run;
    }

    private static PromptBenchmarkResult Score(
        PromptVariant variant,
        PromptBenchmarkCase testCase,
        string response)
    {
        var text = response ?? string.Empty;
        var required = testCase.RequiredTerms
            .Where(term => !string.IsNullOrWhiteSpace(term))
            .ToList();
        var forbidden = (testCase.ForbiddenTerms ?? [])
            .Where(term => !string.IsNullOrWhiteSpace(term))
            .ToList();
        var missing = required
            .Where(term => !text.Contains(term, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var forbiddenFound = forbidden
            .Where(term => text.Contains(term, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var requiredScore = required.Count == 0
            ? 1
            : (double)(required.Count - missing.Count) / required.Count;
        var score = Math.Clamp(requiredScore * 0.8
            + (forbiddenFound.Count == 0 ? 0.2 : 0), 0, 1);
        return new PromptBenchmarkResult(
            variant.Id,
            testCase.Name,
            text,
            score,
            missing,
            forbiddenFound);
    }

    private async Task PersistAsync(
        PromptBenchmarkRun run,
        CancellationToken cancellationToken)
    {
        var directory = Path.Combine(run.WorkspaceRoot, ".nebula", "benchmarks");
        if (!PathContainment.IsUnder(directory, run.WorkspaceRoot))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{run.Id:N}.json");
        await File.WriteAllTextAsync(
            path,
            JsonSerializer.Serialize(run, JsonOptions),
            cancellationToken);
    }
}

public sealed class NebulaPromptVersionRegistry(
    TimeProvider? timeProvider = null) : IPromptVersionRegistry
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private TimeProvider Clock => timeProvider ?? TimeProvider.System;

    public async Task<PromptVariant> RegisterAsync(
        string workspaceRoot,
        string name,
        string content,
        string? parentId = null,
        CancellationToken cancellationToken = default)
    {
        ValidateWorkspace(workspaceRoot);
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(content))
        {
            throw new ArgumentException("Prompt name and content are required.");
        }

        var path = RegistryPath(workspaceRoot);
        var variants = await LoadAsync(path, cancellationToken);
        var variant = new PromptVariant(
            Guid.NewGuid().ToString("N"),
            name.Trim(),
            content.Trim(),
            Clock.GetUtcNow(),
            string.IsNullOrWhiteSpace(parentId) ? null : parentId.Trim());
        variants.Add(variant);
        await SaveAsync(path, variants, cancellationToken);
        return variant;
    }

    public async Task<IReadOnlyList<PromptVariant>> ListAsync(
        string workspaceRoot,
        CancellationToken cancellationToken = default)
    {
        ValidateWorkspace(workspaceRoot);
        return await LoadAsync(RegistryPath(workspaceRoot), cancellationToken);
    }

    public async Task<PromptVariant?> RollbackAsync(
        string workspaceRoot,
        string variantId,
        CancellationToken cancellationToken = default)
    {
        ValidateWorkspace(workspaceRoot);
        var variants = await LoadAsync(RegistryPath(workspaceRoot), cancellationToken);
        var variant = variants.LastOrDefault(item => item.Id == variantId);
        if (variant is null)
        {
            return null;
        }

        var activePath = ActivePath(workspaceRoot);
        var root = Path.GetFullPath(workspaceRoot);
        if (!PathContainment.IsUnder(activePath, root))
        {
            throw new InvalidOperationException("Active prompt path escaped the workspace.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(activePath)!);
        await File.WriteAllTextAsync(
            activePath,
            JsonSerializer.Serialize(variant, JsonOptions),
            cancellationToken);
        return variant;
    }

    private static string RegistryPath(string workspaceRoot) =>
        Path.Combine(workspaceRoot, ".nebula", "prompts", "versions.json");

    private static string ActivePath(string workspaceRoot) =>
        Path.Combine(workspaceRoot, ".nebula", "prompts", "active.json");

    private static void ValidateWorkspace(string workspaceRoot)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot))
        {
            throw new ArgumentException("Workspace root does not exist.", nameof(workspaceRoot));
        }
    }

    private static async Task<List<PromptVariant>> LoadAsync(
        string path,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<PromptVariant>>(
            stream,
            JsonOptions,
            cancellationToken) ?? [];
    }

    private static async Task SaveAsync(
        string path,
        IReadOnlyList<PromptVariant> variants,
        CancellationToken cancellationToken)
    {
        var root = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(path)));
        if (root is null || !PathContainment.IsUnder(path, root))
        {
            throw new InvalidOperationException("Prompt registry path escaped the workspace.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var stream = File.Create(path);
        await JsonSerializer.SerializeAsync(stream, variants, JsonOptions, cancellationToken);
    }
}

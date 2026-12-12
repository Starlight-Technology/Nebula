namespace Nebula.Core.Learning;

public sealed record PromptVariant(
    string Id,
    string Name,
    string Content,
    DateTimeOffset CreatedAt,
    string? ParentId = null);

public sealed record PromptBenchmarkCase(
    string Name,
    string Input,
    IReadOnlyList<string> RequiredTerms,
    IReadOnlyList<string>? ForbiddenTerms = null);

public sealed record PromptBenchmarkResult(
    string VariantId,
    string CaseName,
    string Response,
    double Score,
    IReadOnlyList<string> MissingTerms,
    IReadOnlyList<string> ForbiddenTermsFound);

public sealed record PromptBenchmarkRun(
    Guid Id,
    string WorkspaceRoot,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    IReadOnlyList<PromptBenchmarkResult> Results)
{
    public double AverageScore => Results.Count == 0
        ? 0
        : Results.Average(result => result.Score);

    public PromptVariant? BestVariant(
        IReadOnlyList<PromptVariant> variants,
        double minimumScore = 0.8)
    {
        var best = variants
            .Select(variant => new
            {
                Variant = variant,
                Score = Results
                    .Where(result => result.VariantId == variant.Id)
                    .Select(result => result.Score)
                    .DefaultIfEmpty(0)
                    .Average()
            })
            .OrderByDescending(entry => entry.Score)
            .FirstOrDefault();
        return best is not null && best.Score >= minimumScore ? best.Variant : null;
    }
}

public interface IPromptBenchmarkRunner
{
    Task<string> RunPromptAsync(
        string prompt,
        CancellationToken cancellationToken = default);
}

public interface IPromptBenchmarkService
{
    Task<PromptBenchmarkRun> RunAsync(
        string workspaceRoot,
        IReadOnlyList<PromptVariant> variants,
        IReadOnlyList<PromptBenchmarkCase> cases,
        CancellationToken cancellationToken = default);
}

public interface IPromptVersionRegistry
{
    Task<PromptVariant> RegisterAsync(
        string workspaceRoot,
        string name,
        string content,
        string? parentId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PromptVariant>> ListAsync(
        string workspaceRoot,
        CancellationToken cancellationToken = default);

    Task<PromptVariant?> RollbackAsync(
        string workspaceRoot,
        string variantId,
        CancellationToken cancellationToken = default);
}

public sealed record FineTuningDecision(
    bool Allowed,
    string Reason);

public static class FineTuningPolicy
{
    public static FineTuningDecision Evaluate(
        bool automatic,
        bool curatedDataset,
        bool benchmarkPassed,
        bool operatorApproved)
    {
        if (automatic && !curatedDataset)
        {
            return new FineTuningDecision(false,
                "Automatic fine-tuning requires a curated dataset.");
        }

        if (automatic && !benchmarkPassed)
        {
            return new FineTuningDecision(false,
                "Automatic fine-tuning requires a passing regression benchmark.");
        }

        if (automatic && !operatorApproved)
        {
            return new FineTuningDecision(false,
                "Automatic fine-tuning requires explicit operator approval.");
        }

        if (!curatedDataset || !benchmarkPassed)
        {
            return new FineTuningDecision(false,
                "Fine-tuning is promoted only after dataset curation and benchmark validation.");
        }

        return new FineTuningDecision(true,
            "Dataset and benchmark gates passed.");
    }
}

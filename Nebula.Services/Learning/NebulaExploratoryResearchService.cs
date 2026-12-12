using System.Text;
using System.Text.RegularExpressions;

using Nebula.Core.Learning;

namespace Nebula.Services.Learning;

public sealed class NebulaExploratoryResearchService(
    IWebSearchOrchestrator search,
    IPageFetcher fetcher,
    IContentExtractor extractor,
    TimeProvider? timeProvider = null) : IExploratoryResearchService
{
    private const int MaxContentExcerpt = 1200;

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex Token = new(@"[\p{L}\p{N}]{3,}", RegexOptions.Compiled);

    private static readonly string[] PrimaryHostMarkers =
    [
        "learn.microsoft.com",
        "docs.microsoft.com",
        "developer.mozilla.org",
        "w3.org",
        "rfc-editor.org",
        "docs.python.org",
        "kubernetes.io",
        "postgresql.org",
        "github.com"
    ];

    private TimeProvider Clock => timeProvider ?? TimeProvider.System;

    public async Task<ExploratoryResearchResult> ExploreAsync(
        ExploratoryResearchRequest request,
        CancellationToken cancellationToken = default)
    {
        var warnings = new List<string>();
        var cycles = new List<ExploratoryResearchCycle>();
        var claims = new List<NebulaEpistemicClaim>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var question = (request.Question ?? string.Empty).Trim();
        if (question.Length < 3)
        {
            return new ExploratoryResearchResult(
                false,
                "A pergunta precisa ter pelo menos 3 caracteres.",
                cycles,
                claims,
                warnings,
                "invalid_question");
        }

        var maxCycles = Math.Clamp(request.MaxCycles, 1, 4);
        var maxSources = Math.Clamp(request.MaxSourcesPerCycle, 1, 10);
        var stopReason = "max_cycles";
        for (var cycleNumber = 1; cycleNumber <= maxCycles; cycleNumber++)
        {
            var query = BuildQuery(question, request.Domain, cycleNumber,
                request.PreferRecentSources);
            IReadOnlyList<SearchResult> results;
            try
            {
                results = await search.SearchAsync(query, maxSources, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                warnings.Add($"Pesquisa falhou no ciclo {cycleNumber}: {ex.Message}");
                results = [];
            }

            var newResults = results
                .Where(result => !string.IsNullOrWhiteSpace(result.Url))
                .Where(result => seenUrls.Add(result.Url))
                .Take(maxSources)
                .ToList();
            if (newResults.Count == 0)
            {
                stopReason = cycleNumber == 1 ? "no_sources" : "no_new_sources";
                break;
            }

            var sources = new List<ExploratoryResearchSource>();
            var cycleClaims = new List<NebulaEpistemicClaim>();
            foreach (var result in newResults)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var source = await ReadSourceAsync(result, request, warnings, cancellationToken);
                if (source is null)
                {
                    continue;
                }

                sources.Add(source);
                var claim = ToObservation(source);
                cycleClaims.Add(claim);
                claims.Add(claim);
            }

            cycles.Add(new ExploratoryResearchCycle(
                cycleNumber,
                query,
                sources,
                cycleClaims,
                sources.Count == 0 ? "no_readable_sources" : null));
            if (sources.Count == 0)
            {
                stopReason = "no_readable_sources";
                break;
            }

            if (IdentifiesAnswer(question, sources))
            {
                stopReason = "answer_found";
                break;
            }
        }

        var synthesized = SynthesizeClaims(question, cycles, claims);
        claims.AddRange(synthesized);
        var summary = BuildSummary(question, claims, cycles, stopReason);
        return new ExploratoryResearchResult(
            cycles.Count > 0,
            summary,
            cycles,
            claims,
            warnings,
            stopReason);
    }

    private async Task<ExploratoryResearchSource?> ReadSourceAsync(
        SearchResult result,
        ExploratoryResearchRequest request,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        try
        {
            var page = await fetcher.FetchAsync(result.Url, cancellationToken);
            var extracted = extractor.Extract(page);
            var excerpt = Clip(Whitespace.Replace(
                extracted.Content ?? result.Snippet ?? string.Empty, " "));
            if (excerpt.Length == 0)
            {
                warnings.Add($"Fonte sem texto extraivel: {result.Url}");
                return null;
            }

            var uri = new Uri(result.Url);
            var score = ScoreSource(result, uri);
            return new ExploratoryResearchSource(
                string.IsNullOrWhiteSpace(extracted.Title) ? result.Title : extracted.Title,
                result.Url,
                uri.Host,
                page.RetrievedAt,
                score,
                IsPrimaryHost(uri.Host),
                excerpt);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            warnings.Add($"Falha ao ler {result.Url}: {ex.Message}");
            return null;
        }
    }

    private NebulaEpistemicClaim ToObservation(ExploratoryResearchSource source) =>
        new(
            Guid.NewGuid(),
            NebulaClaimKind.Observation,
            Clip($"{source.Title}: {source.Excerpt}", 600),
            Math.Clamp(source.SourceScore * 0.8, 0.05, 0.9),
            source.Url,
            source.Title,
            source.RetrievedAt,
            Clip(source.Excerpt, 240),
            $"exploratory:{source.Publisher}",
            source.RetrievedAt);

    private IReadOnlyList<NebulaEpistemicClaim> SynthesizeClaims(
        string question,
        IReadOnlyList<ExploratoryResearchCycle> cycles,
        IReadOnlyList<NebulaEpistemicClaim> observations)
    {
        var synthesized = new List<NebulaEpistemicClaim>();
        if (observations.Count < 2)
        {
            return synthesized;
        }

        var grouped = observations
            .Where(claim => !string.IsNullOrWhiteSpace(claim.Statement))
            .Select(claim => new
            {
                Claim = claim,
                Tokens = SharedTokens(question, claim.Statement)
            })
            .Where(value => value.Tokens.Count >= 2)
            .GroupBy(value => string.Join("|", value.Tokens.OrderBy(token => token)));
        foreach (var group in grouped)
        {
            var members = group.Select(value => value.Claim).ToList();
            var shared = group.First().Tokens;
            if (members.Count < 2)
            {
                continue;
            }

            var primaryCount = members.Count(claim =>
                cycles.SelectMany(cycle => cycle.Sources)
                    .Any(source => source.Url == claim.SourceUrl && source.IsPrimarySource) ||
                IsPrimaryUrl(claim.SourceUrl));
            var confidence = Math.Clamp(0.45 + 0.1 * members.Count + 0.05 * primaryCount, 0, 0.9);
            var kind = primaryCount >= 2
                ? NebulaClaimKind.ConfirmedFact
                : NebulaClaimKind.Inference;
            synthesized.Add(new NebulaEpistemicClaim(
                Guid.NewGuid(),
                kind,
                Clip($"Temas recorrentes ({string.Join(", ", shared)}): " +
                     string.Join(" | ", members.Select(member => member.Statement)), 900),
                confidence,
                members.First().SourceUrl,
                members.First().SourceTitle,
                members.Max(member => member.RetrievedAt),
                null,
                $"synthesized:{members.Count}-sources",
                Clock.GetUtcNow()));
        }

        return synthesized;
    }

    private static HashSet<string> SharedTokens(string question, string statement)
    {
        var questionTokens = Token.Matches((question ?? string.Empty).ToLowerInvariant())
            .Select(match => match.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Token.Matches((statement ?? string.Empty).ToLowerInvariant())
            .Select(match => match.Value)
            .Where(questionTokens.Contains)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static bool IdentifiesAnswer(
        string question,
        IReadOnlyList<ExploratoryResearchSource> sources)
    {
        if (sources.Count < 2)
        {
            return false;
        }

        var tokens = Token.Matches(question.ToLowerInvariant())
            .Select(match => match.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (tokens.Count == 0)
        {
            return false;
        }

        return sources.Count(source =>
            tokens.Any(token => source.Excerpt.Contains(token, StringComparison.OrdinalIgnoreCase))) >= 2;
    }

    private static double ScoreSource(SearchResult result, Uri uri)
    {
        var score = Math.Clamp(result.SearchScore <= 1 ? result.SearchScore : 0.5, 0.1, 0.95);
        if (IsPrimaryHost(uri.Host))
        {
            score += 0.2;
        }

        if (uri.Scheme == Uri.UriSchemeHttps)
        {
            score += 0.05;
        }

        return Math.Clamp(score, 0, 1);
    }

    private static bool IsPrimaryHost(string host) =>
        PrimaryHostMarkers.Any(marker =>
            host.Equals(marker, StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith("." + marker, StringComparison.OrdinalIgnoreCase));

    private static bool IsPrimaryUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && IsPrimaryHost(uri.Host);

    private static string BuildQuery(
        string question,
        KnowledgeDomain domain,
        int cycle,
        bool preferRecent)
    {
        var builder = new StringBuilder(question);
        if (cycle > 1)
        {
            builder.Append(cycle == 2 ? " documentation" : " official reference");
        }

        if (domain != KnowledgeDomain.General)
        {
            builder.Append(domain switch
            {
                KnowledgeDomain.DotNet => " .NET",
                KnowledgeDomain.Python => " Python",
                KnowledgeDomain.PowerShell => " PowerShell",
                KnowledgeDomain.LinuxCommands => " Linux",
                KnowledgeDomain.WindowsCommands => " Windows",
                _ => string.Empty
            });
        }

        if (preferRecent)
        {
            builder.Append(' ').Append(DateTimeOffset.UtcNow.Year);
        }

        return builder.ToString().Trim();
    }

    private static string BuildSummary(
        string question,
        IReadOnlyList<NebulaEpistemicClaim> claims,
        IReadOnlyList<ExploratoryResearchCycle> cycles,
        string stopReason)
    {
        var observations = claims.Count(claim => claim.Kind == NebulaClaimKind.Observation);
        var inferences = claims.Count(claim => claim.Kind == NebulaClaimKind.Inference);
        var confirmed = claims.Count(claim => claim.Kind == NebulaClaimKind.ConfirmedFact);
        return $"Pesquisa exploratoria sobre '{Clip(question, 160)}' em {cycles.Count} ciclo(s): " +
               $"{observations} observacao(oes), {inferences} inferencia(s), " +
               $"{confirmed} fato(s) confirmado(s). Parada: {stopReason}.";
    }

    private static string Clip(string text, int limit = MaxContentExcerpt)
    {
        var value = (text ?? string.Empty).Trim();
        return value.Length <= limit ? value : value[..limit] + "...";
    }
}

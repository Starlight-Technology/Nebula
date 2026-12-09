using Nebula.Core.Learning;

namespace Nebula.Services.Learning;

public sealed class InMemoryNebulaOpenQuestionStore : INebulaOpenQuestionStore
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<Guid, NebulaOpenQuestion> questions = [];

    public async Task<NebulaOpenQuestion?> GetAsync(
        string userId,
        Guid questionId,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return questions.TryGetValue(questionId, out var question)
                && string.Equals(question.UserId, userId, StringComparison.Ordinal)
                    ? question
                    : null;
        }
        finally { gate.Release(); }
    }

    public async Task<IReadOnlyList<NebulaOpenQuestion>> GetRecentAsync(
        string userId,
        string? workspace = null,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var normalizedWorkspace = workspace?.Trim();
            return questions.Values
                .Where(question => string.Equals(
                    question.UserId,
                    userId,
                    StringComparison.Ordinal))
                .Where(question => string.IsNullOrEmpty(normalizedWorkspace)
                    || string.Equals(
                        question.Workspace,
                        normalizedWorkspace,
                        StringComparison.Ordinal))
                .OrderByDescending(question => question.Priority)
                .ThenByDescending(question => question.UpdatedAt)
                .Take(Math.Clamp(limit, 1, 500))
                .ToList();
        }
        finally { gate.Release(); }
    }

    public async Task<NebulaOpenQuestion> CreateIfAbsentAsync(
        NebulaOpenQuestion question,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(question);
        if (!question.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(question));
        }

        await gate.WaitAsync(cancellationToken);
        try
        {
            var existing = questions.Values.FirstOrDefault(candidate =>
                string.Equals(candidate.UserId, question.UserId, StringComparison.Ordinal)
                && string.Equals(
                    candidate.QuestionHash,
                    question.QuestionHash,
                    StringComparison.Ordinal));
            if (existing is not null)
            {
                return existing;
            }

            var stored = question.Version == Guid.Empty
                ? question with { Version = Guid.NewGuid() }
                : question;
            questions.Add(stored.Id, stored);
            return stored;
        }
        finally { gate.Release(); }
    }

    public async Task<NebulaOpenQuestion?> UpdateAsync(
        NebulaOpenQuestion question,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(question);
        if (!question.IsValid(out var error))
        {
            throw new ArgumentException(error, nameof(question));
        }

        await gate.WaitAsync(cancellationToken);
        try
        {
            if (!questions.TryGetValue(question.Id, out var existing)
                || !string.Equals(existing.UserId, question.UserId, StringComparison.Ordinal))
            {
                return null;
            }

            if (question.Version != Guid.Empty
                && existing.Version != Guid.Empty
                && question.Version != existing.Version)
            {
                throw new InvalidOperationException(
                    "The open question was modified by another operation. Reload and try again.");
            }

            var updated = question with { Version = Guid.NewGuid() };
            questions[updated.Id] = updated;
            return updated;
        }
        finally { gate.Release(); }
    }

    public async Task<bool> DeleteAsync(
        string userId,
        Guid questionId,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (!questions.TryGetValue(questionId, out var question)
                || !string.Equals(question.UserId, userId, StringComparison.Ordinal))
            {
                return false;
            }

            return questions.Remove(questionId);
        }
        finally { gate.Release(); }
    }

    public async Task<int> DeleteAllAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var ids = questions.Values
                .Where(question => string.Equals(
                    question.UserId,
                    userId,
                    StringComparison.Ordinal))
                .Select(question => question.Id)
                .ToList();
            foreach (var id in ids)
            {
                questions.Remove(id);
            }

            return ids.Count;
        }
        finally { gate.Release(); }
    }
}

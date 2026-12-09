namespace Nebula.Core.Learning;

public interface INebulaOpenQuestionStore
{
    Task<NebulaOpenQuestion?> GetAsync(
        string userId,
        Guid questionId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NebulaOpenQuestion>> GetRecentAsync(
        string userId,
        string? workspace = null,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<NebulaOpenQuestion> CreateIfAbsentAsync(
        NebulaOpenQuestion question,
        CancellationToken cancellationToken = default);

    Task<NebulaOpenQuestion?> UpdateAsync(
        NebulaOpenQuestion question,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(
        string userId,
        Guid questionId,
        CancellationToken cancellationToken = default);

    Task<int> DeleteAllAsync(
        string userId,
        CancellationToken cancellationToken = default);
}

using Nebula.Core.Identity;
using Nebula.Core.Learning;
using Nebula.Core.Memory;

namespace Nebula.Agent.Application;

public sealed class NebulaFeedbackService(
    INebulaFeedbackStore store,
    IUserMemoryService? userMemory = null,
    NebulaSemanticMemoryService? semanticMemory = null,
    NebulaProceduralMemoryService? proceduralMemory = null) : INebulaFeedbackService
{
    public async Task<NebulaFeedbackResult> RecordAsync(
        string userId,
        NebulaFeedbackTargetKind targetKind,
        Guid targetId,
        NebulaFeedbackAction action,
        string? comment = null,
        string? correction = null,
        CancellationToken cancellationToken = default)
    {
        var entry = new NebulaFeedbackEntry(
            Guid.NewGuid(),
            (userId ?? string.Empty).Trim(),
            targetKind,
            targetId,
            action,
            string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(),
            string.IsNullOrWhiteSpace(correction) ? null : correction.Trim(),
            DateTimeOffset.UtcNow);
        if (!entry.IsValid(out var error))
        {
            return new NebulaFeedbackResult(false, error, null);
        }

        var effect = await ApplyEffectAsync(entry, cancellationToken);
        entry = entry with { AppliedEffect = effect };
        await store.AddAsync(entry, cancellationToken);
        return new NebulaFeedbackResult(true,
            $"Feedback registrado ({action}) com efeito: {effect}.", entry);
    }

    public Task<IReadOnlyList<NebulaFeedbackEntry>> GetRecentAsync(
        string userId,
        int limit = 100,
        CancellationToken cancellationToken = default) =>
        store.GetRecentAsync((userId ?? string.Empty).Trim(), limit, cancellationToken);

    private async Task<string> ApplyEffectAsync(
        NebulaFeedbackEntry entry,
        CancellationToken cancellationToken)
    {
        var effects = new List<string>();
        if (entry.Action is NebulaFeedbackAction.MarkUseful
            or NebulaFeedbackAction.MarkNotUseful
            or NebulaFeedbackAction.Correct)
        {
            effects.Add(await ApplyPreferenceAsync(entry, cancellationToken));
        }

        effects.Add(entry.TargetKind switch
        {
            NebulaFeedbackTargetKind.SemanticMemory =>
                await ApplySemanticAsync(entry, cancellationToken),
            NebulaFeedbackTargetKind.ProceduralMemory =>
                await ApplyProceduralAsync(entry, cancellationToken),
            NebulaFeedbackTargetKind.KnowledgeItem =>
                "registrado para revisao do conhecimento; nenhum item foi alterado automaticamente.",
            _ => "registrado para auditoria e ajuste futuro de estilo."
        });
        return string.Join(" ", effects);
    }

    private async Task<string> ApplySemanticAsync(
        NebulaFeedbackEntry entry,
        CancellationToken cancellationToken)
    {
        if (semanticMemory is null)
        {
            return "registrado; servico de memoria semantica indisponivel.";
        }

        var result = entry.Action switch
        {
            NebulaFeedbackAction.Approve =>
                await semanticMemory.ConfirmAsync(entry.UserId, entry.TargetId, cancellationToken),
            NebulaFeedbackAction.Reject =>
                await semanticMemory.RejectAsync(entry.UserId, entry.TargetId, cancellationToken),
            _ => null
        };
        return result is null
            ? "registrado para revisao da memoria semantica."
            : $"memoria semantica atualizada para {result.Status}.";
    }

    private async Task<string> ApplyProceduralAsync(
        NebulaFeedbackEntry entry,
        CancellationToken cancellationToken)
    {
        if (proceduralMemory is null)
        {
            return "registrado; servico de memoria procedimental indisponivel.";
        }

        var result = entry.Action switch
        {
            NebulaFeedbackAction.Approve =>
                await proceduralMemory.ConfirmAsync(entry.UserId, entry.TargetId, cancellationToken),
            NebulaFeedbackAction.Reject =>
                await proceduralMemory.RejectAsync(entry.UserId, entry.TargetId, cancellationToken),
            _ => null
        };
        return result is null
            ? "registrado para revisao da memoria procedimental."
            : $"playbook atualizado para {result.Status}.";
    }

    private async Task<string> ApplyPreferenceAsync(
        NebulaFeedbackEntry entry,
        CancellationToken cancellationToken)
    {
        if (userMemory is null)
        {
            return "registrado sem preferencia persistida.";
        }

        var value = entry.Action switch
        {
            NebulaFeedbackAction.MarkUseful => "util",
            NebulaFeedbackAction.MarkNotUseful => "nao util",
            NebulaFeedbackAction.Correct => $"corrigido: {entry.Correction}",
            _ => entry.Action.ToString()
        };
        await userMemory.SetPreferenceAsync(
            entry.UserId,
            UserMemoryKind.Feedback,
            $"{entry.TargetKind}:{entry.TargetId:N}",
            value,
            cancellationToken);
        return "preferencia de feedback persistida.";
    }
}

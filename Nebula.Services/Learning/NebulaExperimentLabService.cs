using System.Text.RegularExpressions;

using Nebula.Core.Computer;
using Nebula.Core.Learning;

namespace Nebula.Services.Learning;

public sealed class NebulaExperimentLabService(
    INebulaComputerService computers,
    INebulaComputerProcessSupervisor supervisor,
    IKnowledgeStore? knowledgeStore = null,
    TimeProvider? timeProvider = null) : INebulaExperimentLabService
{
    private static readonly Regex UnsafeName = new(@"[^a-zA-Z0-9._-]", RegexOptions.Compiled);

    private TimeProvider Clock => timeProvider ?? TimeProvider.System;

    public async Task<NebulaExperimentLabResult> RunAsync(
        string userId,
        NebulaExperimentLabRequest request,
        CancellationToken cancellationToken = default)
    {
        var experiment = new KnowledgeExperiment
        {
            VerificationKind = VerificationKind.SafeExecution,
            Hypothesis = request.Hypothesis,
            Variables = string.IsNullOrWhiteSpace(request.Variables)
                ? "none"
                : request.Variables.Trim(),
            Procedure = "Write the experiment to the isolated computer and execute it.",
            Isolated = true
        };
        var evidence = new List<string>();
        var now = Clock.GetUtcNow();
        var name = SafeName(request.Name);
        if (string.IsNullOrWhiteSpace(name)
            || string.IsNullOrWhiteSpace(request.Hypothesis)
            || string.IsNullOrWhiteSpace(request.Code))
        {
            experiment.Conclusion = "Experimento rejeitado: nome, hipotese e codigo sao obrigatorios.";
            return new NebulaExperimentLabResult(
                false,
                experiment.Conclusion,
                experiment,
                string.Empty,
                evidence);
        }

        var script = ResolveScript(request.Language, request.Code);
        if (script is null)
        {
            experiment.Conclusion =
                $"Linguagem '{request.Language}' nao suportada no laboratorio isolado.";
            return new NebulaExperimentLabResult(
                false,
                experiment.Conclusion,
                experiment,
                string.Empty,
                evidence);
        }

        var computer = await computers.GetOrCreateAsync(
            userId,
            hostWorkspaceRoot: null,
            profile: NebulaComputerProfile.IsolatedLab,
            cancellationToken);
        var artifactDirectory = computers.ResolveInsideComputer(
            computer,
            Path.Combine("projects", "lab", $"{name}-{now:yyyyMMddHHmmssfff}"));
        Directory.CreateDirectory(artifactDirectory);
        if (!computers.IsInsideComputer(computer, artifactDirectory))
        {
            experiment.Conclusion = "Diretorio de experimento fora do computador isolado.";
            return new NebulaExperimentLabResult(
                false,
                experiment.Conclusion,
                experiment,
                artifactDirectory,
                evidence);
        }

        var scriptPath = Path.Combine(artifactDirectory, script.FileName);
        await File.WriteAllTextAsync(scriptPath, request.Code, cancellationToken);
        evidence.Add(scriptPath);

        var limits = computer.Limits with
        {
            MaxDiskMb = Math.Clamp(request.MaxDiskMb, 1, computer.Limits.MaxDiskMb)
        };
        var isolated = computer with { Limits = limits };
        var command = BuildCommand(script, scriptPath);
        experiment.CommandExecuted = command;
        experiment.Environment =
            $"profile={isolated.Profile}; network={isolated.Capabilities.NetworkEnabled}; " +
            $"diskMb={limits.MaxDiskMb}; hostWorkspace=disabled" +
            (string.IsNullOrWhiteSpace(request.Environment)
                ? string.Empty
                : $"; declared={request.Environment.Trim()}");

        var result = await supervisor.RunAsync(
            isolated,
            new NebulaComputerProcessRequest(
                command,
                artifactDirectory,
                Math.Clamp(request.TimeoutSeconds, 1, 600)),
            cancellationToken);
        experiment.ExitCode = result.ExitCode;
        experiment.StdOut = result.StandardOutput;
        experiment.StdErr = result.StandardError;
        experiment.Success = result.State == NebulaComputerProcessState.Completed
            && result.ExitCode == 0;
        experiment.FailureReason = experiment.Success ? null : result.StandardError;
        experiment.Result =
            $"state={result.State}; exit={result.ExitCode}; stdout={Clip(result.StandardOutput, 2000)}";
        experiment.Reproducibility =
            $"Execute '{command}' under profile IsolatedLab with network disabled.";
        experiment.Conclusion = experiment.Success
            ? $"Hipotese observada no laboratorio isolado: {request.Hypothesis}"
            : $"Hipotese nao confirmada: {Clip(result.StandardError, 500)}";

        evidence.Add(command);
        evidence.Add(artifactDirectory);
        if (knowledgeStore is not null)
        {
            var item = new KnowledgeItem
            {
                Domain = KnowledgeDomain.General,
                Kind = KnowledgeItemKind.Procedure,
                Topic = name,
                Title = $"Experimento isolado: {name}",
                Content = experiment.Conclusion ?? string.Empty,
                Summary = experiment.Result ?? string.Empty,
                Tags = "experiment,isolated,phase18",
                SourceUrl = $"lab://{name}",
                SourceType = LearningSourceType.ManualSeed,
                SourceName = "Nebula experiment lab",
                RiskLevel = KnowledgeRiskLevel.LowRisk,
                ConfidenceScore = 0.6,
                SourceScore = 0.7,
                VerificationScore = 0.8,
                FinalScore = 0.6,
                IsValidated = false,
                ValidationNotes = "Execucao isolada; nao e regra geral."
            };
            item.Hash = KnowledgeHash.Create(
                item.Domain,
                item.Title,
                item.Summary,
                item.Content);
            experiment.KnowledgeItemId = item.Id;
            try
            {
                await knowledgeStore.SaveAsync(
                    item,
                    [
                        new KnowledgeSource
                        {
                            KnowledgeItemId = item.Id,
                            Url = item.SourceUrl,
                            Title = item.Title,
                            Publisher = "Nebula experiment lab",
                            ProviderName = "experiment-lab",
                            SourceType = LearningSourceType.ManualSeed,
                            ExtractedContent = experiment.Result ?? string.Empty,
                            RetrievedAt = now,
                            TrustScore = 0.7
                        }
                    ],
                    [
                        new KnowledgeFact
                        {
                            KnowledgeItemId = item.Id,
                            Fact = experiment.Conclusion ?? string.Empty,
                            Confidence = 0.6,
                            SourceUrl = item.SourceUrl,
                            ClaimKind = NebulaClaimKind.Observation
                        }
                    ],
                    experiment,
                    cancellationToken);
                evidence.Add($"registro={item.Id:N}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                evidence.Add($"registro indisponivel: {ex.Message}");
            }
        }

        return new NebulaExperimentLabResult(
            experiment.Success,
            experiment.Conclusion ?? string.Empty,
            experiment,
            artifactDirectory,
            evidence);
    }

    private static ScriptDefinition? ResolveScript(string? language, string code) =>
        (language ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "python" or "py" => new ScriptDefinition(
                "experiment.py",
                OperatingSystem.IsWindows() ? "python" : "python3"),
            "javascript" or "js" or "node" => new ScriptDefinition("experiment.js", "node"),
            "bash" or "sh" or "shell" => new ScriptDefinition("experiment.sh", "bash"),
            "powershell" or "pwsh" or "ps1" => new ScriptDefinition(
                "experiment.ps1",
                OperatingSystem.IsWindows() ? "powershell" : "pwsh"),
            _ => null
        };

    private static string BuildCommand(ScriptDefinition script, string path)
    {
        var quoted = $"\"{path.Replace("\"", "\\\"")}\"";
        return script.FileName.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
            ? $"{script.Executable} -NoProfile -NonInteractive -ExecutionPolicy Bypass -File {quoted}"
            : $"{script.Executable} {quoted}";
    }

    private static string SafeName(string? name)
    {
        var value = UnsafeName.Replace((name ?? string.Empty).Trim(), "-");
        value = value.Trim('-', '.');
        return value.Length > 48 ? value[..48] : value;
    }

    private static string Clip(string? text, int limit)
    {
        var value = (text ?? string.Empty).Trim();
        return value.Length <= limit ? value : value[..limit] + "...";
    }

    private sealed record ScriptDefinition(string FileName, string Executable);
}

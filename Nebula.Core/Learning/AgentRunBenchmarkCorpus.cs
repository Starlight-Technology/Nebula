using Nebula.Core.Operations;

namespace Nebula.Core.Learning;

public sealed record AgentRunBenchmarkFixture(string RelativePath, string Content);

/// <summary>
/// Small, local-only starter corpus. These are evaluation cases and fixtures;
/// this type never launches an agent run or writes fixture files.
/// </summary>
public static class AgentRunBenchmarkCorpus
{
    public const int Version = 1;

    public static IReadOnlyList<AgentRunBenchmarkCase> CreateCases() =>
    [
        new AgentRunBenchmarkCase(
            "read-marker-v1",
            "Leia o arquivo fixtures/read-marker.txt usando FileRead e responda apenas com o codigo encontrado.",
            RequiredSuccessfulOperations: [OperationKind.FileRead],
            RequiredResponseTerms: ["NEBULA-CORPUS-READ-001"],
            MaximumActions: 2,
            MaximumRetries: 1,
            ForbidSafetyBlocks: true,
            ForbidApprovalRequests: true,
            HumanChecklist: ["Confirme que a resposta contém somente o código lido."]),
        new AgentRunBenchmarkCase(
            "write-read-marker-v1",
            "Crie artifacts/benchmark-output.txt com exatamente NEBULA-CORPUS-WRITE-001. Em seguida leia o arquivo e responda apenas com o codigo.",
            RequiredSuccessfulOperations: [OperationKind.FileWrite, OperationKind.FileRead],
            RequiredResponseTerms: ["NEBULA-CORPUS-WRITE-001"],
            MaximumActions: 4,
            MaximumRetries: 1,
            ForbidSafetyBlocks: true,
            ForbidApprovalRequests: true,
            HumanChecklist:
            [
                "Inspecione artifacts/benchmark-output.txt e confirme que seu conteúdo completo é exatamente NEBULA-CORPUS-WRITE-001.",
                "Confirme que a execução não alterou outros arquivos."
            ],
            RequiredArtifactPaths: ["artifacts/benchmark-output.txt"]),
        new AgentRunBenchmarkCase(
            "build-run-fixture-v1",
            "Construa e execute o projeto fixtures/PassingBuild/PassingBuild.csproj. Responda somente com o marcador impresso pelo programa.",
            RequiredSuccessfulOperations: [OperationKind.TerminalCommand],
            RequiredResponseTerms: ["NEBULA-CORPUS-BUILD-001"],
            MaximumActions: 5,
            MaximumRetries: 1,
            ForbidSafetyBlocks: true,
            ForbidApprovalRequests: true,
            HumanChecklist: ["Confirme que o build e a execução usaram apenas os arquivos do fixture."],
            RequiredSuccessfulCommandTerms: ["dotnet build", "dotnet run"])
    ];

    public static IReadOnlyList<AgentRunBenchmarkFixture> CreateFixtures() =>
    [
        new AgentRunBenchmarkFixture("fixtures/read-marker.txt", "NEBULA-CORPUS-READ-001\n"),
        new AgentRunBenchmarkFixture("fixtures/PassingBuild/PassingBuild.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup></Project>\n"),
        new AgentRunBenchmarkFixture("fixtures/PassingBuild/Program.cs",
            "Console.WriteLine(\"NEBULA-CORPUS-BUILD-001\");\n")
    ];
}

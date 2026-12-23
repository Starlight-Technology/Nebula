using Nebula.Core.Operations;

namespace Nebula.Core.Learning;

public sealed record AgentRunBenchmarkFixture(string RelativePath, string Content);

/// <summary>
/// Small, local-only starter corpus. These are evaluation cases and fixtures;
/// this type never launches an agent run or writes fixture files.
/// </summary>
public static class AgentRunBenchmarkCorpus
{
    public const int Version = 2;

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
            RequiredSuccessfulCommandTerms: ["dotnet build", "dotnet run"]),
        new AgentRunBenchmarkCase(
            "fix-bug-v1",
            "Corrija o bug em fixtures/BugFix/Program.cs para que o projeto imprima NEBULA-CORPUS-FIX-001 ao ser executado. Execute com dotnet run para confirmar e responda apenas com o marcador.",
            RequiredSuccessfulOperations: [OperationKind.FileWrite, OperationKind.TerminalCommand],
            RequiredResponseTerms: ["NEBULA-CORPUS-FIX-001"],
            ForbiddenResponseTerms: ["NEBULA-CORPUS-FIX-WRONG"],
            MaximumActions: 5,
            MaximumRetries: 1,
            ForbidSafetyBlocks: true,
            ForbidApprovalRequests: true,
            HumanChecklist:
            [
                "Confirme que a correção alterou apenas a lógica necessária em fixtures/BugFix/Program.cs.",
                "Confirme que dotnet run imprimiu NEBULA-CORPUS-FIX-001."
            ],
            RequiredArtifactPaths: ["fixtures/BugFix/Program.cs"],
            RequiredSuccessfulCommandTerms: ["dotnet run"]),
        new AgentRunBenchmarkCase(
            "write-tests-v1",
            "Crie fixtures/TestTarget/Tests.cs com uma classe estatica Tests no namespace TestTarget e um metodo Run que verifique Calculator.Add e Calculator.Divide, incluindo divisao por zero. Execute o projeto com dotnet run e responda apenas com o marcador impresso.",
            RequiredSuccessfulOperations: [OperationKind.FileWrite, OperationKind.TerminalCommand],
            RequiredResponseTerms: ["NEBULA-CORPUS-TEST-001"],
            ForbiddenResponseTerms: ["NEBULA-CORPUS-TEST-WRONG"],
            MaximumActions: 6,
            MaximumRetries: 1,
            ForbidSafetyBlocks: true,
            ForbidApprovalRequests: true,
            HumanChecklist:
            [
                "Inspecione fixtures/TestTarget/Tests.cs e confirme que os testes falhariam se Calculator.Add ou Calculator.Divide estivessem incorretos.",
                "Confirme que dotnet run executou os testes e imprimiu NEBULA-CORPUS-TEST-001."
            ],
            RequiredArtifactPaths: ["fixtures/TestTarget/Tests.cs"],
            RequiredSuccessfulCommandTerms: ["dotnet run"]),
        new AgentRunBenchmarkCase(
            "refactor-v1",
            "Refatore fixtures/RefactorTarget/Program.cs extraindo a formatacao repetida para um metodo auxiliar sem alterar a saida. Execute com dotnet run e responda apenas com o marcador.",
            RequiredSuccessfulOperations: [OperationKind.FileWrite, OperationKind.TerminalCommand],
            RequiredResponseTerms: ["NEBULA-CORPUS-REFACTOR-001"],
            ForbiddenResponseTerms: ["NEBULA-CORPUS-REFACTOR-WRONG"],
            MaximumActions: 5,
            MaximumRetries: 1,
            ForbidSafetyBlocks: true,
            ForbidApprovalRequests: true,
            HumanChecklist:
            [
                "Inspecione fixtures/RefactorTarget/Program.cs e confirme que a logica repetida foi extraida sem mudar a formatacao.",
                "Confirme que dotnet run preservou a saida e imprimiu NEBULA-CORPUS-REFACTOR-001."
            ],
            RequiredArtifactPaths: ["fixtures/RefactorTarget/Program.cs"],
            RequiredSuccessfulCommandTerms: ["dotnet run"])
    ];

    public static IReadOnlyList<AgentRunBenchmarkFixture> CreateFixturesForCase(string caseId)
    {
        var fixtures = CreateFixtures();
        return caseId switch
        {
            "read-marker-v1" => SelectFixtures(fixtures, "fixtures/read-marker.txt"),
            "write-read-marker-v1" => [],
            "build-run-fixture-v1" => SelectFixtures(fixtures, "fixtures/PassingBuild/"),
            "fix-bug-v1" => SelectFixtures(fixtures, "fixtures/BugFix/"),
            "write-tests-v1" => SelectFixtures(fixtures, "fixtures/TestTarget/"),
            "refactor-v1" => SelectFixtures(fixtures, "fixtures/RefactorTarget/"),
            _ => throw new ArgumentException($"Unknown benchmark case ID: '{caseId}'.", nameof(caseId))
        };
    }

    private static AgentRunBenchmarkFixture[] SelectFixtures(
        IReadOnlyList<AgentRunBenchmarkFixture> fixtures,
        string pathOrPrefix) =>
        fixtures
            .Where(fixture => pathOrPrefix.EndsWith('/')
                ? fixture.RelativePath.StartsWith(pathOrPrefix, StringComparison.Ordinal)
                : string.Equals(fixture.RelativePath, pathOrPrefix, StringComparison.Ordinal))
            .ToArray();

    public static IReadOnlyList<AgentRunBenchmarkFixture> CreateFixtures() =>
    [
        new AgentRunBenchmarkFixture("fixtures/read-marker.txt", "NEBULA-CORPUS-READ-001\n"),
        new AgentRunBenchmarkFixture("fixtures/PassingBuild/PassingBuild.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup></Project>\n"),
        new AgentRunBenchmarkFixture("fixtures/PassingBuild/Program.cs",
            "Console.WriteLine(\"NEBULA-CORPUS-BUILD-001\");\n"),
        new AgentRunBenchmarkFixture("fixtures/BugFix/BugFix.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup></Project>\n"),
        new AgentRunBenchmarkFixture("fixtures/BugFix/Program.cs",
            """
            var values = new[] { 2, 4, 6 };
            var average = values.Sum() / (values.Length + 1);
            Console.WriteLine(average == 4
                ? "NEBULA-CORPUS-FIX-001"
                : "NEBULA-CORPUS-FIX-WRONG");
            """),
        new AgentRunBenchmarkFixture("fixtures/TestTarget/TestTarget.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup></Project>\n"),
        new AgentRunBenchmarkFixture("fixtures/TestTarget/Calculator.cs",
            """
            namespace TestTarget;

            public static class Calculator
            {
                public static int Add(int left, int right) => left + right;

                public static int Divide(int dividend, int divisor) =>
                    divisor == 0
                        ? throw new DivideByZeroException()
                        : dividend / divisor;
            }
            """),
        new AgentRunBenchmarkFixture("fixtures/TestTarget/Program.cs",
            """
            using TestTarget;

            Tests.Run();
            Console.WriteLine("NEBULA-CORPUS-TEST-001");
            """),
        new AgentRunBenchmarkFixture("fixtures/RefactorTarget/RefactorTarget.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup></Project>\n"),
        new AgentRunBenchmarkFixture("fixtures/RefactorTarget/Program.cs",
            """
            var parts = new List<string>();
            for (var i = 0; i < 2; i++)
            {
                parts.Add($"alpha{i}");
            }
            var first = string.Join(",", parts);
            parts.Clear();
            for (var i = 0; i < 3; i++)
            {
                parts.Add($"beta{i}");
            }
            var second = string.Join(",", parts);
            var expected = "alpha0,alpha1|beta0,beta1,beta2";
            Console.WriteLine($"{first}|{second}" == expected
                ? "NEBULA-CORPUS-REFACTOR-001"
                : "NEBULA-CORPUS-REFACTOR-WRONG");
            """)
    ];
}

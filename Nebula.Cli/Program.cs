using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Text.Json.Serialization;

using Nebula.Agent;
using Nebula.Autonomy;
using Nebula.Core.Autonomy;
using Nebula.Agent.Application;
using Nebula.Agent.Tools;
using Nebula.Agent.Application.Background;
using Nebula.Agent.Application.Events;
using Nebula.Agent.Data;
using Nebula.Agent.Infrastructure;
using Nebula.Agent.Infrastructure.Events;
using Nebula.Agent.Infrastructure.Execution;
using Nebula.Agent.Logging;
using Nebula.Core.Agent;
using Nebula.Core.Background;
using Nebula.Core.Commands;
using Nebula.Core.Interactions;
using Nebula.Core.Learning;
using Nebula.Core.MachineLearning;
using Nebula.Core.Memory;
using Nebula.Core.Operations;
using Nebula.Core.Perception;
using Nebula.Core.Configuration;
using Nebula.Core.Capabilities;
using Nebula.Core.Computer;
using Nebula.Core.Credentials;
using Nebula.Core.Integrations;
using Nebula.Core.Web;
using Nebula.Core.Execution;
using Nebula.Core.Identity;
using Nebula.Core.Projects;
using Nebula.Core.Safety;
using Nebula.Llama.Client;
using Nebula.Runner;
using Nebula.Mongo.Context;
using Nebula.Postgres.Context;
using Nebula.Services.Safety;
using Nebula.Services.Safety.Training;
using Nebula.Services.Autonomy;
using Nebula.Services.Commands;
using Nebula.Services.Capabilities;
using Nebula.Services.Computer;
using Nebula.Services.Integrations;
using Nebula.Services.Credentials;
using Nebula.Services.Learning;
using Nebula.Services.Operations;
using Nebula.Services.Projects;
using Nebula.Services.Identity;
using Nebula.Services.Perception;
using Nebula.Services.Voice;
using MongoDB.Bson;
using MongoDB.Driver;

using ILogger = Nebula.Agent.ILogger;

var configuration = new ConfigurationBuilder()
    .AddEnvironmentVariables()
    .Build();

var autonomyWorkerMode = args.Contains("--autonomy-worker", StringComparer.OrdinalIgnoreCase);

var benchmarkCases = AgentRunBenchmarkCorpus.CreateCases();
if (args.Contains("--list-agent-benchmarks", StringComparer.OrdinalIgnoreCase))
{
    Console.WriteLine(JsonSerializer.Serialize(benchmarkCases, new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    }));
    return;
}

var benchmarkCommandIndex = Array.FindIndex(args, argument =>
    string.Equals(argument, "--evaluate-agent-benchmark", StringComparison.OrdinalIgnoreCase));
if (benchmarkCommandIndex >= 0)
{
    if (args.Length < benchmarkCommandIndex + 3)
    {
        Console.Error.WriteLine(
            "Usage: Nebula.Cli --evaluate-agent-benchmark <workspace> <case-id>=<run-id> [...]");
        Environment.ExitCode = 2;
        return;
    }

    var workspaceRoot = args[benchmarkCommandIndex + 1];
    var casesById = benchmarkCases.ToDictionary(benchmarkCase => benchmarkCase.Id, StringComparer.Ordinal);
    IReadOnlyList<AgentRunBenchmarkSelection> selections;
    try
    {
        selections = AgentRunBenchmarkSelectionParser.Parse(
            args.Skip(benchmarkCommandIndex + 2),
            benchmarkCases);
    }
    catch (ArgumentException exception)
    {
        Console.Error.WriteLine(exception.Message);
        Environment.ExitCode = 2;
        return;
    }

    var connectionString = configuration["POSTGRES_CONNECTION"]
        ?? "Host=localhost;Database=nebula;Username=postgres;Password=postgres123";
    var dbOptions = new DbContextOptionsBuilder<PostgresContext>()
        .UseNpgsql(connectionString)
        .Options;
    await using var benchmarkContext = new PostgresContext(dbOptions);
    await PostgresDatabaseInitializer.InitializeAsync(benchmarkContext);
    var benchmarkService = new AgentRunBenchmarkService(new PostgresAgentRunStore(benchmarkContext));
    var report = await benchmarkService.EvaluateAsync(
        workspaceRoot,
        selections.Select(selection => casesById[selection.CaseId]).ToArray(),
        selections);
    Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    }));
    if (report.Summary.PassedRuns != report.Summary.TotalRuns)
    {
        Environment.ExitCode = 1;
    }

    return;
}

var summarizeBenchmarksIndex = Array.FindIndex(args, argument =>
    string.Equals(argument, "--summarize-agent-benchmarks", StringComparison.OrdinalIgnoreCase));
if (summarizeBenchmarksIndex >= 0)
{
    if (args.Length != summarizeBenchmarksIndex + 2)
    {
        Console.Error.WriteLine(
            "Usage: Nebula.Cli --summarize-agent-benchmarks <workspace>");
        Environment.ExitCode = 2;
        return;
    }

    var workspaceRoot = args[summarizeBenchmarksIndex + 1];
    AgentRunBenchmarkSuiteReport suite;
    try
    {
        suite = await new AgentRunBenchmarkSuiteService().SummarizeAsync(workspaceRoot);
    }
    catch (Exception exception) when (exception is ArgumentException
        or IOException
        or InvalidDataException
        or InvalidOperationException)
    {
        Console.Error.WriteLine(exception.Message);
        Environment.ExitCode = 2;
        return;
    }

    Console.WriteLine(JsonSerializer.Serialize(suite, new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    }));
    if (suite.Metrics.TotalRuns == 0 || suite.Metrics.PassedRuns != suite.Metrics.TotalRuns)
    {
        Environment.ExitCode = 1;
    }

    return;
}

AgentRunBenchmarkExecutionCommand? benchmarkExecutionCommand = null;
var executeBenchmarkIndex = Array.FindIndex(args, argument =>
    string.Equals(argument, "--execute-agent-benchmark", StringComparison.OrdinalIgnoreCase));
if (executeBenchmarkIndex >= 0)
{
    if (args.Length < executeBenchmarkIndex + 4)
    {
        Console.Error.WriteLine(
            "Usage: Nebula.Cli --execute-agent-benchmark <results-workspace> <model> <case-id> [...]");
        Environment.ExitCode = 2;
        return;
    }

    try
    {
        benchmarkExecutionCommand = AgentRunBenchmarkExecutionParser.Parse(
            args.Skip(executeBenchmarkIndex + 1),
            benchmarkCases);
    }
    catch (ArgumentException exception)
    {
        Console.Error.WriteLine(exception.Message);
        Environment.ExitCode = 2;
        return;
    }
}

if (args.Contains("--train-command-safety", StringComparer.OrdinalIgnoreCase))
{
    var trainingDataPath = configuration["COMMAND_SAFETY_TRAINING_DATA"]
        ?? Path.Combine(Environment.CurrentDirectory, "Nebula.Services", "Safety", "Training", "command-training-data.csv");
    var pgConnection = configuration["POSTGRES_CONNECTION"]
        ?? "Host=localhost;Database=nebula;Username=postgres;Password=postgres123";
    var options = new DbContextOptionsBuilder<PostgresContext>()
        .UseNpgsql(pgConnection)
        .Options;
    await using var context = new PostgresContext(options);
    await PostgresDatabaseInitializer.InitializeAsync(context);

    var version = int.TryParse(
        configuration["COMMAND_SAFETY_MODEL_VERSION"],
        out var configuredVersion)
        ? configuredVersion
        : checked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    var result = await new CommandSafetyTrainer().TrainAndSaveAsync(
        trainingDataPath,
        version,
        new PostgresMlModelStore(context));

    var fallbackModelPath =
        configuration["Nebula:CommandSafety:FallbackModelPath"] ??
        configuration["COMMAND_SAFETY_MODEL"];
    if (!string.IsNullOrWhiteSpace(fallbackModelPath))
    {
        var fullFallbackPath = Path.GetFullPath(fallbackModelPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullFallbackPath)!);
        await File.WriteAllBytesAsync(fullFallbackPath, result.ModelData);
        Console.WriteLine(
            $"Optional command safety fallback saved to '{fullFallbackPath}'.");
    }

    Console.WriteLine(
        $"Command safety model version {result.Version} saved to PostgreSQL. " +
        $"Accuracy={result.Metrics.Accuracy:F4}; " +
        $"F1={result.Metrics.F1Score:F4}; active={result.Activated}.");
    return;
}

var hostBuilder = Host.CreateApplicationBuilder(args);
hostBuilder.Logging.ClearProviders();
hostBuilder.Logging.AddProvider(new RedactingLoggerProvider(logging => logging.AddConsole()));

var services = hostBuilder.Services;

services.AddSingleton(_ => new NebulaRuntimeSettings
{
    MainModel = configuration["LLAMA_MODEL"] ?? configuration["OLLAMA_MODEL"] ?? string.Empty,
    LearningModel = configuration["LEARNING_MODEL"] ?? configuration["LLAMA_MODEL"] ?? configuration["OLLAMA_MODEL"] ?? string.Empty,
    WebResearchProvider = configuration["WebResearch:Provider"] ?? NebulaRuntimeSettings.DefaultWebResearchProvider,
    ResponseLanguageCode = configuration["Nebula:ResponseLanguageCode"] ?? NebulaRuntimeSettings.DefaultLanguageCode,
    ResponseLanguageName = configuration["Nebula:ResponseLanguageName"] ?? NebulaRuntimeSettings.DefaultLanguageName,
    AutoApproveCommands =
        bool.TryParse(
            configuration["Nebula:AutoApproveCommands"],
            out var autoApproveCommands)
            ? autoApproveCommands
            : false,
    AutoApproveCommandsConfigured =
        bool.TryParse(
            configuration["Nebula:AutoApproveCommands"],
            out var autoApproveCommandsConfigured),
    AutoApproveCategories = ParseCategoryList(
        configuration["Nebula:AutoApproveCategories"]),
    WorkspaceRoot = configuration["Nebula:WorkspaceRoot"] ?? string.Empty,
    UserId = configuration["Nebula:UserId"] ?? string.Empty,
    AutonomyProfile =
        Enum.TryParse<AutonomyProfile>(
            configuration["Nebula:AutonomyProfile"],
            ignoreCase: true,
            out var autonomyProfile)
            ? autonomyProfile
            : AutonomyProfile.Standard,
    ProviderMode =
        Enum.TryParse<ProviderMode>(
            configuration["Nebula:ProviderMode"],
            ignoreCase: true,
            out var providerMode)
            ? providerMode
            : NebulaRuntimeSettings.GetDefaultProviderModeForProfile(
                Enum.TryParse<AutonomyProfile>(
                    configuration["Nebula:AutonomyProfile"],
                    ignoreCase: true,
                    out var profile)
                    ? profile
                    : AutonomyProfile.Standard),
    SandboxMode =
        Enum.TryParse<SandboxMode>(
            configuration["Nebula:Sandbox:Mode"],
            ignoreCase: true,
            out var sandboxMode)
            ? sandboxMode
            : SandboxMode.Disabled,
    SandboxModeFloor =
        Enum.TryParse<SandboxMode>(
            configuration["Nebula:Sandbox:Mode"],
            ignoreCase: true,
            out var sandboxModeFloor)
            ? sandboxModeFloor
            : SandboxMode.Disabled,
    SandboxRuntime =
        NebulaRuntimeSettings.ParseSandboxRuntime(
            configuration["Nebula:Sandbox:Runtime"]),
    SandboxSidecarUrl =
        configuration["Nebula:Sandbox:SidecarUrl"]?.Trim() ?? string.Empty,
    SandboxSidecarToken =
        configuration["Nebula:Sandbox:SidecarToken"]?.Trim() ?? string.Empty,
    SandboxImage = configuration["Nebula:Sandbox:Image"] ?? "mcr.microsoft.com/powershell:lts",
    SandboxMemoryLimitMb =
        long.TryParse(configuration["Nebula:Sandbox:MemoryLimitMb"], out var sandboxMemoryLimitMb)
            ? sandboxMemoryLimitMb
            : 0,
    SandboxCpuLimit =
        double.TryParse(
            configuration["Nebula:Sandbox:CpuLimit"],
            System.Globalization.CultureInfo.InvariantCulture,
            out var sandboxCpuLimit)
            ? sandboxCpuLimit
            : 0,
    SmokeTestEnabled =
        !bool.TryParse(
            configuration["Nebula:SmokeTest:Enabled"],
            out var smokeTestEnabled) ||
        smokeTestEnabled,
    SmokeTestTimeoutSeconds =
        int.TryParse(
            configuration["Nebula:SmokeTest:TimeoutSeconds"],
            out var smokeTestTimeout) && smokeTestTimeout > 0
            ? smokeTestTimeout
            : NebulaRuntimeSettings.DefaultSmokeTestTimeoutSeconds,
    ScreenshotEnabled =
        !bool.TryParse(
            configuration["Nebula:Screenshot:Enabled"],
            out var screenshotEnabled) ||
        screenshotEnabled,
    ScreenshotDiffThresholdPercent =
        double.TryParse(
            configuration["Nebula:Screenshot:DiffThresholdPercent"],
            System.Globalization.CultureInfo.InvariantCulture,
            out var screenshotDiffThreshold) && screenshotDiffThreshold >= 0
            ? screenshotDiffThreshold
            : 0.1,
    ScreenshotCaptureDelayMs =
        int.TryParse(
            configuration["Nebula:Screenshot:CaptureDelayMs"],
            out var screenshotCaptureDelay) && screenshotCaptureDelay >= 0
            ? screenshotCaptureDelay
            : 1000
});
services.AddSingleton<ILlamaClient>(_ => new LlamaClient());
services.AddSingleton<IShellExecutor, ShellExecutor>();
services.AddSingleton<ISandboxRuntimeLocator, SandboxRuntimeLocator>();
services.AddSingleton<ICommandSandbox>(provider =>
{
    var settings = provider.GetRequiredService<NebulaRuntimeSettings>();
    if (!string.IsNullOrWhiteSpace(settings.SandboxSidecarUrl))
    {
        return new SandboxSidecarCommandSandbox(
            settings,
            settings.SandboxSidecarUrl,
            settings.SandboxSidecarToken);
    }

    return new DockerCommandSandbox(
        (IResolvedCommandExecutor)provider.GetRequiredService<IShellExecutor>(),
        settings,
        provider.GetRequiredService<ISandboxRuntimeLocator>());
});
services.AddSingleton<IRuntimeCommandEnvironmentDetector, RuntimeCommandEnvironmentDetector>();
services.AddSingleton<ICommandIntentParser, CommandIntentParser>();
services.AddSingleton<ICommandResolver, CommandResolver>();
services.AddSingleton<IOperationKindDetector, OperationKindDetector>();
services.AddSingleton<IExecutionEvidenceCollector, ExecutionEvidenceCollector>();
services.AddSingleton<IFileWriteSafetyClassifier>(provider =>
    new FileWriteSafetyClassifier(
        ReferenceWorkspace.Resolve(
            provider.GetRequiredService<NebulaRuntimeSettings>().WorkspaceRoot).Root));
services.AddSingleton<IScriptContentSafetyClassifier, ScriptContentSafetyClassifier>();
services.AddSingleton<IJsonExtractor, JsonExtractor>();
services.AddSingleton<ILogger, ConsoleLogger>();
services.AddSingleton<DeterministicCommandClassifier>(provider =>
{
    var runtimeSettings = provider.GetRequiredService<NebulaRuntimeSettings>();
    return new DeterministicCommandClassifier(() =>
        ReferenceWorkspace.Resolve(runtimeSettings.WorkspaceRoot).Root);
});
services.AddScoped<MlNetCommandClassifier>(provider =>
    new MlNetCommandClassifier(
        provider.GetRequiredService<IMlModelStore>(),
        configuration["Nebula:CommandSafety:FallbackModelPath"] ??
            configuration["COMMAND_SAFETY_MODEL"],
        provider.GetRequiredService<ILogger>().Log));
services.AddScoped<ICommandClassifier>(provider =>
    new CompositeCommandClassifier(
        provider.GetRequiredService<DeterministicCommandClassifier>(),
        provider.GetRequiredService<MlNetCommandClassifier>()));
services.AddScoped<ICommandPolicyEngine>(provider =>
    new CommandPolicyEngine(
        provider.GetRequiredService<ICommandClassifier>(),
        provider.GetRequiredService<ILogger>().Log));
services.AddScoped<IOperationPolicyEngine>(provider =>
    new OperationPolicyEngine(
        provider.GetRequiredService<ICommandPolicyEngine>(),
        provider.GetRequiredService<ILogger>().Log));
services.AddWebResearch(
    configuration,
    message => Console.WriteLine(message));
services.AddScoped<IExploratoryResearchService, NebulaExploratoryResearchService>();
services.AddScoped<INebulaKnowledgeEvaluator, NebulaKnowledgeEvaluator>();
services.AddScoped<IPromptBenchmarkRunner, LlamaPromptBenchmarkRunner>();
services.AddScoped<IPromptBenchmarkService, NebulaPromptBenchmarkService>();
services.AddScoped<IPromptVersionRegistry, NebulaPromptVersionRegistry>();
services.AddSingleton<IKnowledgeClassifier>(provider =>
    new KnowledgeClassificationPipeline(
        configuration["KNOWLEDGE_CLASSIFIER_MODEL"],
        provider.GetRequiredService<ILogger>().Log));
services.AddSingleton<IKnowledgeScoreEngine, KnowledgeScoreEngine>();
services.AddSingleton<IKnowledgeAutomationPolicy, KnowledgeAutomationPolicy>();
services.AddScoped<IKnowledgeExtractor>(provider =>
    new LlamaKnowledgeExtractor(
        provider.GetRequiredService<ILlamaClient>(),
        provider.GetRequiredService<IJsonExtractor>(),
        provider.GetRequiredService<NebulaRuntimeSettings>(),
        fallbackExtractor: new KnowledgeExtractor(),
        log: provider.GetRequiredService<ILogger>().Log));
services.AddScoped<ISafeExperimentRunner, SafeExperimentRunner>();
services.AddSingleton<IBackgroundTaskQueue, BackgroundTaskQueue>();
services.AddHostedService<BackgroundTaskHostedService>();
services.AddSingleton<IConversationMemoryStore, InMemoryConversationMemoryRepository>();
services.AddScoped<NebulaContextBuilder>();
services.AddScoped<IConversationContextService, ConversationContextService>();

var mongoConn = configuration["MONGO_CONNECTION"] ?? "mongodb://admin:password@localhost:27017/nebula?authSource=admin";
var mongoDb = configuration["MONGO_DATABASE"] ?? "nebula";
try
{
    var mongoSettings = MongoClientSettings.FromConnectionString(mongoConn);
    mongoSettings.ServerSelectionTimeout = TimeSpan.FromSeconds(3);
    mongoSettings.ConnectTimeout = TimeSpan.FromSeconds(3);
    var testClient = new MongoClient(mongoSettings);
    var testDb = testClient.GetDatabase(mongoDb);
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
    testDb.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1), cancellationToken: cts.Token).GetAwaiter().GetResult();

    services.AddSingleton<IMongoContext>(_ => new MongoContext(mongoConn, mongoDb));
    services.AddSingleton<IPromptRequestStore, MongoPromptRequestRepository>();
    services.AddSingleton<IConversationMemoryStore, MongoConversationMemoryRepository>();
}
catch (MongoAuthenticationException ex)
{
    Console.WriteLine("Warning: MongoDB authentication failed. Falling back to NoOpPromptRequestRepository. " + ex.Message);
    services.AddSingleton<IPromptRequestStore, NoOpPromptRequestRepository>();
}
catch (OperationCanceledException)
{
    Console.WriteLine("Warning: MongoDB ping timed out after 2s. Falling back to NoOpPromptRequestRepository.");
    services.AddSingleton<IPromptRequestStore, NoOpPromptRequestRepository>();
}
catch (Exception ex)
{
    Console.WriteLine("Warning: Could not connect to MongoDB. Falling back to NoOpPromptRequestRepository. " + ex.Message);
    services.AddSingleton<IPromptRequestStore, NoOpPromptRequestRepository>();
}

var pgConn = configuration["POSTGRES_CONNECTION"] ?? "Host=localhost;Database=nebula;Username=postgres;Password=postgres123";
services.AddDbContext<PostgresContext>(opts => opts.UseNpgsql(pgConn));
services.AddScoped<IMlModelStore, PostgresMlModelStore>();
services.AddScoped<ICommandRepository, PostgresCommandRepository>();
services.AddScoped<IPromptRequestStore, PostgresPromptRequestRepository>();
services.AddScoped<IPromptRequestRepository, CompositePromptRequestRepository>();
services.AddScoped<IConversationMemoryStore, PostgresConversationMemoryRepository>();
services.AddScoped<IConversationMemoryRepository, CompositeConversationMemoryRepository>();
services.AddScoped<IKnowledgeStore, PostgresKnowledgeStore>();
services.AddScoped<IKnowledgeRepository, PostgresKnowledgeStore>();
services.AddScoped<IAgentRunStore, PostgresAgentRunStore>();
services.AddScoped<IFetchedPageCache, PostgresFetchedPageCache>();
services.AddScoped<ILearningEngine, LearningEngine>();
services.AddScoped<IKnowledgeQueryService, KnowledgeQueryService>();
services.AddScoped<ILearningFromExecutionService, LearningFromExecutionService>();
services.AddScoped<IPostTaskLearningService, PostTaskLearningService>();
services.AddScoped<IOutputVerificationService, OutputVerificationService>();
services.AddScoped<ITranslationService, TranslationService>();
services.AddScoped<IErrorFixService, ErrorFixService>();
services.AddScoped<IEnvironmentValidator, EnvironmentValidator>();
services.AddScoped<IResultValidator, ResultValidator>();
services.AddScoped<IWorkspaceStackDetector, DeterministicStackDetector>();
services.AddScoped<IDeterministicVerificationService, DeterministicVerificationService>();
services.AddScoped<IProjectTemplateCatalog, ProjectTemplateCatalog>();
services.AddScoped<IWorkspaceMapService, WorkspaceMapService>();
services.AddScoped<IProjectScaffolder, ProjectScaffolder>();
services.AddScoped<IProjectStackValidator, ProjectStackValidator>();
services.AddScoped<IPlannedPatchApplier, PlannedPatchApplier>();
services.AddScoped<IWorkspaceMemoryStore, PostgresWorkspaceMemoryStore>();
services.AddScoped<WorkspaceMemoryService>();
services.AddScoped<IUserMemoryStore, PostgresUserMemoryStore>();
services.AddScoped<PostgresNebulaStateStore>();
services.AddScoped<INebulaStateStore>(provider => provider.GetRequiredService<PostgresNebulaStateStore>());
services.AddScoped<NebulaIdentityService>();
services.AddScoped<PostgresNebulaPresenceStore>();
services.AddScoped<INebulaPresenceStore>(provider => provider.GetRequiredService<PostgresNebulaPresenceStore>());
services.AddScoped<NebulaPresenceService>();
services.AddSingleton(NebulaComputerOptions.FromConfiguration(key => configuration[key]));
services.AddSingleton(NebulaCredentialOptions.FromConfiguration(
    key => configuration[key]));
services.AddSingleton<ICredentialCipher>(provider =>
{
    var options = provider.GetRequiredService<NebulaCredentialOptions>();
    return options.IsConfigured
        ? new AesGcmCredentialCipher(options.EncryptionKey)
        : DisabledCredentialCipher.Instance;
});
services.AddScoped<ICredentialStore, PostgresCredentialStore>();
services.AddScoped<ICredentialVault, CredentialVault>();
services.AddSingleton(NebulaCalendarOptions.FromConfiguration(
    key => configuration[key]));
services.AddScoped<ICalendarConnector, LocalCalendarConnector>();
services.AddSingleton<IAgentToolRegistry, AgentToolRegistry>();
services.AddScoped<INebulaCapabilityProvider, NebulaCoreCapabilityProvider>();
services.AddScoped<INebulaCapabilityProvider, NebulaAgentCapabilityProvider>();
services.AddScoped<INebulaCapabilityCatalog, NebulaCapabilityCatalog>();
services.AddSingleton<INebulaComputerService, NebulaComputerService>();
services.AddSingleton<INebulaComputerProcessSupervisor>(provider =>
    new NebulaComputerProcessSupervisor(
        provider.GetRequiredService<ICommandSandbox>() as IComputerAwareCommandSandbox
            ?? throw new InvalidOperationException("Computer process execution requires a computer-aware sandbox."),
        provider.GetRequiredService<IRuntimeCommandEnvironmentDetector>()));
services.AddScoped<INebulaExperimentLabService, NebulaExperimentLabService>();
services.AddScoped<INebulaSelfImprovementService, NebulaSelfImprovementService>();
services.AddScoped<NebulaOperatorDataService>();
services.AddScoped<INebulaObjectiveStore, PostgresNebulaObjectiveStore>();
services.AddScoped<NebulaObjectiveService>();
services.AddScoped<INebulaOpenQuestionStore, PostgresNebulaOpenQuestionStore>();
services.AddScoped<NebulaOpenQuestionService>();
services.AddScoped<INebulaFeedbackStore, PostgresNebulaFeedbackStore>();
services.AddScoped<INebulaFeedbackService, NebulaFeedbackService>();
services.AddScoped<INebulaEpisodeStore, PostgresNebulaEpisodeStore>();
services.AddScoped<INebulaEpisodeCorrectionStore, PostgresNebulaEpisodeCorrectionStore>();
services.AddScoped<NebulaEpisodeMemoryService>();
services.AddScoped<NebulaEpisodeRecallService>();
services.AddScoped<NebulaEpisodeConsolidationService>();
services.AddScoped<INebulaSemanticMemoryStore, PostgresNebulaSemanticMemoryStore>();
services.AddScoped<NebulaSemanticMemoryService>();
services.AddScoped<INebulaProceduralMemoryStore, PostgresNebulaProceduralMemoryStore>();
services.AddScoped<NebulaProceduralMemoryService>();
services.AddScoped<NebulaAutobiographicalMemoryService>();
services.AddScoped<IUserMemoryService, UserMemoryService>();
services.AddScoped<IKnowledgeSearchService, KnowledgeSearchService>();
services.AddScoped<IProjectDocumentationIndexer, ProjectDocumentationIndexer>();
services.AddScoped<ICommandAllowlistService, CommandAllowlistService>();
services.AddScoped<IWorkspaceCategoryPolicyService, WorkspaceCategoryPolicyService>();
services.AddScoped<IPolicySimulator>(provider => new PolicySimulator(
    provider.GetRequiredService<ICommandIntentParser>(),
    provider.GetRequiredService<ICommandResolver>(),
    provider.GetRequiredService<IRuntimeCommandEnvironmentDetector>(),
    provider.GetRequiredService<IOperationKindDetector>(),
    provider.GetRequiredService<ICommandPolicyEngine>(),
    provider.GetRequiredService<IOperationPolicyEngine>(),
    provider.GetRequiredService<ICommandApprovalService>(),
    provider.GetRequiredService<IWorkspaceCategoryPolicyService>(),
    provider.GetRequiredService<NebulaRuntimeSettings>()));
services.AddScoped<IGitDiffService, GitDiffService>();
services.AddScoped<Nebula.Core.Agent.IGitService, Nebula.Agent.Infrastructure.GitService>();
services.AddScoped<Nebula.Core.Agent.ITestRunnerService, Nebula.Agent.Infrastructure.TestRunnerService>();
services.AddScoped<Nebula.Core.Agent.ISmokeTestService, Nebula.Agent.Infrastructure.SmokeTestService>();
services.AddScoped<Nebula.Core.Agent.IPortDetectionService, Nebula.Agent.Infrastructure.PortDetectionService>();
services.Configure<Nebula.Core.Agent.PullRequestOptions>(
    configuration.GetSection("Nebula:PullRequest"));
services.Configure<Nebula.Core.Agent.ScreenshotOptions>(
    configuration.GetSection("Nebula:Screenshot"));
services.AddScoped<Nebula.Core.Agent.IPullRequestService, Nebula.Agent.Infrastructure.PullRequestService>();
services.AddScoped<Nebula.Core.Agent.IMigrationService, Nebula.Agent.Infrastructure.MigrationService>();
services.AddScoped<Nebula.Core.Agent.IScreenshotService, Nebula.Agent.Infrastructure.ScreenshotService>();
services.AddHttpClient();
services.AddNebulaNetworkUsageTracking();
services.AddNebulaVoice(configuration);
services.AddNebulaPerception(configuration);
services.AddScoped<ICommandApprovalService, CommandApprovalService>();
services.AddAgentRunProcessing();

services.AddScoped<IAgentActionRunner>(provider => new AgentActionRunner(
    provider.GetRequiredService<ILlamaClient>(),
    provider.GetRequiredService<IShellExecutor>(),
    provider.GetRequiredService<IJsonExtractor>(),
    provider.GetRequiredService<ILogger>(),
    commandRepository: provider.GetRequiredService<ICommandRepository>(),
    maxRetries:
        int.TryParse(configuration["NEBULA_MAX_ACTION_RETRIES"], out var runnerMaxRetries)
            ? runnerMaxRetries
            : 6,
    maxSteps:
        int.TryParse(configuration["NEBULA_MAX_ACTION_STEPS"], out var runnerMaxSteps)
            ? runnerMaxSteps
            : 15,
    commandPolicyEngine: provider.GetRequiredService<ICommandPolicyEngine>(),
    runtimeSettings: provider.GetRequiredService<NebulaRuntimeSettings>(),
    agentRunStore: provider.GetRequiredService<IAgentRunStore>(),
    commandIntentParser: provider.GetRequiredService<ICommandIntentParser>(),
    commandResolver: provider.GetRequiredService<ICommandResolver>(),
    environmentDetector: provider.GetRequiredService<IRuntimeCommandEnvironmentDetector>(),
    operationKindDetector: provider.GetRequiredService<IOperationKindDetector>(),
    scriptContentClassifier: provider.GetRequiredService<IScriptContentSafetyClassifier>(),
    fileWriteSafetyClassifier: provider.GetRequiredService<IFileWriteSafetyClassifier>(),
    operationPolicyEngine: provider.GetRequiredService<IOperationPolicyEngine>(),
    evidenceCollector: provider.GetRequiredService<IExecutionEvidenceCollector>(),
    learningEngine: provider.GetRequiredService<ILearningEngine>(),
    knowledgeQueryService: provider.GetRequiredService<IKnowledgeQueryService>(),
    learningFromExecution: provider.GetRequiredService<ILearningFromExecutionService>(),
    postTaskLearning: provider.GetRequiredService<IPostTaskLearningService>(),
    outputVerificationService: provider.GetRequiredService<IOutputVerificationService>(),
    translationService: provider.GetRequiredService<ITranslationService>(),
    deterministicVerificationService: provider.GetRequiredService<IDeterministicVerificationService>(),
    projectTemplateCatalog: provider.GetRequiredService<IProjectTemplateCatalog>(),
    projectScaffolder: provider.GetRequiredService<IProjectScaffolder>(),
    projectStackValidator: provider.GetRequiredService<IProjectStackValidator>(),
    workspaceMapService: provider.GetRequiredService<IWorkspaceMapService>(),
    plannedPatchApplier: provider.GetRequiredService<IPlannedPatchApplier>(),
    gitDiffService: provider.GetRequiredService<IGitDiffService>(),
    commandSandbox: provider.GetRequiredService<ICommandSandbox>(),
    computerOptions: provider.GetService<NebulaComputerOptions>(),
    computerService: provider.GetService<INebulaComputerService>(),
    computerProcessSupervisor: provider.GetService<INebulaComputerProcessSupervisor>(),
    migrationService: provider.GetRequiredService<IMigrationService>(),
    approvalService: provider.GetRequiredService<ICommandApprovalService>(),
    workspaceMemoryService: provider.GetRequiredService<WorkspaceMemoryService>(),
    commandAllowlistService: provider.GetRequiredService<ICommandAllowlistService>(),
    workspaceCategoryPolicyService: provider.GetRequiredService<IWorkspaceCategoryPolicyService>(),
    knowledgeSearchService: provider.GetRequiredService<IKnowledgeSearchService>(),
    projectDocumentationIndexer: provider.GetRequiredService<IProjectDocumentationIndexer>(),
    userMemoryService: provider.GetRequiredService<IUserMemoryService>(),
    portDetectionService: provider.GetService<Nebula.Core.Agent.IPortDetectionService>(),
    smokeTestService: provider.GetService<Nebula.Core.Agent.ISmokeTestService>(),
    screenshotService: provider.GetService<Nebula.Core.Agent.IScreenshotService>(),
    episodeMemoryService: provider.GetRequiredService<NebulaEpisodeMemoryService>(),
    episodeRecallService: provider.GetRequiredService<NebulaEpisodeRecallService>(),
    semanticMemoryService: provider.GetRequiredService<NebulaSemanticMemoryService>(),
    proceduralMemoryService: provider.GetRequiredService<NebulaProceduralMemoryService>(),
    presenceService: provider.GetService<NebulaPresenceService>(),
    pageFetcher: provider.GetService<IPageFetcher>(),
    contentExtractor: provider.GetService<IContentExtractor>(),
    webSearchOrchestrator: provider.GetService<IWebSearchOrchestrator>(),
    webResearchOptions: provider.GetService<WebResearchOptions>(),
    webRequestService: provider.GetService<INebulaWebRequestService>(),
    calendarConnector: provider.GetService<ICalendarConnector>(),
    exploratoryResearchService: provider.GetService<IExploratoryResearchService>(),
    experimentLabService: provider.GetService<INebulaExperimentLabService>(),
    feedbackService: provider.GetService<INebulaFeedbackService>(),
    knowledgeEvaluator: provider.GetService<INebulaKnowledgeEvaluator>(),
    selfImprovementService: provider.GetService<INebulaSelfImprovementService>(),
    perceptionService: provider.GetService<INebulaPerceptionService>()));

if (autonomyWorkerMode)
{
    services.AddNebulaAutonomyPersistence();
    services.AddNebulaAutonomy(new AutonomyOptions
    {
        Enabled = !bool.TryParse(configuration["Nebula:Autonomy:Enabled"], out var autonomyEnabled)
            || autonomyEnabled,
        WorkerId = configuration["Nebula:Autonomy:WorkerId"] ?? string.Empty,
        UserId = string.IsNullOrWhiteSpace(configuration["Nebula:UserId"])
            ? "default"
            : configuration["Nebula:UserId"]!,
        Workspace = configuration["Nebula:WorkspaceRoot"] ?? string.Empty,
        ModelName = configuration["LLAMA_MODEL"] ?? configuration["OLLAMA_MODEL"],
        PollIntervalSeconds = int.TryParse(configuration["Nebula:Autonomy:PollIntervalSeconds"], out var autonomyPoll)
            ? autonomyPoll
            : 15,
        LeaseDurationSeconds = int.TryParse(configuration["Nebula:Autonomy:LeaseDurationSeconds"], out var autonomyLease)
            ? autonomyLease
            : 120,
        HeartbeatIntervalSeconds = int.TryParse(configuration["Nebula:Autonomy:HeartbeatIntervalSeconds"], out var autonomyHeartbeat)
            ? autonomyHeartbeat
            : 20,
        RunPollIntervalSeconds = int.TryParse(configuration["Nebula:Autonomy:RunPollIntervalSeconds"], out var autonomyRunPoll)
            ? autonomyRunPoll
            : 3,
        MaxStepsPerRun = int.TryParse(configuration["Nebula:Autonomy:MaxStepsPerRun"], out var autonomySteps)
            ? autonomySteps
            : 30,
        Profile = Enum.TryParse<AutonomyProfile>(
            configuration["Nebula:AutonomyProfile"],
            ignoreCase: true,
            out var autonomyProfile)
            ? autonomyProfile
            : AutonomyProfile.Standard
    });
}

services.AddScoped<IManager>(provider => new Manager(
    provider.GetRequiredService<ILlamaClient>(),
    provider.GetRequiredService<IShellExecutor>(),
    provider.GetRequiredService<IJsonExtractor>(),
    provider.GetRequiredService<ILogger>(),
    commandRepository: provider.GetRequiredService<ICommandRepository>(),
    promptRepository: provider.GetRequiredService<IPromptRequestRepository>(),
    conversationMemoryRepository: provider.GetRequiredService<IConversationMemoryRepository>(),
    contextBuilder: provider.GetRequiredService<NebulaContextBuilder>(),
    maxActionRetries:
        int.TryParse(configuration["NEBULA_MAX_ACTION_RETRIES"], out var maxActionRetries)
            ? maxActionRetries
            : 6,
    maxActionSteps:
        int.TryParse(configuration["NEBULA_MAX_ACTION_STEPS"], out var maxActionSteps)
            ? maxActionSteps
            : 15,
    actionRunner: provider.GetRequiredService<IAgentActionRunner>(),
    conversationContextService: provider.GetRequiredService<IConversationContextService>(),
    commandPolicyEngine: provider.GetRequiredService<ICommandPolicyEngine>(),
    orchestrator: provider.GetRequiredService<IAgentRunOrchestrator>()));

using var host = hostBuilder.Build();

await PostgresDatabaseInitializer.InitializeWithRetryAsync(host.Services);
await host.StartAsync();
if (benchmarkExecutionCommand is not null)
{
    var benchmarkStopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
    try
    {
        using var scope = host.Services.CreateScope();
        var executor = scope.ServiceProvider.GetRequiredService<IAgentRunBenchmarkExecutor>();
        var options = new AgentRunBenchmarkExecutionOptions(
            benchmarkExecutionCommand.ModelName,
            MaxSteps: int.TryParse(configuration["Nebula:Benchmarks:MaxSteps"], out var benchmarkMaxSteps)
                ? benchmarkMaxSteps
                : AgentRunBenchmarkExecutionOptions.DefaultMaxSteps,
            MaxRetriesPerStep: int.TryParse(configuration["Nebula:Benchmarks:MaxRetriesPerStep"], out var benchmarkMaxRetries)
                ? benchmarkMaxRetries
                : AgentRunBenchmarkExecutionOptions.DefaultMaxRetriesPerStep,
            RunTimeout: TimeSpan.FromSeconds(
                int.TryParse(configuration["Nebula:Benchmarks:RunTimeoutSeconds"], out var benchmarkRunTimeout)
                    ? benchmarkRunTimeout
                    : (int)AgentRunBenchmarkExecutionOptions.DefaultRunTimeout.TotalSeconds),
            SettleTimeout: TimeSpan.FromSeconds(
                int.TryParse(configuration["Nebula:Benchmarks:SettleTimeoutSeconds"], out var benchmarkSettleTimeout)
                    ? benchmarkSettleTimeout
                    : (int)AgentRunBenchmarkExecutionOptions.DefaultSettleTimeout.TotalSeconds),
            PollInterval: TimeSpan.FromMilliseconds(
                int.TryParse(configuration["Nebula:Benchmarks:PollIntervalMilliseconds"], out var benchmarkPollInterval)
                    ? benchmarkPollInterval
                    : (int)AgentRunBenchmarkExecutionOptions.DefaultPollInterval.TotalMilliseconds));

        var execution = await executor.ExecuteAsync(
            benchmarkExecutionCommand.ReportWorkspaceRoot,
            benchmarkExecutionCommand.CaseIds,
            options,
            benchmarkStopping);
        Console.WriteLine(JsonSerializer.Serialize(execution, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true
        }));
        if (execution.Reports
            .SelectMany(report => report.Summary.Results)
            .Any(result => !result.Passed))
        {
            Environment.ExitCode = 1;
        }
    }
    catch (OperationCanceledException) when (benchmarkStopping.IsCancellationRequested)
    {
        Console.Error.WriteLine("Encerramento solicitado.");
        Environment.ExitCode = 2;
    }
    catch (Exception exception) when (exception is ArgumentException
        or IOException
        or InvalidOperationException
        or HttpRequestException)
    {
        Console.Error.WriteLine(exception.Message);
        Environment.ExitCode = 2;
    }
    finally
    {
        await host.StopAsync();
    }

    return;
}

if (autonomyWorkerMode)
{
    Console.WriteLine("Nebula autonomy worker running. Press Ctrl+C to stop.");
    await host.WaitForShutdownAsync();
    return;
}

var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
try
{
    await RunInteractiveAsync(host.Services, stopping);
}
catch (OperationCanceledException) when (stopping.IsCancellationRequested)
{
    Console.WriteLine("Encerramento solicitado.");
}
finally
{
    await host.StopAsync();
}

static async Task RunInteractiveAsync(IServiceProvider services, CancellationToken stopping)
{
    using var scope = services.CreateScope();

    var llamaClient = scope.ServiceProvider.GetRequiredService<ILlamaClient>();
    await llamaClient.EnsureInstalledModelSelectedAsync(stopping);

    var manager = scope.ServiceProvider.GetRequiredService<IManager>();
    var runtimeSettings = scope.ServiceProvider.GetRequiredService<NebulaRuntimeSettings>();

    while (!stopping.IsCancellationRequested)
    {
        var prompt = await Task.Run(Console.ReadLine, stopping).WaitAsync(stopping);
        if (prompt is null)
        {
            break;
        }

        if (string.IsNullOrEmpty(prompt))
        {
            continue;
        }

        if (prompt.Equals("exit", StringComparison.OrdinalIgnoreCase) ||
            prompt.Equals("sair", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("Bye.");
            break;
        }

        const string resumeRead = "/retomar-leitura";
        if (prompt.StartsWith(resumeRead, StringComparison.OrdinalIgnoreCase))
        {
            var parts = prompt.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || !parts[0].Equals(resumeRead, StringComparison.OrdinalIgnoreCase) ||
                !Guid.TryParse(parts[1], out var runId))
            {
                Console.WriteLine("Uso de /retomar-leitura <id-da-execução>");
                continue;
            }

            var pendingRead = await PendingReadApproval.FindAsync(
                scope.ServiceProvider.GetRequiredService<IAgentRunStore>(), runId,
                runtimeSettings.WorkspaceRoot, stopping);
            if (pendingRead is null)
            {
                Console.WriteLine("Nenhuma leitura pendente disponível para esta execução.");
                continue;
            }

            Console.Write($"Aprovar uma vez [s/N] {pendingRead.Command.Run}? ");
            if (!IsApproval(await Task.Run(Console.ReadLine, stopping).WaitAsync(stopping)))
            {
                Console.WriteLine("Leitura não executada.");
                continue;
            }

            var previousConversation = manager.ActiveConversationId;
            try
            {
                manager.SelectConversation(pendingRead.ConversationId);
                PrintTurn(await manager.RunApprovedCommandAsync(pendingRead.Command, null,
                    ApprovalScope.Once, stopping));
            }
            catch (ApprovalUnavailableException ex)
            {
                Console.WriteLine(ex.Message);
            }
            finally
            {
                manager.SelectConversation(previousConversation);
            }
            continue;
        }

        using var cancellationSource = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        var progressLock = new object();
        var lastDisplayedPlan = string.Empty;
        var displayedEventCount = 0;
        var progress = new Progress<ConversationTurn>(update =>
        {
            lock (progressLock)
            {
                if (!string.IsNullOrWhiteSpace(update.CurrentPlan) &&
                    !string.Equals(lastDisplayedPlan, update.CurrentPlan, StringComparison.Ordinal))
                {
                    Console.WriteLine("[PLANO]");
                    Console.WriteLine(update.CurrentPlan);
                    lastDisplayedPlan = update.CurrentPlan;
                }

                foreach (var actionEvent in update.ActionEvents.Skip(displayedEventCount))
                {
                    Console.WriteLine(
                        $"[{actionEvent.Kind}] " +
                        $"{actionEvent.Title}: {TruncateLine(actionEvent.Message)}");
                }

                displayedEventCount = Math.Max(displayedEventCount, update.ActionEvents.Count);
            }
        });
        var turnTask = manager.ManageConversationAsync(
            new UserMessage(prompt, InteractionMode.Agent)
            {
                WorkspaceRoot = runtimeSettings.WorkspaceRoot
            },
            progress,
            cancellationToken: cancellationSource.Token);

        while (!turnTask.IsCompleted)
        {
            if (!Console.IsInputRedirected && Console.KeyAvailable)
            {
                var key = Console.ReadKey(intercept: true);
                if (key.Key == ConsoleKey.Escape)
                {
                    cancellationSource.Cancel();
                    Console.WriteLine("(cancelando...)");
                    break;
                }
            }

            await Task.Delay(50);
        }

        var turn = await turnTask;
        lock (progressLock)
        {
            PrintPlan(turn, ref lastDisplayedPlan);
        }
        PrintTurn(turn);

        const int maxApprovalRounds = 10;
        var approvalRounds = 0;
        var declinedCommands = new HashSet<Guid>();
        while (turn.ActionStatus == ActionExecutionStatus.AwaitingApproval &&
               approvalRounds < maxApprovalRounds)
        {
            var pending = turn.Commands
                .Where(IsPendingApproval)
                .Where(command => !declinedCommands.Contains(command.StepId))
                .ToList();
            if (pending.Count == 0)
            {
                break;
            }

            var approvedAny = false;
            foreach (var command in pending)
            {
                if (command.OperationKind == OperationKind.FileRead &&
                    await scope.ServiceProvider.GetRequiredService<IAgentRunStore>()
                        .GetRunIdByStepIdAsync(command.StepId, stopping) is { } parentId)
                {
                    Console.WriteLine($"Para retomar depois use /retomar-leitura {parentId}");
                }
                Console.Write($"Executar aprovado? [s/N] {command.Run}: ");
                var answer = await Task.Run(Console.ReadLine, stopping).WaitAsync(stopping);
                if (!IsApproval(answer))
                {
                    Console.WriteLine("Aprovacao recusada.");
                    declinedCommands.Add(command.StepId);
                    continue;
                }

                approvalRounds++;
                try
                {
                    turn = await manager.RunApprovedCommandAsync(
                        command,
                        progress: null,
                        cancellationToken: cancellationSource.Token);
                }
                catch (ApprovalUnavailableException ex)
                {
                    Console.WriteLine(ex.Message);
                    declinedCommands.Add(command.StepId);
                    continue;
                }
                PrintPlan(turn, ref lastDisplayedPlan);
                PrintTurn(turn);
                approvedAny = true;
                break;
            }

            if (!approvedAny)
            {
                break;
            }
        }

        if (turn.ActionStatus == ActionExecutionStatus.AwaitingApproval)
        {
            Console.WriteLine(
                approvalRounds >= maxApprovalRounds
                    ? "(limite de aprovacoes por turno atingido)"
                    : "(aprovacoes pendentes encerradas)");
        }

        Console.WriteLine("[=== turno concluido ===]");
    }
}

static void PrintPlan(ConversationTurn turn, ref string lastPlan)
{
    if (!string.IsNullOrWhiteSpace(turn.CurrentPlan) &&
        !string.Equals(lastPlan, turn.CurrentPlan, StringComparison.Ordinal))
    {
        Console.WriteLine("[PLANO]");
        Console.WriteLine(turn.CurrentPlan);
        lastPlan = turn.CurrentPlan;
    }
}

static void PrintTurn(ConversationTurn turn)
{
    Console.WriteLine($"[STATUS] {turn.ActionStatus}");
    Console.WriteLine(turn.Response);

    foreach (var command in turn.Commands)
    {
        Console.WriteLine(
            $"[COMANDO] kind={command.OperationKind} executado={command.Executed} " +
            $"decisao={command.SafetyDecision} sandbox={command.Sandboxed} " +
            $"saida={command.ExitCode} run={command.Run}");
        if (!string.IsNullOrWhiteSpace(command.StandardOutput))
        {
            Console.WriteLine($"    stdout: {TruncateLine(command.StandardOutput)}");
        }

        if (!string.IsNullOrWhiteSpace(command.StandardError))
        {
            Console.WriteLine($"    stderr: {TruncateLine(command.StandardError)}");
        }
    }
}

static bool IsPendingApproval(CommandExecution command)
{
    return command.SafetyDecision == CommandSafetyDecisionType.AskApproval &&
           !command.Executed &&
           !command.ApprovedByUser &&
           !command.AutoApproved &&
           !string.IsNullOrWhiteSpace(command.Run);
}

static bool IsApproval(string? answer)
{
    var normalized = answer?.Trim();
    return normalized?.Equals("s", StringComparison.OrdinalIgnoreCase) == true ||
           normalized?.Equals("y", StringComparison.OrdinalIgnoreCase) == true;
}

static string TruncateLine(string value)
{
    var singleLine = value.Replace("\r", " ").Replace("\n", " ").Trim();
    return singleLine.Length <= 400 ? singleLine : singleLine[..400] + "...";
}

static List<string> ParseCategoryList(string? value)
{
    if (string.IsNullOrWhiteSpace(value))
    {
        return [];
    }

    return value
        .Split(',', StringSplitOptions.RemoveEmptyEntries)
        .Select(category => category.Trim().ToLowerInvariant())
        .Where(category => category.Length > 0)
        .Distinct(StringComparer.Ordinal)
        .ToList();
}


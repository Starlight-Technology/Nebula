using Corona.Theming;

using Microsoft.EntityFrameworkCore;

using MongoDB.Bson;
using MongoDB.Driver;

using Microsoft.Extensions.Logging;

using Nebula.Agent;
using Nebula.Autonomy;
using Nebula.Agent.Application;
using Nebula.Agent.Tools;
using Nebula.Agent.Application.Background;
using Nebula.Agent.Application.Events;
using Nebula.Agent.Infrastructure;
using Nebula.Agent.Infrastructure.Events;
using Nebula.Agent.Infrastructure.Execution;
using Nebula.Agent.Data;
using Nebula.Agent.Logging;
using Nebula.App.Shared.State;
using Nebula.App.Web.Auth;
using Nebula.App.Web.Components;
using Nebula.App.Web.Health;
using Nebula.App.Shared.Setup;
using Nebula.Core.Agent;
using Nebula.Core.Background;
using Nebula.Core.Commands;
using Nebula.Core.Configuration;
using Nebula.Core.Capabilities;
using Nebula.Core.Computer;
using Nebula.Core.Credentials;
using Nebula.Core.Integrations;
using Nebula.Core.Web;
using Nebula.Core.Execution;
using Nebula.Core.Identity;
using Nebula.Habitat;
using Nebula.Core.Learning;
using Nebula.Core.Memory;
using Microsoft.AspNetCore.Components.Server;

using Nebula.Core.MachineLearning;
using Nebula.Core.Operations;
using Nebula.Core.Perception;
using Nebula.Core.Projects;
using Nebula.Core.Safety;
using Nebula.Llama.Client;
using Nebula.Llama.Client.Telemetry;
using Nebula.Mongo.Context;
using Nebula.Postgres.Context;
using Nebula.Runner;
using Nebula.Services.Autonomy;
using Nebula.Services.Commands;
using Nebula.Services.Capabilities;
using Nebula.Services.Computer;
using Nebula.Services.Integrations;
using Nebula.Services.Credentials;
using Nebula.Services.Learning;
using Nebula.Services.Operations;
using Nebula.Services.Projects;
using Nebula.Services.Safety;
using Nebula.Services.Identity;
using Nebula.Services.Perception;
using Nebula.Services.Voice;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddProvider(new RedactingLoggerProvider(logging =>
{
    logging.AddConfiguration(builder.Configuration.GetSection("Logging"));
    logging.AddConsole();
}));

builder.Services.AddHealthChecks()
    .AddCheck<PostgresReadinessHealthCheck>(
        "postgres",
        tags: ["ready"],
        timeout: TimeSpan.FromSeconds(2))
    .AddCheck<OllamaReadinessHealthCheck>(
        "ollama",
        tags: ["ready"],
        timeout: TimeSpan.FromSeconds(2))
    .AddCheck<AgentRunWorkerHealthCheck>(
        "agent-worker",
        tags: ["ready"],
        timeout: TimeSpan.FromSeconds(1));

var webAuthOptions = WebAuthOptions.FromConfiguration(
    builder.Configuration,
    builder.Environment);

builder.Services.AddSingleton(webAuthOptions);
builder.Services.AddNebulaWebAuth(webAuthOptions);
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddInteractiveWebAssemblyComponents();

builder.Services.Configure<Microsoft.AspNetCore.Components.Server.CircuitOptions>(options =>
{
    options.DisconnectedCircuitMaxRetained = 100;
    options.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(10);
    options.DetailedErrors = true;
    options.JSInteropDefaultCallTimeout = TimeSpan.FromMinutes(5);
});

builder.Services.AddSingleton<ILlamaClient>(_ => new LlamaClient());
builder.Services.AddSingleton<IHostHardwareProbe>(_ => new HostHardwareProbe(
    commandRunner: new ProcessRuntimeCommandRunner()));

var telemetryUrl = builder.Configuration["NEBULA_TELEMETRY_URL"] ??
                   Environment.GetEnvironmentVariable("NEBULA_TELEMETRY_URL");
if (!string.IsNullOrWhiteSpace(telemetryUrl))
{
    builder.Services.AddSingleton<ITelemetrySource>(_ => new HttpTelemetrySource(telemetryUrl));
}
builder.Services.AddSingleton<ILlamaRuntimeTelemetryService, LlamaRuntimeTelemetryService>();
builder.Services.AddSingleton<IRuntimeSetupAdvisor>(sp => new RuntimeSetupAdvisor(
    "Web app",
    sp.GetRequiredService<IHostHardwareProbe>()));
builder.Services.AddSingleton<IOllamaUpdateService, OllamaUpdateService>();
builder.Services.AddSingleton<IProjectDoctorService, ProjectDoctorService>();
builder.Services.AddScoped(_ => new NebulaRuntimeSettings
{
    MainModel =
        builder.Configuration["LLAMA_MODEL"] ??
        builder.Configuration["OLLAMA_MODEL"] ??
        string.Empty,
    LearningModel =
        builder.Configuration["LEARNING_MODEL"] ??
        builder.Configuration["LLAMA_MODEL"] ??
        builder.Configuration["OLLAMA_MODEL"] ??
        string.Empty,
    WebResearchProvider =
        builder.Configuration["WebResearch:Provider"] ??
        NebulaRuntimeSettings.DefaultWebResearchProvider,
    ResponseLanguageCode =
        builder.Configuration["Nebula:ResponseLanguageCode"] ??
        NebulaRuntimeSettings.DefaultLanguageCode,
    ResponseLanguageName =
        builder.Configuration["Nebula:ResponseLanguageName"] ??
        NebulaRuntimeSettings.DefaultLanguageName,
    AutoApproveCommands =
        builder.Configuration.GetValue<bool>("Nebula:AutoApproveCommands"),
    AutoApproveCommandsConfigured =
        !string.IsNullOrWhiteSpace(
            builder.Configuration["Nebula:AutoApproveCommands"]),
    AutoApproveCategories =
        RuntimeSettingsBinding.ParseCategoryList(
            builder.Configuration["Nebula:AutoApproveCategories"]),
    RequireDeterministicVerification =
        builder.Configuration.GetValue(
            "Nebula:RequireDeterministicVerification",
            true),
    CommandTimeoutSeconds =
        builder.Configuration.GetValue(
            "Nebula:CommandTimeoutSeconds",
            0),
    ScriptTimeoutSeconds =
        builder.Configuration.GetValue(
            "Nebula:ScriptTimeoutSeconds",
            0),
    MaxVerificationRetries =
        builder.Configuration.GetValue(
            "Nebula:MaxVerificationRetries",
            2),
    WorkspaceRoot =
        builder.Configuration["Nebula:WorkspaceRoot"] ??
        string.Empty,
    UserId =
        builder.Configuration["Nebula:UserId"] ??
        string.Empty,
    AutonomyProfile =
        RuntimeSettingsBinding.ParseAutonomyProfile(
            builder.Configuration["Nebula:AutonomyProfile"]),
    ProviderMode =
        RuntimeSettingsBinding.ParseProviderMode(
            builder.Configuration["Nebula:ProviderMode"]),
    SandboxMode =
        RuntimeSettingsBinding.ParseSandboxMode(
            builder.Configuration["Nebula:Sandbox:Mode"]),
    SandboxModeFloor =
        RuntimeSettingsBinding.ParseSandboxMode(
            builder.Configuration["Nebula:Sandbox:Mode"]),
    SandboxRuntime =
        NebulaRuntimeSettings.ParseSandboxRuntime(
            builder.Configuration["Nebula:Sandbox:Runtime"]),
    SandboxSidecarUrl =
        builder.Configuration["Nebula:Sandbox:SidecarUrl"]?.Trim() ?? string.Empty,
    SandboxSidecarToken =
        builder.Configuration["Nebula:Sandbox:SidecarToken"]?.Trim() ?? string.Empty,
    SandboxImage =
        builder.Configuration["Nebula:Sandbox:Image"] ??
        "mcr.microsoft.com/powershell:lts",
    SandboxMemoryLimitMb =
        builder.Configuration.GetValue(
            "Nebula:Sandbox:MemoryLimitMb",
            0L),
    SandboxCpuLimit =
        builder.Configuration.GetValue(
            "Nebula:Sandbox:CpuLimit",
            0d),
    SmokeTestEnabled =
        builder.Configuration.GetValue(
            "Nebula:SmokeTest:Enabled",
            true),
    SmokeTestTimeoutSeconds =
        builder.Configuration.GetValue(
            "Nebula:SmokeTest:TimeoutSeconds",
            NebulaRuntimeSettings.DefaultSmokeTestTimeoutSeconds),
    ScreenshotEnabled =
        builder.Configuration.GetValue(
            "Nebula:Screenshot:Enabled",
            true),
    ScreenshotDiffThresholdPercent =
        builder.Configuration.GetValue(
            "Nebula:Screenshot:DiffThresholdPercent",
            0.1),
    ScreenshotCaptureDelayMs =
        builder.Configuration.GetValue(
            "Nebula:Screenshot:CaptureDelayMs",
            1000)
});
builder.Services.AddScoped<NebulaWorkspaceState>();
builder.Services.AddSingleton<DatabaseInitializationState>();
builder.Services.AddSingleton<IShellExecutor, ShellExecutor>();
builder.Services.AddSingleton<ISandboxRuntimeLocator, SandboxRuntimeLocator>();
builder.Services.AddScoped<ICommandSandbox>(provider =>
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
builder.Services.AddSingleton<IRuntimeCommandEnvironmentDetector, RuntimeCommandEnvironmentDetector>();
builder.Services.AddSingleton<ICommandIntentParser, CommandIntentParser>();
builder.Services.AddSingleton<ICommandResolver, CommandResolver>();
builder.Services.AddSingleton<IOperationKindDetector, OperationKindDetector>();
builder.Services.AddSingleton<IExecutionEvidenceCollector, ExecutionEvidenceCollector>();
builder.Services.AddScoped<IFileWriteSafetyClassifier>(provider =>
    new FileWriteSafetyClassifier(
        ReferenceWorkspace.Resolve(
            provider.GetRequiredService<NebulaRuntimeSettings>().WorkspaceRoot).Root));
builder.Services.AddScoped<IScriptContentSafetyClassifier, ScriptContentSafetyClassifier>();
builder.Services.AddSingleton<IJsonExtractor, JsonExtractor>();
builder.Services.AddSingleton<Nebula.Agent.ILogger, ConsoleLogger>();
builder.Services.AddScoped<DeterministicCommandClassifier>(provider =>
    new DeterministicCommandClassifier(
        ReferenceWorkspace.Resolve(
            provider.GetRequiredService<NebulaRuntimeSettings>().WorkspaceRoot).Root,
        provider.GetRequiredService<IScriptContentSafetyClassifier>()));
builder.Services.AddScoped<MlNetCommandClassifier>(provider =>
    new MlNetCommandClassifier(
        provider.GetRequiredService<IMlModelStore>(),
        builder.Configuration["Nebula:CommandSafety:FallbackModelPath"] ??
            builder.Configuration["COMMAND_SAFETY_MODEL"],
        provider.GetRequiredService<Nebula.Agent.ILogger>().Log));
builder.Services.AddScoped<ICommandClassifier>(provider =>
    new CompositeCommandClassifier(
        provider.GetRequiredService<DeterministicCommandClassifier>(),
        provider.GetRequiredService<MlNetCommandClassifier>()));
builder.Services.AddScoped<ICommandPolicyEngine>(provider =>
    new CommandPolicyEngine(
        provider.GetRequiredService<ICommandClassifier>(),
        provider.GetRequiredService<Nebula.Agent.ILogger>().Log));
builder.Services.AddScoped<IOperationPolicyEngine>(provider =>
    new OperationPolicyEngine(
        provider.GetRequiredService<ICommandPolicyEngine>(),
        provider.GetRequiredService<Nebula.Agent.ILogger>().Log));
builder.Services.AddWebResearch(
    builder.Configuration,
    message => Console.WriteLine(message));
builder.Services.AddScoped<IExploratoryResearchService, NebulaExploratoryResearchService>();
builder.Services.AddScoped<INebulaKnowledgeEvaluator, NebulaKnowledgeEvaluator>();
builder.Services.AddScoped<IPromptBenchmarkRunner, LlamaPromptBenchmarkRunner>();
builder.Services.AddScoped<IPromptBenchmarkService, NebulaPromptBenchmarkService>();
builder.Services.AddScoped<IPromptVersionRegistry, NebulaPromptVersionRegistry>();
builder.Services.AddSingleton<IKnowledgeClassifier>(provider =>
    new KnowledgeClassificationPipeline(
        builder.Configuration["KNOWLEDGE_CLASSIFIER_MODEL"],
        provider.GetRequiredService<Nebula.Agent.ILogger>().Log));
builder.Services.AddSingleton<IKnowledgeScoreEngine, KnowledgeScoreEngine>();
builder.Services.AddSingleton<IKnowledgeAutomationPolicy, KnowledgeAutomationPolicy>();
builder.Services.AddHttpClient<ILearningSourceReader, LearningSourceReader>();
builder.Services.AddScoped<IKnowledgeExtractor>(provider =>
    new LlamaKnowledgeExtractor(
        provider.GetRequiredService<ILlamaClient>(),
        provider.GetRequiredService<IJsonExtractor>(),
        provider.GetRequiredService<NebulaRuntimeSettings>(),
        fallbackExtractor: new KnowledgeExtractor(),
        log: provider.GetRequiredService<Nebula.Agent.ILogger>().Log));
builder.Services.AddScoped<ISafeExperimentRunner, SafeExperimentRunner>();
builder.Services.AddSingleton<IConversationMemoryStore, InMemoryConversationMemoryRepository>();
builder.Services.AddSingleton<IBackgroundTaskQueue, BackgroundTaskQueue>();
builder.Services.AddHostedService<BackgroundTaskHostedService>();
builder.Services.AddScoped<NebulaContextBuilder>();

var mongoConn = builder.Configuration["MONGO_CONNECTION"] ?? "mongodb://admin:password@localhost:27017/nebula?authSource=admin";
var mongoDb = builder.Configuration["MONGO_DATABASE"] ?? "nebula";

try
{
    var testClient = new MongoClient(mongoConn);
    var testDb = testClient.GetDatabase(mongoDb);
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
    testDb.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1), cancellationToken: cts.Token).GetAwaiter().GetResult();

    builder.Services.AddSingleton<IMongoContext>(_ => new MongoContext(mongoConn, mongoDb));
    builder.Services.AddSingleton<IPromptRequestStore, MongoPromptRequestRepository>();
    builder.Services.AddSingleton<IConversationMemoryStore, MongoConversationMemoryRepository>();
}
catch (MongoAuthenticationException ex)
{
    Console.WriteLine("Warning: MongoDB authentication failed. Falling back to NoOpPromptRequestRepository. " + ex.Message);
    builder.Services.AddSingleton<IPromptRequestStore, NoOpPromptRequestRepository>();
}
catch (OperationCanceledException)
{
    Console.WriteLine("Warning: MongoDB ping timed out after 2s. Falling back to NoOpPromptRequestRepository.");
    builder.Services.AddSingleton<IPromptRequestStore, NoOpPromptRequestRepository>();
}
catch (Exception ex)
{
    Console.WriteLine("Warning: Could not connect to MongoDB. Falling back to NoOpPromptRequestRepository. " + ex.Message);
    builder.Services.AddSingleton<IPromptRequestStore, NoOpPromptRequestRepository>();
}

var pgConn = builder.Configuration["POSTGRES_CONNECTION"] ?? "Host=postgres-nebula;Database=nebula;Username=postgres;Password=postgres123";
builder.Services.AddDbContext<PostgresContext>(options => options.UseNpgsql(pgConn));
builder.Services.AddScoped<IMlModelStore, PostgresMlModelStore>();
builder.Services.AddScoped<ICommandRepository, PostgresCommandRepository>();
builder.Services.AddScoped<IPromptRequestStore, PostgresPromptRequestRepository>();
builder.Services.AddScoped<IPromptRequestRepository, CompositePromptRequestRepository>();
builder.Services.AddScoped<IConversationMemoryStore, PostgresConversationMemoryRepository>();
builder.Services.AddScoped<IConversationMemoryRepository, CompositeConversationMemoryRepository>();
builder.Services.AddScoped<IKnowledgeStore, PostgresKnowledgeStore>();
builder.Services.AddScoped<IKnowledgeRepository, PostgresKnowledgeStore>();
builder.Services.AddScoped<IAgentRunStore, PostgresAgentRunStore>();
builder.Services.AddScoped<IFetchedPageCache, PostgresFetchedPageCache>();
builder.Services.AddScoped<IWorkspaceMemoryStore, PostgresWorkspaceMemoryStore>();
builder.Services.AddScoped<WorkspaceMemoryService>();
builder.Services.AddScoped<IUserMemoryStore, PostgresUserMemoryStore>();
builder.Services.AddScoped<PostgresNebulaStateStore>();
builder.Services.AddScoped<INebulaStateStore>(provider => provider.GetRequiredService<PostgresNebulaStateStore>());
builder.Services.AddScoped<NebulaIdentityService>();
builder.Services.AddScoped<PostgresNebulaPresenceStore>();
builder.Services.AddScoped<INebulaPresenceStore>(provider => provider.GetRequiredService<PostgresNebulaPresenceStore>());
builder.Services.AddScoped<NebulaPresenceService>();
builder.Services.AddSingleton(NebulaComputerOptions.FromConfiguration(key => builder.Configuration[key]));
builder.Services.AddSingleton<INebulaComputerService, NebulaComputerService>();
builder.Services.AddScoped<INebulaComputerProcessSupervisor>(provider =>
    new NebulaComputerProcessSupervisor(
        provider.GetRequiredService<ICommandSandbox>() as IComputerAwareCommandSandbox
            ?? throw new InvalidOperationException("Computer process execution requires a computer-aware sandbox."),
        provider.GetRequiredService<IRuntimeCommandEnvironmentDetector>()));
builder.Services.AddScoped<INebulaExperimentLabService, NebulaExperimentLabService>();
builder.Services.AddScoped<INebulaSelfImprovementService, NebulaSelfImprovementService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<HabitatSnapshotService>();
builder.Services.AddScoped<HabitatInteractionService>();
builder.Services.AddScoped<IHabitatActionExecutor, WorkspaceHabitatActionExecutor>();
builder.Services.AddScoped<NebulaOperatorDataService>();
builder.Services.AddScoped<INebulaObjectiveStore, PostgresNebulaObjectiveStore>();
builder.Services.AddNebulaAutonomyPersistence();
builder.Services.AddScoped<NebulaObjectiveService>();
builder.Services.AddScoped<INebulaOpenQuestionStore, PostgresNebulaOpenQuestionStore>();
builder.Services.AddScoped<NebulaOpenQuestionService>();
builder.Services.AddScoped<INebulaFeedbackStore, PostgresNebulaFeedbackStore>();
builder.Services.AddScoped<INebulaFeedbackService, NebulaFeedbackService>();
builder.Services.AddScoped<INebulaEpisodeStore, PostgresNebulaEpisodeStore>();
builder.Services.AddScoped<INebulaEpisodeCorrectionStore, PostgresNebulaEpisodeCorrectionStore>();
builder.Services.AddScoped<NebulaEpisodeMemoryService>();
builder.Services.AddScoped<NebulaEpisodeRecallService>();
builder.Services.AddScoped<NebulaEpisodeConsolidationService>();
builder.Services.AddScoped<INebulaSemanticMemoryStore, PostgresNebulaSemanticMemoryStore>();
builder.Services.AddScoped<NebulaSemanticMemoryService>();
builder.Services.AddScoped<INebulaProceduralMemoryStore, PostgresNebulaProceduralMemoryStore>();
builder.Services.AddScoped<NebulaProceduralMemoryService>();
builder.Services.AddScoped<NebulaAutobiographicalMemoryService>();
builder.Services.AddScoped<ISandboxSettingsStore, PostgresSandboxSettingsStore>();
builder.Services.AddSingleton(NebulaCredentialOptions.FromConfiguration(
    key => builder.Configuration[key]));
builder.Services.AddSingleton<ICredentialCipher>(provider =>
{
    var options = provider.GetRequiredService<NebulaCredentialOptions>();
    return options.IsConfigured
        ? new AesGcmCredentialCipher(options.EncryptionKey)
        : DisabledCredentialCipher.Instance;
});
builder.Services.AddScoped<ICredentialStore, PostgresCredentialStore>();
builder.Services.AddScoped<ICredentialVault, CredentialVault>();
builder.Services.AddSingleton(NebulaCalendarOptions.FromConfiguration(
    key => builder.Configuration[key]));
builder.Services.AddScoped<ICalendarConnector, LocalCalendarConnector>();
builder.Services.AddSingleton<IAgentToolRegistry, AgentToolRegistry>();
builder.Services.AddScoped<INebulaCapabilityProvider, NebulaCoreCapabilityProvider>();
builder.Services.AddScoped<INebulaCapabilityProvider, NebulaAgentCapabilityProvider>();
builder.Services.AddScoped<INebulaCapabilityCatalog, NebulaCapabilityCatalog>();
builder.Services.AddScoped<IUserMemoryService, UserMemoryService>();
builder.Services.AddScoped<IKnowledgeSearchService, KnowledgeSearchService>();
builder.Services.AddScoped<IProjectDocumentationIndexer, ProjectDocumentationIndexer>();
builder.Services.AddScoped<ICommandAllowlistService, CommandAllowlistService>();
builder.Services.AddScoped<IWorkspaceCategoryPolicyService, WorkspaceCategoryPolicyService>();
builder.Services.AddScoped<IPolicySimulator>(provider => new PolicySimulator(
    provider.GetRequiredService<ICommandIntentParser>(),
    provider.GetRequiredService<ICommandResolver>(),
    provider.GetRequiredService<IRuntimeCommandEnvironmentDetector>(),
    provider.GetRequiredService<IOperationKindDetector>(),
    provider.GetRequiredService<ICommandPolicyEngine>(),
    provider.GetRequiredService<IOperationPolicyEngine>(),
    provider.GetRequiredService<ICommandApprovalService>(),
    provider.GetRequiredService<IWorkspaceCategoryPolicyService>(),
    provider.GetRequiredService<NebulaRuntimeSettings>()));
builder.Services.AddScoped<ILearningEngine, LearningEngine>();
builder.Services.AddScoped<IKnowledgeQueryService, KnowledgeQueryService>();
builder.Services.AddScoped<ILearningFromExecutionService, LearningFromExecutionService>();
builder.Services.AddScoped<IPostTaskLearningService, PostTaskLearningService>();
builder.Services.AddScoped<IOutputVerificationService, OutputVerificationService>();
builder.Services.AddScoped<IErrorFixService, ErrorFixService>();
builder.Services.AddScoped<IEnvironmentValidator, EnvironmentValidator>();
builder.Services.AddScoped<IResultValidator, ResultValidator>();
builder.Services.AddScoped<IWorkspaceStackDetector, DeterministicStackDetector>();
builder.Services.AddScoped<IDeterministicVerificationService, DeterministicVerificationService>();
builder.Services.AddScoped<ITranslationService, TranslationService>();
builder.Services.AddScoped<IProjectTemplateCatalog, ProjectTemplateCatalog>();
builder.Services.AddScoped<IWorkspaceMapService, WorkspaceMapService>();
builder.Services.AddScoped<IProjectScaffolder, ProjectScaffolder>();
builder.Services.AddScoped<IProjectStackValidator, ProjectStackValidator>();
builder.Services.AddScoped<IPlannedPatchApplier, PlannedPatchApplier>();
builder.Services.AddScoped<IGitDiffService, GitDiffService>();
builder.Services.AddScoped<IGitService, GitService>();
builder.Services.AddScoped<ITestRunnerService, TestRunnerService>();
builder.Services.AddScoped<ISmokeTestService, SmokeTestService>();
builder.Services.AddScoped<IPortDetectionService, PortDetectionService>();
builder.Services.Configure<PullRequestOptions>(
    builder.Configuration.GetSection("Nebula:PullRequest"));
builder.Services.Configure<ScreenshotOptions>(
    builder.Configuration.GetSection("Nebula:Screenshot"));
builder.Services.AddScoped<IPullRequestService, PullRequestService>();
builder.Services.AddScoped<IMigrationService, MigrationService>();
builder.Services.AddScoped<IScreenshotService, ScreenshotService>();
builder.Services.AddHttpClient();
builder.Services.AddNebulaNetworkUsageTracking();
builder.Services.AddNebulaVoice(builder.Configuration);
builder.Services.AddNebulaPerception(builder.Configuration);
builder.Services.AddScoped<ICommandApprovalService, CommandApprovalService>();
builder.Services.AddScoped<IConversationContextService, ConversationContextService>();

builder.Services.AddAgentRunProcessing();

builder.Services.AddScoped<IAgentActionRunner>(provider => new AgentActionRunner(
    provider.GetRequiredService<ILlamaClient>(),
    provider.GetRequiredService<IShellExecutor>(),
    provider.GetRequiredService<IJsonExtractor>(),
    provider.GetRequiredService<Nebula.Agent.ILogger>(),
    commandRepository: provider.GetRequiredService<ICommandRepository>(),
    maxRetries:
        int.TryParse(builder.Configuration["NEBULA_MAX_ACTION_RETRIES"], out var runnerMaxRetries)
            ? runnerMaxRetries
            : 6,
    maxSteps:
        int.TryParse(builder.Configuration["NEBULA_MAX_ACTION_STEPS"], out var runnerMaxSteps)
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
    errorFixService: provider.GetService<IErrorFixService>(),
    environmentValidator: provider.GetService<IEnvironmentValidator>(),
    portDetectionService: provider.GetService<IPortDetectionService>(),
    smokeTestService: provider.GetService<ISmokeTestService>(),
    screenshotService: provider.GetService<IScreenshotService>(),
    episodeMemoryService: provider.GetRequiredService<NebulaEpisodeMemoryService>(),
    episodeRecallService: provider.GetRequiredService<NebulaEpisodeRecallService>(),
    semanticMemoryService: provider.GetRequiredService<NebulaSemanticMemoryService>(),
    proceduralMemoryService: provider.GetRequiredService<NebulaProceduralMemoryService>(),
    resultValidator: provider.GetService<IResultValidator>(),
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
builder.Services.AddScoped<IManager>(provider => new Manager(
    provider.GetRequiredService<ILlamaClient>(),
    provider.GetRequiredService<IShellExecutor>(),
    provider.GetRequiredService<IJsonExtractor>(),
    provider.GetRequiredService<Nebula.Agent.ILogger>(),
    commandRepository: provider.GetRequiredService<ICommandRepository>(),
    promptRepository: provider.GetRequiredService<IPromptRequestRepository>(),
    conversationMemoryRepository: provider.GetRequiredService<IConversationMemoryRepository>(),
    contextBuilder: provider.GetRequiredService<NebulaContextBuilder>(),
    maxActionRetries:
        int.TryParse(builder.Configuration["NEBULA_MAX_ACTION_RETRIES"], out var maxActionRetries)
            ? maxActionRetries
            : 6,
    maxActionSteps:
        int.TryParse(builder.Configuration["NEBULA_MAX_ACTION_STEPS"], out var maxActionSteps)
            ? maxActionSteps
            : 15,
    actionRunner: provider.GetRequiredService<IAgentActionRunner>(),
    conversationContextService: provider.GetRequiredService<IConversationContextService>(),
    commandPolicyEngine: provider.GetRequiredService<ICommandPolicyEngine>(),
    orchestrator: provider.GetRequiredService<IAgentRunOrchestrator>()));
builder.Services.AddCoronaTheming(CoronaThemes.Dark());

var app = builder.Build();

if (!webAuthOptions.Enabled)
{
    app.Logger.LogWarning(
        "Web authentication is disabled because {EnvironmentVariable} is not configured. " +
        "This is only allowed in Development; set a token before exposing the app.",
        WebAuthOptions.EnvironmentVariable);
}

await PostgresDatabaseInitializer.InitializeWithRetryAsync(app.Services, app.Lifetime.ApplicationStopping);

app.Services
    .GetRequiredService<DatabaseInitializationState>()
    .MarkReady();

using (var startupScope = app.Services.CreateScope())
{
    var llamaClient = startupScope.ServiceProvider.GetRequiredService<ILlamaClient>();
    await llamaClient.EnsureInstalledModelSelectedAsync();
}

if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseWhen(
    context => !context.Request.Path.StartsWithSegments("/api"),
    branch => branch.UseStatusCodePagesWithReExecute(
        "/not-found",
        createScopeForStatusCodePages: true));
app.UseHttpsRedirection();

if (webAuthOptions.Enabled)
{
    app.UseAuthentication();
    app.UseAuthorization();
}

app.UseAntiforgery();
app.MapNebulaHealthEndpoints();
app.MapStaticAssets().AllowAnonymous();
app.MapNebulaWebAuthEndpoints();

var researchSearchEndpoint = app.MapGet(
    "/api/research/search",
    async (
        string q,
        ISearchProvider searchProvider,
        NebulaRuntimeSettings runtimeSettings,
        WebResearchOptions webResearchOptions,
        CancellationToken cancellationToken) =>
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return Results.BadRequest(new
            {
                error = "Query string parameter 'q' is required."
            });
        }

        var providerName = string.IsNullOrWhiteSpace(
            runtimeSettings.WebResearchProvider)
            ? webResearchOptions.Provider
            : runtimeSettings.WebResearchProvider;
        var results = await searchProvider.SearchAsync(
            q,
            cancellationToken);

        return Results.Ok(new ResearchSearchResponse(
            q,
            results.Select(result => new ResearchSearchResult(
                providerName,
                result.Title,
                result.Url,
                result.Snippet,
                result.SearchScore)).ToList()));
    });

var screenshotKinds = new Dictionary<string, string>(
    StringComparer.OrdinalIgnoreCase)
{
    ["baseline"] = string.Empty,
    ["current"] = ".current",
    ["diff"] = ".diff"
};

var screenshotEndpoint = app.MapGet(
    "/api/screenshots/{kind}/{artifactId:guid}",
    async (
        string kind,
        Guid artifactId,
        IAgentRunStore agentRunStore,
        CancellationToken cancellationToken) =>
    {
        if (!screenshotKinds.TryGetValue(kind, out var suffix))
        {
            return Results.NotFound();
        }

        var artifact = await agentRunStore.GetArtifactAsync(
            artifactId,
            cancellationToken);
        if (artifact is null || string.IsNullOrWhiteSpace(artifact.Path))
        {
            return Results.NotFound();
        }

        var path = ResolveScreenshotPath(artifact.Path, suffix);
        if (path is null || !File.Exists(path))
        {
            return Results.NotFound();
        }

        return Results.File(path, "image/png");
    });

var capabilitiesEndpoint = app.MapGet(
    "/api/capabilities",
    async (
        INebulaCapabilityCatalog catalog,
        NebulaRuntimeSettings settings,
        CancellationToken cancellationToken) =>
    {
        var userId = string.IsNullOrWhiteSpace(settings.UserId)
            ? "default"
            : settings.UserId.Trim();
        var capabilities = await catalog.ListAsync(
            userId,
            settings.WorkspaceRoot,
            cancellationToken);
        return Results.Ok(capabilities);
    });

if (webAuthOptions.Enabled)
{
    researchSearchEndpoint.RequireAuthorization();
    screenshotEndpoint.RequireAuthorization();
    capabilitiesEndpoint.RequireAuthorization();
}

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(
        typeof(Nebula.App.Shared._Imports).Assembly,
        typeof(Nebula.App.Web.Client._Imports).Assembly);

app.Run();

static string? ResolveScreenshotPath(string artifactPath, string suffix)
{
    var fullPath = Path.GetFullPath(artifactPath);
    var marker =
        $"{Path.DirectorySeparatorChar}.nebula" +
        $"{Path.DirectorySeparatorChar}screenshots" +
        $"{Path.DirectorySeparatorChar}";
    var markerIndex = fullPath.IndexOf(marker, StringComparison.Ordinal);
    if (markerIndex < 0)
    {
        return null;
    }

    var root = fullPath[..(markerIndex + marker.Length - 1)];
    if (!PathContainment.IsUnder(fullPath, root) ||
        IsReparsePoint(root) ||
        IsReparsePoint(Directory.GetParent(root)?.FullName))
    {
        return null;
    }

    var directory = Path.GetDirectoryName(fullPath);
    if (string.IsNullOrWhiteSpace(directory))
    {
        return null;
    }

    var name = Path.GetFileNameWithoutExtension(
        Path.GetFileNameWithoutExtension(fullPath));
    if (string.IsNullOrWhiteSpace(name))
    {
        return null;
    }

    return Path.Combine(directory, $"{name}{suffix}.png");
}

static bool IsReparsePoint(string? path)
{
    if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
    {
        return true;
    }

    return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
}

public sealed record ResearchSearchResponse(
    string Query,
    IReadOnlyList<ResearchSearchResult> ProviderResults);

public sealed record ResearchSearchResult(
    string Provider,
    string Title,
    string Url,
    string Snippet,
    double Score);

internal static class RuntimeSettingsBinding
{
    public static SandboxMode ParseSandboxMode(string? value)
    {
        return Enum.TryParse<SandboxMode>(value, ignoreCase: true, out var mode)
            ? mode
            : SandboxMode.Disabled;
    }

    public static AutonomyProfile ParseAutonomyProfile(string? value)
    {
        return Enum.TryParse<AutonomyProfile>(value, ignoreCase: true, out var profile)
            ? profile
            : AutonomyProfile.Standard;
    }

    public static ProviderMode ParseProviderMode(string? value)
    {
        return Enum.TryParse<ProviderMode>(value, ignoreCase: true, out var providerMode)
            ? providerMode
            : ProviderMode.LocalPreferred;
    }

    public static List<string> ParseCategoryList(string? value)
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
}

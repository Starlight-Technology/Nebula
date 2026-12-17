using Corona.Theming;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using MongoDB.Bson;
using MongoDB.Driver;

using Nebula.Agent;
using Nebula.Autonomy;
using Nebula.Agent.Application;
using Nebula.Agent.Tools;
using Nebula.Agent.Application.Background;
using Nebula.Agent.Application.Events;
using Nebula.Agent.Data;
using Nebula.Agent.Infrastructure;
using Nebula.Agent.Infrastructure.Events;
using Nebula.Agent.Infrastructure.Execution;
using Nebula.Agent.Logging;
using Nebula.App.Shared.Setup;
using Nebula.App.Shared.State;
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
using Nebula.Core.MachineLearning;
using Nebula.Core.Memory;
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

namespace Nebula.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
            });

        builder.Services.AddMauiBlazorWebView();

        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new RedactingLoggerProvider(logging => logging.AddDebug()));

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
#endif

        builder.Services.AddSingleton<ILlamaClient>(_ => new LlamaClient());
        builder.Services.AddSingleton<IHostHardwareProbe>(_ => new HostHardwareProbe(
            commandRunner: new ProcessRuntimeCommandRunner()));

        var telemetryUrl = Environment.GetEnvironmentVariable("NEBULA_TELEMETRY_URL");
        if (!string.IsNullOrWhiteSpace(telemetryUrl))
        {
            builder.Services.AddSingleton<ITelemetrySource>(_ => new HttpTelemetrySource(telemetryUrl));
        }

        builder.Services.AddSingleton<ILlamaRuntimeTelemetryService, LlamaRuntimeTelemetryService>();
        builder.Services.AddSingleton<IRuntimeSetupAdvisor>(sp => new RuntimeSetupAdvisor(
            "Native app",
            sp.GetRequiredService<IHostHardwareProbe>()));
        builder.Services.AddSingleton<IOllamaUpdateService, OllamaUpdateService>();
        builder.Services.AddSingleton<IProjectDoctorService, ProjectDoctorService>();
        builder.Services.AddScoped(_ => new NebulaRuntimeSettings
        {
            MainModel =
                Environment.GetEnvironmentVariable("LLAMA_MODEL") ??
                Environment.GetEnvironmentVariable("OLLAMA_MODEL") ??
                string.Empty,
            LearningModel =
                Environment.GetEnvironmentVariable("LEARNING_MODEL") ??
                Environment.GetEnvironmentVariable("LLAMA_MODEL") ??
                Environment.GetEnvironmentVariable("OLLAMA_MODEL") ??
                string.Empty,
            WebResearchProvider =
                Environment.GetEnvironmentVariable("WebResearch__Provider") ??
                NebulaRuntimeSettings.DefaultWebResearchProvider,
            ResponseLanguageCode =
                Environment.GetEnvironmentVariable("NEBULA_RESPONSE_LANGUAGE_CODE") ??
                NebulaRuntimeSettings.DefaultLanguageCode,
            ResponseLanguageName =
                Environment.GetEnvironmentVariable("NEBULA_RESPONSE_LANGUAGE_NAME") ??
                NebulaRuntimeSettings.DefaultLanguageName,
            AutoApproveCommands =
                bool.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_AUTO_APPROVE_COMMANDS"),
                    out var autoApproveCommands) &&
                autoApproveCommands,
            AutoApproveCommandsConfigured =
                bool.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_AUTO_APPROVE_COMMANDS"),
                    out var autoApproveCommandsConfigured),
            AutoApproveCategories = ParseCategoryList(
                Environment.GetEnvironmentVariable("NEBULA_AUTO_APPROVE_CATEGORIES")),
            RequireDeterministicVerification =
                !bool.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_REQUIRE_DETERMINISTIC_VERIFICATION"),
                    out var requireVerification) ||
                requireVerification,
            CommandTimeoutSeconds =
                int.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_COMMAND_TIMEOUT_SECONDS"),
                    out var commandTimeout) && commandTimeout >= 0
                    ? commandTimeout
                    : 0,
            ScriptTimeoutSeconds =
                int.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_SCRIPT_TIMEOUT_SECONDS"),
                    out var scriptTimeout) && scriptTimeout >= 0
                    ? scriptTimeout
                    : 0,
            MaxVerificationRetries =
                int.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_MAX_VERIFICATION_RETRIES"),
                    out var maxVerificationRetries) && maxVerificationRetries > 0
                    ? maxVerificationRetries
                    : 2,
            WorkspaceRoot =
                Environment.GetEnvironmentVariable("NEBULA_WORKSPACE_ROOT") ??
                string.Empty,
            UserId =
                Environment.GetEnvironmentVariable("NEBULA_USER_ID") ??
                string.Empty,
            AutonomyProfile =
                Enum.TryParse<AutonomyProfile>(
                    Environment.GetEnvironmentVariable("NEBULA_AUTONOMY_PROFILE"),
                    ignoreCase: true,
                    out var autonomyProfile)
                    ? autonomyProfile
                    : AutonomyProfile.Standard,
            ProviderMode =
                Enum.TryParse<ProviderMode>(
                    Environment.GetEnvironmentVariable("NEBULA_PROVIDER_MODE"),
                    ignoreCase: true,
                    out var providerMode)
                    ? providerMode
                    : NebulaRuntimeSettings.GetDefaultProviderModeForProfile(
                        Enum.TryParse<AutonomyProfile>(
                            Environment.GetEnvironmentVariable("NEBULA_AUTONOMY_PROFILE"),
                            ignoreCase: true,
                            out var profile)
                            ? profile
                            : AutonomyProfile.Standard),
            SandboxMode =
                Enum.TryParse<SandboxMode>(
                    Environment.GetEnvironmentVariable("NEBULA_SANDBOX_MODE"),
                    ignoreCase: true,
                    out var sandboxMode)
                    ? sandboxMode
                    : SandboxMode.Disabled,
            SandboxModeFloor =
                Enum.TryParse<SandboxMode>(
                    Environment.GetEnvironmentVariable("NEBULA_SANDBOX_MODE"),
                    ignoreCase: true,
                    out var sandboxModeFloor)
                    ? sandboxModeFloor
                    : SandboxMode.Disabled,
            SandboxRuntime =
                NebulaRuntimeSettings.ParseSandboxRuntime(
                    Environment.GetEnvironmentVariable("NEBULA_SANDBOX_RUNTIME")),
            SandboxImage =
                Environment.GetEnvironmentVariable("NEBULA_SANDBOX_IMAGE") ??
                "mcr.microsoft.com/powershell:lts",
            SandboxMemoryLimitMb =
                long.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_SANDBOX_MEMORY_LIMIT_MB"),
                    out var sandboxMemoryLimitMb) && sandboxMemoryLimitMb > 0
                    ? sandboxMemoryLimitMb
                    : 0,
            SandboxCpuLimit =
                double.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_SANDBOX_CPU_LIMIT"),
                    out var sandboxCpuLimit) && sandboxCpuLimit > 0
                    ? sandboxCpuLimit
                    : 0,
            SmokeTestEnabled =
                !bool.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_SMOKE_TEST_ENABLED"),
                    out var smokeTestEnabled) ||
                smokeTestEnabled,
            SmokeTestTimeoutSeconds =
                int.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_SMOKE_TEST_TIMEOUT_SECONDS"),
                    out var smokeTestTimeout) && smokeTestTimeout > 0
                    ? smokeTestTimeout
                    : NebulaRuntimeSettings.DefaultSmokeTestTimeoutSeconds,
            ScreenshotEnabled =
                !bool.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_SCREENSHOT_ENABLED"),
                    out var screenshotEnabled) ||
                screenshotEnabled,
            ScreenshotDiffThresholdPercent =
                double.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_SCREENSHOT_DIFF_THRESHOLD"),
                    out var screenshotDiffThreshold) && screenshotDiffThreshold >= 0
                    ? screenshotDiffThreshold
                    : 0.1,
            ScreenshotCaptureDelayMs =
                int.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_SCREENSHOT_CAPTURE_DELAY_MS"),
                    out var screenshotCaptureDelay) && screenshotCaptureDelay >= 0
                    ? screenshotCaptureDelay
                    : 1000
        });
        builder.Services.AddScoped<NebulaWorkspaceState>();
        builder.Services.AddSingleton<DatabaseInitializationState>();
        builder.Services.AddSingleton<MauiDatabaseInitializationService>();
        builder.Services.AddSingleton<IShellExecutor, ShellExecutor>();
        builder.Services.AddSingleton<ISandboxRuntimeLocator, SandboxRuntimeLocator>();
        builder.Services.AddSingleton<ICommandSandbox>(provider =>
            new DockerCommandSandbox(
                (IResolvedCommandExecutor)provider.GetRequiredService<IShellExecutor>(),
                provider.GetRequiredService<NebulaRuntimeSettings>(),
                provider.GetRequiredService<ISandboxRuntimeLocator>()));
        builder.Services.AddSingleton<IRuntimeCommandEnvironmentDetector, RuntimeCommandEnvironmentDetector>();
        builder.Services.AddSingleton<ICommandIntentParser, CommandIntentParser>();
        builder.Services.AddSingleton<ICommandResolver, CommandResolver>();
        builder.Services.AddSingleton<IOperationKindDetector, OperationKindDetector>();
        builder.Services.AddSingleton<IExecutionEvidenceCollector, ExecutionEvidenceCollector>();
        builder.Services.AddSingleton<IFileWriteSafetyClassifier>(provider =>
            new FileWriteSafetyClassifier(
                ReferenceWorkspace.Resolve(
                    provider.GetRequiredService<NebulaRuntimeSettings>().WorkspaceRoot).Root));
        builder.Services.AddSingleton<IScriptContentSafetyClassifier, ScriptContentSafetyClassifier>();
        builder.Services.AddSingleton<IJsonExtractor, JsonExtractor>();
        builder.Services.AddSingleton<Agent.ILogger, ConsoleLogger>();
        builder.Services.AddSingleton<DeterministicCommandClassifier>(provider =>
            new DeterministicCommandClassifier(
                ReferenceWorkspace.Resolve(
                    provider.GetRequiredService<NebulaRuntimeSettings>().WorkspaceRoot).Root,
                provider.GetRequiredService<IScriptContentSafetyClassifier>()));
        builder.Services.AddScoped<MlNetCommandClassifier>(provider =>
            new MlNetCommandClassifier(
                provider.GetRequiredService<IMlModelStore>(),
                builder.Configuration[
                    "Nebula:CommandSafety:FallbackModelPath"] ??
                    Environment.GetEnvironmentVariable(
                        "COMMAND_SAFETY_MODEL"),
                provider.GetRequiredService<Agent.ILogger>().Log));
        builder.Services.AddScoped<ICommandClassifier>(provider =>
            new CompositeCommandClassifier(
                provider.GetRequiredService<DeterministicCommandClassifier>(),
                provider.GetRequiredService<MlNetCommandClassifier>()));
        builder.Services.AddScoped<ICommandPolicyEngine>(provider =>
            new CommandPolicyEngine(
                provider.GetRequiredService<ICommandClassifier>(),
                provider.GetRequiredService<Agent.ILogger>().Log));
        builder.Services.AddScoped<IOperationPolicyEngine>(provider =>
            new OperationPolicyEngine(
                provider.GetRequiredService<ICommandPolicyEngine>(),
                provider.GetRequiredService<Agent.ILogger>().Log));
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
                Environment.GetEnvironmentVariable("KNOWLEDGE_CLASSIFIER_MODEL"),
                provider.GetRequiredService<Agent.ILogger>().Log));
        builder.Services.AddSingleton<IKnowledgeScoreEngine, KnowledgeScoreEngine>();
        builder.Services.AddSingleton<IKnowledgeAutomationPolicy, KnowledgeAutomationPolicy>();
        builder.Services.AddHttpClient<ILearningSourceReader, LearningSourceReader>();
        builder.Services.AddScoped<IKnowledgeExtractor>(provider =>
            new LlamaKnowledgeExtractor(
                provider.GetRequiredService<ILlamaClient>(),
                provider.GetRequiredService<IJsonExtractor>(),
                provider.GetRequiredService<NebulaRuntimeSettings>(),
                fallbackExtractor: new KnowledgeExtractor(),
                log: provider.GetRequiredService<Agent.ILogger>().Log));
        builder.Services.AddScoped<ISafeExperimentRunner, SafeExperimentRunner>();
        builder.Services.AddSingleton<IBackgroundTaskQueue, BackgroundTaskQueue>();
        builder.Services.AddHostedService<BackgroundTaskHostedService>();
        builder.Services.AddSingleton<IConversationMemoryStore, InMemoryConversationMemoryRepository>();
        builder.Services.AddScoped<NebulaContextBuilder>();
        builder.Services.AddScoped<IConversationContextService, ConversationContextService>();

        var mongoConn = Environment.GetEnvironmentVariable("MONGO_CONNECTION")
            ?? "mongodb://admin:password@localhost:27017/nebula?authSource=admin";
        var mongoDb = Environment.GetEnvironmentVariable("MONGO_DATABASE") ?? "nebula";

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

        var pgConn = Environment.GetEnvironmentVariable("POSTGRES_CONNECTION")
            ?? "Host=localhost;Database=nebula;Username=postgres;Password=postgres123";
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
        builder.Services.AddSingleton<INebulaComputerProcessSupervisor>(provider =>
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
        builder.Services.AddScoped<ICommandApprovalService, CommandApprovalService>();

        builder.Services.AddAgentRunProcessing();

        builder.Services.AddScoped<IAgentActionRunner>(provider => new AgentActionRunner(
            provider.GetRequiredService<ILlamaClient>(),
            provider.GetRequiredService<IShellExecutor>(),
            provider.GetRequiredService<IJsonExtractor>(),
            provider.GetRequiredService<Agent.ILogger>(),
            commandRepository: provider.GetRequiredService<ICommandRepository>(),
            maxRetries:
                int.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_MAX_ACTION_RETRIES"),
                    out var runnerMaxRetries)
                    ? runnerMaxRetries
                    : 6,
            maxSteps:
                int.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_MAX_ACTION_STEPS"),
                    out var runnerMaxSteps)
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
            provider.GetRequiredService<Agent.ILogger>(),
            commandRepository: provider.GetRequiredService<ICommandRepository>(),
            promptRepository: provider.GetRequiredService<IPromptRequestRepository>(),
            conversationMemoryRepository: provider.GetRequiredService<IConversationMemoryRepository>(),
            contextBuilder: provider.GetRequiredService<NebulaContextBuilder>(),
            maxActionRetries:
                int.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_MAX_ACTION_RETRIES"),
                    out var maxActionRetries)
                    ? maxActionRetries
                    : 6,
            maxActionSteps:
                int.TryParse(
                    Environment.GetEnvironmentVariable("NEBULA_MAX_ACTION_STEPS"),
                    out var maxActionSteps)
                    ? maxActionSteps
                    : 15,
            actionRunner: provider.GetRequiredService<IAgentActionRunner>(),
            conversationContextService: provider.GetRequiredService<IConversationContextService>(),
            commandPolicyEngine: provider.GetRequiredService<ICommandPolicyEngine>(),
            orchestrator: provider.GetRequiredService<IAgentRunOrchestrator>()));

        builder.Services.AddCoronaTheming(CoronaThemes.Dark());

        var app = builder.Build();

        app.Services
            .GetRequiredService<MauiDatabaseInitializationService>()
            .Start();

        var llamaClient = app.Services.GetRequiredService<ILlamaClient>();
        _ = llamaClient.EnsureInstalledModelSelectedAsync();

        return app;
    }

    private static List<string> ParseCategoryList(string? value)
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

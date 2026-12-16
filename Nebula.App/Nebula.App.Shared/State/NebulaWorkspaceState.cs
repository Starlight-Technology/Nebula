using Corona.Components.Enums;

using Microsoft.JSInterop;

using Nebula.Agent;
using Nebula.Agent.Application;
using Nebula.Agent.Data;
using Nebula.App.Shared.Setup;
using Nebula.Core.Agent;
using Nebula.Core.Configuration;
using Nebula.Core.Execution;
using Nebula.Core.Interactions;
using Nebula.Core.Memory;
using Nebula.Core.Operations;
using Nebula.Core.Projects;
using Nebula.Core.Safety;
using Nebula.Llama.Client;
using Nebula.Runner;

using System.Text.Json;

namespace Nebula.App.Shared.State;

public sealed class NebulaWorkspaceState(
    IManager manager,
    ILlamaClient llamaClient,
    IRuntimeSetupAdvisor runtimeSetupAdvisor,
    IJSRuntime jsRuntime,
    NebulaRuntimeSettings runtimeSettings,
    IConversationMemoryRepository? conversationMemoryRepository = null,
    IOllamaUpdateService? ollamaUpdateService = null,
    IProjectDoctorService? projectDoctorService = null,
    IAgentRunStore? agentRunStore = null,
    ICommandRepository? commandRepository = null,
    ICommandAllowlistService? commandAllowlistService = null,
    IWorkspaceCategoryPolicyService? workspaceCategoryPolicyService = null,
    IPolicySimulator? policySimulator = null,
    IUserMemoryService? userMemoryService = null,
    Core.Agent.IGitService? gitService = null,
    Nebula.Runner.IShellExecutor? shellExecutor = null,
    ISandboxSettingsStore? sandboxSettingsStore = null) : IDisposable, IAsyncDisposable
{
    private const string QuickSettingsStorageKey = "nebula.quick-settings.v1";

    private const int ConversationHistoryLimit = 50;
    private const int ConversationHistoryMessageLimit = 400;

    private readonly List<ConversationEntryViewModel> turns = [];
    private readonly List<LlamaPullProgress> pullUpdates = [];

    private IJSObjectReference? environmentModule;
    private CancellationTokenSource? activeTurnCancellationSource;
    private bool settingsLoaded;
    private bool sandboxInheritedFromGlobal;
    private string sandboxSettingsOrigin = "server";
    private bool isDisposed;

    private readonly Core.Agent.IGitService? _gitService = gitService;
    private readonly Nebula.Runner.IShellExecutor? _shellExecutor = shellExecutor;

    public event Action? Changed;

    public Core.Agent.IGitService? GitService => _gitService;
    public Nebula.Runner.IShellExecutor? ShellExecutor => _shellExecutor;

    public IReadOnlyList<string> StarterPrompts { get; } =
    [
        "Resuma este projeto e destaque os modulos principais",
        "Explique a diferenca entre os modos Conversa e Agente",
        "Liste os riscos tecnicos mais importantes desta solucao",
        "Sugira um modelo melhor para tarefas de codigo neste projeto"
    ];

    public IReadOnlyList<SuggestedModelOption> SuggestedModels { get; } =
    [
        new("qwen3:8b", "Equilibrado para conversa, codigo e automacao local."),
        new("deepseek-r1:8b", "Mais foco em raciocinio passo a passo."),
        new("llama3.1:8b", "Boa opcao geral para chat e tarefas tecnicas."),
        new("phi4-mini", "Opcao leve para maquinas locais mais modestas.")
    ];

    public IReadOnlyList<AccelerationProfileOption> AccelerationProfiles { get; } =
    [
        new(
            "cpu",
            "CPU",
            "Modo padrao, sem dependencias extras de driver ou passthrough.",
            "docker compose up -d",
            "Seguro",
            CoronaColorSemantic.Neutral),
        new(
            "nvidia",
            "NVIDIA CUDA",
            "Perfil recomendado para Linux e Windows com WSL2 quando o host ja usa NVIDIA Container Toolkit.",
            "docker compose -f docker-compose.yml -f docker-compose.nvidia.yml up -d",
            "Estavel",
            CoronaColorSemantic.Success),
        new(
            "amd",
            "AMD ROCm",
            "Perfil para Linux com `ollama/ollama:rocm` e dispositivos `/dev/kfd` + `/dev/dri` expostos ao container.",
            "docker compose -f docker-compose.yml -f docker-compose.amd.yml up -d",
            "Linux",
            CoronaColorSemantic.Warning),
        new(
            "intel",
            "Intel Vulkan",
            "Perfil experimental via Vulkan. Tambem pode servir como fallback para outras GPUs com driver Vulkan funcional.",
            "docker compose -f docker-compose.yml -f docker-compose.intel.yml up -d",
            "Experimental",
            CoronaColorSemantic.Warning)
    ];

    public IReadOnlyList<ResponseLanguageOption> ResponseLanguages { get; } =
    [
        new("pt-BR", "Portugues (Brasil)"),
        new("en-US", "English (United States)"),
        new("es-ES", "Espanol"),
        new("fr-FR", "Francais"),
        new("de-DE", "Deutsch"),
        new("it-IT", "Italiano")
    ];

    public IReadOnlyList<WebResearchProviderOption> WebResearchProviders { get; } =
    [
        new("Free", "Automatico gratuito", "Documentacao direta, SearXNG e fallback para Bing HTML."),
        new("DirectDocumentation", "Documentacao direta", "Usa apenas fontes oficiais conhecidas pelo Nebula."),
        new("SearXng", "SearXNG", "Pesquisa gratuita em instancia local/self-hosted."),
        new("BingHtml", "Bing HTML", "Pesquisa publica sem chave de API."),
        new("Brave", "Brave Search", "Requer WebResearch:ApiKey configurada no servidor."),
        new("Disabled", "Desativado", "Impede pesquisa web e aprendizado por fontes externas.")
    ];

    public IReadOnlyList<ConversationEntryViewModel> Turns => turns;

    public IReadOnlyList<ConversationSummary> ConversationHistory { get; private set; } = [];

    public bool IsHistoryLoading { get; private set; }

    public string? HistoryFeedback { get; private set; }

    public bool HasConversationHistory => ConversationHistory.Count > 0;

    public Guid ActiveConversationId => manager.ActiveConversationId;

    public IReadOnlyList<LlamaPullProgress> PullUpdates => pullUpdates;

    public NebulaRuntimeSettings RuntimeSettings => runtimeSettings;
    public string UserMemoryUserId =>
        userMemoryService?.DefaultUserId
        ?? (string.IsNullOrWhiteSpace(runtimeSettings.UserId) ? "default" : runtimeSettings.UserId);

    public QuickSettingsDraft QuickSettings { get; } = new()
    {
        MainModel = string.IsNullOrWhiteSpace(runtimeSettings.MainModel)
            ? llamaClient.SelectedModel
            : runtimeSettings.MainModel,
        LearningModel = string.IsNullOrWhiteSpace(runtimeSettings.LearningModel)
            ? llamaClient.SelectedModel
            : runtimeSettings.LearningModel,
        WebResearchProvider = runtimeSettings.WebResearchProvider,
        AccelerationProfile = runtimeSettings.AccelerationProfile,
        ResponseLanguageCode = runtimeSettings.ResponseLanguageCode,
        WorkspaceRoot = runtimeSettings.WorkspaceRoot,
        UserId = runtimeSettings.UserId,
        AutonomyProfile = FormatAutonomyProfile(runtimeSettings.AutonomyProfile),
        ProviderMode = runtimeSettings.ProviderMode,
        AutoApproveCommands = runtimeSettings.EffectiveAutoApproveCommands,
        AutoApproveCommandsConfigured = runtimeSettings.AutoApproveCommandsConfigured,
        CompactMode = runtimeSettings.CompactMode,
        SmokeTestEnabled = runtimeSettings.SmokeTestEnabled,
        SmokeTestTimeoutSeconds = runtimeSettings.SmokeTestTimeoutSeconds,
        ScreenshotEnabled = runtimeSettings.ScreenshotEnabled,
        ScreenshotDiffThresholdPercent = runtimeSettings.ScreenshotDiffThresholdPercent,
        ScreenshotViewportsText = runtimeSettings.ScreenshotViewportsText,
        ScreenshotCaptureDelayMs = runtimeSettings.ScreenshotCaptureDelayMs,
        SandboxMode = FormatSandboxMode(runtimeSettings.SandboxMode),
        SandboxImage = runtimeSettings.SandboxImage,
        SandboxMemoryLimitMb = runtimeSettings.SandboxMemoryLimitMb,
        SandboxCpuLimit = runtimeSettings.SandboxCpuLimit,
        SandboxScope = string.IsNullOrWhiteSpace(runtimeSettings.WorkspaceRoot)
            ? "global"
            : "workspace"
    };

    public LlamaRuntimeState? RuntimeState { get; private set; }

    public RuntimeSetupRecommendation? SetupRecommendation { get; private set; }

    public ClientEnvironmentProbe? EnvironmentProbe { get; private set; }

    public string ComposerText { get; set; } = string.Empty;

    public string LearningSourceFilePathsText { get; set; } = string.Empty;

    public string LearningSourceUrlsText { get; set; } = string.Empty;

    public InteractionMode SelectedInteractionMode { get; private set; } = InteractionMode.Chat;

    public string ModelInstallText { get; set; } = string.Empty;

    public string? ModelFeedback { get; private set; }

    public string? OllamaServerVersion { get; private set; }

    public bool IsUpdatingOllama { get; private set; }

    public IReadOnlyList<string> OllamaUpdateOutput { get; private set; } = [];

    public ProjectDiagnosticReport? ProjectDiagnostic { get; private set; }

    public bool IsRunningProjectDoctor { get; private set; }

    public string? ProjectDoctorFeedback { get; private set; }

    public IReadOnlyList<AgentRun> AgentRuns { get; private set; } = [];

    public AgentRun? SelectedAgentRun { get; private set; }

    public bool IsLoadingAgentRuns { get; private set; }

    public string? AgentRunsFeedback { get; private set; }

    public string AllowlistCommandText { get; set; } = string.Empty;

    public IReadOnlyList<string> WorkspaceAllowlistCommands { get; private set; } = [];

    public bool IsLoadingAllowlist { get; private set; }

    public string? AllowlistFeedback { get; private set; }

    public string WorkspaceCategoryText { get; set; } = string.Empty;

    public IReadOnlyList<string> WorkspaceAutoApproveCategories { get; private set; } = [];

    public bool IsLoadingWorkspaceCategories { get; private set; }

    public string? WorkspaceCategoriesFeedback { get; private set; }

    public string UserLanguagePreference { get; set; } = "pt-BR";

    public string UserDetailPreference { get; set; } = "normal";

    public string UserAutonomyPreference { get; set; } = "normal";

    public string UserStylePreference { get; set; } = "direto";

    public string? UserPreferencesFeedback { get; private set; }

    public string PolicySimulatorText { get; set; } = string.Empty;

    public PolicySimulationResult? PolicySimulation { get; private set; }

    public bool IsSimulatingPolicy { get; private set; }

    public string? PolicySimulationError { get; private set; }

    public string? EnvironmentDetectionError { get; private set; }

    public string? SettingsFeedback { get; private set; }

    public bool IsSending { get; private set; }

    public bool IsRefreshingRuntime { get; private set; }

    public bool IsInstallingModel { get; private set; }

    public bool IsDetectingEnvironment { get; private set; }

    public bool IsLoadingSettings { get; private set; }

    public bool IsSavingSettings { get; private set; }

    public bool IsSandboxInheritedFromGlobal => sandboxInheritedFromGlobal;

    public string SandboxSettingsOrigin => sandboxSettingsOrigin;

    public bool IsSandboxModeLockedForSelectedProfile =>
        RuntimeSettings.SandboxModeFloor == SandboxMode.Docker &&
        ParseAutonomyProfile(QuickSettings.AutonomyProfile) is
            AutonomyProfile.Conservative or AutonomyProfile.Standard;

    public string SandboxPolicyHint
    {
        get
        {
            if (IsSandboxModeLockedForSelectedProfile)
            {
                return "O perfil atual exige o sandbox Docker configurado no servidor e nao permite desativa-lo.";
            }

            if (RuntimeSettings.SandboxModeFloor == SandboxMode.Docker &&
                ParseAutonomyProfile(QuickSettings.AutonomyProfile) is
                    AutonomyProfile.Autonomous or AutonomyProfile.Lab)
            {
                return "Este perfil pode desativar o sandbox, mas isso reduz o isolamento configurado no servidor.";
            }

            return "O modo Docker exige o binario docker disponivel no host. Comandos elegiveis rodam sem rede e sem privilegios.";
        }
    }

    public bool IsRuntimeOnline => RuntimeState?.IsAvailable == true;

    public bool CanSend => !IsSending && !string.IsNullOrWhiteSpace(ComposerText);

    public bool CanLearnFromSources =>
        !IsSending &&
        (!string.IsNullOrWhiteSpace(LearningSourceFilePathsText) ||
         !string.IsNullOrWhiteSpace(LearningSourceUrlsText));

    public bool IsModelBusy => IsRefreshingRuntime || IsInstallingModel || IsSending;

    public bool CanInstallModel => !IsModelBusy && !string.IsNullOrWhiteSpace(ModelInstallText);

    public string ActiveModelName => RuntimeState?.SelectedModel ?? llamaClient.SelectedModel;

    public string LlamaUrl => llamaClient.LlamaUrl;

    public int InstalledModelCount => RuntimeState?.InstalledModels.Count ?? 0;

    /// <summary>
    /// The effective reference workspace folder the agent works on. Resolves
    /// the configured workspace root (creating the folder when missing) and
    /// falls back to a fresh empty workspace when nothing is configured.
    /// </summary>
    public ReferenceWorkspace ResolvedWorkspace =>
        ReferenceWorkspace.Resolve(
            QuickSettings.WorkspaceRoot,
            ActiveConversationId);

    public async Task EnsureRuntimeAsync()
    {
        if (RuntimeState is null)
        {
            await RefreshRuntimeAsync();
        }
    }

    public async Task SendAsync()
    {
        await SubmitPromptAsync(ComposerText);
    }

    public async Task SendDryRunAsync()
    {
        await SubmitDryRunAsync(ComposerText);
    }

    public async Task SendStarterAsync(string prompt)
    {
        await SubmitPromptAsync(prompt);
    }

    public async Task LearnFromSourcesAsync()
    {
        if (!CanLearnFromSources)
        {
            return;
        }

        var prompt = BuildLearningSourcesPrompt();
        var previousMode = SelectedInteractionMode;
        SelectedInteractionMode = InteractionMode.Agent;
        await SubmitPromptAsync(prompt);
        SelectedInteractionMode = previousMode;
        LearningSourceFilePathsText = string.Empty;
        LearningSourceUrlsText = string.Empty;
        NotifyChanged();
    }

    public async Task EnsureSettingsLoadedAsync()
    {
        if (settingsLoaded || IsLoadingSettings)
        {
            return;
        }

        IsLoadingSettings = true;
        SettingsFeedback = null;
        NotifyChanged();

        try
        {
            var serverSandboxMode = RuntimeSettings.SandboxMode;
            var serverSandboxImage = RuntimeSettings.SandboxImage;
            var serverSandboxMemoryLimitMb = RuntimeSettings.SandboxMemoryLimitMb;
            var serverSandboxCpuLimit = RuntimeSettings.SandboxCpuLimit;
            var usedLocalSandbox = false;
            var localSandboxScope = string.Empty;

            try
            {
                var json = await jsRuntime.InvokeAsync<string?>(
                    "localStorage.getItem",
                    QuickSettingsStorageKey);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var snapshot = JsonSerializer.Deserialize<NebulaRuntimeSettingsSnapshot>(json);
                    if (snapshot is not null)
                    {
                        RuntimeSettings.Apply(snapshot);
                        if (snapshot.SandboxConfigured)
                        {
                            usedLocalSandbox = true;
                            localSandboxScope = snapshot.SandboxScope;
                        }
                        else
                        {
                            RuntimeSettings.SandboxMode = serverSandboxMode;
                            RuntimeSettings.SandboxImage = serverSandboxImage;
                            RuntimeSettings.SandboxMemoryLimitMb = serverSandboxMemoryLimitMb;
                            RuntimeSettings.SandboxCpuLimit = serverSandboxCpuLimit;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is JSException or InvalidOperationException or JsonException)
            {
                SettingsFeedback =
                    "Nao consegui carregar as preferencias locais. Tentando a configuracao persistida.";
            }

            if (string.IsNullOrWhiteSpace(RuntimeSettings.MainModel))
            {
                RuntimeSettings.MainModel = llamaClient.SelectedModel;
            }

            if (string.IsNullOrWhiteSpace(RuntimeSettings.LearningModel))
            {
                RuntimeSettings.LearningModel = RuntimeSettings.MainModel;
            }

            var workspace = RuntimeSettings.WorkspaceRoot?.Trim() ?? string.Empty;
            var usedDatabaseSandbox = false;
            if (sandboxSettingsStore is not null)
            {
                try
                {
                    var stored = await sandboxSettingsStore.GetEffectiveAsync(
                        NormalizeSandboxUserId(RuntimeSettings.UserId),
                        workspace);
                    if (stored is not null)
                    {
                        usedDatabaseSandbox = true;
                        RuntimeSettings.SandboxMode = stored.Mode;
                        RuntimeSettings.SandboxImage = stored.Image;
                        RuntimeSettings.SandboxMemoryLimitMb = stored.MemoryLimitMb;
                        RuntimeSettings.SandboxCpuLimit = stored.CpuLimit;
                        sandboxInheritedFromGlobal =
                            stored.Workspace.Length == 0 && workspace.Length > 0;
                        sandboxSettingsOrigin = stored.Workspace.Length == 0
                            ? "global"
                            : "workspace";
                        QuickSettings.SandboxScope = stored.Workspace.Length == 0
                            ? "global"
                            : "workspace";
                    }
                }
                catch (Exception)
                {
                    SettingsFeedback =
                        "Nao consegui carregar o sandbox persistido. Usando a configuracao local.";
                }
            }

            if (!usedDatabaseSandbox)
            {
                sandboxInheritedFromGlobal = false;
                sandboxSettingsOrigin = usedLocalSandbox ? "local" : "server";
                QuickSettings.SandboxScope = usedLocalSandbox
                    ? NormalizeSandboxScope(localSandboxScope, workspace)
                    : workspace.Length == 0
                        ? "global"
                        : "workspace";
            }

            RuntimeSettings.SandboxMode = NebulaRuntimeSettings.ResolveSandboxMode(
                RuntimeSettings.AutonomyProfile,
                RuntimeSettings.SandboxModeFloor,
                RuntimeSettings.SandboxMode);
            RuntimeSettings.SandboxImage = NebulaRuntimeSettings.NormalizeSandboxImage(
                RuntimeSettings.SandboxImage);
            RuntimeSettings.SandboxMemoryLimitMb = Math.Max(0, RuntimeSettings.SandboxMemoryLimitMb);
            RuntimeSettings.SandboxCpuLimit = Math.Max(0, RuntimeSettings.SandboxCpuLimit);

            SyncQuickSettingsDraft();
            await ApplyConfiguredMainModelAsync();
            settingsLoaded = true;
        }
        finally
        {
            IsLoadingSettings = false;
            NotifyChanged();
        }
    }

    public async Task SaveQuickSettingsAsync()
    {
        if (IsSavingSettings)
        {
            return;
        }

        IsSavingSettings = true;
        SettingsFeedback = null;
        NotifyChanged();

        try
        {
            var language = ResponseLanguages.FirstOrDefault(option =>
                    option.Code.Equals(
                        QuickSettings.ResponseLanguageCode,
                        StringComparison.OrdinalIgnoreCase))
                ?? ResponseLanguages[0];
            var profile = ParseAutonomyProfile(QuickSettings.AutonomyProfile);
            var requestedSandboxMode = ParseSandboxMode(QuickSettings.SandboxMode);
            var effectiveSandboxMode = NebulaRuntimeSettings.ResolveSandboxMode(
                profile,
                RuntimeSettings.SandboxModeFloor,
                requestedSandboxMode);
            var workspace = QuickSettings.WorkspaceRoot?.Trim() ?? string.Empty;
            var sandboxScope = NormalizeSandboxScope(QuickSettings.SandboxScope, workspace);
            var sandboxWorkspace = sandboxScope == "global" ? string.Empty : workspace;
            var sandboxUserId = NormalizeSandboxUserId(QuickSettings.UserId);
            var sandboxImage = NebulaRuntimeSettings.NormalizeSandboxImage(
                QuickSettings.SandboxImage);
            var sandboxMemoryLimitMb = Math.Max(0, QuickSettings.SandboxMemoryLimitMb);
            var sandboxCpuLimit = Math.Max(0, QuickSettings.SandboxCpuLimit);

            var snapshot = new NebulaRuntimeSettingsSnapshot
            {
                MainModel = NormalizeModelSetting(
                    QuickSettings.MainModel,
                    llamaClient.SelectedModel),
                LearningModel = NormalizeModelSetting(
                    QuickSettings.LearningModel,
                    QuickSettings.MainModel),
                WebResearchProvider = QuickSettings.WebResearchProvider,
                AccelerationProfile = QuickSettings.AccelerationProfile,
                ResponseLanguageCode = language.Code,
                ResponseLanguageName = language.Name,
                AutoApproveCommands = QuickSettings.AutoApproveCommands,
                AutoApproveCommandsConfigured = QuickSettings.AutoApproveCommandsConfigured,
                AutoApproveCategories = RuntimeSettings.AutoApproveCategories.ToList(),
                WorkspaceRoot = workspace,
                UserId = QuickSettings.UserId?.Trim() ?? string.Empty,
                AutonomyProfile = profile,
                ProviderMode = QuickSettings.ProviderMode,
                RequireDeterministicVerification = RuntimeSettings.RequireDeterministicVerification,
                CommandTimeoutSeconds = RuntimeSettings.CommandTimeoutSeconds,
                ScriptTimeoutSeconds = RuntimeSettings.ScriptTimeoutSeconds,
                MaxVerificationRetries = RuntimeSettings.MaxVerificationRetries,
                MaxConsecutiveErrorRetries = RuntimeSettings.MaxConsecutiveErrorRetries,
                EnableResultValidation = RuntimeSettings.EnableResultValidation,
                EnableEnvironmentValidation = RuntimeSettings.EnableEnvironmentValidation,
                SandboxMode = effectiveSandboxMode,
                SandboxConfigured = true,
                SandboxScope = sandboxScope,
                SandboxImage = sandboxImage,
                SandboxMemoryLimitMb = sandboxMemoryLimitMb,
                SandboxCpuLimit = sandboxCpuLimit,
                CompactMode = QuickSettings.CompactMode,
                SmokeTestEnabled = QuickSettings.SmokeTestEnabled,
                SmokeTestTimeoutSeconds = Math.Max(1, QuickSettings.SmokeTestTimeoutSeconds),
                ScreenshotEnabled = QuickSettings.ScreenshotEnabled,
                ScreenshotDiffThresholdPercent = QuickSettings.ScreenshotDiffThresholdPercent,
                ScreenshotViewports = ParseScreenshotViewports(
                    QuickSettings.ScreenshotViewportsText,
                    RuntimeSettings.ScreenshotViewports),
                ScreenshotCaptureDelayMs = Math.Max(0, QuickSettings.ScreenshotCaptureDelayMs)
            };

            RuntimeSettings.Apply(snapshot);

            string? persistenceWarning = null;
            if (sandboxSettingsStore is not null)
            {
                try
                {
                    if (sandboxScope == "global" && workspace.Length > 0)
                    {
                        await sandboxSettingsStore.DeleteAsync(
                            sandboxUserId,
                            workspace);
                    }

                    await sandboxSettingsStore.SaveAsync(new SandboxSettings(
                        sandboxUserId,
                        sandboxWorkspace,
                        requestedSandboxMode,
                        sandboxImage,
                        sandboxMemoryLimitMb,
                        sandboxCpuLimit,
                        DateTimeOffset.UtcNow));
                    sandboxInheritedFromGlobal = false;
                    sandboxSettingsOrigin = sandboxWorkspace.Length == 0
                        ? "global"
                        : "workspace";
                }
                catch (Exception ex)
                {
                    persistenceWarning =
                        $"Nao foi possivel persistir o sandbox no banco: {ex.Message}";
                }
            }

            if (sandboxSettingsStore is null || persistenceWarning is not null)
            {
                sandboxInheritedFromGlobal = false;
                sandboxSettingsOrigin = "local";
            }

            SyncQuickSettingsDraft();
            QuickSettings.SandboxScope = sandboxScope;
            var modelApplied = await ApplyConfiguredMainModelAsync();
            var persistedSnapshot = RuntimeSettings.CreateSnapshot();
            persistedSnapshot.SandboxScope = sandboxScope;
            var json = JsonSerializer.Serialize(persistedSnapshot);
            await jsRuntime.InvokeVoidAsync(
                "localStorage.setItem",
                QuickSettingsStorageKey,
                json);

            settingsLoaded = true;
            var feedback = modelApplied
                ? "Configuracao salva e aplicada nesta sessao."
                : $"Configuracao salva. O modelo {RuntimeSettings.MainModel} precisa estar instalado para ser ativado.";
            if (persistenceWarning is not null)
            {
                feedback = $"{feedback} {persistenceWarning}";
            }

            SettingsFeedback = feedback;
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException)
        {
            SettingsFeedback = $"Nao consegui salvar a configuracao: {ex.Message}";
        }
        finally
        {
            IsSavingSettings = false;
            NotifyChanged();
        }
    }

    public void UseDetectedAccelerationProfile()
    {
        QuickSettings.AccelerationProfile =
            SetupRecommendation?.ProfileKey ?? NebulaRuntimeSettings.DefaultAccelerationProfile;
        NotifyChanged();
    }

    public string GetConfiguredAccelerationCommand()
    {
        if (QuickSettings.AccelerationProfile.Equals(
                NebulaRuntimeSettings.DefaultAccelerationProfile,
                StringComparison.OrdinalIgnoreCase))
        {
            return SetupRecommendation?.Command ?? "Detectar automaticamente ao abrir Runtime";
        }

        return AccelerationProfiles.FirstOrDefault(profile =>
                profile.Key.Equals(
                    QuickSettings.AccelerationProfile,
                    StringComparison.OrdinalIgnoreCase))
            ?.Command ?? "docker compose up -d";
    }

    public void SelectInteractionMode(InteractionMode mode)
    {
        if (IsSending || SelectedInteractionMode == mode)
        {
            return;
        }

        SelectedInteractionMode = mode;
        NotifyChanged();
    }

    public void CancelActiveTurn()
    {
        if (!IsSending || activeTurnCancellationSource is null)
        {
            return;
        }

        activeTurnCancellationSource.Cancel();
        NotifyChanged();
    }

    public async Task SubmitPromptAsync(string prompt)
    {
        if (IsSending)
        {
            return;
        }

        var normalizedPrompt = prompt.Trim();
        if (string.IsNullOrWhiteSpace(normalizedPrompt))
        {
            return;
        }

        await EnsureSettingsLoadedAsync();

        var turn = new ConversationEntryViewModel
        {
            Prompt = normalizedPrompt,
            Mode = SelectedInteractionMode,
            RequestedModel = ActiveModelName,
            ConversationId = ActiveConversationId
        };

        turns.Add(turn);
        ComposerText = string.Empty;
        IsSending = true;
        NotifyChanged();

        activeTurnCancellationSource?.Cancel();
        activeTurnCancellationSource?.Dispose();

        var turnCancellationSource = new CancellationTokenSource();
        activeTurnCancellationSource = turnCancellationSource;

        _ = CompleteTurnAsync(turn, normalizedPrompt, turnCancellationSource);
    }

    /// <summary>
    /// Submits a prompt forced into Agent mode. Used by surfaces such as the
    /// Habitat that always execute real work through the agent pipeline.
    /// </summary>
    public async Task SubmitAgentPromptAsync(string prompt)
    {
        if (IsSending)
        {
            return;
        }

        var normalizedPrompt = prompt.Trim();
        if (string.IsNullOrWhiteSpace(normalizedPrompt))
        {
            return;
        }

        await EnsureSettingsLoadedAsync();

        var turn = new ConversationEntryViewModel
        {
            Prompt = normalizedPrompt,
            Mode = InteractionMode.Agent,
            RequestedModel = ActiveModelName,
            ConversationId = ActiveConversationId
        };

        turns.Add(turn);
        ComposerText = string.Empty;
        IsSending = true;
        NotifyChanged();

        activeTurnCancellationSource?.Cancel();
        activeTurnCancellationSource?.Dispose();

        var turnCancellationSource = new CancellationTokenSource();
        activeTurnCancellationSource = turnCancellationSource;

        _ = CompleteTurnAsync(turn, normalizedPrompt, turnCancellationSource);
    }

    /// <summary>
    /// Submits the prompt in dry-run (preview) mode: the agent plans and the
    /// system previews the safety decisions for each proposed action, without
    /// executing commands or writing files.
    /// </summary>
    public async Task SubmitDryRunAsync(string prompt)
    {
        if (IsSending)
        {
            return;
        }

        var normalizedPrompt = prompt.Trim();
        if (string.IsNullOrWhiteSpace(normalizedPrompt))
        {
            return;
        }

        await EnsureSettingsLoadedAsync();

        var turn = new ConversationEntryViewModel
        {
            Prompt = normalizedPrompt,
            Mode = SelectedInteractionMode,
            RequestedModel = ActiveModelName,
            ConversationId = ActiveConversationId
        };

        turns.Add(turn);
        ComposerText = string.Empty;
        IsSending = true;
        NotifyChanged();

        activeTurnCancellationSource?.Cancel();
        activeTurnCancellationSource?.Dispose();

        var turnCancellationSource = new CancellationTokenSource();
        activeTurnCancellationSource = turnCancellationSource;

        _ = CompleteTurnAsync(turn, normalizedPrompt, turnCancellationSource, isDryRun: true);
    }

    public Task ApproveCommandAsync(CommandExecution command)
    {
        if (!CanApproveCommand(command))
        {
            return Task.CompletedTask;
        }

        var editedRun = ConsumeEditedCommand(command.Id);
        var commandToRun = string.IsNullOrWhiteSpace(editedRun)
            ? command
            : new CommandExecution
            {
                StepId = command.StepId,
                OperationKind = command.OperationKind,
                Attempt = command.Attempt,
                Id = command.Id,
                Objective = command.Objective,
                Run = editedRun,
                OriginalCommand = command.OriginalCommand,
                ResolvedFileName = command.ResolvedFileName,
                ResolvedArguments = command.ResolvedArguments,
                OperatingSystem = command.OperatingSystem,
                Shell = command.Shell,
                ResolutionReasons = command.ResolutionReasons,
                WorkingDirectory = command.WorkingDirectory,
                TargetPath = command.TargetPath,
                PlannedFiles = command.PlannedFiles,
                Content = command.Content,
                Language = command.Language,
                TemplateId = command.TemplateId,
                MigrationAction = command.MigrationAction,
                MigrationFramework = command.MigrationFramework,
                MigrationName = command.MigrationName,
                MigrationContext = command.MigrationContext,
                MigrationDryRun = command.MigrationDryRun,
                WebMethod = command.WebMethod,
                WebUrl = command.WebUrl,
                WebBody = command.WebBody,
                WebContentType = command.WebContentType,
                WebUploadPath = command.WebUploadPath,
                WebUploadFieldName = command.WebUploadFieldName,
                CalendarAction = command.CalendarAction,
                CalendarTitle = command.CalendarTitle,
                CalendarDescription = command.CalendarDescription,
                CalendarLocation = command.CalendarLocation,
                CalendarStartsAt = command.CalendarStartsAt,
                CalendarEndsAt = command.CalendarEndsAt,
                CalendarAllDay = command.CalendarAllDay,
                CalendarEventId = command.CalendarEventId
            };

        var turn = new ConversationEntryViewModel
        {
            Prompt = $"Aprovar e executar: {commandToRun.Run}",
            Mode = InteractionMode.Agent,
            RequestedModel = ActiveModelName,
            ConversationId = ActiveConversationId
        };

        turns.Add(turn);
        IsSending = true;
        SettingsFeedback = null;
        NotifyChanged();

        activeTurnCancellationSource?.Cancel();
        activeTurnCancellationSource?.Dispose();

        var turnCancellationSource = new CancellationTokenSource();
        activeTurnCancellationSource = turnCancellationSource;

        var scope = command.OperationKind is
            OperationKind.Migration or OperationKind.WebRequest or OperationKind.Calendar
            ? ApprovalScope.Once
            : SelectedApprovalScope;
        _ = CompleteApprovedCommandTurnAsync(
            turn,
            commandToRun,
            scope,
            turnCancellationSource);
        return Task.CompletedTask;
    }

    public async Task RefreshRuntimeAsync()
    {
        if (IsRefreshingRuntime)
        {
            return;
        }

        IsRefreshingRuntime = true;
        NotifyChanged();

        try
        {
            RuntimeState = await llamaClient.GetRuntimeStateAsync(forceRefresh: true);
            ModelFeedback = RuntimeState.IsAvailable
                ? $"Catalogo atualizado com {RuntimeState.InstalledModels.Count} modelo(s)."
                : "O runtime nao respondeu. Verifique se o Ollama esta ativo localmente.";
            UpdateSetupRecommendation();
        }
        finally
        {
            IsRefreshingRuntime = false;
            NotifyChanged();
        }
    }

    public async Task RefreshOllamaVersionAsync()
    {
        try
        {
            OllamaServerVersion = await llamaClient.GetServerVersionAsync();
        }
        catch
        {
            OllamaServerVersion = null;
        }

        NotifyChanged();
    }

    public async Task UpdateOllamaServerAsync()
    {
        if (IsUpdatingOllama || ollamaUpdateService is null)
        {
            return;
        }

        IsUpdatingOllama = true;
        ModelFeedback = "Atualizando o container do Ollama... Isso pode demorar alguns minutos.";
        NotifyChanged();

        try
        {
            var result = await ollamaUpdateService.UpdateServerAsync();
            OllamaServerVersion = result.NewVersion ?? OllamaServerVersion;
            OllamaUpdateOutput = result.OutputLines;
            ModelFeedback = result.Message;
        }
        catch (OperationCanceledException)
        {
            ModelFeedback = "Atualizacao do Ollama cancelada.";
        }
        finally
        {
            IsUpdatingOllama = false;
            NotifyChanged();
        }
    }

    public async Task RunProjectDoctorAsync()
    {
        if (IsRunningProjectDoctor || projectDoctorService is null)
        {
            return;
        }

        IsRunningProjectDoctor = true;
        ProjectDoctorFeedback = null;
        NotifyChanged();

        try
        {
            ProjectDiagnostic = await projectDoctorService.RunAsync();
            ProjectDoctorFeedback = ProjectDiagnostic.AllHealthy
                ? "Ambiente de desenvolvimento saudavel."
                : $"{ProjectDiagnostic.ProblemCount} item(ns) com problema. Veja as sugestoes abaixo.";
        }
        catch (OperationCanceledException)
        {
            ProjectDoctorFeedback = "Diagnostico cancelado.";
        }
        finally
        {
            IsRunningProjectDoctor = false;
            NotifyChanged();
        }
    }

    public async Task LoadAgentRunsAsync()
    {
        if (IsLoadingAgentRuns || agentRunStore is null)
        {
            return;
        }

        IsLoadingAgentRuns = true;
        AgentRunsFeedback = null;
        NotifyChanged();

        try
        {
            AgentRuns = await agentRunStore.GetRunsAsync(limit: 25);
            AgentRunsFeedback = AgentRuns.Count == 0
                ? "Nenhuma execucao de agente registrada ainda."
                : null;
        }
        catch (Exception ex)
        {
            AgentRunsFeedback = $"Nao consegui carregar o historico: {ex.Message}";
        }
        finally
        {
            IsLoadingAgentRuns = false;
            NotifyChanged();
        }
    }

    public async Task OpenAgentRunAsync(Guid runId)
    {
        if (agentRunStore is null)
        {
            return;
        }

        SelectedAgentRun = await agentRunStore.GetRunAsync(runId);
        NotifyChanged();
    }

    public Task CloseAgentRunAsync()
    {
        SelectedAgentRun = null;
        NotifyChanged();
        return Task.CompletedTask;
    }

    public async Task LoadAllowlistAsync()
    {
        if (IsLoadingAllowlist || commandAllowlistService is null)
        {
            return;
        }

        IsLoadingAllowlist = true;
        AllowlistFeedback = null;
        NotifyChanged();

        try
        {
            var entries = await commandAllowlistService.ListAsync(
                ResolvedWorkspace.Root);
            WorkspaceAllowlistCommands = entries
                .Select(entry => entry.Value)
                .ToList();
            AllowlistFeedback = WorkspaceAllowlistCommands.Count == 0
                ? "Nenhum comando na allowlist deste workspace ainda."
                : null;
        }
        catch (Exception ex)
        {
            AllowlistFeedback = $"Nao consegui carregar a allowlist: {ex.Message}";
        }
        finally
        {
            IsLoadingAllowlist = false;
            NotifyChanged();
        }
    }

    public async Task AddAllowlistCommandAsync()
    {
        if (commandAllowlistService is null ||
            string.IsNullOrWhiteSpace(AllowlistCommandText))
        {
            return;
        }

        var command = AllowlistCommandText.Trim();
        AllowlistCommandText = string.Empty;
        AllowlistFeedback = null;
        NotifyChanged();

        await commandAllowlistService.AddAsync(
            ResolvedWorkspace.Root,
            command,
            evidence: "Added by user in Settings.");
        AllowlistFeedback =
            $"Comando adicionado a allowlist deste workspace: {command}";
        await LoadAllowlistAsync();
    }

    public async Task SaveUserPreferencesAsync()
    {
        if (userMemoryService is null)
        {
            UserPreferencesFeedback = "Memoria do usuario nao esta disponivel.";
            NotifyChanged();
            return;
        }

        UserPreferencesFeedback = null;
        NotifyChanged();

        try
        {
            var userId = userMemoryService.DefaultUserId;
            await userMemoryService.SetPreferenceAsync(
                userId,
                UserMemoryKind.Language,
                UserMemoryKind.Language.ToString(),
                UserLanguagePreference);
            await userMemoryService.SetPreferenceAsync(
                userId,
                UserMemoryKind.DetailLevel,
                UserMemoryKind.DetailLevel.ToString(),
                UserDetailPreference);
            await userMemoryService.SetPreferenceAsync(
                userId,
                UserMemoryKind.AutonomyTolerance,
                UserMemoryKind.AutonomyTolerance.ToString(),
                UserAutonomyPreference);
            await userMemoryService.SetPreferenceAsync(
                userId,
                UserMemoryKind.Style,
                UserMemoryKind.Style.ToString(),
                UserStylePreference);
            UserPreferencesFeedback =
                "Preferencias salvas; o agente e o chat vao se ajustar a elas nas proximas respostas.";
        }
        catch (Exception ex)
        {
            UserPreferencesFeedback = $"Nao consegui salvar as preferencias: {ex.Message}";
        }
        finally
        {
            NotifyChanged();
        }
    }

    public async Task LoadWorkspaceCategoriesAsync()
    {
        if (IsLoadingWorkspaceCategories || workspaceCategoryPolicyService is null)
        {
            return;
        }

        IsLoadingWorkspaceCategories = true;
        WorkspaceCategoriesFeedback = null;
        NotifyChanged();

        try
        {
            var entries = await workspaceCategoryPolicyService.ListAsync(
                ResolvedWorkspace.Root);
            WorkspaceAutoApproveCategories = entries
                .Select(entry => entry.Value)
                .ToList();
            WorkspaceCategoriesFeedback =
                WorkspaceAutoApproveCategories.Count == 0
                    ? "Nenhuma categoria auto-aprovada para este workspace ainda."
                    : null;
        }
        catch (Exception ex)
        {
            WorkspaceCategoriesFeedback =
                $"Nao consegui carregar as categorias: {ex.Message}";
        }
        finally
        {
            IsLoadingWorkspaceCategories = false;
            NotifyChanged();
        }
    }

    public async Task AddWorkspaceCategoryAsync()
    {
        if (workspaceCategoryPolicyService is null ||
            string.IsNullOrWhiteSpace(WorkspaceCategoryText))
        {
            return;
        }

        var category = WorkspaceCategoryText.Trim();
        WorkspaceCategoryText = string.Empty;
        WorkspaceCategoriesFeedback = null;
        NotifyChanged();

        await workspaceCategoryPolicyService.AddAsync(
            ResolvedWorkspace.Root,
            category,
            evidence: "Added by user in Settings.");
        WorkspaceCategoriesFeedback =
            $"Categoria auto-aprovada adicionada a este workspace: {category}";
        await LoadWorkspaceCategoriesAsync();
    }

    public async Task RunPolicySimulationAsync()
    {
        if (policySimulator is null ||
            IsSimulatingPolicy ||
            string.IsNullOrWhiteSpace(PolicySimulatorText))
        {
            return;
        }

        var text = PolicySimulatorText.Trim();
        IsSimulatingPolicy = true;
        PolicySimulation = null;
        PolicySimulationError = null;
        NotifyChanged();

        try
        {
            PolicySimulation = await policySimulator.SimulateAsync(
                text,
                workingDirectory: ResolvedWorkspace.Root);
        }
        catch (Exception ex)
        {
            PolicySimulationError = $"Falha na simulacao: {ex.Message}";
        }
        finally
        {
            IsSimulatingPolicy = false;
            NotifyChanged();
        }
    }

    public IReadOnlyList<StoredCommand> ApprovedCommands { get; private set; } = [];

    public bool IsLoadingApprovedCommands { get; private set; }

    public string? ApprovedCommandsFeedback { get; private set; }

    public async Task LoadApprovedCommandsAsync()
    {
        if (IsLoadingApprovedCommands || commandRepository is null)
        {
            return;
        }

        IsLoadingApprovedCommands = true;
        ApprovedCommandsFeedback = null;
        NotifyChanged();

        try
        {
            var commands = await commandRepository.GetApprovedCommandsAsync(skip: 0, take: 100);
            ApprovedCommands = commands.ToList();
            ApprovedCommandsFeedback = ApprovedCommands.Count == 0
                ? "Nenhum comando aprovado (manual ou automatico) registrado ainda."
                : null;
        }
        catch (Exception ex)
        {
            ApprovedCommandsFeedback = $"Nao consegui carregar a auditoria: {ex.Message}";
        }
        finally
        {
            IsLoadingApprovedCommands = false;
            NotifyChanged();
        }
    }

    public Task ResumeTaskAsync(AgentRun run)
    {
        if (IsSending)
        {
            return Task.CompletedTask;
        }

        if (run.ConversationId != Guid.Empty)
        {
            manager.SelectConversation(run.ConversationId);
        }

        var turn = new ConversationEntryViewModel
        {
            Prompt = $"Retomar tarefa: {run.Prompt}",
            Mode = InteractionMode.Agent,
            RequestedModel = ActiveModelName,
            ConversationId = run.ConversationId
        };

        turns.Add(turn);
        IsSending = true;
        NotifyChanged();

        activeTurnCancellationSource?.Cancel();
        activeTurnCancellationSource?.Dispose();

        var turnCancellationSource = new CancellationTokenSource();
        activeTurnCancellationSource = turnCancellationSource;

        _ = CompleteResumeTurnAsync(turn, run, turnCancellationSource);
        return Task.CompletedTask;
    }

    public static string GetAgentRunStatusLabel(AgentRun run)
    {
        if (run.IsCancelled)
        {
            return "Cancelado";
        }

        return run.Status switch
        {
            nameof(ActionExecutionStatus.Completed) => "Concluido",
            nameof(ActionExecutionStatus.Failed) => "Falhou",
            nameof(ActionExecutionStatus.Unsafe) => "Inseguro",
            nameof(ActionExecutionStatus.AwaitingApproval) => "Aguardando aprovacao",
            _ => run.Status
        };
    }

    public static CoronaColorSemantic GetAgentRunStatusColor(AgentRun run)
    {
        if (run.IsCancelled)
        {
            return CoronaColorSemantic.Neutral;
        }

        return run.Status switch
        {
            nameof(ActionExecutionStatus.Completed) => CoronaColorSemantic.Success,
            nameof(ActionExecutionStatus.Failed) => CoronaColorSemantic.Warning,
            nameof(ActionExecutionStatus.Unsafe) => CoronaColorSemantic.Danger,
            _ => CoronaColorSemantic.Neutral
        };
    }

    public static string FormatRunDuration(AgentRun run)
    {
        var start = run.StartedAt;
        var end = run.FinishedAt ?? DateTimeOffset.UtcNow;
        var duration = end - start;
        return duration.TotalSeconds < 60
            ? $"{Math.Max(0, (int)duration.TotalSeconds)}s"
            : $"{Math.Max(0, (int)duration.TotalMinutes)}min {Math.Max(0, duration.Seconds)}s";
    }

    public static bool IsLiveRun(AgentRun? run) =>
        run is { FinishedAt: null, IsCancelled: false } &&
        (AgentRunStates.InterruptedCandidates.Contains(run.Status, StringComparer.OrdinalIgnoreCase) ||
         string.Equals(run.Status, nameof(ActionExecutionStatus.AwaitingApproval), StringComparison.OrdinalIgnoreCase));

    public static bool IsResumableRun(AgentRun? run)
    {
        if (run is null)
        {
            return false;
        }

        return !run.IsCancelled && run.FinishedAt is null &&
               run.Status != nameof(ActionExecutionStatus.Completed) &&
               run.Status != nameof(ActionExecutionStatus.Failed) &&
               run.Status != nameof(ActionExecutionStatus.Unsafe) &&
               run.Status != nameof(ActionExecutionStatus.Blocked) &&
               run.Status != nameof(ActionExecutionStatus.Cancelled);
    }

    public ConversationEntryViewModel? ActiveMissionTurn
    {
        get
        {
            if (Turns.Count == 0 || Turns[^1].Mode != InteractionMode.Agent)
            {
                return null;
            }

            return Turns[^1];
        }
    }

    public static string GetTurnStatusLabel(ActionExecutionStatus? status)
    {
        if (status is null)
        {
            return "Sem execucao";
        }

        return status switch
        {
            ActionExecutionStatus.Started => "Iniciado",
            ActionExecutionStatus.Validating => "Validando",
            ActionExecutionStatus.Planning => "Planejando",
            ActionExecutionStatus.Executing => "Executando",
            ActionExecutionStatus.Retrying => "Reexecutando",
            ActionExecutionStatus.Completed => "Concluido",
            ActionExecutionStatus.Failed => "Falhou",
            ActionExecutionStatus.Unsafe => "Inseguro",
            ActionExecutionStatus.AwaitingApproval => "Aguardando aprovacao",
            ActionExecutionStatus.Cancelled => "Cancelado",
            ActionExecutionStatus.Observing => "Observando",
            ActionExecutionStatus.Correcting => "Corrigindo",
            ActionExecutionStatus.Blocked => "Bloqueado",
            _ => status.Value.ToString()
        };
    }

    public async Task DetectEnvironmentAsync()
    {
        if (IsDetectingEnvironment)
        {
            return;
        }

        IsDetectingEnvironment = true;
        EnvironmentDetectionError = null;
        NotifyChanged();

        try
        {
            environmentModule ??= await jsRuntime.InvokeAsync<IJSObjectReference>(
                "import",
                "./_content/Nebula.App.Shared/nebula-runtime.js");

            EnvironmentProbe = await environmentModule.InvokeAsync<ClientEnvironmentProbe>("getClientEnvironment");
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException)
        {
            EnvironmentProbe = null;
            EnvironmentDetectionError = "Nao consegui ler todos os detalhes do shell da interface, entao a recomendacao usa apenas os sinais do host do agente.";
        }
        finally
        {
            UpdateSetupRecommendation();
            IsDetectingEnvironment = false;
            NotifyChanged();
        }
    }

    public async Task SelectInstalledModelAsync(string modelName)
    {
        if (IsModelBusy)
        {
            return;
        }

        var changed = await llamaClient.SelectModelAsync(modelName);
        if (!changed)
        {
            await RefreshRuntimeAsync();
            ModelFeedback = $"Nao consegui ativar {modelName} porque ele nao aparece como instalado.";
            NotifyChanged();
            return;
        }

        await RefreshRuntimeAsync();
        ModelFeedback = $"Modelo ativo alterado para {llamaClient.SelectedModel}.";
        NotifyChanged();
    }

    public async Task InstallModelAsync()
    {
        await InstallSpecificModelAsync(ModelInstallText, false);
    }

    public async Task InstallAndActivateModelAsync()
    {
        await InstallSpecificModelAsync(ModelInstallText, true);
    }

    public async Task HandleSuggestedModelAsync(SuggestedModelOption suggestion)
    {
        if (ModelNamesMatch(ActiveModelName, suggestion.Name))
        {
            return;
        }

        var isInstalled = RuntimeState?.InstalledModels.Any(model => ModelNamesMatch(model.Name, suggestion.Name)) == true;
        if (isInstalled)
        {
            await SelectInstalledModelAsync(suggestion.Name);
            return;
        }

        await InstallSpecificModelAsync(suggestion.Name, true);
    }

    public async Task InstallSpecificModelAsync(string modelName, bool activateAfterInstall)
    {
        if (IsModelBusy)
        {
            return;
        }

        var normalizedModel = modelName.Trim();
        if (string.IsNullOrWhiteSpace(normalizedModel))
        {
            return;
        }

        pullUpdates.Clear();
        IsInstallingModel = true;
        ModelFeedback = activateAfterInstall
            ? $"Instalando {normalizedModel} e preparando a troca do modelo ativo..."
            : $"Instalando {normalizedModel}...";

        NotifyChanged();

        try
        {
            var reporter = new Progress<LlamaPullProgress>(update =>
            {
                pullUpdates.Add(update);
                if (pullUpdates.Count > 6)
                {
                    pullUpdates.RemoveAt(0);
                }

                NotifyChanged();
            });

            var result = await llamaClient.PullModelAsync(
                normalizedModel,
                activateAfterInstall: activateAfterInstall,
                progress: reporter);

            if (result.Success)
            {
                ModelInstallText = string.Empty;
                await RefreshRuntimeAsync();
            }

            ModelFeedback = result.Message;
        }
        finally
        {
            IsInstallingModel = false;
            NotifyChanged();
        }
    }

    public async Task UpdateInstalledModelAsync(string modelName)
    {
        if (IsModelBusy)
        {
            return;
        }

        var normalizedModel = modelName.Trim();
        if (string.IsNullOrWhiteSpace(normalizedModel))
        {
            return;
        }

        pullUpdates.Clear();
        IsInstallingModel = true;
        ModelFeedback = $"Verificando atualizacoes de {normalizedModel}...";
        NotifyChanged();

        try
        {
            var reporter = new Progress<LlamaPullProgress>(update =>
            {
                pullUpdates.Add(update);
                if (pullUpdates.Count > 6)
                {
                    pullUpdates.RemoveAt(0);
                }

                NotifyChanged();
            });

            var result = await llamaClient.PullModelAsync(
                normalizedModel,
                activateAfterInstall: false,
                progress: reporter);

            if (result.Success)
            {
                await RefreshRuntimeAsync();
            }

            ModelFeedback = result.Message;
        }
        finally
        {
            IsInstallingModel = false;
            NotifyChanged();
        }
    }

    public Task ClearConversation()
    {
        if (IsSending)
        {
            return Task.CompletedTask;
        }

        turns.Clear();
        manager.StartNewConversation();
        HistoryFeedback = null;
        NotifyChanged();
        return Task.CompletedTask;
    }

    public async Task LoadConversationHistoryAsync()
    {
        if (IsHistoryLoading || conversationMemoryRepository is null)
        {
            return;
        }

        IsHistoryLoading = true;
        HistoryFeedback = null;
        NotifyChanged();

        try
        {
            var history = await conversationMemoryRepository.GetRecentConversationsAsync(
                ConversationHistoryLimit);

            ConversationHistory = history;
            if (ConversationHistory.Count == 0)
            {
                HistoryFeedback = "Nenhuma conversa persistida ainda.";
            }
        }
        catch (Exception ex)
        {
            HistoryFeedback = $"Nao foi possivel carregar o historico: {ex.Message}";
        }
        finally
        {
            IsHistoryLoading = false;
            if (!isDisposed)
            {
                NotifyChanged();
            }
        }
    }

    public async Task OpenConversationAsync(Guid conversationId)
    {
        if (IsSending || conversationMemoryRepository is null)
        {
            return;
        }

        HistoryFeedback = null;
        NotifyChanged();

        try
        {
            var messages = await conversationMemoryRepository.GetRecentMessagesAsync(
                conversationId,
                ConversationHistoryMessageLimit);

            turns.Clear();
            RebuildTurnsFromMessages(conversationId, messages);
            manager.SelectConversation(conversationId);
            ComposerText = string.Empty;
            SettingsFeedback = null;

            if (turns.Count == 0)
            {
                HistoryFeedback = "Conversa aberta, mas nenhuma mensagem foi encontrada.";
            }
        }
        catch (Exception ex)
        {
            HistoryFeedback = $"Nao foi possivel abrir a conversa: {ex.Message}";
        }
        finally
        {
            NotifyChanged();
        }
    }

    private void RebuildTurnsFromMessages(Guid conversationId, IReadOnlyList<ConversationMessage> messages)
    {
        ConversationEntryViewModel? pendingTurn = null;

        foreach (var message in messages)
        {
            if (message.Role == ConversationRoles.User)
            {
                pendingTurn = new ConversationEntryViewModel
                {
                    Prompt = message.Content,
                    Mode = InteractionMode.Chat,
                    RequestedModel = ActiveModelName,
                    ConversationId = conversationId
                };
                turns.Add(pendingTurn);
            }
            else if (message.Role == ConversationRoles.Assistant && pendingTurn is not null)
            {
                pendingTurn.Result = new ConversationTurn
                {
                    ConversationId = conversationId,
                    RequestId = Guid.NewGuid(),
                    Prompt = pendingTurn.Prompt,
                    Mode = pendingTurn.Mode,
                    ModelName = pendingTurn.RequestedModel,
                    Classification = InteractionMode.Chat.ToString(),
                    Response = message.Content
                };
                pendingTurn = null;
            }
        }
    }

    public string GetHostSummary()
    {
        return SetupRecommendation is null
            ? "Lendo host do agente..."
            : $"{SetupRecommendation.Host.PlatformLabel} {SetupRecommendation.Host.ArchitectureLabel}";
    }

    public string GetClientShellSummary()
    {
        if (SetupRecommendation?.Client is null)
        {
            return IsDetectingEnvironment
                ? "Lendo shell da interface..."
                : "Sem leitura detalhada do shell";
        }

        return $"{SetupRecommendation.Client.BrowserLabel} em {SetupRecommendation.Client.PlatformLabel}";
    }

    public string GetAccelerationStatusText()
    {
        return SetupRecommendation is null
            ? "Analisando o melhor perfil..."
            : $"{SetupRecommendation.ProfileName} ({SetupRecommendation.ModeLabel.ToLowerInvariant()})";
    }

    public string GetRuntimeScopeSummary()
    {
        if (SetupRecommendation is null)
        {
            return "Lendo endpoint";
        }

        return SetupRecommendation.Runtime.IsLocal
            ? $"Local ({llamaClient.LlamaUrl})"
            : $"Remoto ({llamaClient.LlamaUrl})";
    }

    public CoronaColorSemantic GetRecommendationColor()
    {
        if (SetupRecommendation is null)
        {
            return CoronaColorSemantic.Neutral;
        }

        if (!SetupRecommendation.UsesGpu)
        {
            return CoronaColorSemantic.Neutral;
        }

        return SetupRecommendation.IsExperimental
            ? CoronaColorSemantic.Warning
            : CoronaColorSemantic.Success;
    }

    public CoronaColorSemantic GetConfidenceColor()
    {
        return SetupRecommendation?.ConfidenceLabel switch
        {
            "Alta" => CoronaColorSemantic.Success,
            "Media" => CoronaColorSemantic.Primary,
            _ => CoronaColorSemantic.Warning
        };
    }

    public bool IsRecommendedProfile(AccelerationProfileOption profile)
    {
        return SetupRecommendation?.ProfileKey == profile.Key;
    }

    public string GetAccelerationCardClass(AccelerationProfileOption profile)
    {
        return IsRecommendedProfile(profile)
            ? "nebula-acceleration-card is-recommended"
            : "nebula-acceleration-card";
    }

    public string GetAccelerationBadge(AccelerationProfileOption profile)
    {
        return IsRecommendedProfile(profile)
            ? "Recomendado"
            : profile.Badge;
    }

    public CoronaColorSemantic GetAccelerationBadgeColor(AccelerationProfileOption profile)
    {
        return IsRecommendedProfile(profile)
            ? GetRecommendationColor()
            : profile.Color;
    }

    public string GetComposerCardClass()
    {
        return Turns.Count == 0
            ? "nebula-composer-card"
            : "nebula-composer-card nebula-composer-card--sticky";
    }

    public ApprovalScope SelectedApprovalScope { get; set; } = ApprovalScope.Once;

    private readonly Dictionary<int, string> editingCommands = new();

    public bool IsEditingCommand(int commandId) => editingCommands.ContainsKey(commandId);

    public string GetEditedCommand(int commandId) =>
        editingCommands.TryGetValue(commandId, out var text) ? text : string.Empty;

    public void StartEditingCommand(CommandExecution command)
    {
        if (CanApproveCommand(command))
        {
            editingCommands[command.Id] = command.Run;
            NotifyChanged();
        }
    }

    public void UpdateEditedCommand(int commandId, string newCommand)
    {
        if (editingCommands.ContainsKey(commandId))
        {
            editingCommands[commandId] = newCommand;
        }
    }

    public void HandleEditedCommandInput(int commandId, string newCommand)
    {
        if (editingCommands.ContainsKey(commandId))
        {
            editingCommands[commandId] = newCommand;
        }
    }

    public void CancelEditingCommand(int commandId)
    {
        editingCommands.Remove(commandId);
        NotifyChanged();
    }

    public string ConsumeEditedCommand(int commandId)
    {
        if (editingCommands.TryGetValue(commandId, out var text))
        {
            editingCommands.Remove(commandId);
            return text;
        }
        return string.Empty;
    }

    public string TimelineFilterText { get; set; } = string.Empty;

    public ActionExecutionEventKind? TimelineFilterKind { get; set; }

    public ActionExecutionStatus? TimelineFilterStatus { get; set; }

    public bool TimelineShowOnlyErrors { get; set; }

    public void SetTimelineFilterText(string text)
    {
        TimelineFilterText = text ?? string.Empty;
        NotifyChanged();
    }

    public void SetTimelineFilterKind(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "all")
        {
            TimelineFilterKind = null;
        }
        else if (Enum.TryParse<ActionExecutionEventKind>(value, out var kind))
        {
            TimelineFilterKind = kind;
        }
        NotifyChanged();
    }

    public void SetTimelineFilterStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "all")
        {
            TimelineFilterStatus = null;
        }
        else if (Enum.TryParse<ActionExecutionStatus>(value, out var status))
        {
            TimelineFilterStatus = status;
        }
        NotifyChanged();
    }

    public void ToggleTimelineShowOnlyErrors(bool value)
    {
        TimelineShowOnlyErrors = value;
        NotifyChanged();
    }

    public void ClearTimelineFilters()
    {
        TimelineFilterText = string.Empty;
        TimelineFilterKind = null;
        TimelineFilterStatus = null;
        TimelineShowOnlyErrors = false;
        NotifyChanged();
    }

    public IReadOnlyList<ActionExecutionEvent> GetFilteredActionEvents(ConversationEntryViewModel turn)
    {
        var events = GetActionEvents(turn);
        if (events.Count == 0)
        {
            return events;
        }

        var filtered = events.AsEnumerable();

        if (TimelineFilterKind.HasValue)
        {
            filtered = filtered.Where(e => e.Kind == TimelineFilterKind.Value);
        }

        if (TimelineFilterStatus.HasValue)
        {
            filtered = filtered.Where(e => e.Status == TimelineFilterStatus.Value);
        }

        if (TimelineShowOnlyErrors)
        {
            filtered = filtered.Where(e => e.IsError || e.Status == ActionExecutionStatus.Failed || e.Status == ActionExecutionStatus.Unsafe);
        }

        if (!string.IsNullOrWhiteSpace(TimelineFilterText))
        {
            var q = TimelineFilterText.Trim();
            filtered = filtered.Where(e =>
                e.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                e.Message.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (e.Command != null && e.Command.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (e.ToolResponse != null && e.ToolResponse.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (e.Error != null && e.Error.Contains(q, StringComparison.OrdinalIgnoreCase)));
        }

        return filtered.ToList();
    }

    public bool CanApproveCommand(CommandExecution command)
    {
        return !IsSending &&
               command.SafetyDecision == CommandSafetyDecisionType.AskApproval &&
               !command.Executed &&
               !command.ApprovedByUser &&
               !command.AutoApproved &&
               command.OperationKind is (
                   OperationKind.TerminalCommand or
                   OperationKind.ScriptExecution or
                   OperationKind.FileRead or
                   OperationKind.FileWrite or
                   OperationKind.ScriptContent or
                   OperationKind.PlannedPatch or
                   OperationKind.ProjectScaffold or
                   OperationKind.Migration or
                   OperationKind.WebRequest or
                   OperationKind.Calendar) &&
               !string.IsNullOrWhiteSpace(command.Run);
    }

    public static string GetApprovalScopeLabel(ApprovalScope scope) =>
        scope switch
        {
            ApprovalScope.Conversation => "Aprovar nesta conversa",
            ApprovalScope.Workspace => "Aprovar neste workspace",
            ApprovalScope.Category => "Auto-aprovar categoria",
            _ => "Aprovar uma vez"
        };

    public static ApprovalScope ParseApprovalScope(string? value) =>
        Enum.TryParse<ApprovalScope>(value, out var scope)
            ? scope
            : ApprovalScope.Once;

    public string GetCommandApprovalSummary()
    {
        return RuntimeSettings.EffectiveAutoApproveCommands
            ? "Auto-aprovacao ativa"
            : "Aprovacao manual";
    }

    public static string GetReasoningText(ConversationTurn turn)
    {
        return string.IsNullOrWhiteSpace(turn.Reasoning)
            ? "O modelo nao retornou um bloco explicito de raciocinio neste turno."
            : turn.Reasoning;
    }

    public static string GetTurnModelLabel(ConversationEntryViewModel turn)
    {
        return turn.Result?.ModelName ?? turn.RequestedModel;
    }

    public static IReadOnlyList<ActionExecutionEvent> GetActionEvents(ConversationEntryViewModel turn)
    {
        if (turn.Result is null)
        {
            return turn.StreamingActionEvents;
        }

        // While background is still streaming (Result is just Started placeholder), show live streaming events.
        if (turn.Result.ActionStatus == ActionExecutionStatus.Started && turn.StreamingActionEvents.Count > 0)
        {
            if (turn.Result.ActionEvents.Count == 0)
            {
                return turn.StreamingActionEvents;
            }

            var merged = new List<ActionExecutionEvent>(turn.Result.ActionEvents);
            merged.AddRange(turn.StreamingActionEvents.Where(e => merged.All(m => m.Id != e.Id)));
            return merged;
        }

        return turn.Result.ActionEvents;
    }

    public static IReadOnlyList<CommandExecution> GetVisibleCommands(ConversationEntryViewModel turn)
    {
        if (turn.Result is null)
        {
            return turn.StreamingCommands;
        }

        if (turn.Result.ActionStatus == ActionExecutionStatus.Started && turn.StreamingCommands.Count > 0)
        {
            if (turn.Result.Commands.Count == 0)
            {
                return turn.StreamingCommands;
            }

            var merged = new List<CommandExecution>(turn.Result.Commands);
            merged.AddRange(turn.StreamingCommands.Where(c => merged.All(m => m.Id != c.Id)));
            return merged;
        }

        return turn.Result.Commands;
    }

    public static CoronaColorSemantic GetActionStatusColor(ActionExecutionStatus status)
    {
        return status switch
        {
            ActionExecutionStatus.Completed => CoronaColorSemantic.Success,
            ActionExecutionStatus.Unsafe => CoronaColorSemantic.Danger,
            ActionExecutionStatus.Failed or ActionExecutionStatus.Cancelled => CoronaColorSemantic.Warning,
            ActionExecutionStatus.Executing or ActionExecutionStatus.Retrying => CoronaColorSemantic.Primary,
            _ => CoronaColorSemantic.Neutral
        };
    }

    public static string GetActionEventLabel(ActionExecutionEvent actionEvent)
    {
        return actionEvent.Kind.ToString();
    }

    public static string FormatBoolean(bool value) => value ? "sim" : "nao";

    public static string FormatConversationDate(ConversationSummary conversation)
    {
        var local = conversation.UpdatedAt.ToLocalTime();
        var now = DateTime.Now;

        if (local.Date == now.Date)
        {
            return $"Hoje, {local:HH\\:mm}";
        }

        if (local.Date == now.Date.AddDays(-1))
        {
            return $"Ontem, {local:HH\\:mm}";
        }

        if (local.Year == now.Year)
        {
            return local.ToString("dd/MM");
        }

        return local.ToString("dd/MM/yyyy");
    }

    public static bool ModelNamesMatch(string left, string right)
    {
        return NormalizeModelName(left).Equals(NormalizeModelName(right), StringComparison.OrdinalIgnoreCase);
    }

    public async ValueTask DisposeAsync()
    {
        Dispose();

        if (environmentModule is not null)
        {
            try
            {
                await environmentModule.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
                // The browser circuit was already disconnected during disposal.
            }
            catch (InvalidOperationException)
            {
                // The JS module was not available anymore during disposal.
            }
        }
    }

    public void Dispose()
    {
        isDisposed = true;
        activeTurnCancellationSource?.Cancel();
        activeTurnCancellationSource?.Dispose();
        activeTurnCancellationSource = null;
    }

    private async Task CompleteTurnAsync(
        ConversationEntryViewModel turn,
        string normalizedPrompt,
        CancellationTokenSource turnCancellationSource,
        bool isDryRun = false)
    {
        try
        {
            var progress = new InlineProgress<ConversationTurn>(partialTurn =>
            {
                var isTerminal = partialTurn.ActionStatus is
                    ActionExecutionStatus.Completed or
                    ActionExecutionStatus.Failed or
                    ActionExecutionStatus.Unsafe or
                    ActionExecutionStatus.Blocked or
                    ActionExecutionStatus.AwaitingApproval or
                    ActionExecutionStatus.Cancelled;

                if (isTerminal)
                {
                    turn.Result = partialTurn;
                    turn.StreamingClassification = null;
                    turn.StreamingResponse = null;
                    turn.StreamingReasoning = null;
                    turn.StreamingActionStatus = null;
                    turn.StreamingActionEvents.Clear();
                    turn.StreamingCommands.Clear();
                    turn.StreamingCurrentPlan = null;
                    IsSending = false;
                }
                else
                {
                    turn.StreamingClassification = partialTurn.Classification;
                    turn.StreamingResponse = partialTurn.Response;
                    turn.StreamingReasoning = partialTurn.Reasoning;
                    turn.StreamingActionStatus = partialTurn.ActionStatus;
                    turn.StreamingActionEvents = partialTurn.ActionEvents.ToList();
                    turn.StreamingCommands = partialTurn.Commands.ToList();
                    turn.StreamingCurrentPlan = partialTurn.CurrentPlan;
                }

                if (!isDisposed)
                {
                    NotifyChanged();
                }
            });

            turn.Result = await manager.ManageConversationAsync(
                new UserMessage(
                    normalizedPrompt,
                    turn.Mode,
                    WorkspaceRoot: ResolvedWorkspace.Root,
                    IsDryRun: isDryRun),
                progress,
                turnCancellationSource.Token);
            // Keep IsSending true while background run streams progress; terminal status will set it false.
            // Streaming fields are managed by the progress handler.
        }
        catch (OperationCanceledException) when (turnCancellationSource.IsCancellationRequested && isDisposed)
        {
            // Disposal intentionally stops the active turn without updating UI state.
        }
        catch (OperationCanceledException) when (turnCancellationSource.IsCancellationRequested)
        {
            turn.StreamingClassification = null;
            turn.StreamingResponse = null;
            turn.StreamingReasoning = null;
            turn.StreamingActionStatus = null;

            var events = turn.StreamingActionEvents.ToList();
            events.Add(new ActionExecutionEvent
            {
                Kind = ActionExecutionEventKind.Cancelled,
                Status = ActionExecutionStatus.Cancelled,
                Step = Math.Max(1, events.LastOrDefault()?.Step ?? 1),
                Attempt = Math.Max(1, events.LastOrDefault()?.Attempt ?? 1),
                Title = "Action cancelled",
                Message = "Execucao cancelada pelo usuario."
            });

            turn.Result = new ConversationTurn
            {
                Prompt = normalizedPrompt,
                Mode = turn.Mode,
                ModelName = turn.RequestedModel,
                Classification = turn.Mode.ToString(),
                Response = "Execucao cancelada pelo usuario.",
                ActionStatus = ActionExecutionStatus.Cancelled,
                ActionEvents = events,
                Commands = turn.StreamingCommands.ToList(),
                IsCancelled = true
            };

            turn.StreamingActionEvents.Clear();
            turn.StreamingCommands.Clear();
        }
        catch (Exception ex)
        {
            turn.Error = ex.Message;
        }
        finally
        {
            IsSending = false;

            if (ReferenceEquals(activeTurnCancellationSource, turnCancellationSource))
            {
                activeTurnCancellationSource.Dispose();
                activeTurnCancellationSource = null;
            }

            if (!isDisposed)
            {
                NotifyChanged();
                _ = RefreshConversationHistoryAfterTurnAsync();
            }
        }
    }

    private async Task RefreshConversationHistoryAfterTurnAsync()
    {
        if (conversationMemoryRepository is null)
        {
            return;
        }

        try
        {
            ConversationHistory = await conversationMemoryRepository.GetRecentConversationsAsync(
                ConversationHistoryLimit);
        }
        catch
        {
            // History refresh is best-effort; the active turn is already complete.
        }
        finally
        {
            if (!isDisposed)
            {
                NotifyChanged();
            }
        }
    }

    private async Task CompleteApprovedCommandTurnAsync(
        ConversationEntryViewModel turn,
        CommandExecution command,
        ApprovalScope scope,
        CancellationTokenSource turnCancellationSource)
    {
        try
        {
            var progress = new InlineProgress<ConversationTurn>(partialTurn =>
            {
                var isTerminal = partialTurn.ActionStatus is
                    ActionExecutionStatus.Completed or
                    ActionExecutionStatus.Failed or
                    ActionExecutionStatus.Unsafe or
                    ActionExecutionStatus.Blocked or
                    ActionExecutionStatus.AwaitingApproval or
                    ActionExecutionStatus.Cancelled;

                if (isTerminal)
                {
                    turn.Result = partialTurn;
                    turn.StreamingClassification = null;
                    turn.StreamingResponse = null;
                    turn.StreamingReasoning = null;
                    turn.StreamingActionStatus = null;
                    turn.StreamingActionEvents.Clear();
                    turn.StreamingCommands.Clear();
                    IsSending = false;
                }
                else
                {
                    turn.StreamingClassification = partialTurn.Classification;
                    turn.StreamingResponse = partialTurn.Response;
                    turn.StreamingReasoning = partialTurn.Reasoning;
                    turn.StreamingActionStatus = partialTurn.ActionStatus;
                    turn.StreamingActionEvents = partialTurn.ActionEvents.ToList();
                    turn.StreamingCommands = partialTurn.Commands.ToList();
                }

                if (!isDisposed)
                {
                    NotifyChanged();
                }
            });

            turn.Result = await manager.RunApprovedCommandAsync(
                command,
                progress,
                scope,
                turnCancellationSource.Token);
            // Streaming managed by progress handler; terminal status promotes to Result.
        }
        catch (OperationCanceledException) when (turnCancellationSource.IsCancellationRequested && isDisposed)
        {
            // Disposal intentionally stops the active turn without updating UI state.
        }
        catch (OperationCanceledException) when (turnCancellationSource.IsCancellationRequested)
        {
            turn.StreamingClassification = null;
            turn.StreamingResponse = null;
            turn.StreamingReasoning = null;
            turn.StreamingActionStatus = null;

            turn.Result = new ConversationTurn
            {
                Prompt = turn.Prompt,
                Mode = InteractionMode.Agent,
                ModelName = turn.RequestedModel,
                Classification = InteractionMode.Agent.ToString(),
                Response = "Execucao cancelada pelo usuario.",
                ActionStatus = ActionExecutionStatus.Cancelled,
                Commands = turn.StreamingCommands.ToList(),
                IsCancelled = true
            };

            turn.StreamingActionEvents.Clear();
            turn.StreamingCommands.Clear();
        }
        catch (Exception ex)
        {
            turn.Error = ex.Message;
        }
        finally
        {
            IsSending = false;

            if (ReferenceEquals(activeTurnCancellationSource, turnCancellationSource))
            {
                activeTurnCancellationSource.Dispose();
                activeTurnCancellationSource = null;
            }

            if (!isDisposed)
            {
                NotifyChanged();
            }
        }
    }

    private async Task CompleteResumeTurnAsync(
        ConversationEntryViewModel turn,
        AgentRun run,
        CancellationTokenSource turnCancellationSource)
    {
        try
        {
            var progress = new InlineProgress<ConversationTurn>(partialTurn =>
            {
                var isTerminal = partialTurn.ActionStatus is
                    ActionExecutionStatus.Completed or
                    ActionExecutionStatus.Failed or
                    ActionExecutionStatus.Unsafe or
                    ActionExecutionStatus.Blocked or
                    ActionExecutionStatus.AwaitingApproval or
                    ActionExecutionStatus.Cancelled;

                if (isTerminal)
                {
                    turn.Result = partialTurn;
                    turn.StreamingClassification = null;
                    turn.StreamingResponse = null;
                    turn.StreamingReasoning = null;
                    turn.StreamingActionStatus = null;
                    turn.StreamingActionEvents.Clear();
                    turn.StreamingCommands.Clear();
                    turn.StreamingCurrentPlan = null;
                    IsSending = false;
                }
                else
                {
                    turn.StreamingClassification = partialTurn.Classification;
                    turn.StreamingResponse = partialTurn.Response;
                    turn.StreamingReasoning = partialTurn.Reasoning;
                    turn.StreamingActionStatus = partialTurn.ActionStatus;
                    turn.StreamingActionEvents = partialTurn.ActionEvents.ToList();
                    turn.StreamingCommands = partialTurn.Commands.ToList();
                    turn.StreamingCurrentPlan = partialTurn.CurrentPlan;
                }

                if (!isDisposed)
                {
                    NotifyChanged();
                }
            });

            turn.Result = await manager.ResumeTaskAsync(
                run,
                progress,
                turnCancellationSource.Token);
            // Streaming managed by progress handler.
        }
        catch (OperationCanceledException) when (turnCancellationSource.IsCancellationRequested && isDisposed)
        {
            // Disposal intentionally stops the active turn without updating UI state.
        }
        catch (OperationCanceledException) when (turnCancellationSource.IsCancellationRequested)
        {
            turn.StreamingClassification = null;
            turn.StreamingResponse = null;
            turn.StreamingReasoning = null;
            turn.StreamingActionStatus = null;

            turn.Result = new ConversationTurn
            {
                Prompt = turn.Prompt,
                Mode = InteractionMode.Agent,
                ModelName = turn.RequestedModel,
                Classification = InteractionMode.Agent.ToString(),
                Response = "Execucao cancelada pelo usuario.",
                ActionStatus = ActionExecutionStatus.Cancelled,
                Commands = turn.StreamingCommands.ToList(),
                IsCancelled = true
            };

            turn.StreamingActionEvents.Clear();
            turn.StreamingCommands.Clear();
            turn.StreamingCurrentPlan = null;
        }
        catch (Exception ex)
        {
            turn.Error = ex.Message;
        }
        finally
        {
            IsSending = false;

            if (ReferenceEquals(activeTurnCancellationSource, turnCancellationSource))
            {
                activeTurnCancellationSource.Dispose();
                activeTurnCancellationSource = null;
            }

            if (!isDisposed)
            {
                NotifyChanged();
                _ = RefreshConversationHistoryAfterTurnAsync();
            }
        }
    }

    private void UpdateSetupRecommendation()
    {
        SetupRecommendation = runtimeSetupAdvisor.BuildRecommendation(EnvironmentProbe, llamaClient.LlamaUrl);
    }

    private async Task<bool> ApplyConfiguredMainModelAsync()
    {
        if (string.IsNullOrWhiteSpace(RuntimeSettings.MainModel) ||
            ModelNamesMatch(llamaClient.SelectedModel, RuntimeSettings.MainModel))
        {
            return true;
        }

        try
        {
            var selected = await llamaClient.SelectModelAsync(RuntimeSettings.MainModel);
            if (selected)
            {
                RuntimeState = await llamaClient.GetRuntimeStateAsync(forceRefresh: true);
            }

            return selected;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return false;
        }
    }

    private void SyncQuickSettingsDraft()
    {
        QuickSettings.MainModel = NormalizeModelSetting(
            RuntimeSettings.MainModel,
            llamaClient.SelectedModel);
        QuickSettings.LearningModel = NormalizeModelSetting(
            RuntimeSettings.LearningModel,
            QuickSettings.MainModel);
        QuickSettings.WebResearchProvider = RuntimeSettings.WebResearchProvider;
        QuickSettings.AccelerationProfile = RuntimeSettings.AccelerationProfile;
        QuickSettings.ResponseLanguageCode = RuntimeSettings.ResponseLanguageCode;
        QuickSettings.WorkspaceRoot = RuntimeSettings.WorkspaceRoot;
        QuickSettings.UserId = RuntimeSettings.UserId;
        QuickSettings.AutonomyProfile = FormatAutonomyProfile(RuntimeSettings.AutonomyProfile);
        QuickSettings.ProviderMode = RuntimeSettings.ProviderMode;
        QuickSettings.AutoApproveCommands = RuntimeSettings.AutoApproveCommandsConfigured
            ? RuntimeSettings.AutoApproveCommands
            : RuntimeSettings.EffectiveAutoApproveCommands;
        QuickSettings.AutoApproveCommandsConfigured =
            RuntimeSettings.AutoApproveCommandsConfigured;
        QuickSettings.SandboxMode = FormatSandboxMode(RuntimeSettings.SandboxMode);
        QuickSettings.SandboxImage = RuntimeSettings.SandboxImage;
        QuickSettings.SandboxMemoryLimitMb = RuntimeSettings.SandboxMemoryLimitMb;
        QuickSettings.SandboxCpuLimit = RuntimeSettings.SandboxCpuLimit;
        QuickSettings.CompactMode = RuntimeSettings.CompactMode;
        QuickSettings.SmokeTestEnabled = RuntimeSettings.SmokeTestEnabled;
        QuickSettings.SmokeTestTimeoutSeconds = RuntimeSettings.SmokeTestTimeoutSeconds;
        QuickSettings.ScreenshotEnabled = RuntimeSettings.ScreenshotEnabled;
        QuickSettings.ScreenshotDiffThresholdPercent = RuntimeSettings.ScreenshotDiffThresholdPercent;
        QuickSettings.ScreenshotViewportsText = RuntimeSettings.ScreenshotViewportsText;
        QuickSettings.ScreenshotCaptureDelayMs = RuntimeSettings.ScreenshotCaptureDelayMs;
    }

    public bool IsGitRepository { get; private set; }

    public IAgentRunStore? AgentRunStore => agentRunStore;

    public IAgentRunOrchestrator? Orchestrator { get; set; }

    public IReadOnlyList<AutonomyProfileOption> AutonomyProfiles { get; } =
    [
        new("conservative", "Conservador", "Pouca autonomia, pede aprovacao frequente."),
        new("normal", "Normal", "Equilibrado entre autonomia e controle."),
        new("autonomous", "Autonomo", "Alta autonomia, auto-aprova acoes de baixo risco."),
        new("yolo", "YOLO", "Autonomia maxima, executa sem perguntar (use com cuidado).")
    ];

    private static AutonomyProfile ParseAutonomyProfile(string? value)
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            "conservative" => AutonomyProfile.Conservative,
            "autonomous" => AutonomyProfile.Autonomous,
            "yolo" or "lab" or "laboratory" => AutonomyProfile.Lab,
            _ => AutonomyProfile.Standard
        };
    }

    private static string FormatAutonomyProfile(AutonomyProfile profile)
    {
        return profile switch
        {
            AutonomyProfile.Conservative => "conservative",
            AutonomyProfile.Autonomous => "autonomous",
            AutonomyProfile.Lab => "yolo",
            _ => "normal"
        };
    }

    private static SandboxMode ParseSandboxMode(string? value)
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            "docker" => SandboxMode.Docker,
            _ => SandboxMode.Disabled
        };
    }

    private static string FormatSandboxMode(SandboxMode mode)
    {
        return mode == SandboxMode.Docker ? "docker" : "disabled";
    }

    private static string NormalizeSandboxScope(string? scope, string workspace)
    {
        if (string.IsNullOrWhiteSpace(workspace))
        {
            return "global";
        }

        return scope?.Trim().Equals("global", StringComparison.OrdinalIgnoreCase) == true
            ? "global"
            : "workspace";
    }

    private string NormalizeSandboxUserId(string? userId)
    {
        var normalized = userId?.Trim();
        return string.IsNullOrWhiteSpace(normalized)
            ? userMemoryService?.DefaultUserId ?? "default"
            : normalized;
    }

    private static List<string> ParseScreenshotViewports(
        string? value,
        IReadOnlyList<string> fallback)
    {
        var viewports = (value ?? string.Empty)
            .Split(
                ['\r', '\n', ','],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(viewport => !string.IsNullOrWhiteSpace(viewport))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return viewports.Count > 0
            ? viewports
            : fallback.ToList();
    }

    public void NormalizeSandboxForSelectedProfile()
    {
        var profile = ParseAutonomyProfile(QuickSettings.AutonomyProfile);
        if (!QuickSettings.AutoApproveCommandsConfigured)
        {
            QuickSettings.AutoApproveCommands =
                NebulaRuntimeSettings.GetDefaultAutoApproveForProfile(profile);
        }

        var requestedMode = ParseSandboxMode(QuickSettings.SandboxMode);
        QuickSettings.SandboxMode = FormatSandboxMode(
            NebulaRuntimeSettings.ResolveSandboxMode(
                profile,
                RuntimeSettings.SandboxModeFloor,
                requestedMode));
        NotifyChanged();
    }

    public void NormalizeSandboxScopeFromWorkspace()
    {
        QuickSettings.SandboxScope = NormalizeSandboxScope(
            QuickSettings.SandboxScope,
            QuickSettings.WorkspaceRoot?.Trim() ?? string.Empty);
        NotifyChanged();
    }

    public void SetAutoApproveCommands(bool value)
    {
        QuickSettings.AutoApproveCommands = value;
        QuickSettings.AutoApproveCommandsConfigured = true;
        NotifyChanged();
    }

    public void ApplyAutonomyProfileDefaults()
    {
        var profile = ParseAutonomyProfile(QuickSettings.AutonomyProfile);
        QuickSettings.AutoApproveCommands =
            NebulaRuntimeSettings.GetDefaultAutoApproveForProfile(profile);
        QuickSettings.AutoApproveCommandsConfigured = false;
        QuickSettings.SandboxMode = FormatSandboxMode(
            NebulaRuntimeSettings.ResolveSandboxMode(
                profile,
                RuntimeSettings.SandboxModeFloor,
                NebulaRuntimeSettings.GetDefaultSandboxForProfile(profile)));
        NotifyChanged();
    }

    public async Task RefreshGitStatusAsync()
    {
        try
        {
            var gitService = GitService;
            if (gitService is null)
            {
                IsGitRepository = false;
                return;
            }

            var status = await gitService.GetStatusAsync(ResolvedWorkspace.Root);
            IsGitRepository = status.IsRepository;
        }
        catch
        {
            IsGitRepository = false;
        }
        NotifyChanged();
    }

    public T? GetService<T>() where T : class
    {
        return this switch
        {
            _ when typeof(T) == typeof(Nebula.Runner.IShellExecutor) => (T?)(object?)ShellExecutor,
            _ when typeof(T) == typeof(IAgentRunOrchestrator) => (T?)(object?)Orchestrator,
            _ when typeof(T) == typeof(Core.Agent.IGitService) => (T?)(object?)GitService,
            _ => null
        };
    }

    private void NotifyChanged()
    {
        Changed?.Invoke();
    }

    private static string NormalizeModelName(string modelName)
    {
        var trimmed = modelName.Trim();
        return trimmed.EndsWith(":latest", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^7]
            : trimmed;
    }

    private static string NormalizeModelSetting(string? modelName, string fallback)
    {
        return string.IsNullOrWhiteSpace(modelName)
            ? fallback.Trim()
            : modelName.Trim();
    }

    private string BuildLearningSourcesPrompt()
    {
        var objective = string.IsNullOrWhiteSpace(ComposerText)
            ? "Aprenda com as fontes adicionadas."
            : ComposerText.Trim();
        var files = NormalizeLines(LearningSourceFilePathsText);
        var urls = NormalizeLines(LearningSourceUrlsText);
        var builder = new System.Text.StringBuilder();
        builder.AppendLine(objective);
        if (files.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("[learning_source_files]");
            foreach (var file in files)
            {
                builder.AppendLine(file);
            }

            builder.AppendLine("[/learning_source_files]");
        }

        if (urls.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("[learning_source_sites]");
            foreach (var url in urls)
            {
                builder.AppendLine(url);
            }

            builder.AppendLine("[/learning_source_sites]");
        }

        return builder.ToString().Trim();
    }

    private static IReadOnlyList<string> NormalizeLines(string value) =>
        value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private sealed class InlineProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value)
        {
            handler(value);
        }
    }
}

public sealed class ConversationEntryViewModel
{
    public Guid ConversationId { get; set; }

    public string Prompt { get; set; } = string.Empty;

    public InteractionMode Mode { get; set; }

    public string RequestedModel { get; set; } = string.Empty;

    public ConversationTurn? Result { get; set; }

    public string? Error { get; set; }

    public string? StreamingClassification { get; set; }

    public string? StreamingResponse { get; set; }

    public string? StreamingReasoning { get; set; }

    public ActionExecutionStatus? StreamingActionStatus { get; set; }

    public string? StreamingCurrentPlan { get; set; }

    public List<ActionExecutionEvent> StreamingActionEvents { get; set; } = [];

    public List<CommandExecution> StreamingCommands { get; set; } = [];

    public bool HasStreamingContent =>
        !string.IsNullOrWhiteSpace(StreamingResponse) ||
        !string.IsNullOrWhiteSpace(StreamingReasoning) ||
        StreamingActionEvents.Count > 0;

    public bool ShowReasoning { get; set; } = true;

    public bool IsDryRun { get; set; }
}

public sealed record SuggestedModelOption(string Name, string Description);

public sealed class QuickSettingsDraft
{
    public string MainModel { get; set; } = string.Empty;

    public string LearningModel { get; set; } = string.Empty;

    public string WebResearchProvider { get; set; } =
        NebulaRuntimeSettings.DefaultWebResearchProvider;

    public string AccelerationProfile { get; set; } =
        NebulaRuntimeSettings.DefaultAccelerationProfile;

    public string ResponseLanguageCode { get; set; } =
        NebulaRuntimeSettings.DefaultLanguageCode;

    public string WorkspaceRoot { get; set; } = string.Empty;

    public string UserId { get; set; } = string.Empty;

    public ProviderMode ProviderMode { get; set; } = ProviderMode.LocalPreferred;

    public bool AutoApproveCommands { get; set; }

    public bool AutoApproveCommandsConfigured { get; set; }

    public string SandboxMode { get; set; } = "disabled";

    public string SandboxImage { get; set; } = NebulaRuntimeSettings.DefaultSandboxImage;

    public long SandboxMemoryLimitMb { get; set; }

    public double SandboxCpuLimit { get; set; }

    public string SandboxScope { get; set; } = "workspace";

    public bool CompactMode { get; set; }

    public string AutonomyProfile { get; set; } = "normal";

    public bool SmokeTestEnabled { get; set; } = true;

    public int SmokeTestTimeoutSeconds { get; set; } = 10;

    public bool ScreenshotEnabled { get; set; }

    public double ScreenshotDiffThresholdPercent { get; set; } = 1.0;

    public string ScreenshotViewportsText { get; set; } = "1280x720,1920x1080";

    public int ScreenshotCaptureDelayMs { get; set; } = 500;
}

public sealed record ResponseLanguageOption(string Code, string Name);

public sealed record WebResearchProviderOption(
    string Key,
    string Name,
    string Description);

public sealed record AccelerationProfileOption(
    string Key,
    string Name,
    string Description,
    string Command,
    string Badge,
    CoronaColorSemantic Color);

public sealed record AutonomyProfileOption(
    string Key,
    string Name,
    string Description);

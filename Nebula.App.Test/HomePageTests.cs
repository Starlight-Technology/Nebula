using System.Text.Json;

using Bunit;

using Microsoft.Extensions.DependencyInjection;

using Nebula.Agent;
using Nebula.Agent.Data;
using Nebula.App.Shared.Pages;
using Nebula.App.Shared.Setup;
using Nebula.App.Shared.State;
using Nebula.Core.Agent;
using Nebula.Core.Configuration;
using Nebula.Core.Execution;
using Nebula.Core.Interactions;
using Nebula.Core.Learning;
using Nebula.Core.Operations;
using Nebula.Core.Safety;
using Nebula.Core.Voice;
using Nebula.Llama.Client;
using Nebula.Services.Learning;

namespace Nebula.App.Test;

public sealed class HomePageTests : HomePageTestContext
{
    [Fact]
    public void send_async_must_show_pending_state_and_then_render_response_and_reasoning()
    {
        var completion = new TaskCompletionSource<ConversationTurn>();
        var manager = new FakeManager
        {
            ManageConversationAsyncHandler = (_, progress, _) =>
            {
                progress?.Report(new ConversationTurn
                {
                    Prompt = "Explique a arquitetura",
                    Mode = InteractionMode.Chat,
                    ModelName = "qwen3:8b",
                    Classification = InteractionMode.Chat.ToString(),
                    Response = "Resposta parcial do mock",
                    Reasoning = "Raciocinio parcial do mock"
                });

                return completion.Task;
            }
        };

        RegisterPageServices(manager, new FakeLlamaClient());

        var component = Render<Chat>();

        component.Find("textarea").Input("Explique a arquitetura");
        FindButton(component, "Enviar").Click();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Preparando resposta de conversa", component.Markup);
            Assert.Contains("Explique a arquitetura", component.Markup);
            Assert.Contains("Raciocinio parcial do mock", component.Markup);
            AssertReasoningBeforeResponse(component);
        });

        completion.SetResult(new ConversationTurn
        {
            Prompt = "Explique a arquitetura",
            Mode = InteractionMode.Chat,
            ModelName = "qwen3:8b",
            Classification = InteractionMode.Chat.ToString(),
            Response = "Resposta do mock",
            Reasoning = "Raciocinio do mock"
        });

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Resposta do mock", component.Markup);
            Assert.Contains("Raciocinio do mock", component.Markup);
            Assert.DoesNotContain("Preparando resposta de conversa", component.Markup);
            AssertReasoningBeforeResponse(component);
        });
    }

    [Fact]
    public void voice_button_plays_synthesized_audio()
    {
        var manager = new FakeManager
        {
            ManageConversationAsyncHandler = (_, _, _) => Task.FromResult(new ConversationTurn
            {
                Prompt = "Ola",
                Mode = InteractionMode.Chat,
                ModelName = "qwen3:8b",
                Classification = InteractionMode.Chat.ToString(),
                Response = "Resposta falada"
            })
        };
        var voice = new FakeVoiceInteractionService();

        RegisterPageServices(manager, new FakeLlamaClient());
        Services.AddSingleton<IVoiceInteractionService>(voice);
        JSInterop.SetupModule("./_content/Nebula.App.Shared/nebula-runtime.js")
            .SetupVoid("playAudio", "AQID", "audio/wav");

        var component = Render<Chat>();

        component.Find("textarea").Input("Ola");
        FindButton(component, "Enviar").Click();

        component.WaitForAssertion(() => Assert.Contains("Resposta falada", component.Markup));
        FindButton(component, "Ouvir").Click();

        component.WaitForAssertion(() => Assert.Equal(["Resposta falada"], voice.SpokenTexts));
    }

    [Fact]
    public void send_async_must_render_error_panel_when_manager_fails()
    {
        var manager = new FakeManager
        {
            ManageConversationAsyncHandler = (_, _, _) => Task.FromException<ConversationTurn>(new InvalidOperationException("Falha simulada"))
        };

        RegisterPageServices(manager, new FakeLlamaClient());

        var component = Render<Chat>();

        component.Find("textarea").Input("Teste com erro");
        FindButton(component, "Enviar").Click();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Nao consegui concluir este turno", component.Markup);
            Assert.Contains("Falha simulada", component.Markup);
        });
    }

    [Fact]
    public void send_async_must_show_cancel_button_and_render_cancelled_turn()
    {
        var manager = new FakeManager
        {
            ManageConversationAsyncHandler = async (_, progress, cancellationToken) =>
            {
                progress?.Report(new ConversationTurn
                {
                    Prompt = "Execute uma acao lenta",
                    Mode = InteractionMode.Agent,
                    ModelName = "qwen3:8b",
                    Classification = InteractionMode.Agent.ToString(),
                    ActionStatus = ActionExecutionStatus.Executing,
                    ActionEvents =
                    [
                        new ActionExecutionEvent
                        {
                            Kind = ActionExecutionEventKind.ActionStarted,
                            Status = ActionExecutionStatus.Executing,
                            Step = 1,
                            Attempt = 1,
                            Title = "Action started",
                            Message = "Running slow command",
                            Command = "slowcmd"
                        }
                    ]
                });

                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return new ConversationTurn();
            }
        };

        RegisterPageServices(manager, new FakeLlamaClient());

        var component = Render<Chat>();

        FindModeButton(component, "Agente").Click();
        component.Find("textarea").Input("Execute uma acao lenta");
        FindButton(component, "Enviar").Click();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Action started", component.Markup);
            Assert.Contains("slowcmd", component.Markup);
            Assert.Contains("Cancelar", component.Markup);
        });

        FindButton(component, "Cancelar").Click();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Execucao cancelada pelo usuario", component.Markup);
            Assert.DoesNotContain("Executando tarefa do agente", component.Markup);
        });
    }

    [Fact]
    public void mode_selector_must_send_selected_mode_to_backend_and_keep_session_choice()
    {
        UserMessage? receivedMessage = null;
        var manager = new FakeManager
        {
            ManageConversationAsyncHandler = (message, _, _) =>
            {
                receivedMessage = message;
                return Task.FromResult(new ConversationTurn
                {
                    Prompt = message.Content,
                    Mode = message.Mode,
                    ModelName = "qwen3:8b",
                    Classification = message.Mode.ToString(),
                    Response = "Executado"
                });
            }
        };

        RegisterPageServices(manager, new FakeLlamaClient());

        var component = Render<Chat>();
        FindModeButton(component, "Agente").Click();
        component.Find("textarea").Input("Crie um arquivo teste.txt");
        FindButton(component, "Enviar").Click();

        component.WaitForAssertion(() =>
        {
            Assert.NotNull(receivedMessage);
            Assert.Equal("Crie um arquivo teste.txt", receivedMessage!.Content);
            Assert.Equal(InteractionMode.Agent, receivedMessage.Mode);
            Assert.Contains(
                "nebula-mode-selector__button is-active",
                FindModeButton(component, "Agente").ClassName);
        });
    }

    [Fact]
    public void learn_sources_button_must_send_files_and_sites_to_agent_mode()
    {
        UserMessage? receivedMessage = null;
        var manager = new FakeManager
        {
            ManageConversationAsyncHandler = (message, _, _) =>
            {
                receivedMessage = message;
                return Task.FromResult(new ConversationTurn
                {
                    Prompt = message.Content,
                    Mode = message.Mode,
                    ModelName = "qwen3:8b",
                    Classification = message.Mode.ToString(),
                    Response = "Aprendi fontes adicionadas."
                });
            }
        };

        RegisterPageServices(manager, new FakeLlamaClient());

        var component = Render<Chat>();
        component.Find(".nebula-composer__input")
            .Input("Aprenda com estes materiais");
        component.FindAll(".nebula-learning-sources__input")[0]
            .Input(@"C:\docs\manual.txt");
        component.FindAll(".nebula-learning-sources__input")[1]
            .Input("https://example.test/learn");
        FindButton(component, "Aprender fontes").Click();

        component.WaitForAssertion(() =>
        {
            Assert.NotNull(receivedMessage);
            Assert.Equal(InteractionMode.Agent, receivedMessage!.Mode);
            Assert.Contains(
                "[learning_source_files]",
                receivedMessage.Content);
            Assert.Contains(
                @"C:\docs\manual.txt",
                receivedMessage.Content);
            Assert.Contains(
                "[learning_source_sites]",
                receivedMessage.Content);
            Assert.Contains(
                "https://example.test/learn",
                receivedMessage.Content);
        });
    }

    [Fact]
    public void approve_command_button_must_execute_the_pending_command()
    {
        CommandExecution? approvedCommand = null;
        var pendingCommand = new CommandExecution
        {
            Id = 1,
            Attempt = 1,
            Objective = "Install package",
            Run = "pip install requests",
            OperationKind = OperationKind.TerminalCommand,
            SafetyDecision = CommandSafetyDecisionType.AskApproval,
            Notes = "decision=AskApproval"
        };
        var manager = new FakeManager
        {
            ManageConversationAsyncHandler = (message, _, _) =>
                Task.FromResult(new ConversationTurn
                {
                    Prompt = message.Content,
                    Mode = InteractionMode.Agent,
                    ModelName = "qwen3:8b",
                    Classification = InteractionMode.Agent.ToString(),
                    Response = "O passo 1 requer confirmacao explicita.",
                    ActionStatus = ActionExecutionStatus.AwaitingApproval,
                    Commands = [pendingCommand]
                }),
            RunApprovedCommandAsyncHandler = (command, _, _) =>
            {
                approvedCommand = command;
                return Task.FromResult(new ConversationTurn
                {
                    Prompt = $"Aprovar e executar: {command.Run}",
                    Mode = InteractionMode.Agent,
                    ModelName = "qwen3:8b",
                    Classification = InteractionMode.Agent.ToString(),
                    Response = "Comando aprovado executado.",
                    ActionStatus = ActionExecutionStatus.Completed,
                    Commands =
                    [
                        new CommandExecution
                        {
                            Id = 1,
                            Attempt = 1,
                            Objective = command.Objective,
                            Run = command.Run,
                            OperationKind = command.OperationKind,
                            SafetyDecision = CommandSafetyDecisionType.AskApproval,
                            ApprovedByUser = true,
                            Executed = true,
                            ExitCode = 0,
                            Output = "ok"
                        }
                    ]
                });
            }
        };

        RegisterPageServices(manager, new FakeLlamaClient());

        var component = Render<Chat>();
        FindModeButton(component, "Agente").Click();
        component.Find("textarea").Input("Instale requests");
        FindButton(component, "Enviar").Click();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Executar aprovado", component.Markup);
            Assert.Contains("Aguardando aprovacao", component.Markup);
            Assert.Contains("Policy: AskApproval", component.Markup);
        });

        FindButton(component, "Executar aprovado").Click();

        component.WaitForAssertion(() =>
        {
            Assert.NotNull(approvedCommand);
            Assert.Equal("pip install requests", approvedCommand!.Run);
            Assert.Contains("Comando aprovado executado", component.Markup);
            Assert.Contains("Aprovacao: manual", component.Markup);
        });
    }

    [Fact]
    public void approve_command_button_must_appear_for_pending_file_writes_and_keep_content()
    {
        CommandExecution? approvedCommand = null;
        var pendingCommand = new CommandExecution
        {
            Id = 1,
            Attempt = 1,
            Objective = "Create index.html",
            Run = "write-file \"C:\\workspace\\index.html\"",
            OperationKind = OperationKind.FileWrite,
            TargetPath = @"C:\workspace\index.html",
            Content = "<!doctype html><title>Olá</title>",
            SafetyDecision = CommandSafetyDecisionType.AskApproval,
            Notes = "decision=AskApproval"
        };
        var manager = new FakeManager
        {
            ManageConversationAsyncHandler = (message, _, _) =>
                Task.FromResult(new ConversationTurn
                {
                    Prompt = message.Content,
                    Mode = InteractionMode.Agent,
                    ModelName = "qwen3:8b",
                    Classification = InteractionMode.Agent.ToString(),
                    Response = "O passo 1 requer confirmacao explicita.",
                    ActionStatus = ActionExecutionStatus.AwaitingApproval,
                    Commands = [pendingCommand]
                }),
            RunApprovedCommandAsyncHandler = (command, _, _) =>
            {
                approvedCommand = command;
                return Task.FromResult(new ConversationTurn
                {
                    Prompt = $"Aprovar e executar: {command.Run}",
                    Mode = InteractionMode.Agent,
                    ModelName = "qwen3:8b",
                    Classification = InteractionMode.Agent.ToString(),
                    Response = "Comando aprovado executado.",
                    ActionStatus = ActionExecutionStatus.Completed,
                    Commands =
                    [
                        new CommandExecution
                        {
                            Id = 1,
                            Attempt = 1,
                            Objective = command.Objective,
                            Run = command.Run,
                            OperationKind = command.OperationKind,
                            TargetPath = command.TargetPath,
                            Content = command.Content,
                            SafetyDecision = CommandSafetyDecisionType.AskApproval,
                            ApprovedByUser = true,
                            Executed = true,
                            ExitCode = 0,
                            Output = "ok"
                        }
                    ]
                });
            }
        };

        RegisterPageServices(manager, new FakeLlamaClient());

        var component = Render<Chat>();
        FindModeButton(component, "Agente").Click();
        component.Find("textarea").Input("Crie um index.html");
        FindButton(component, "Enviar").Click();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Executar aprovado", component.Markup);
            Assert.Contains("Aguardando aprovacao", component.Markup);
        });

        FindButton(component, "Executar aprovado").Click();

        component.WaitForAssertion(() =>
        {
            Assert.NotNull(approvedCommand);
            Assert.Equal(OperationKind.FileWrite, approvedCommand!.OperationKind);
            Assert.Equal(@"C:\workspace\index.html", approvedCommand!.TargetPath);
            Assert.Equal("<!doctype html><title>Olá</title>", approvedCommand!.Content);
            Assert.Contains("Comando aprovado executado", component.Markup);
        });
    }

    [Fact]
    public void quick_settings_must_save_language_provider_and_gpu_preferences()
    {
        RegisterPageServices(new FakeManager(), new FakeLlamaClient());

        var component = Render<Nebula.App.Shared.Pages.Settings>();
        component.WaitForAssertion(() =>
                {
                    Assert.Contains("Preferencias do Nebula", component.Markup);
                    Assert.Contains("Modelo de aprendizado", component.Markup);
                });

        component.Find("input[value='BingHtml']").Change("BingHtml");
        component.Find("#auto-approve-commands").Change(true);
        component.Find("select option[value='nvidia']").ParentElement!.Change("nvidia");
        component.Find("select option[value='es-ES']").ParentElement!.Change("es-ES");
        component.FindAll("button")
            .Single(button => button.TextContent.Contains(
                "Salvar configuracao",
                StringComparison.OrdinalIgnoreCase))
            .Click();

        component.WaitForAssertion(() =>
        {
            var settings = Services.GetRequiredService<NebulaRuntimeSettings>();
            Assert.Equal("BingHtml", settings.WebResearchProvider);
            Assert.Equal("nvidia", settings.AccelerationProfile);
            Assert.Equal("es-ES", settings.ResponseLanguageCode);
            Assert.Equal("Espanol", settings.ResponseLanguageName);
            Assert.True(settings.AutoApproveCommands);
            Assert.Contains(
                JSInterop.Invocations,
                invocation => invocation.Identifier == "localStorage.setItem");
            Assert.Contains("Configuracao salva e aplicada", component.Markup);
        });
    }

    [Fact]
    public void settings_must_expose_focused_tabs_and_explain_autonomy()
    {
        RegisterPageServices(new FakeManager(), new FakeLlamaClient());

        var component = Render<Nebula.App.Shared.Pages.Settings>();
        component.WaitForAssertion(() =>
        {
            Assert.Contains("Modelos e IA", component.Markup);
            Assert.Contains("Agente e Seguranca", component.Markup);
            Assert.Contains("Execucao e Qualidade", component.Markup);
            Assert.Contains("Pesquisa e Curiosidade", component.Markup);
            Assert.Contains("Preferencias do Usuario", component.Markup);
            Assert.Contains("Memoria e Dados", component.Markup);
            Assert.Contains("O que cada parte da autonomia faz", component.Markup);
            Assert.Contains("Perfis de autonomia", component.Markup);
            Assert.Contains("Selecionar um perfil aqui nao liga o worker", component.Markup);
        });
    }

    [Fact]
    public async Task settings_must_manage_open_questions_with_explicit_authorization()
    {
        RegisterPageServices(new FakeManager(), new FakeLlamaClient());

        var component = Render<Nebula.App.Shared.Pages.Settings>();
        component.WaitForAssertion(() =>
            Assert.Contains("Perguntas abertas e curiosidade", component.Markup));

        var state = Services.GetRequiredService<NebulaWorkspaceState>();
        var service = Services.GetRequiredService<NebulaOpenQuestionService>();
        await service.CreateAsync(
            state.UserMemoryUserId,
            state.ResolvedWorkspace.Root,
            "Quais dependencias mudaram?",
            "Sugestao do worker para manter o projeto saudavel.",
            "Listar dependencias e changelog.",
            origin: NebulaOpenQuestionOrigin.SystemSuggestion);

        component.FindAll("button")
            .Single(button => button.TextContent.Contains(
                "Recarregar perguntas",
                StringComparison.OrdinalIgnoreCase))
            .Click();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Quais dependencias mudaram?", component.Markup);
            Assert.Contains("somente sugestao", component.Markup);
        });

        component.FindAll("button")
            .Single(button => button.TextContent.Contains(
                "Autorizar pesquisa",
                StringComparison.OrdinalIgnoreCase))
            .Click();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Pesquisa autorizada explicitamente", component.Markup);
            Assert.Contains("pesquisa autorizada", component.Markup);
        });
    }

    [Fact]
    public void quick_settings_must_persist_sandbox_preferences()
    {
        var store = new FakeSandboxSettingsStore();
        var workspace = Path.Combine(
            Path.GetTempPath(),
            $"nebula-sandbox-{Guid.NewGuid():N}");
        RegisterPageServices(
            new FakeManager(),
            new FakeLlamaClient(),
            sandboxSettingsStore: store);

        var component = Render<Nebula.App.Shared.Pages.Settings>();
        component.WaitForAssertion(() =>
            Assert.Contains("Sandbox de comandos", component.Markup));

        component.Find("#user-id").Change("user-a");
        component.Find("#workspace-root").Change(workspace);
        component.Find("#sandbox-scope").Change("workspace");
        component.Find("#sandbox-mode").Change("docker");
        component.Find("#sandbox-image").Change("custom/image:latest");
        component.Find("#sandbox-memory").Change("1024");
        component.Find("#sandbox-cpu").Change("1.5");
        component.FindAll("button")
            .Single(button => button.TextContent.Contains(
                "Salvar configuracao",
                StringComparison.OrdinalIgnoreCase))
            .Click();

        component.WaitForAssertion(() =>
        {
            var saved = Assert.Single(store.SavedSettings);
            Assert.Equal("user-a", saved.UserId);
            Assert.Equal(workspace, saved.Workspace);
            Assert.Equal(SandboxMode.Docker, saved.Mode);
            Assert.Equal("custom/image:latest", saved.Image);
            Assert.Equal(1024, saved.MemoryLimitMb);
            Assert.Equal(1.5, saved.CpuLimit);

            var settings = Services.GetRequiredService<NebulaRuntimeSettings>();
            Assert.Equal(SandboxMode.Docker, settings.SandboxMode);
            Assert.Equal("custom/image:latest", settings.SandboxImage);
            Assert.Equal(1024, settings.SandboxMemoryLimitMb);
            Assert.Equal(1.5, settings.SandboxCpuLimit);
            Assert.Contains(
                JSInterop.Invocations,
                invocation => invocation.Identifier == "localStorage.setItem");
        });
    }

    [Fact]
    public void settings_must_load_sandbox_from_global_database_row()
    {
        var workspace = Path.Combine(
            Path.GetTempPath(),
            $"nebula-sandbox-{Guid.NewGuid():N}");
        var store = new FakeSandboxSettingsStore();
        store.Seed(new SandboxSettings(
            "user-a",
            string.Empty,
            SandboxMode.Docker,
            "global/image:latest",
            2048,
            2,
            DateTimeOffset.UtcNow));
        RegisterPageServices(
            new FakeManager(),
            new FakeLlamaClient(),
            sandboxSettingsStore: store);

        var runtimeSettings = Services.GetRequiredService<NebulaRuntimeSettings>();
        runtimeSettings.UserId = "user-a";
        runtimeSettings.WorkspaceRoot = workspace;

        var component = Render<Nebula.App.Shared.Pages.Settings>();
        component.WaitForAssertion(() =>
        {
            var state = Services.GetRequiredService<NebulaWorkspaceState>();
            Assert.Equal("docker", state.QuickSettings.SandboxMode);
            Assert.Equal("global", state.QuickSettings.SandboxScope);
            Assert.True(state.IsSandboxInheritedFromGlobal);
            Assert.Equal(SandboxMode.Docker, runtimeSettings.SandboxMode);
            Assert.Equal("global/image:latest", runtimeSettings.SandboxImage);
            Assert.Equal(2048, runtimeSettings.SandboxMemoryLimitMb);
            Assert.Equal(2, runtimeSettings.SandboxCpuLimit);
        });
    }

    [Fact]
    public async Task saving_global_scope_must_remove_workspace_override()
    {
        var workspace = Path.Combine(
            Path.GetTempPath(),
            $"nebula-sandbox-{Guid.NewGuid():N}");
        var store = new FakeSandboxSettingsStore();
        store.Seed(new SandboxSettings(
            "user-a",
            workspace,
            SandboxMode.Docker,
            "workspace/image:latest",
            1024,
            1,
            DateTimeOffset.UtcNow));
        RegisterPageServices(
            new FakeManager(),
            new FakeLlamaClient(),
            sandboxSettingsStore: store);

        var runtimeSettings = Services.GetRequiredService<NebulaRuntimeSettings>();
        runtimeSettings.UserId = "user-a";
        runtimeSettings.WorkspaceRoot = workspace;

        var component = Render<Nebula.App.Shared.Pages.Settings>();
        component.WaitForAssertion(() =>
            Assert.Contains("Sandbox de comandos", component.Markup));

        component.Find("#sandbox-scope").Change("global");
        component.FindAll("button")
            .Single(button => button.TextContent.Contains(
                "Salvar configuracao",
                StringComparison.OrdinalIgnoreCase))
            .Click();

        component.WaitForAssertion(() =>
            Assert.Contains("Configuracao salva", component.Markup));

        var effective = await store.GetEffectiveAsync("user-a", workspace);
        Assert.NotNull(effective);
        Assert.Equal(string.Empty, effective!.Workspace);
        Assert.Equal(SandboxMode.Docker, effective.Mode);
        Assert.Equal("workspace/image:latest", effective.Image);

        var setItem = Assert.Single(
            JSInterop.Invocations,
            invocation => invocation.Identifier == "localStorage.setItem");
        var cachedSnapshot = JsonSerializer.Deserialize<NebulaRuntimeSettingsSnapshot>(
            Assert.IsType<string>(setItem.Arguments[1]));
        Assert.NotNull(cachedSnapshot);
        Assert.Equal("global", cachedSnapshot!.SandboxScope);
    }

    [Fact]
    public void local_snapshot_must_keep_global_scope_without_database_row()
    {
        var workspace = Path.Combine(
            Path.GetTempPath(),
            $"nebula-sandbox-{Guid.NewGuid():N}");
        var snapshot = new NebulaRuntimeSettingsSnapshot
        {
            MainModel = "qwen3:8b",
            WorkspaceRoot = workspace,
            SandboxMode = SandboxMode.Docker,
            SandboxConfigured = true,
            SandboxScope = "global"
        };
        JSInterop
            .Setup<string?>("localStorage.getItem", "nebula.quick-settings.v1")
            .SetResult(JsonSerializer.Serialize(snapshot));
        RegisterPageServices(new FakeManager(), new FakeLlamaClient());

        var component = Render<Nebula.App.Shared.Pages.Settings>();
        component.WaitForAssertion(() =>
        {
            var state = Services.GetRequiredService<NebulaWorkspaceState>();
            Assert.Equal("global", state.QuickSettings.SandboxScope);
            Assert.Equal("docker", state.QuickSettings.SandboxMode);
        });
    }

    [Fact]
    public void legacy_local_snapshot_must_not_override_server_sandbox_mode()
    {
        JSInterop
            .Setup<string?>("localStorage.getItem", "nebula.quick-settings.v1")
            .SetResult("""{"MainModel":"qwen3:8b","SandboxMode":1}""");
        RegisterPageServices(new FakeManager(), new FakeLlamaClient());

        var component = Render<Nebula.App.Shared.Pages.Settings>();
        component.WaitForAssertion(() =>
        {
            var runtimeSettings = Services.GetRequiredService<NebulaRuntimeSettings>();
            var state = Services.GetRequiredService<NebulaWorkspaceState>();
            Assert.Equal(SandboxMode.Disabled, runtimeSettings.SandboxMode);
            Assert.Equal("disabled", state.QuickSettings.SandboxMode);
        });
    }

    [Fact]
    public void conservative_profile_must_not_disable_server_docker_floor()
    {
        RegisterPageServices(
            new FakeManager(),
            new FakeLlamaClient(),
            sandboxModeFloor: SandboxMode.Docker);

        var runtimeSettings = Services.GetRequiredService<NebulaRuntimeSettings>();
        runtimeSettings.AutonomyProfile = AutonomyProfile.Conservative;

        var component = Render<Nebula.App.Shared.Pages.Settings>();
        component.WaitForAssertion(() =>
            Assert.Contains("Sandbox de comandos", component.Markup));

        var state = Services.GetRequiredService<NebulaWorkspaceState>();
        Assert.True(state.IsSandboxModeLockedForSelectedProfile);
        Assert.True(component.Find("#sandbox-mode").HasAttribute("disabled"));

        state.QuickSettings.SandboxMode = "disabled";
        state.NormalizeSandboxForSelectedProfile();

        Assert.Equal("docker", state.QuickSettings.SandboxMode);
    }

    [Fact]
    public void profile_change_must_refresh_auto_approve_defaults_when_not_configured()
    {
        RegisterPageServices(new FakeManager(), new FakeLlamaClient());
        var state = Services.GetRequiredService<NebulaWorkspaceState>();
        state.QuickSettings.AutonomyProfile = "yolo";
        state.QuickSettings.AutoApproveCommandsConfigured = false;

        state.NormalizeSandboxForSelectedProfile();

        Assert.True(state.QuickSettings.AutoApproveCommands);
        Assert.False(state.QuickSettings.AutoApproveCommandsConfigured);
    }

    [Fact]
    public void profile_change_must_preserve_explicit_auto_approve_choice()
    {
        RegisterPageServices(new FakeManager(), new FakeLlamaClient());
        var state = Services.GetRequiredService<NebulaWorkspaceState>();
        state.SetAutoApproveCommands(true);
        state.QuickSettings.AutonomyProfile = "conservative";

        state.NormalizeSandboxForSelectedProfile();

        Assert.True(state.QuickSettings.AutoApproveCommands);
        Assert.True(state.QuickSettings.AutoApproveCommandsConfigured);
    }

    private static AngleSharp.Dom.IElement FindModeButton(
        IRenderedComponent<Chat> component,
        string label)
    {
        return component.FindAll(".nebula-mode-selector__button")
            .Single(button => button.TextContent.Trim().Equals(
                label,
                StringComparison.OrdinalIgnoreCase));
    }

    private static void AssertReasoningBeforeResponse(
            IRenderedComponent<Chat> component)
    {
        var responseStack = component.Find(".nebula-response-stack");
        Assert.True(responseStack.Children.Length >= 2);
        Assert.Equal("DETAILS", responseStack.Children[0].TagName);
        Assert.Equal("SECTION", responseStack.Children[1].TagName);
    }

    [Fact]
    public async Task chat_page_must_render_saved_conversations_in_history_rail()
    {
        var repository = new InMemoryConversationMemoryRepository();
        var conversationId = Guid.NewGuid();
        await repository.UpsertStateAsync(new ConversationState
        {
            ConversationId = conversationId,
            CurrentGoal = "Refatorar o modulo de seguranca",
            UpdatedAt = DateTime.UtcNow
        });

        Services.AddSingleton<IConversationMemoryRepository>(repository);
        RegisterPageServices(new FakeManager(), new FakeLlamaClient());

        var component = Render<Chat>();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Historico", component.Markup);
            Assert.Contains("Refatorar o modulo de seguranca", component.Markup);
        });
    }

    [Fact]
    public async Task chat_page_must_open_conversation_when_history_item_is_clicked()
    {
        var repository = new InMemoryConversationMemoryRepository();
        var conversationId = Guid.NewGuid();
        await repository.UpsertStateAsync(new ConversationState
        {
            ConversationId = conversationId,
            CurrentGoal = "Conversa salva",
            UpdatedAt = DateTime.UtcNow
        });
        await repository.AddMessageAsync(new ConversationMessage
        {
            ConversationId = conversationId,
            Role = ConversationRoles.User,
            Content = "primeira pergunta"
        });
        await repository.AddMessageAsync(new ConversationMessage
        {
            ConversationId = conversationId,
            Role = ConversationRoles.Assistant,
            Content = "primeira resposta"
        });

        var manager = new FakeManager();
        Services.AddSingleton<IConversationMemoryRepository>(repository);
        RegisterPageServices(manager, new FakeLlamaClient());

        var component = Render<Chat>();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Conversa salva", component.Markup);
        });

        component.Find(".nebula-history-item").Click();

        component.WaitForAssertion(() =>
        {
            Assert.Equal(conversationId, manager.ActiveConversationId);
            Assert.Contains("primeira pergunta", component.Markup);
            Assert.Contains("primeira resposta", component.Markup);
        });
    }

    [Fact]
    public void chat_page_must_show_mission_panel_with_plan_when_agent_turn_is_active()
    {
        var manager = new FakeManager
        {
            ManageConversationAsyncHandler = (_, _, _) => Task.FromResult(new ConversationTurn
            {
                Prompt = "Crie um script hello.py",
                Mode = InteractionMode.Agent,
                ModelName = "qwen3:8b",
                Classification = InteractionMode.Agent.ToString(),
                Response = "Script criado.",
                ActionStatus = ActionExecutionStatus.Completed,
                CurrentPlan = "#1 [completed] Create hello.py\n#2 [completed] Verify with Get-ChildItem"
            })
        };

        RegisterPageServices(manager, new FakeLlamaClient());

        var component = Render<Chat>();
        Services.GetRequiredService<NebulaWorkspaceState>().SelectInteractionMode(InteractionMode.Agent);

        component.Find("textarea").Input("Crie um script hello.py");
        FindButton(component, "Enviar").Click();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Missao atual", component.Markup);
            Assert.Contains("Concluido", component.Markup);
            Assert.Contains("Create hello.py", component.Markup);
            Assert.Contains("Get-ChildItem", component.Markup);
            Assert.Contains("Concluidos: 2", component.Markup);
        });
    }

    [Fact]
    public void audit_page_must_render_approved_commands_from_repository()
    {
        var repository = new FakeCommandRepository
        {
            Approved =
            [
                new StoredCommand
                {
                    Id = Guid.NewGuid(),
                    Objective = "List files",
                    Command = "Get-ChildItem",
                    OsType = "Windows",
                    WorkingDirectory = "C:\\work",
                    Shell = "powershell",
                    SafetyDecision = "Allow",
                    ApprovedByUser = true,
                    Executed = true,
                    ExitCode = 0,
                    ExecutedAt = DateTimeOffset.UtcNow,
                    CreatedAt = DateTime.UtcNow
                }
            ]
        };
        Services.AddSingleton<ICommandRepository>(repository);
        RegisterPageServices(new FakeManager(), new FakeLlamaClient());

        var component = Render<Audit>();

        component.WaitForAssertion(() =>
        {
            Assert.Contains("Get-ChildItem", component.Markup);
            Assert.Contains("Manual", component.Markup);
            Assert.Contains("List files", component.Markup);
            Assert.Contains("Allow", component.Markup);
            Assert.Contains("powershell", component.Markup);
        });
    }

    private sealed class FakeCommandRepository : ICommandRepository
    {
        public List<StoredCommand> Approved { get; set; } = [];

        public Task<StoredCommand> SaveAsync(StoredCommand command, CancellationToken cancellationToken = default)
            => Task.FromResult(command);

        public Task<StoredCommand?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult<StoredCommand?>(null);

        public Task<IEnumerable<StoredCommand>> GetByRequestIdAsync(Guid requestId, CancellationToken cancellationToken = default)
            => Task.FromResult<IEnumerable<StoredCommand>>(new List<StoredCommand>());

        public Task<StoredCommand> UpdateExecutionAsync(Guid commandId, bool executed, string? result, CancellationToken cancellationToken = default)
            => Task.FromResult(new StoredCommand { Id = commandId });

        public Task<StoredCommand> UpdateExecutionDetailsAsync(
            Guid commandId,
            bool executed,
            string? result,
            int? exitCode,
            string? standardOutput,
            string? standardError,
            DateTimeOffset? executedAt,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new StoredCommand { Id = commandId, Executed = executed });

        public Task<IEnumerable<StoredCommand>> GetApprovedCommandsAsync(int skip = 0, int take = 100, CancellationToken cancellationToken = default)
            => Task.FromResult<IEnumerable<StoredCommand>>(Approved);

        public Task<IEnumerable<StoredCommand>> GetByOsTypeAsync(string osType, CancellationToken cancellationToken = default)
            => Task.FromResult<IEnumerable<StoredCommand>>(new List<StoredCommand>());

        public Task<IEnumerable<StoredCommand>> GetExecutedCommandsAsync(int skip = 0, int take = 100, CancellationToken cancellationToken = default)
            => Task.FromResult<IEnumerable<StoredCommand>>(Approved);

        public Task<CommandVerification> SaveVerificationAsync(CommandVerification verification, CancellationToken cancellationToken = default)
            => Task.FromResult(verification);

        public Task<CommandVerification?> GetVerificationAsync(Guid commandId, CancellationToken cancellationToken = default)
            => Task.FromResult<CommandVerification?>(null);
    }

    [Fact]
    public void can_approve_command_must_allow_pending_migration()
    {
        RegisterPageServices(new FakeManager(), new FakeLlamaClient());
        var state = Services.GetRequiredService<NebulaWorkspaceState>();

        var command = new CommandExecution
        {
            OperationKind = OperationKind.Migration,
            MigrationAction = MigrationAction.Create,
            MigrationName = "AddUsers",
            Run = "migration create AddUsers",
            SafetyDecision = CommandSafetyDecisionType.AskApproval
        };

        Assert.True(state.CanApproveCommand(command));
    }

    private sealed class FakeManager : IManager
    {
        public Guid ActiveConversationId { get; private set; } = Guid.NewGuid();

        public Func<UserMessage, IProgress<ConversationTurn>?, CancellationToken, Task<ConversationTurn>> ManageConversationAsyncHandler { get; set; }
            = (message, _, _) => Task.FromResult(new ConversationTurn
            {
                Prompt = message.Content,
                Mode = message.Mode,
                ModelName = "qwen3:8b",
                Classification = message.Mode.ToString(),
                Response = "Resposta padrao"
            });

        public Func<CommandExecution, IProgress<ConversationTurn>?, CancellationToken, Task<ConversationTurn>> RunApprovedCommandAsyncHandler { get; set; }
            = (command, _, _) => Task.FromResult(new ConversationTurn
            {
                Prompt = $"Aprovar e executar: {command.Run}",
                Mode = InteractionMode.Agent,
                ModelName = "qwen3:8b",
                Classification = InteractionMode.Agent.ToString(),
                Response = "Comando aprovado executado.",
                ActionStatus = ActionExecutionStatus.Completed
            });

        public Task<ConversationTurn> ManageConversationAsync(UserMessage message)
        {
            return ManageConversationAsync(message, progress: null, cancellationToken: default);
        }

        public Task<ConversationTurn> ManageConversationAsync(
            UserMessage message,
            IProgress<ConversationTurn>? progress,
            CancellationToken cancellationToken = default)
        {
            return ManageConversationAsyncHandler(message, progress, cancellationToken);
        }

        public Task<ConversationTurn> RunApprovedCommandAsync(
            CommandExecution command,
            IProgress<ConversationTurn>? progress,
            CancellationToken cancellationToken = default)
        {
            return RunApprovedCommandAsyncHandler(command, progress, cancellationToken);
        }

        public Task<ConversationTurn> RunApprovedCommandAsync(
            CommandExecution command,
            IProgress<ConversationTurn>? progress,
            ApprovalScope scope,
            CancellationToken cancellationToken = default)
        {
            return RunApprovedCommandAsyncHandler(command, progress, cancellationToken);
        }

        public Func<AgentRun, IProgress<ConversationTurn>?, CancellationToken, Task<ConversationTurn>> ResumeTaskAsyncHandler { get; set; }
            = (run, _, _) => Task.FromResult(new ConversationTurn
            {
                Prompt = run.Prompt,
                Mode = InteractionMode.Agent,
                ModelName = "qwen3:8b",
                Classification = InteractionMode.Agent.ToString(),
                Response = "Tarefa retomada.",
                ActionStatus = ActionExecutionStatus.Completed
            });

        public Task<ConversationTurn> ResumeTaskAsync(
            AgentRun run,
            IProgress<ConversationTurn>? progress,
            CancellationToken cancellationToken = default)
        {
            return ResumeTaskAsyncHandler(run, progress, cancellationToken);
        }

        public Task<string> ManageResponse(UserMessage message)
        {
            return Task.FromResult(message.Content);
        }

        public Guid StartNewConversation()
        {
            ActiveConversationId = Guid.NewGuid();
            return ActiveConversationId;
        }

        public Guid SelectConversation(Guid conversationId)
        {
            ActiveConversationId = conversationId;
            return ActiveConversationId;
        }

        public Task<string> GenerateCommandSteps(string userRequest)
        {
            throw new NotSupportedException();
        }

        public Task<bool> VerifyCommandCorrectAsync(Command command)
        {
            throw new NotSupportedException();
        }

        public Task<bool> VerifyCommandSafetyAsync(Command command)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class FakeLlamaClient : ILlamaClient
    {
        public string LlamaUrl { get; set; } = "http://localhost:11434/api/generate";

        public string SelectedModel { get; private set; } = "qwen3:8b";

        public Task<string> GetResponseAsync(string prompt)
        {
            return Task.FromResult(prompt);
        }

        public Task<string> GetResponseAsync(
            string prompt,
            IProgress<LlamaStreamUpdate>? progress,
            CancellationToken cancellationToken = default)
        {
            progress?.Report(new LlamaStreamUpdate
            {
                Response = prompt,
                Reasoning = "Mock reasoning"
            });

            return Task.FromResult(prompt);
        }

        public Task<LlamaRuntimeState> GetRuntimeStateAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new LlamaRuntimeState
            {
                GenerateUrl = LlamaUrl,
                ApiBaseUrl = "http://localhost:11434/api",
                SelectedModel = SelectedModel,
                IsAvailable = true,
                SelectedModelInstalled = true,
                InstalledModels =
                [
                    new LlamaModelInfo
                    {
                        Name = SelectedModel,
                        SizeBytes = 4L * 1024 * 1024 * 1024,
                        ModifiedAt = DateTimeOffset.UtcNow,
                        Details = new LlamaModelDetails
                        {
                            Family = "qwen",
                            ParameterSize = "8B",
                            QuantizationLevel = "Q4_K_M",
                            Format = "gguf"
                        }
                    }
                ]
            });
        }

        public Task<string?> GetServerVersionAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult<string?>("0.24.0");
        }

        public Task<IReadOnlyList<LlamaModelInfo>> GetInstalledModelsAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<LlamaModelInfo>>(
            [
                new LlamaModelInfo
                {
                    Name = SelectedModel
                }
            ]);
        }

        public Task<bool> SelectModelAsync(string modelName, CancellationToken cancellationToken = default)
        {
            SelectedModel = modelName;
            return Task.FromResult(true);
        }

        public Task<bool> EnsureInstalledModelSelectedAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(true);
        }

        public Task<LlamaPullResult> PullModelAsync(string modelName, bool activateAfterInstall = false, IProgress<LlamaPullProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            SelectedModel = modelName;
            return Task.FromResult(new LlamaPullResult
            {
                ModelName = modelName,
                Success = true,
                Activated = activateAfterInstall,
                Message = "Mock pull concluido."
            });
        }
    }
}

public sealed class FakeVoiceInteractionService : IVoiceInteractionService
{
    public List<string> SpokenTexts { get; } = [];

    public VoiceSessionState State { get; private set; } = VoiceSessionState.Idle;

    public VoiceCapabilities GetCapabilities()
    {
        return new VoiceCapabilities(
            true,
            false,
            true,
            false,
            null,
            "fake",
            null);
    }

    public Task<VoiceInputResult> AcceptInputAsync(
        VoiceInputRequest request,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new VoiceInputResult(
            true,
            request.FallbackText ?? string.Empty,
            VoiceInputSource.Text,
            true,
            null));
    }

    public Task<VoiceOutputResult> SpeakAsync(
        VoiceOutputRequest request,
        CancellationToken cancellationToken = default)
    {
        SpokenTexts.Add(request.Text);
        State = VoiceSessionState.Speaking;
        return Task.FromResult(new VoiceOutputResult(
            true,
            true,
            false,
            null,
            new byte[] { 1, 2, 3 },
            "audio/wav"));
    }

    public void Interrupt()
    {
        State = VoiceSessionState.Cancelled;
    }
}

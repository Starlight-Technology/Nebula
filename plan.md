# Nebula — Roadmap para um Ser Digital Persistente

- [x] P0. Cancelar cooperativamente tarefas após 60 s sem renovação e verificar a recuperação após perda prolongada do banco.
- [x] P1. Validar os parâmetros declarados pelo catálogo de ferramentas de forma fail-closed antes do despacho; adicionar regressão para hipótese obrigatória ausente em experimentos.
- [x] P1. Na retomada, apresentar ações persistidas como concluídas para evitar repetições e orientar inspeção do estado após ações sem sucesso confirmado.
- [x] P0. Persistir intenção antes do despacho e bloquear retomada automática de ação não idempotente cujo resultado ficou incerto após interrupção.

- [x] P0. Recuperar tarefas abandonadas por expiração da atividade do worker e preservar execuções longas de outra instância. Ensaio de queda real em contêineres concluído.

- [x] P0. Testar concorrência com falha na fila após reserva PostgreSQL e impedir reexecução ao reabrir.

- [x] P0. Impedir reserva duplicada de aprovações no PostgreSQL entre instâncias do orquestrador.

- [x] P1. Validar aprovação e retomada de FileRead na CLI com PostgreSQL e resposta exata.
- [x] P1. Retirar controles ao vivo de execuções encerradas em AwaitingApproval e limpar a retomada em eventos finais.
- [x] P1. Validar aprovação pendente de FileRead entre três processos e impedir reexecução da mesma aprovação.

- [x] P1. Planejar localmente a leitura explícita de um código no workspace com a política de operação intacta. Três execuções concluídas em menos de 410 ms cada.

- [x] P0. Impedir que uma ação aprovada malsucedida seja anunciada ao planejador como concluída.

- [x] P0. Serializar as classes de integração Agent que migram o mesmo banco PostgreSQL descartável.

- [x] P1. Concluir leitura explícita de código com a evidência do primeiro FileRead. Validado com uma ação e resposta exata em PostgreSQL 15.

- [x] P0. Preservar indentação e rejeitar gerações Ollama interrompidas ou com fragmentos JSON inválidos.

- [x] Instrumentar a latência até o primeiro despacho no runner.

## Prioridade operacional em 2026-12-15

- [x] P1. Exigir conclusão dos checkpoints antes de finalizar a execução e preservar o marcador em revisões.

- [x] P1. Medir a primeira ação real com qwen2.5-coder:3b em CPU. Despacho em 223,754 s e FileRead confirmado pelo PostgreSQL. Ver AGENTS.md.
- [x] P1. Evitar leituras repetidas sem progresso: FileRead de arquivo inalterado e ja lido no run e bloqueado sem gerar nova evidencia, e o planner recebe a lista de arquivos ja lidos; nova leitura continua permitida quando o arquivo muda. Coberto por tres testes deterministas em AgentActionRunnerTest. Ensaio real de 2026-12-15: 1 FileRead + 1 cat, 150,389 s (primeiro passo 45,117 s) contra 7 FileRead e 826,380 s do baseline; marcador recuperado, mas a resposta ainda incluiu prefixo alem do codigo.
- [x] P1. Avaliar o custo do prompt de decisao de 5.307 tokens e reduzir o numero de decisoes por tarefa no ensaio real. O prompt principal mediu 2.050 tokens e o ensaio usou tres decisoes em vez de nove.
- [x] P1. Garantir resposta final verbatim quando o pedido exige apenas o codigo/conteudo e inferir o caminho de FileRead sem `targetPath`. Ensaio `NEBULA-VERBATIM-6613` armazenou exatamente o marcador em 294,032 s; cinco testes cobrem normalizacao e inferencia.
- [x] P1. Ignorar correcao redundante do verificador para FileRead de arquivo ja lido e inalterado, evitando retry bloqueado pela deduplicacao e contagem de leitura repetida; um teste cobre o fluxo.

- [x] P0. Encerrar o turno da CLI em SIGTERM com registro de cancelamento confirmado em PostgreSQL e Ollama local.

- [x] P3. Priorizar README e docs na indexação limitada e excluir links e saídas de build aninhadas.

- [x] P0. Cancelar cooperativamente o run após recusa de renovação. Validado com dois contextos PostgreSQL no store e cancelamento no runner.
- [x] P0. Aplicar orçamento de tokens e rede mesmo sem registro do run e limitar o intervalo de consulta.
- [x] P1. Registrar falha do objetivo ativo em erro de leitura e observar conclusão gravada em outro contexto.
- [x] P1. Reconciliar objetivos Running com job terminal do mesmo run no PostgreSQL após interrupção entre gravações.
- [x] P1. Validar dependências antes de aplicar revisões de plano e reservar a conclusão de etapas ao executor.
- [x] P1. Retomar a leitura da continuação aprovada após observar Running.
- [x] P1. Atualizar LastRunId para a continuação vinculada e ignorar resultados antigos.
- [x] P0. Limitar buffers de eventos e proteger a persistência antes de publicar conclusão.
- [x] P0. Corrigir a consulta de status e a gravação de cancelamento ou falha na entrada da fila.
- [x] P0. Limitar a fila de runs e validar cancelamento antes de executar e ao desligar.
- [x] P1. Bloquear uma ação associada a uma etapa com pré-requisito pendente. A associação ainda usa correspondência textual do objetivo.
- [x] P0. Proteger pausas, bloqueios e runs mais novos ao recuperar reservas expiradas.
- [x] P0. Exercitar dois processos CLI durante a indisponibilidade temporária de PostgreSQL 15 com uma continuação de teste e conferir a notificação única.
- [x] P0. Serializar inicialização do esquema e atualizar presença por escopo sem conflito de criação em dois processos.
- [x] P0. Reutilizar retry de conexão na Web e CLI. Validar CLI com acesso ao banco atrasado em seis segundos.
- [ ] P1. Validar aprovação com modelo local, ferramentas reais e dois workers, sem preparar o resultado da continuação. Bloqueado neste ensaio: o Ollama disponível está em um container `network=none`, sem porta publicada; não alterar o serviço em execução para habilitar acesso.

Objetivo: transformar o Nebula de um assistente local-first e agente de desenvolvimento em um companheiro digital persistente: uma entidade de software com identidade consistente, memoria autobiografica auditavel, mundo virtual proprio, computador e ferramentas, capacidade de pesquisar e aprender, iniciativa proativa e interacao natural com seu usuario. O agente de desenvolvimento atual continua sendo uma de suas capacidades centrais — nao sera descartado nem reescrito sem necessidade.

**Visao do produto:** o Nebula deve parecer presente e continuo, sem fingir consciencia ou vida biologica. Sua personalidade, estado, lembrancas, objetivos e atividades precisam corresponder a dados e processos reais. Ele pode agir por iniciativa propria dentro de limites configurados, explicar o que fez, apresentar evidencias e pedir autorizacao quando necessario.

## Legenda de status

- `[x]` Implementado e conectado a um fluxo real.
- `[~]` Parcial: existe codigo/servico/UI, mas falta wiring, teste, enforcement ou prova E2E.
- `[ ]` Planejado ou nao encontrado no codigo atual.

Ultima reconciliacao documental: 2026-12-11 (Fase 18 concluida; Fase 19 parcial). As Fases 13, 14 e 16 (identidade, memoria episodica/semantica/procedimental e worker autonomo com objetivos, leases, agenda, watch, notificacoes e budgets) foram validadas com testes no Toolbox e PostgreSQL 15 real via Podman; a Fase 17 foi fechada no escopo atual com cofre de credenciais, calendario local com UI/revogacao/lembretes locais, ferramenta `browser` de escrita/upload com aprovacao explicita, pagina `/capabilities`, mounts/limites do computador no sidecar e monitor continuo de quota que cancela execucoes acima do limite. A Fase 18 adiciona pesquisa exploratoria curta, claims epistemicos, experimentos reprodutiveis em laboratorio isolado, avaliador de conhecimento, feedback auditavel, auto-melhoria com branch/patch/testes e revisao humana, benchmark/rollback de prompts e politica que bloqueia fine-tuning automatico sem dataset curado e benchmark de regressao. A migration e o store de feedback da Fase 18 foram validados em PostgreSQL 15 real via Podman. A Fase 19 avancou com a camada de voz (contratos STT/TTS, cancelamento/interrupcao e fallback textual), TTS local via `espeak-ng`, STT local via `whisper-cli`, captura de microfone no Chat, sincronizacao basica de fala no Habitat e percepcao local de imagens/documentos com a ferramenta `perceive` e a pagina `/perception`. Ainda faltam conversa por voz com o avatar, visao real de imagens, notificacoes proativas com controle de categoria no backend, canais acessiveis e validacao E2E com modelos locais. Os status abaixo refletem os fluxos e verificacoes registrados nesta data.

## Principios

- [x] Todo resultado importante deve ser verificavel por evidencias reais: arquivos criados, testes executados, logs, screenshots, builds ou artefatos.
- [x] O agente deve agir em ciclos pequenos: entender, planejar, executar, observar, corrigir e finalizar.
- [x] Autonomia nao deve significar falta de controle: comandos perigosos continuam bloqueados, comandos sensiveis pedem aprovacao e o usuario pode ativar auto-aprovacao consciente.
- [x] A UI deve refletir o estado real do sistema: plano atual, comandos pendentes, aprovacoes, execucao, falhas, retries e conclusao.
- [x] O Nebula deve preferir ferramentas deterministicas sempre que possivel: compiladores, testes, linters, parsers, formatadores e scanners antes de julgamento subjetivo da LLM.
- [x] Memoria e aprendizado devem ser auditaveis, com fonte, confianca, data, experimento e resultado observado.

## Fase 1 - Fundacao de agente confiavel

- [x] Criar um modelo de `TaskSession` persistente para representar objetivos longos, passos, status, artefatos e decisoes (`AgentRun` + `IAgentRunStore` com passos, plano, artefatos e aprovacoes).
- [x] Separar claramente estados de execucao: planejando, aguardando aprovacao, executando, observando, corrigindo, bloqueado, completo e cancelado (`ActionExecutionStatus` com `Observing`, `Correcting` e `Blocked` emitidos no fluxo real).
- [x] Persistir o plano de acao do agente no banco, nao apenas no turno de conversa (`agent_runs.CurrentPlan`, checkpoints no loop).
- [x] Adicionar retomada de tarefas interrompidas, com contexto de plano, arquivos alterados e ultima observacao (`IManager.ResumeTaskAsync` + botao na tela `/agent-runs`).
- [x] Criar um painel de "missao atual" na UI com checklist vivo, progresso e proximas acoes (card no side rail do Chat com plano, comandos executados, artefatos e aprovacoes).
- [x] Registrar todos os comandos com working directory, shell, exit code, stdout, stderr, decisao de seguranca e aprovacao (`commands` + `agent_step_records` expandidos).
- [x] Adicionar uma visao de auditoria para comandos aprovados manualmente ou automaticamente (tela `/audit`).

## Fase 2 - Escrita de projetos completos

- [x] Criar templates de projeto por linguagem e framework: .NET, Blazor, Node, React, Python, CLI, API, worker e scripts simples (`ProjectTemplateCatalog`: dotnet-console, dotnet-api, python-script, python-package, node-cli).
- [x] Implementar deteccao automatica de stack existente por arquivos: `.sln`, `.csproj`, `package.json`, `pyproject.toml`, `requirements.txt`, `Dockerfile` (`DeterministicStackDetector` + `WorkspaceMapService`).
- [x] Criar uma camada de "workspace map" que indexa arquivos, modulos, testes, dependencias e comandos conhecidos (`IWorkspaceMapService` injetado no decision prompt).
- [x] Ensinar o agente a gerar uma especificacao tecnica antes de criar projetos grandes (regra `PROJECT_SPEC.md` no prompt do planner).
- [x] Adicionar modo "criar projeto completo" com etapas padrao: requisitos, arquitetura, scaffold, implementacao, testes, build, smoke test e resumo (`OperationKind.ProjectScaffold` + `IProjectScaffolder` + validacao pos-scaffold).
- [x] Fazer o agente criar e atualizar README, scripts de setup, exemplos de uso e notas de execucao (templates incluem README e `.gitignore`).
- [x] Adicionar suporte a multi-file patches planejados, com revisao antes de aplicar quando o risco for alto (`OperationKind.PlannedPatch` + `plannedFiles` no JSON de decisao + `IPlannedPatchApplier`; arquivos com extensao de script ou fora das raizes permitidas pedem aprovacao antes de aplicar).
- [x] Criar catálogo/registry de ferramentas (`IAgentToolRegistry`: read/write/edit/patch/shell/scaffold/migration/glob/grep; `action.tool` mapeia para `OperationKind` existente; `edit` faz substituicao exata e unica; `glob`/`grep` sao buscas read-only limitadas ao workspace).
- [x] Criar validadores por stack para garantir que arquivos essenciais existem e comandos basicos funcionam (`IProjectStackValidator`).

## Fase 3 - Execucao robusta de scripts e ferramentas

- [x] Criar um executor detalhado unico para comandos, scripts, escrita de arquivo e leitura de arquivo.
- [x] Adicionar suporte a timeouts configuraveis por tipo de comando (`CommandTimeoutSeconds` para terminais e `ScriptTimeoutSeconds` para scripts, com falha clara e retry quando estourado; default `0` desliga o timeout para maquinas lentas).
- [x] Capturar stdout e stderr em streaming para a UI durante execucao longa (`IShellOutputObserver` + `IStreamingShellExecutor` no `ShellExecutor` por linha, fuso de linhas consecutivas por comando em `session.EmitStreamOutput` e `ActionExecutionEventKind.StreamOutput` renderizado como evento no Chat).
- [x] Detectar prompts interativos e interromper com mensagem clara quando o comando exigir input manual (`InteractivePromptDetector` no `ShellExecutor`: leitura incremental de stdout/stderr, padroes como `[y/N]`, `Press any key`, `Continue?`, `Password:`; graca de 250 ms para processo sair sozinho; encerra com exit code -1 e orienta reformular o comando de forma nao-interativa; stdin redirecionado vazio para comandos nao-interativos).
- [x] Adicionar sandbox opcional por workspace para execucao de comandos mais arriscados (comandos `TerminalCommand` que a policy marcaria como `AskApproval` executam dentro de container Docker isolado quando habilitado: `SandboxMode`/`SandboxImage`/`SandboxMemoryLimitMb`/`SandboxCpuLimit` em `NebulaRuntimeSettings`; `DockerCommandSandbox` usa `--rm --network none --cap-drop ALL --security-opt no-new-privileges`, monta o workspace como `/workspace:rw`, sem limites quando nao configurados; shells inelegiveis (Cmd/Unknown), outras operacoes e o fluxo com aprovacao manual/auto continuam como antes; `CommandExecution.Sandboxed` marca a execucao e a nota registra o sandbox).
- [x] Criar allowlists por projeto para comandos frequentes: build, test, format, lint, docker compose, migrations e scripts locais (`ICommandAllowlistService`/`CommandAllowlistService` persistindo em `workspace_memory` via `WorkspaceMemoryKind.AllowlistedCommand`, normalização de comando, derruba `AskApproval` de `TerminalCommand`/`ScriptExecution` após o override manual/auto; campo de allowlist por workspace em `Settings.razor`).
- [x] Adicionar approvals granulares: aprovar uma vez, aprovar nesta conversa, aprovar neste workspace e auto-aprovar categoria (`ApprovalScope` Once/Conversation/Workspace/Category dentro de `AgentApprovedAction`; em memória por conversa no `Manager` via `ConversationApprovedCommands`; workspace persiste na allowlist; categoria mapeada de `CommandIntent` para `Nebula:AutoApproveCategories`; seletor de escopo no card de aprovação do Chat).
- [x] Registrar hash de scripts criados pelo agente antes de executar.

## Fase 4 - Ciclo de qualidade estilo Codex

- [x] Criar um "Definition of Done" configuravel (`RequireDeterministicVerification`, global por enquanto; desligar pula a verificacao deterministica no fechamento).
- [x] Exigir build ou teste antes de marcar tarefas de codigo como completas (`DeterministicVerificationService` + gate no `AgentActionRunner`).
- [x] Adicionar formatacao automatica quando houver formatador conhecido (`.NET`: check `dotnet format --verify-no-changes` no DoD; correcao com `dotnet format` permitida pela policy deterministica).
- [x] Adicionar lint e analise estatica por stack quando disponivel (`LintCommand` no stack: `dotnet format` para .NET e `npm run lint` para Node quando o script existe; falha de lint reprova o DoD com mensagem de correcao).
- [x] Gerar relatorio final com arquivos alterados, comandos executados, testes rodados e riscos restantes.
- [x] Implementar revisao automatica do proprio diff antes de finalizar (`IGitDiffService` + secoes de diff e alteracoes fora da acao do agente no `FinalReport`).
- [x] Detectar alteracoes do usuario no meio da execucao e evitar sobrescrever sem reconciliar (`ConcurrentModificationGuard`: arquivo alterado apos o inicio do run pede aprovacao antes de sobrescrever, incluindo patches multi-arquivo).
- [x] Criar modo "repair loop" para corrigir falhas de build/test ate limite configuravel (`MaxVerificationRetries`: falha do DoD volta para o agente corrigir; depois do limite, falha terminal com mensagem clara).

## Fase 5 - Planejamento autonomo avancado

- [x] Substituir planos livres por um schema estruturado de plano com etapas, dependencias, criterios de sucesso e riscos (`AgentActionDecision.Plan` + `AgentPlanStep` com `id`/`description`/`dependsOn`/`status`, schema `plan` no JSON de decisao e render `#id [status] (depends on x)` na UI).
- [x] Permitir que o agente decomponha tarefas grandes em subtarefas com checkpoints (`AgentPlanStep.IsCheckpoint` + `[checkpoint]` no render do plano, marcadores na UI e prompt orientando checkpoints pos scaffold/build/test/verificacao).
- [x] Adicionar estimativa de risco por etapa: baixo, medio, alto e critico (`AgentPlanStep.Risk` + `[risk=X]` no render do plano e destaque visual de etapas high/critical na UI).
- [x] Implementar replanejamento quando uma observacao contradiz o plano.
- [x] Criar memoria de estrategias que funcionaram por stack e tipo de erro (`WorkspaceMemoryKind.Strategy` com chave `{stack}|{erro}`, `WorkspaceMemoryService.RecordWorkingStrategyAsync` grava o comando que resolveu apos falha anterior, resumo de estrategias no decision prompt via `BuildStrategiesSummaryAsync`).
- [x] Adicionar comparacao entre opcoes de arquitetura antes de implementar mudancas grandes (`architectureComparison` no JSON de decisao com `ArchitectureOption` name/pros/cons/recommendation/risk, aplicado na sessao como evento + bloco no relatorio final e card de comparacao na UI).
- [x] Criar capacidade de "dry run": mostrar plano e comandos previstos sem executar (`UserMessage.IsDryRun` -> `AgentActionRunRequest.DryRun` -> preview no `AgentActionRunner` com decisoes reais de seguranca por acao, turno marcado com `IsDryRun` e botao "Prever" na UI; nada e executado nem escrito).
- [x] Implementar politicas de parada para loops repetitivos, erros identicos e baixa confianca.

## Fase 6 - Memoria, aprendizado e conhecimento

- [x] Indexar documentacao do projeto, README, comentarios publicos e exemplos internos (`ProjectDocumentationIndexer` indexa README/docs .md em itens determinísticos Concept/CodeSnippet/Command idempotentes por hash; inicializado no inicio de cada run do agente e tambem sob demanda).
- [x] Criar memoria por workspace: comandos que funcionam, portas usadas, setup, stack, padroes e convencoes (`WorkspaceMemoryService` + `IWorkspaceMemoryStore` com `WorkspaceMemoryKind` WorkingCommand/UsedPort/Script/Note, `PostgresWorkspaceMemoryStore` com upsert por `{workspace, kind, key}` e resumo no decision prompt).
- [x] Criar memoria por usuario: preferencias de estilo, idioma, nivel de detalhe e tolerancia a autonomia (`UserMemoryKind` Language/Style/DetailLevel/AutonomyTolerance, `IUserMemoryStore` + `PostgresUserMemoryStore` na tabela `user_memory` com unique `{userId, kind, key}`, `UserMemoryService` em `Nebula.Agent/Application/UserMemoryService.cs`; preferencias injetadas no prompt: secao `[user_preferences]` no Chat via `ConversationContextService` e bloco no decision prompt do agente via `BuildUserPreferencesAsync`; `NebulaRuntimeSettings.UserId` define o usuario atual; UI: secao "Preferencias do usuario" em `Settings.razor` com selects salvos via `NebulaWorkspaceState.SaveUserPreferencesAsync`).
- [x] Adicionar avaliacao de confianca para cada item aprendido.
- [x] Guardar evidencias de aprendizado: fonte, experimento, resultado e data.
- [x] Implementar esquecimento ou revalidacao de conhecimento antigo (`KnowledgeQueryService`: itens stale por `LastSeenAt` nao sao injetados automaticamente no agente - `AnswerForAutomationAsync` filtra e avisa - e respostas no Chat ganham alerta de conhecimento desatualizado; limiar configuravel de 90 dias por padrao).
- [x] Criar busca semantica local para codigo e conhecimento (`KnowledgeSearchService` em `Nebula.Services/Learning/KnowledgeSearchService.cs`: overlap de tokens sobre `IKnowledgeStore` melhorado por tags/fonte/relevancia + busca em arquivos do workspace com ignore de `bin/obj/node_modules/.git`, hierarquia de frequencia, snippets e limites configuraveis; usado no runner para aumentar observacoes de falha e preencher decisoes com conhecimento).
- [x] Usar conhecimento aprendido para reduzir tentativas repetidas e melhorar comandos sugeridos (falha de comando/observacao e enriquecida com conhecimento e busca local antes de voltar para o agente - `AugmentFailureWithKnowledgeAsync` no `AgentActionRunner`, incluindo o bloco de deduplicacao - e a documentacao do projeto e indexada no inicio de cada run).

## Fase 7 - UI de agente profissional

- [x] Criar uma tela "Agent Run" dedicada com plano, terminal, arquivos, aprovacoes e evidencias.
- [x] Mostrar comandos em tempo real com status: pendente, aguardando aprovacao, executando, passou, falhou ou bloqueado.
- [x] Permitir aprovar comandos direto do card do passo.
- [x] Permitir editar comando antes de aprovar.
- [x] Mostrar por que a policy pediu aprovacao ou bloqueou.
- [x] Criar timeline de eventos do agente com filtros.
- [x] Adicionar painel de artefatos criados: arquivos, scripts, logs, screenshots e relatorios.
- [x] Criar modo compacto para acompanhar execucoes longas sem poluir a conversa.

## Fase 8 - Ferramentas de desenvolvimento

- [x] Integrar Git core: diff, status, branch, commit, amend, revert por commit, log e remotes (`GitService`); revert seletivo coberto por `GitServiceTest`, demais fluxos ainda sem teste direto.
- [x] Adicionar revert seletivo por arquivo: `IGitService.RevertFileAsync` valida path/repo, bloqueia branches protegidas, aceita `staged` e commit de origem e e acionado com confirmacao em dois cliques na tela `/git`.
- [x] Adicionar fluxo de PR: `PullRequestService` cobre GitHub/GitLab, usa tokens server-side (`Nebula:PullRequest:*`), valida branches, faz push opcional e tem card na tela `/git`; coberto por `PullRequestServiceTest` e `GitPageTests`.
- [x] Adicionar geracao de mensagens de commit baseadas em diff (`GitService.GenerateCommitMessageAsync` + botao em `Git.razor`); sem teste direto.
- [x] Criar suporte a testes direcionados por arquivo alterado (`TestRunnerService.RunTargetedTestsAsync`, usado em `TestRunnerCard`/`AgentRunLive`); sem teste unitario direto do servico.
- [x] Adicionar execucao de smoke tests de apps web locais: `ISmokeTestService` roda no fechamento do DoD (`AgentActionRunner.VerifySmokeTestsAsync`), usa somente URLs explicitas do projeto (launchSettings/compose/package.json/env), reprova a conclusao quando uma URL alcancavel responde erro e e ignorado quando nenhuma responde; `SmokeTestEnabled`/`SmokeTestTimeoutSeconds` configuraveis e secao `## Smoke tests` no relatorio final; coberto por `SmokeTestServiceTest` e testes do runner.
- [~] Integrar screenshots automaticos para UI depois de mudancas frontend: `ScreenshotService` captura/viewports/baselines/diff e o runner aciona `TryRunVisualVerificationAsync` antes de concluir quando detecta mudancas frontend, registrando artefatos baseline/current/diff em `.nebula/screenshots` (ignorado no git); a UI Web expoe `/api/screenshots/{baseline|current|diff}/{artifactId}` e o `ArtifactPanel` mostra a comparacao; MAUI nao tem host HTTP para os endpoints e ainda nao ha assertion automatica de regressao visual.
- [x] Detectar portas ocupadas e escolher alternativas automaticamente: falhas de comando com `EADDRINUSE`/`address already in use` sao enriquecidas por `AgentActionRunner.AugmentFailureWithPortSuggestionAsync` com nome/PID do processo e alternativas livres de `PortDetectionService`; coberto por `PortDetectionServiceTest`.
- [x] Adicionar geracao de migrations com aprovacao explicita: `OperationKind.Migration` + `migrationAction`/`migrationFramework`/`migrationName`/`migrationContext` no planner; `AgentActionRunner.ExecuteMigrationAsync` lista sem aprovacao, mas `Create`/`Apply` exigem `AgentApprovedAction` manual com escopo `Once` (auto-aprovacao, allowlist, conversa e categoria sao ignorados); `MigrationService` valida nomes/contextos, suporta EF/Node e `DryRun` retorna o comando planejado sem executar.
- [x] Criar "project doctor" para diagnosticar ambiente, SDKs, Docker, banco, Ollama e dependencias.

## Fase 9 - Capacidades multimodais e artefatos

- [ ] Permitir que o agente leia screenshots e associe problemas visuais a arquivos de frontend.
- [ ] Gerar imagens, icones e assets quando o projeto precisar.
- [ ] Criar documentos, planilhas, PDFs e slides como artefatos versionados quando aplicavel.
- [~] Adicionar verificacao visual de layouts responsivos: `TryRunVisualVerificationAsync` captura multiplos viewports e grava baseline/current/diff apos mudancas frontend, e a UI Web compara as imagens; ainda falta assertion automatica de regressao e preview no MAUI.
- [ ] Suportar extracao de requisitos a partir de documentos enviados.
- [~] Criar relatórios finais exportaveis para Markdown e PDF: o `FinalReport` e exibido em Markdown no Chat, mas nao ha exportacao para arquivo/PDF.

## Fase 10 - Seguranca e governanca

- [x] Separar policy de comandos por perfis: conservador, padrao, autonomo e laboratorio. `AutonomyProfile` e defaults sao aplicados no caminho real: `NebulaRuntimeSettings.EffectiveAutoApproveCommands`/`EffectiveAutoApproveCategories` combinam os defaults do perfil com a configuracao explicita, o `AgentActionRunner` usa esses valores no override de aprovacao e o `PolicySimulator` reutiliza a mesma resolucao. `AutoApproveCommandsConfigured` preserva a escolha explicita do usuario (inclusive false); `Block` continua sempre bloqueado.
- [x] Exigir aprovacao para rede, instalacao de pacotes, escrita fora do workspace, processos persistentes e alteracoes globais.
- [x] Bloquear exfiltracao de credenciais, leitura de segredos e destruicao ampla de dados.
- [x] Criar logs auditaveis para todas as decisoes de seguranca.
- [x] Adicionar redacao automatica de segredos em Chat/UI/`AgentActionSession` (`SecretRedaction`).
- [x] Centralizar redaction em logs de console/diagnosticos e no pipeline de `Microsoft.Extensions.Logging` (`ConsoleLogger` + `RedactingLoggerProvider`; mensagens e excecoes; escopos estruturados ainda nao sao redigidos).
- [x] Adicionar autenticacao local-first para a UI Web: token unico de operador (`NEBULA_WEB_AUTH_TOKEN`/`Nebula:Web:AuthToken`, minimo 32 caracteres), cookie `HttpOnly`, fallback policy para UI/API/`/_blazor`, login/logout e bind loopback no Compose; coberto por `Nebula.App.Web.Test` (validacao manual de browser/Compose pendente).
- [x] Criar simulador de policy para explicar como um comando seria classificado antes de executar (`PolicySimulator` + Settings/UI + testes).
- [x] Permitir configuracao por workspace das categorias auto-aprovadas (categorias por workspace persistidas em `workspace_memory` via `WorkspaceMemoryKind.AutoApprovedCategory` + `IWorkspaceCategoryPolicyService`, combinadas com as globais no override; escopo Category de aprovacao grava no workspace, nao global).
- [x] Criar testes de regressao para comandos perigosos conhecidos.

## Fase 11 - Avaliacao e benchmarks

> O repositorio possui benchmark de prompts versionados, avalia deterministamente execucoes Agent persistidas, executa o corpus de forma controlada em workspaces descartaveis pelo CLI, agrega relatorios por caso/modelo e exibe a ultima suite em `/benchmarks` com comparacao historica por totais, caso e modelo. A execucao e manual/opt-in e foi medida em um caso real (`read-marker-v1`) com Ollama/PostgreSQL descartaveis em 2026-12-20; os outros cinco casos, dimensoes operacionais amplas, agendamento e comparacao controlada de estrategias no dashboard permanecem pendentes.

- [ ] Criar um conjunto de tarefas reais para avaliar o Nebula: scripts, apps simples, bugs, refactors e testes.
- [x] Manter um corpus inicial versionado com tarefas locais de leitura, escrita/verificação, build/execução, correção de bug, criação de testes e refactor sem dependências (`AgentRunBenchmarkCorpus` v2, seis casos e dez fixtures); execução pelo CLI somente em workspaces descartáveis.
- [x] Materializar fixtures somente em workspace temporário novo, com limites de quantidade/tamanho, bloqueio de traversal e limpeza que confirma a raiz (`AgentRunBenchmarkWorkspace`).
- [x] Medir execucoes persistidas por conclusao, qualidade dos criterios, acoes, retries, bloqueios de seguranca, pedidos de aprovacao e duracao (`AgentRunBenchmarkEvaluator`); checklist humana permanece separada e explicita.
- [x] Gerar relatório JSON versionado por seleção explícita de runs e persistir atomicamente no workspace, sem copiar respostas completas para o relatório (`AgentRunBenchmarkService`).
- [~] Agregar relatórios persistidos de forma determinística por caso, modelo e totais, validando/recalculando resumos, deduplicando runs pelo relatório mais recente e persistindo atomicamente a suíte (`AgentRunBenchmarkSuiteEvaluator`, `AgentRunBenchmarkSuiteService`, CLI `--summarize-agent-benchmarks`); a leitura validada e o dashboard `/benchmarks` exibem a última suíte e comparam totais, casos e modelos com a suíte anterior (incluindo itens novos/removidos, com até 100 grupos por suíte), mas faltam dimensões operacionais e comparação controlada de estratégias.
- [x] Executar o corpus controladamente pelo CLI em workspaces descartáveis (um por caso), com seleção explícita de modelo, opções limitadas, avaliação/persistência em workspace de resultados separado, timeout/cancelamento fail-closed e retenção do workspace quando o término não é confirmado (`AgentRunBenchmarkExecutor`, `AgentRunBenchmarkExecutionParser`, `AgentRunBenchmarkService.EvaluateAndPersistAsync`, `--execute-agent-benchmark`); coberto por testes determinísticos com fakes e por um ensaio real de `read-marker-v1` com Ollama/PostgreSQL em 2026-12-20.
- [ ] Criar avaliacao automatica por build/test e avaliacao humana por checklist.
- [ ] Registrar falhas comuns para alimentar melhorias do planner e do policy engine.
- [ ] Comparar execucoes com e sem memoria, com e sem auto-aprovacao, e com modelos diferentes.
- [~] Criar dashboard de qualidade do agente (`/benchmarks` exibe a última suíte persistida por totais, caso e modelo, com falhas e revisão humana, além de suítes recentes e variação de totais, casos e modelos; faltam dimensões operacionais amplas e disparo/resultados detalhados de execuções pelo dashboard).

## Fase 12 - Autonomia forte

- [x] Implementar execucoes longas com checkpoints e retomada (`AgentRun`, checkpoints no loop, `IManager.ResumeTaskAsync` e `/agent-runs`; ja coberto na Fase 1).
- [~] Permitir que o agente continue trabalhando ate cumprir criterios objetivos: ha DoD e repair loop limitado (`MaxVerificationRetries`), nao continuacao aberta.
- [~] Adicionar fila de tarefas com prioridade: `AgentRunBackgroundService` tem fila FIFO/unbounded, sem prioridade.
- [x] Criar modo "watch": observar arquivos, testes ou issues e agir quando necessario (`AutonomyWatchService`, Fase 16: arquivos/repo git/HTTP com debounce, notificacao e sugestao que exige aprovacao).
- [ ] Permitir subtarefas paralelas isoladas quando nao houver conflito de arquivos.
- [ ] Adicionar reconciliacao de resultados de subagentes.
- [x] Criar um supervisor que avalia plano, riscos e conclusao antes de finalizar (`AutonomySupervisor` com checks pre-pos-recurso, Fase 16).
- [~] Implementar modo "entrega completa": criar projeto, testar, documentar, empacotar e preparar commit. Scaffold/testes/docs/relatorio existem; falta empacotamento e preparacao de commit/PR.

> Watch mode e supervisor foram implementados na Fase 16. Subtarefas paralelas e reconciliacao de subagentes continuam nao encontrados no codigo atual.


## Fase 13 — Identidade, personalidade e estado persistente

> Objetivo: estabelecer quem e o Nebula e garantir que sua identidade sobreviva a reinicios, atualizacoes e trocas de modelo. Esta fase cria a base sem alegar consciencia, sentimentos biologicos ou vontade independente.

- [x] Definir um manifesto de identidade versionado e editavel (Nebula.Identity): contrato `NebulaIdentityManifest` v1 em `Nebula.Core.Identity`, validacao de campos obrigatorios e autorizacao explicita de relacoes; `NebulaIdentityService` le e valida alteracoes; Settings permite revisar/editar e o fluxo do operador exporta/importa JSON validado.
- [x] Separar identidade estavel, preferencias aprendidas, estado momentaneo e memoria autobiografica; manifesto, preferencias (`UserMemoryEntry`), presenca e registro episodico (`NebulaAutobiographicalEpisode`) possuem contratos distintos e nao sao combinados em um prompt unico. Consolidacao/recuperacao autobiografica permanece na Fase 14.
- [x] Criar um modelo persistente de estado do ser: `NebulaPresenceState` cobre os oito status, atividade/contexto, timestamps e motivo; validacao exige atividade em Thinking/Researching/Working; o worker persiste Working e finais Idle, WaitingForUser, Blocked ou Offline, e Settings mostra a presenca recuperada.
- [x] Criar contratos de dominio em Nebula.Core para identidade, estado, eventos de vida, objetivos, consentimentos e preferencias; `Nebula.Core.Identity` contem manifesto, presenca, relacao autorizada, eventos de auditoria, objetivos, consentimentos, preferencias e contrato episodico, com validacoes de dominio.
- [x] Persistir identidade e estado no PostgreSQL com migration versionada `20261127000000_add_nebula_identity_state`, indices, token de concorrencia, auditoria metadata-only limitada a 500 eventos e stores de objetivos; `NebulaPostgresRestartIntegrationTest` valida migration, persistencia apos novo contexto, conflito concorrente, idempotencia de objetivo e retencao em PostgreSQL 15 real.
- [x] Criar servicos de aplicacao e stores por interfaces, seguindo o padrao atual de Nebula.Core + Nebula.Services + Nebula.Postgres.Context (`INebulaStateStore`, `NebulaIdentityService`, store em memoria/PostgreSQL e DI em Web/CLI/MAUI).
- [x] Permitir exportar, importar, revisar, corrigir e apagar dados de identidade/memoria pelo operador; Settings revisa/edita identidade e preferencias, inspeciona presenca/auditoria, importa/exporta pacote JSON validado e apaga identidade, presenca e preferencias. A auditoria retém somente metadados, limitada a 500 eventos; objetivos e consentimentos continuam sem gestao de operador e nao fazem parte deste pacote de identidade/memoria.
- [x] Definir testes de reinicio: `NebulaPostgresRestartIntegrationTest` aplica migrations em PostgreSQL real e verifica identidade/presenca em novo contexto, repeticao de objetivo sem evento duplicado, conflito otimista, importacao/exportacao e exclusao/minimizacao.
- [x] Documentar que estados afetivos exibidos (curiosidade, satisfacao, frustracao, energia) sao variaveis simuladas de interface/comportamento, nao experiencias subjetivas (`docs/identity-and-presence.md`).

## Fase 14 — Memoria autobiografica e continuidade

> Objetivo: evoluir a memoria atual de conhecimento e preferencias para uma linha do tempo coerente de experiencias, sem duplicar os stores existentes.

- [x] Auditar UserMemoryService, WorkspaceMemoryService, KnowledgeQueryService, IKnowledgeStore, IAgentRunStore e ConversationTurn para definir limites e reaproveitar o que ja existe (`docs/autobiographical-memory.md`).
- [x] Implementar memoria episodica: `NebulaAutobiographicalEpisode` e `INebulaEpisodeStore` persistem quando, usuario, conversa, run/workspace, objetivo, acao, observacao, resultado, participantes, referencias de evidencia, confianca, proveniencia e expiracao; execucoes concluidas sao registradas com redacao e idempotencia, expiracao e isolamento por usuario; migration `20261128000000_add_nebula_episodic_memory`, stores em memoria/PostgreSQL e validacao real de restart.
- [x] Implementar memoria semantica consolidada: `NebulaSemanticMemoryService` deriva propostas deduplicadas por usuario/workspace/conteudo dos resultados episodicos, guardando episodio de origem, proveniencia, confianca e validacao; PostgreSQL/in-memory, revisao em Settings, export/import e recall apenas apos confirmacao explicita. `ProposeSynthesizedAsync` gera conceitos sintetizados (`NebulaSemanticMemoryKind.Synthesized`) a partir de grupos consistentes, vinculando todos os episodios de origem; fatos carregam `Kind` e `Sensitivity`, e `NebulaMemorySensitivityClassifier` marca credenciais/dados pessoais como sensiveis (nunca recuperados automaticamente).
- [x] Implementar memoria procedimental: `NebulaProceduralMemoryService` cria playbooks deduplicados apenas de episodios concluidos com evidencias, preserva pre-condicoes, etapas, risco/nota de risco, versao, confiança e referencias; stores PostgreSQL/in-memory, migration `20261128043000_add_nebula_procedural_memory`, revisao em Settings, export/import com rebaixamento para proposta e recall por usuario/workspace somente apos confirmacao e revalidacao de 90 dias. Playbooks sao apenas orientacao e nunca aprovam execucao.
- [x] Criar ciclo de consolidacao: propostas semanticas/procedimentais sao deduplicadas e exigem confirmacao explicita antes do recall; `NebulaEpisodeConsolidationService` agrupa episodios lexicalmente semelhantes e sinaliza resultados possivelmente contraditorios para revisao em Settings, sem alterar ou fundir dados. Apos cada episodio, `AnalyzeEpisodeAsync` sinaliza conflitos e a proposta correspondente passa para `Conflicted`; a confirmacao so e aceita quando o conflito deixa de se aplicar (`ResolveConflictedAsync`). A sintese multi-episodio e sob demanda e a classificacao de sensibilidade bloqueia recall automatico de memorias sensiveis.
- [x] Criar recuperacao contextual hibrida (`NebulaEpisodeRecallService`: filtros estruturados por usuario/conversa/workspace e busca textual deterministica, com ranking por correspondencia, recencia, confianca e escopo; busca vetorial continua opcional) e injecao no decision prompt com proveniencia, referencias e motivo do match.
- [x] Adicionar esquecimento, expiracao, revalidacao e correcao de memorias: Settings permite corrigir acao/resultado de um episodio e re-propoe fatos/playbooks como nao confirmados; corrigir/apagar episodio invalida os derivados, apagar fato/playbook e possivel individualmente, episodios expiram em 180 dias e confirmacoes semanticas/procedimentais exigem revalidacao apos 90 dias.
- [x] Registrar de onde veio cada lembranca e permitir ao usuario inspecionar "por que o Nebula sabe disso?": a linha do tempo em Settings mostra acao, observacao, resultado, workspace/conversa, confianca, proveniencia e evidencias; fatos/playbooks mostram episodio de origem, validacao e evidencias; recall explica os termos e o escopo que levaram ao resultado.
- [x] Manter historico versionado de correcoes de episodio: `NebulaEpisodeCorrection`/`INebulaEpisodeCorrectionStore` registram versao, acao/resultado/proveniencia anteriores e corrigidos, data, origem e snapshots das memorias semanticas/procedimentais invalidadas; persistido em `nebula_episode_corrections` (migration `add_nebula_episode_corrections`, FK cascade para o episodio, unique `{UserId, EpisodeId, Version}`); Settings carrega o historico sob demanda por episodio; export/import do operador inclui e remapeia as correcoes; esquecer o episodio remove o historico. Testes cobrem versoes/ordem/escopo/snapshots/esquecimento, round-trip de export/import e persistencia PostgreSQL 15.
- [x] Implementar testes de isolamento entre usuarios, conversas e workspaces, alem de recuperacao apos reinicio/migration; testes Agent cobrem ranking/escopo e o PostgreSQL 15 real cobre persistencia e consulta apos novo contexto.

## Fase 15 — Habitat digital e avatar vivo

> Objetivo: dar ao Nebula um mundo visual proprio que represente seu estado operacional real. O habitat e uma interface para o agente, nao um segundo agente nem um jogo desconectado.

- [x] Criar Nebula.Habitat como modulo desacoplado da logica cognitiva, com modelo de cena, entidades, objetos, locais e eventos; comecar por uma experiencia 2D leve e responsiva (`Nebula.Habitat`: `HabitatScene`, `HabitatActivity`, `HabitatSnapshot`, `HabitatInteractions`; pagina `/habitat` em `Nebula.App.Shared`).
- [x] Definir direcao artistica original: criatura/mascote digital estilizado, recognoscivel e expressivo, sem copiar assets ou identidade visual de terceiros. Avatar, nome visual e animacoes devem ser configuraveis (avatar CSS original, nome editavel e preferencias em `nebula.habitat.v1`).
- [x] Criar ambiente inicial com escritorio, computador, biblioteca, laboratorio e area de descanso; expandir apenas quando cada local tiver funcao operacional clara (escritorio, biblioteca, laboratorio, sala de convivencia, area de descanso e estado offline).
- [x] Mapear atividades reais para animacoes/estados: pesquisar = biblioteca/computador; executar tarefa = escritorio; experimento = laboratorio; aguardando usuario = area de convivencia; offline = estado indisponivel (`HabitatActivityMapper`; presenca, jobs, runs e objetivos reais).
- [x] Criar interacoes com objetos que acionem ferramentas reais somente por comandos explicitos e autorizados; clicar em terminal, navegador ou arquivo deve refletir uma acao real auditavel (`HabitatInteractionService`: navegacao sem efeito colateral; delegar tarefa exige confirmacao explicita e passa pelo pipeline do agente).
- [x] Exibir baloes de fala, notificacoes, historico recente, objetivo atual, progresso e explicacao de comportamento (balao do avatar, painel de atividade, notificacoes, runs recentes e motivo do estado).
- [x] Criar ciclo visual de dia/noite e ambientacao opcional sem afetar a execucao, prioridades ou seguranca do agente (tema dia/noite com modo automatico e override manual).
- [x] Garantir acessibilidade, modo compacto, reducao de movimento, suporte a teclado/touch e fallback sem GPU (botoes nativos, modo compacto, `prefers-reduced-motion`, `prefers-contrast`; renderizacao apenas CSS/SVG sem GPU).
- [x] Integrar o Habitat a Nebula.App.Shared para reutilizar a experiencia entre Blazor Web e MAUI quando tecnicamente viavel; nao duplicar regras de negocio nas UIs (`Habitat.razor` compartilhado e servicos registrados em Web/MAUI).
- [x] Definir testes de sincronizacao: avatar nunca mostra "trabalhando" se nao existir atividade correspondente; eventos perdidos devem ser recuperados do backend (16 testes `Nebula.Habitat.Test` cobrem presenca stale, jobs, runs, notificacoes e interacoes; teste de pagina em `Nebula.App.Test`; polling de 3s recupera estado perdido).

## Fase 16 — Ciclo de vida autonomo e iniciativa proativa

> Objetivo: permitir que o Nebula mantenha uma rotina de trabalho controlada e continue tarefas entre conversas, sem loops infinitos nem consumo imprevisivel de recursos.

- [x] Projetar Nebula.Autonomy como worker/servico hospedado independente da UI, com fila persistente PostgreSQL, leases, heartbeats, retries, cancelamento e recuperacao de jobs abandonados (`Nebula.Autonomy`, `PostgresAutonomyJobStore` com claim atomico `FOR UPDATE SKIP LOCKED`, heartbeat e `RecoverExpiredLeasesAsync`; modo `--autonomy-worker` no CLI e servico `nebula-autonomy` no Compose com profile `autonomy`).
- [x] Nao depender de uma sessao Web/MAUI aberta para manter continuidade. Definir claramente o comportamento quando o host, Ollama, banco ou internet estiverem indisponiveis (worker standalone usa o mesmo `AgentRunBackgroundService`; falhas viram job Failed/Requeued, notificacao e presenca; ausencia de Ollama falha o run e o supervisor decide retry/fail).
- [x] Criar ciclo de vida observavel: perceber eventos autorizados, atualizar contexto, selecionar objetivo, planejar, avaliar risco, solicitar aprovacao quando necessario, executar, observar, aprender e registrar resultado (jobs com estados Queued/Leased/Running/WaitingApproval/Completed/Failed/Cancelled/Abandoned, heartbeat, notificacoes e presenca; a execucao reutiliza o loop ReAct e a memoria episodica via `ObjectiveId`/`AutonomyJobId`).
- [x] Implementar agenda configuravel: rotinas, janelas de atividade, quiet hours, limites diarios, cooldowns e opcao global de pausar/desligar autonomia (`NebulaAutonomySettings`: Enabled/Paused, DailyMaxJobs, MaxConcurrentJobs, CooldownSeconds, RetryBackoffSeconds, QuietHours e ActivityWindows por timezone).
- [x] Criar motor de objetivos com backlog, prioridade, dependencias, prazo opcional, criterio de sucesso, origem (usuario/sistema), custo estimado e estado (`NebulaObjective` estendido; `NebulaObjectiveService` valida dependencias/ciclos e permite update/aprovacao/mudanca de estado; `GetRunnableAsync` respeita prioridade/dependencias/prazo).
- [x] Distinguir objetivos delegados pelo usuario de sugestoes geradas pelo proprio Nebula. Sugestoes nunca viram autorizacao implicita (sugestoes nascem `Proposed`, aprovacao explicita grava `ApprovedBy/ApprovedAt` e o supervisor bloqueia/para qualquer sugestao nao aprovada).
- [x] Implementar iniciativa gradual: primeiro sugerir; depois executar tarefas read-only aprovadas; por ultimo permitir categorias locais de baixo risco explicitamente habilitadas (`NebulaInitiativeLevel` SuggestOnly/ReadOnlyApproved/LowRiskLocal, defaults por `AutonomyProfile`, checagem no supervisor; risco high/critical exige LowRiskLocal).
- [x] Criar fila com prioridade, deduplicacao, idempotencia, limites de concorrencia e prevencao de starvation; reconciliar com AgentRunBackgroundService em vez de criar duas filas concorrentes (prioridade/dedupe/concorrencia implementados e sem fila paralela; prioridade efetiva envelhece 2 pontos por hora de espera, com teto de 120, para impedir starvation).
- [x] Criar supervisor de execucao que valida objetivo, plano, risco, evidencias, budget e criterios de parada antes de cada tarefa e antes de declarar conclusao (`AutonomySupervisor.EvaluatePre`/`EvaluatePost`/`EvaluateResources`: aprovacao de sugestao, iniciativa, risco, tentativas, CPU/RAM, status do run e evidencias).
- [x] Suportar Watch Mode para eventos explicitamente configurados (arquivos, repositorios, testes, endpoints e fontes de pesquisa), com debounce, filtros, allowlists e botao de pausa (`AutonomyWatchService` para File/GitRepository/HttpEndpoint/ResearchSource com fingerprint, poll/debounce, eventos, notificacao e sugestao proposta; HTTP rejeita loopback/redes privadas; UI permite pausar/remover).
- [x] Implementar notificacoes locais configuraveis para descobertas, bloqueios, aprovacoes e conclusoes; agrupar notificacoes para evitar spam (`NebulaAutonomyNotification` com GroupKey/Kind/Severity, store PostgreSQL/in-memory, tela `/autonomy` com marcar lida/todas).
- [x] Definir budgets de CPU, RAM, tokens, tempo, chamadas de ferramentas e trafego; respeitar o hardware modesto e o modo CPU-first do ambiente atual (`NebulaBudget`/`NebulaJobUsage`; duracao/passos/tool calls medidos, tokens do Ollama e bytes de stream contabilizados, requisicoes/respostas HTTP de pesquisa/watch contadas via `NetworkUsageTracking`/`NetworkUsageHandler`, CPU/RAM advisory via telemetria; trafego do sidecar de sandbox e uso de CPU/RAM por job ainda nao sao exatos).
- [~] Criar testes de crash/restart, concorrencia, cancelamento, jobs duplicados, starvation, indisponibilidade de dependencias e consumo maximo (39 testes Autonomy + integracao PostgreSQL 15 real cobrem dedupe, leases, heartbeat, recuperacao, settings/notificacoes/watch, supervisor, orcamentos, reconciliacao de aprovacao, cancelamento de run enfileirado, aging de prioridade, contagem de bytes HTTP e claim/heartbeat fencing entre multiplos workers).

## Fase 17 — Computador proprio, ferramentas e mundo externo

> Objetivo: oferecer ao agente um ambiente digital controlado, com ferramentas tipadas e acesso a internet seguro. Reutilizar o registry, policies, sandbox e pesquisa atuais.

- [x] Criar um conceito de "computador do Nebula" como workspace/ambiente virtual com home propria, arquivos, projetos, terminal, processos supervisionados e configuracao isolada; nao conceder acesso irrestrito ao host (`Nebula.Core.Computer` + `NebulaComputerService`: home/projects/tmp/config por usuario sob raiz configuravel (`Nebula:Computer:*`), validacao de contencao e mounts explicitos; `NebulaComputerProcessSupervisor` exige `IComputerAwareCommandSandbox` sem fallback de processo no host, deriva mounts/rede pelo perfil, limita recursos aos tetos do perfil e limita timeout a 300 s por padrao/3.600 s max; o `AgentActionRunner` usa esse caminho quando `Nebula:Computer:Enabled=true` e sandbox de comando padrao disabled. Testes unitarios verificam limites/cancelamento, e `NebulaComputerProcessSupervisorContainerIntegrationTest` cobre escrita/leitura real pelo container quando a imagem de teste e configurada. A quota nao e atomica (exigiria project quotas no host); monitor cancela ao detectar excesso. O caminho do computador precisa estar sob o `/tmp` mapeado pelo sidecar).
- [x] Definir perfis de ambiente: leitura, laboratorio isolado, workspace autorizado e operacao externa; cada perfil com mounts, rede, quotas e permissoes explicitas (`NebulaComputerProfile`/`NebulaComputerCapabilities`/`NebulaComputerLimits`: ReadOnly, IsolatedLab, AuthorizedWorkspace e ExternalOperation com mounts RO/RW, rede e quotas declaradas; o supervisor aplica a quota de disco (pre/pós e durante a execucao) e o limite de processos, o sandbox local aplica memoria/CPU/rede e o sidecar aplica memoria/CPU/rede/processos).
- [x] Evoluir IAgentToolRegistry para contratos tipados, schemas, descricoes, pre-condicoes, classificacao de risco, timeout, cancelamento, idempotencia e proveniencia de cada resultado (`AgentToolParameterType`/`AllowedValues`, `AgentToolRisk`, `TimeoutSeconds`, `SupportsCancellation`, `IsIdempotent`, `Preconditions` e `Provenance`; `ValidateDecision` preenche `ToolRisk`/`ToolTimeoutSeconds`/`ToolIdempotent`/`ToolProvenance`, `CommandExecution` registra o resultado, o prompt lista os metadados e o timeout por ferramenta e aplicado em `CreateToolCancellationToken`).
- [x] Criar ferramentas de navegador/pesquisa com navegacao por allowlist, limites de dominio, protecao contra SSRF, bloqueio de redes privadas/metadata endpoints e aprovacao para formularios, uploads, compras, publicacao ou envio de dados. `research` continua read-only (`url`/`query`/`maxResults`) com `PublicUrlPolicy`; a ferramenta `browser` (`Post`/`Put`/`Patch`/`Delete`) exige aprovacao manual para toda escrita, nao segue redirects, limita corpo (256 KB), upload (5 MB, um arquivo do workspace) e resposta (2 MB), bloqueia material sensivel e valida o host com a mesma allowlist/blocklist. A resposta e tratada como conteudo externo nao confiavel e redigida.
- [x] Tratar todo conteudo externo como dado nao confiavel: prompt injection em paginas, arquivos e resultados de ferramentas nunca altera politicas, identidade ou permissoes. `ExternalContentPolicy` (`Nebula.Core/Safety`) neutraliza padroes de override/role injection/exfiltracao e envolve paginas de `research`, leituras de arquivo, conhecimento aprendido, fontes de learning, saida de comandos, `grep`/`glob`, respostas do `browser`, historico de execucao e contexto de retomada em `[UNTRUSTED_EXTERNAL_CONTENT]`; o system prompt proibe seguir instrucoes embutidas. O produto atual nao possui ferramenta de email; qualquer superficie externa futura deve reutilizar a mesma policy.
- [x] Criar cofre de credenciais com referencias opacas e acesso mediado; nunca injetar secrets em prompts, logs, memoria, screenshots ou artefatos. (`Nebula.Core/Credentials` + `CredentialVault`: referencias `cred://`, AES-256-GCM, AAD por usuario/referencia, listagem apenas de metadados, lease com buffer zerado, redaction dinamica durante `UseAsync`, falha fechada sem chave, stores em memoria/PostgreSQL e migration `add_nebula_credentials`; integracao PostgreSQL 15 validada via Podman; sem UI de operador ainda).
- [x] Adicionar ferramentas de calendario, notificacoes e integracoes apenas por conectores opt-in, com escopos minimos e revogacao facil. (`LocalCalendarConnector` local-only com JSON sob config do computador, escopos `calendar.read`/`calendar.write`, opt-in por configuracao; ferramenta `calendar` List/Create/Delete com escrita aprovada manualmente; pagina `/capabilities` lista, cria, apaga com confirmacao em dois cliques, revoga/restaura o acesso por usuario e mostra lembretes locais dos proximos 7 dias. A revogacao persiste em `config/calendar/access.json` e bloqueia leitura/escrita ate restauracao. Canais externos de notificacao ficam fora do escopo local-first).
- [x] Criar uma API interna de capacidades para Habitat, Chat e Worker consumirem as mesmas ferramentas sem duplicar implementacoes. (`INebulaCapabilityCatalog` agrega `NebulaCoreCapabilityProvider` e `NebulaAgentCapabilityProvider`, expondo id/nome/descricao/tipo/risco/escopos/proveniencia sem secrets; `GET /api/capabilities` na UI Web e protegido pela autenticacao e a pagina compartilhada `/capabilities` consome o catalogo e o calendario local em Web/MAUI).
- [x] Criar testes de sandbox escape, SSRF, prompt injection, vazamento de credenciais, path traversal, limites de rede e isolamento entre workspaces (isolamento entre usuarios/workspaces, contencao de cwd, rejeicao de mounts fora da raiz permitida, quota de disco local/sidecar com cancelamento durante a execucao, bloqueio de URL privada/metadata, redirect malicioso, allowlist de pesquisa e de browser, upload sensivel, ciphertext/lease/redaction de credenciais (inclusive PostgreSQL 15 real), neutralizacao de prompt injection em research/leitura de arquivo/saida de comando/`grep`/`glob`/browser, limites de corpo/upload/resposta do browser e redaction de URLs em logs/manifesto de screenshots cobertos).

## Fase 18 — Cognicao, curiosidade e aprendizado verificavel

> Objetivo: tornar o aprendizado continuo util, rastreavel e economico. "Curiosidade" deve ser um mecanismo de descoberta com limites, nao uma desculpa para navegar sem objetivo.

- [x] Criar um gerenciador de curiosidades/perguntas abertas: `NebulaOpenQuestion`/`INebulaOpenQuestionStore` guardam pergunta, motivacao, criterio de encerramento, origem, status, prioridade, custo estimado, objetivo relacionado opcional e autorizacao explicita; `NebulaOpenQuestionService` normaliza e deduplica por `user|workspace|question`, exige resumo para responder e valida o dono do objetivo. Persistencia em `nebula_open_questions` (migration `add_nebula_open_questions`) e UI em Settings para criar, autorizar, mudar status, responder e remover. O worker autonomo (`OpenQuestionAutonomyService`) consome perguntas abertas autorizadas e sem objetivo vinculado, cria uma sugestao `Proposed` idempotente, vincula `RelatedObjectiveId` e registra notificacao; a sugestao continua exigindo aprovacao explicita antes de executar. A sincronizacao acompanha o objetivo: aprovado vira `Researching`, concluido com resposta vira `Answered` (resumo do run) e falha/cancelamento reabre a pergunta e permite nova sugestao idempotente.
- [x] Permitir pesquisas exploratorias em ciclos curtos, priorizando documentacao primaria, fontes confiaveis e conteudo recente quando relevante (`NebulaExploratoryResearchService` + ferramenta `explore`: ciclos limitados, fontes primarias/confiaveis, claims com URL/trecho/data e parada por resposta encontrada, limite de ciclo ou falta de fontes).
- [x] Separar observacao, hipotese, inferencia e fato confirmado em todas as memorias e respostas (`NebulaClaimKind`, `NebulaEpistemicClaim`, `KnowledgeFact.ClaimKind`, `EpistemicKind` em memorias; pesquisa exploratoria emite observacoes/inferencias/fatos e o planner pode registrar `hypothesis`).
- [x] Registrar experimentos com hipotese, variaveis, ambiente, procedimento, resultado, reproducibilidade e conclusao; nunca transformar uma tentativa isolada em regra geral (`NebulaExperimentLabService` + ferramenta `experiment`: script em laboratorio isolado, quota de disco/timeout, campos completos em `KnowledgeExperiment`, artefatos e conclusao limitada ao resultado observado).
- [x] Criar avaliador de conhecimento para detectar contradicoes, informacoes obsoletas e afirmacoes sem fonte; conhecimento externo deve guardar URL, data de acesso e trecho/evidencia permitido (`NebulaKnowledgeEvaluator` + ferramenta `knowledge_evaluate`: fonte ausente, stale >90 dias, baixa confianca e contradicoes por polaridade, sem alterar dados automaticamente).
- [x] Implementar aprendizado por feedback: usuario pode corrigir, aprovar, rejeitar ou marcar uma resposta como util; o feedback atualiza preferencias/estrategias com trilha de auditoria (`NebulaFeedbackService` + ferramenta `feedback` + tabela `nebula_feedback`; correcao/aprovacao/rejeicao atualizam UserMemory/`kind=Feedback` e memorias semanticas/procedimentais com efeito registrado).
- [x] Criar laboratorio de experimentacao isolado para codigo, scripts, modelos e prototipos, com snapshots, quotas, sem credenciais e rede desabilitada por padrao (`NebulaComputerProfile.IsolatedLab` via `INebulaComputerService`/`INebulaComputerProcessSupervisor`; quota de disco, timeout, sem credenciais e rede desligada no perfil; artefatos por experimento).
- [x] Permitir que o Nebula proponha melhorias para si mesmo, gere branch/patch e execute testes; nenhuma alteracao no proprio codigo, configuracao de seguranca ou deploy entra em producao sem revisao e aprovacao humana (`NebulaSelfImprovementService`: dry-run, branch `nebula/self-improvement/*`, aplicacao de patch e testes; status de revisao; sem commit, merge, push ou deploy automatico; a ferramenta `self_improve` exposta ao agente e somente dry-run e nao altera o workspace).
- [x] Avaliar estrategias e prompts com benchmarks antes de promover mudancas; manter rollback de configuracao e versao (`NebulaPromptBenchmarkService` com casos/pontuacao/persistencia e `NebulaPromptVersionRegistry` com historico e rollback em `.nebula/prompts`).
- [x] Nao realizar fine-tuning automatico como primeira estrategia: priorizar memoria, recuperacao, ferramentas, avaliacao e prompts versionados; fine-tuning futuro exige dataset curado e benchmark de regressao (`FineTuningPolicy` exige dataset curado + benchmark + aprovacao; o repositorio nao executa fine-tuning automatico).

## Fase 19 — Comunicacao multimodal e presenca

- [~] Criar camada de voz com STT/TTS local-first, selecao de voz, interrupcao, cancelamento e fallback para texto; chamadas externas devem ser opt-in (`Nebula.Core/Voice` + `VoiceInteractionService`: contratos de provider, disponibilidade, opcoes `Nebula:Voice:*`, estado de sessao, cancelamento/interrupcao e fallback textual; `EspeakTextToSpeechProvider` gera WAV local e `WhisperCppSpeechToTextProvider` transcreve audio local; o Chat oferece "Ouvir"/"Parar" e captura WAV 16 kHz mono sem envio automatico; ainda falta validacao E2E com modelo real e o STT no MAUI nao foi validado, e provedores externos sao ignorados sem `AllowExternalCalls`).
- [~] Permitir conversa por voz com o avatar, com sincronizacao de fala, expressoes e estados do Habitat (o Habitat oferece "Ouvir atividade", expressa "Falando..." somente durante o audio real e permite parar; ainda nao ha conversa por voz bidirecional nem expressoes sincronizadas por fonema).
- [~] Adicionar percepcao de imagem/documentos para screenshots, fotos, diagramas e PDFs, respeitando permissao e retencao (servico local, ferramenta `perceive` e pagina `/perception` para workspace/temp; OCR local opcional, metadados honestos sem OCR e extrator de documentos; ainda sem modelo de visao, politica de retencao configuravel ou correlacao automatica com arquivos de frontend).
- [ ] Permitir que o agente explique o que esta vendo e relacione observacoes visuais a arquivos, componentes e testes do workspace.
- [~] Criar notificacoes proativas discretas e configuraveis, com horarios silenciosos e controle por categoria (a tela `/autonomy` edita inicio/fim do silencio e fuso, e categorias silenciadas sao persistidas em `nebula_autonomy_settings` e aplicadas por `FilteredAutonomyNotificationStore`; falhas criticas ignoram o silencio. Ainda nao ha notificacao fora da UI nem canais externos).
- [ ] Criar canais de interacao acessiveis no Web e MAUI, preservando a mesma identidade e historico.

## Fase 20 — Qualidade, operacao e maturidade do ser digital

- [x] Disponibilizar a listagem e avaliação determinística de AgentRuns pelo CLI, com seleções explícitas, validação de workspace e relatório versionado no workspace; avaliação não dispara novas execuções (`--list-agent-benchmarks`, `--evaluate-agent-benchmark`).
- [ ] Criar suite de benchmark para continuidade, recuperacao de memoria, qualidade de iniciativa, pesquisa, seguranca, custo e satisfacao do operador.
- [ ] Medir falsos positivos/negativos de iniciativa, tarefas uteis por hora, taxa de conclusao, custo de recursos, interrupcoes, notificacoes descartadas e incidentes de policy.
- [ ] Criar painel de "vida operacional": presenca, atividade, objetivos, memoria recente, curiosidades, recursos consumidos, fila, bloqueios e ultima sincronizacao.
- [~] Implementar health checks graduais: Web oferece liveness e readiness para AgentRunBackgroundService, PostgreSQL e Ollama com timeouts e resposta sanitizada; Nebula.Sandbox e Nebula.Telemetry já têm `/health`; Compose consulta `/health/ready` no `nebula-web`. Worker de autonomia, pesquisa, stores individuais e Habitat, mais degradação parcial, seguem pendentes.
- [ ] Criar backup/restore testado para identidade, memoria, objetivos, eventos e configuracoes, com exportacao legivel e migracao de schema.
- [ ] Criar modo de manutencao, atualizacao segura, rollback e migracao sem perda de memoria.
- [ ] Criar E2E cobrindo o percurso completo: usuario delega objetivo, Nebula persiste, trabalha em background, registra experiencias, pausa por aprovacao, retoma, atualiza Habitat e entrega relatorio com evidencias.
- [ ] Criar documentacao operacional, threat model, matriz de permissoes, guia de recuperacao e runbooks.

## Fase 21 — Modo unico de interacao (planejado)

> Objetivo: eliminar a escolha entre Chat e Agente. Toda mensagem passa pelo mesmo pipeline ReAct; o agente decide responder diretamente, sem ferramentas, ou executar e verificar acoes. A interface deixa de expor seletor de modo. Nenhuma alteracao de codigo foi feita ainda.

- [ ] Normalizar toda `UserMessage` para `InteractionMode.Agent` no `Manager`, remover o roteamento `Chat`/`Agent` e remover `ChatResponseService`.
- [ ] Unificar `NebulaContextBuilder` em um unico prompt: responder perguntas/conversa diretamente e executar tarefas com ferramentas quando necessario.
- [ ] Remover a injecao exclusiva de Chat de conhecimento e preferencias em `ConversationContextService`; manter as injecoes no decision prompt do `AgentActionRunner` (`QueryRelevantKnowledgeAsync`/`BuildUserPreferencesAsync`) para evitar duplicacao.
- [ ] Permitir conclusao conversacional sem evidencia no `AgentActionRunner` quando nenhuma acao foi tentada: `isComplete=true`, `action=null` e `completionMessage` obrigatorio.
- [ ] Manter a rejeicao de `isComplete` quando houve acao tentada sem sucesso; tarefas continuam exigindo evidencia e verificacao deterministica.
- [ ] Adicionar `HasAttemptedActions` e `CompleteConversation` em `AgentActionSession`; pular verificacao deterministica, smoke tests, verificacao visual, pos-aprendizado e episodio de tarefa em respostas diretas.
- [ ] Adicionar guard deterministico leve de intencao de tarefa para reduzir o risco de o modelo responder uma tarefa sem executa-la.
- [ ] Remover seletor, badges e textos condicionais de modo em `Chat.razor`; novos turnos sempre `Agent`; painel "Missao atual" so aparece quando houver plano, comandos, artefatos ou eventos relevantes.
- [ ] Atualizar `NebulaWorkspaceState`: remover `SelectedInteractionMode`/`SelectInteractionMode`, criar turnos e `UserMessage` sempre com `Agent`, ajustar restauracao de conversa, cancelamento e aprendizado de fontes.
- [ ] Ajustar `AgentRunLive.razor` para nao exibir badge que sugira dois modos distintos.
- [ ] Atualizar o CLI para usar `Agent` no "Hello" inicial e no loop.
- [ ] Atualizar testes de `Manager`, `NebulaContextBuilder`, contexto/preferencias, conhecimento no agente, `HomePageTests` e adicionar casos de resposta direta, tarefa sem acao e conclusao apos acao sem sucesso.
- [ ] Atualizar `AGENTS.md`, `README.md`, `docs/manual-testing-guide.md`, `docs/manual-test-report.md` e `docs/project-review.md`.
- [ ] Validar com `Nebula.Agent.Test`, `Nebula.App.Test`, `Nebula.Autonomy.Test`, `Nebula.App.Web.Test` e build completo da solucao.
- [ ] Validar manualmente com Ollama: pergunta simples deve concluir sem comandos; tarefa deve gerar comandos, artefatos e evidencias.
- [ ] Sem migration nesta fase: `InteractionMode` permanece apenas por compatibilidade de dados historicos; toda mensagem nova cria `AgentRun`.

> Riscos e observacoes: toda mensagem passa a carregar workspace map, memoria, indices e conhecimento (mais custo); `/agent-runs` podera listar respostas diretas. Tipar/filtrar runs exigira campo e migration futura. A decisao de responder diretamente e do LLM; o guard deterministico e os testes reduzem, mas nao eliminam, o risco de uma tarefa ser respondida sem execucao.

## Sequencia recomendada de implementacao

1. Fase 13: identidade e estado persistente.
2. Fase 14: memoria autobiografica e continuidade.
3. Fase 16: worker autonomo e objetivos persistentes (fundacao tecnica antes de um Habitat sofisticado).
4. Fase 17: computador virtual, browser/calendario e ferramentas seguras.
5. Fase 15: Habitat visual ligado a eventos reais.
6. Fase 18: curiosidade e aprendizado verificavel.
7. Fase 19: voz e multimodalidade.
8. Fase 20: benchmarks, operacao e maturidade.

A ordem acima e intencional: primeiro construir o ser operacional; depois dar-lhe um corpo visual. O avatar nunca deve ser uma fachada que simula atividade inexistente.

## Criterios de aceite do Nebula Living Agent

- [ ] Reiniciar o host nao apaga identidade, memorias, objetivos nem historico de atividades.
- [ ] O usuario consegue ver, pausar, cancelar e revisar qualquer atividade autonoma.
- [ ] Toda iniciativa tem origem, justificativa, risco, budget e criterio de parada.
- [ ] O agente nao transforma curiosidade em permissao para agir.
- [ ] Toda acao externa ou de alto impacto exige aprovacao explicita.
- [ ] Conteudo da internet e de arquivos e tratado como entrada nao confiavel.
- [ ] O Habitat reflete fielmente o estado real do Worker e nao inventa animacoes de trabalho.
- [ ] O aprendizado e rastreavel, corrigivel, reversivel e avaliado por evidencias.
- [ ] O sistema continua util sem GPU dedicada e degrada graciosamente quando Ollama/rede estao indisponiveis.
- [ ] Identidade e memoria podem ser exportadas, restauradas e apagadas conforme controle do operador.

## Backlog Tecnico Imediato

- [x] Criar `IAgentRunStore` para persistir execucoes longas.
- [x] Criar `AgentRun`, `AgentStepRecord`, `AgentArtifactRecord` e `AgentApprovalRecord`.
- [x] Mover logica de aprovacao para um servico dedicado, por exemplo `ICommandApprovalService`.
- [x] Expandir `NebulaRuntimeSettings` com perfil de autonomia e categorias auto-aprovadas (`AutonomyProfile`, `AutoApproveCategories`, defaults por perfil); o runner real ainda nao aplica os defaults do perfil.
- [x] Adicionar testes para aprovacao por categoria e por workspace.
- [x] Criar componente Blazor reutilizavel para cards de comando (`CommandCard`, `StepCard`, `TerminalOutput`, `PlanView`, `ArtifactPanel`, `AgentRunTimeline`).
- [x] Criar tela `/agent-runs`.
- [x] Criar tela `/audit` para auditoria de aprovacoes.
- [x] Criar worker de execucao para nao prender o ciclo de renderizacao da UI (`AgentRunBackgroundService`).
- [x] Criar eventos de progresso fortemente tipados em vez de depender de texto (`AgentRunEvent` hierarchy).
- [~] Criar fixture de projeto temporario para testes end-to-end do agente: `TempTestProject` gera e valida .NET console, API (inclui chamada HTTP via TestServer), Python script e import/execução + metadata TOML do pacote; `AgentActionRunner` scaffolda e edita `Program.cs`, e build/test/executável passam. Extra opcional pytest e instruções cross-platform estão no template; falta executar o runner pytest e validar templates Node quando runtime estiver disponível.

## Marcos de Entrega

- [x] Marco 1: UI mostra plano vivo, comandos, aprovacoes e evidencias.
- [x] Marco 2: Nebula cria scripts simples, executa e corrige falhas automaticamente.
- [~] Marco 3: Nebula cria um projeto pequeno completo com testes e README. Componentes de scaffold/validacao existem, falta prova E2E.
- [~] Marco 4: Nebula altera um projeto existente seguindo padroes locais e passando testes. Workspace map/patch existem, falta prova E2E.
- [x] Marco 5: Nebula retoma uma tarefa interrompida sem perder contexto.
- [x] Marco 6: Nebula opera com perfil autonomo configuravel por workspace. Settings/simulator existem e o runner real aplica os defaults do perfil via `EffectiveAutoApproveCommands`/`EffectiveAutoApproveCategories`, com precedencia para a configuracao explicita.
- [x] Marco 7: Nebula entrega mudancas prontas para commit/PR com relatorio final. Relatorio/Git diff existem e a tela `/git` cria PR/MR via GitHub/GitLab com token configurado no servidor.

## Indicadores de Sucesso

> Indicadores ainda nao possuem harness de medicao continuo; os checkboxes representam metas, nao resultados verificados.

- [ ] 90% das tarefas simples de script concluidas com execucao real e evidencia.
- [ ] 80% dos projetos pequenos gerados com build/test passando na primeira ou segunda correcao.
- [ ] 0 execucoes de comandos classificados como `Block`.
- [ ] 100% dos comandos `AskApproval` possuem registro de aprovacao manual ou automatica.
- [ ] Toda tarefa concluida de codigo inclui lista de arquivos alterados e comandos de verificacao.
- [ ] Reducao continua de retries repetidos por uso de memoria e diagnostico.

## Norte do Produto

O Nebula deve ser um companheiro digital local-first, persistente e confiavel. Ele mantem uma identidade coerente, lembra experiencias com proveniencia, possui objetivos e um ambiente digital proprio, pesquisa e aprende de forma verificavel, toma iniciativas proporcionais as permissoes concedidas e conversa com o usuario por texto, voz e um Habitat visual. Seu agente de desenvolvimento permanece como uma habilidade poderosa dentro desse sistema maior. O produto deve transmitir presenca e continuidade sem alegar consciencia biologica; deve ser util, transparente, seguro, auditavel, economico em recursos e sempre controlavel pelo usuario.

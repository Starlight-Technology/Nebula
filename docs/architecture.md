# Arquitetura operacional do Nebula

A execução ativa com IAgentRunRecoveryStore usa um prazo local de 60 s entre confirmações de atividade. O worker desconta a latência da renovação do prazo e cancela cooperativamente o token da ferramenta se perder contato com o banco. Isso deixa margem antes da expiração de 90 s. Não há prazo máximo de inferência enquanto as renovações ocorrem.

O Web expõe `/health/live` sem dependências e `/health/ready` com estado do AgentRunBackgroundService, conectividade PostgreSQL e versão do servidor Ollama. PostgreSQL/Ollama têm timeout de 2 s e worker de 1 s. Os endpoints são anônimos para sondas de orquestração; readiness retorna apenas status por dependência e omite descrições/exceções. Worker de autonomia, pesquisa, stores individuais e Habitat ainda não integram readiness; Compose também ainda não consome o endpoint em healthcheck.

`NebulaComputerProcessSupervisor` exige um `IComputerAwareCommandSandbox`; ele não tem fallback para executar a string de comando diretamente no host. Seleciona o shell do ambiente, traduz o diretório de trabalho para um mount explícito do perfil e passa rede, memória, CPU (convertida de percentual para cores), disco e PIDs ao sandbox. Timeout padrão é 300 s e o máximo aceito é 3.600 s. A política do perfil IsolatedLab desliga rede e não monta o workspace do host. Testes unitários cobrem opções encaminhadas, timeout e comportamento sem sandbox. O teste opt-in `NebulaComputerProcessSupervisorContainerIntegrationTest` executa escrita e leitura reais através do supervisor e backend Docker/Podman. Passou em 2026-12-16 com Docker CLI 29.8.2 conectado à API rootless Podman 6.2.1 e imagem SDK .NET 10 local. A execução isolada descartável anterior também confirmou rede desligada e limites configurados. O teste requer uma imagem local com Bash, runtime de teste em PATH e `NEBULA_TEST_COMPUTER_SANDBOX_IMAGE`; sem essa variável fica ignorado.

`AgentRunBenchmarkEvaluator` aplica critérios determinísticos a um `AgentRun` persistido: status e horário de conclusão, correspondência do prompt, operações e termos de comandos bem-sucedidos, termos de resposta, evidência de artefatos relativos ao workspace, limites de ações/retries/duração, bloqueios e pedidos de aprovação. O resumo separa taxa de conclusão de aprovação do caso e calcula métricas sem inferir qualidade semântica. `AgentRunBenchmarkService` recebe seleções explícitas e únicas, exige modo Agent e workspace coincidente, e grava atomicamente um relatório JSON versionado em `.nebula/benchmarks/agent-runs`, sem incluir respostas completas. Itens de checklist são apresentados como revisão humana pendente. `AgentRunBenchmarkCorpus` fornece casos e fixtures para leitura, escrita/verificação e build/run de um app .NET sem dependências externas. `AgentRunBenchmarkWorkspace.CreateAsync` materializa até 32 fixtures/512 KiB em um diretório temporário novo e descartável, com contenção de caminho. O CLI lista os casos com `--list-agent-benchmarks` e avalia execuções existentes com `--evaluate-agent-benchmark <workspace> <case-id>=<run-guid>`; não cria tarefas nem chama o modelo durante avaliação. O fixture .NET 10 passou em teste no Toolbox e em smoke test de container Podman via API rootless; nenhum desses testes percorre o supervisor de computador virtual de ponta a ponta.

Antes do despacho de cada ferramenta assíncrona, AgentActionRunner persiste um `AgentStepRecord` com `OutcomeUnknown=true` e o valor `ToolIdempotent`. A chamada é recusada se a intenção não puder ser gravada. Quando a ferramenta retorna, `EmitActionCompleted` limpa a marca na próxima persistência do run. A migração `add_agent_step_outcome_unknown` adiciona esses campos. Se um worker for interrompido enquanto a marca ainda está ativa, `ResumeAsync` recusa retomada automática quando a ação não é idempotente (ou não tem idempotência conhecida); a mensagem pede inspeção do destino antes de iniciar nova tarefa. Leituras idempotentes podem ser retomadas, com aviso para conferir o destino. Isso reduz a repetição automática, mas não fornece exactly-once nem desfaz efeitos externos.

No PostgreSQL, AgentRunBackgroundService atualiza os IDs em fila e em execução em lote a cada 15 s usando um escopo separado. A execução também confirma o estado ativo antes de iniciar o runner. A varredura no início e nos ciclos seguintes marca como Failed apenas registros ativos sem renovação há mais de 90 s. A atualização condicional preserva o histórico e o vínculo de aprovação. Stores sem IAgentRunRecoveryStore conservam a reconciliação antiga na inicialização.

A CLI usa PendingReadApproval.FindAsync para reconstruir apenas uma confirmação de FileRead pendente. A seleção exige caminho absoluto, comando canônico e ausência de filha. A conversa original é selecionada temporariamente após confirmação Once. A checagem anterior à confirmação não substitui a reserva transacional do orquestrador.

O PostgresAgentRunStore implementa IAgentApprovalReservationStore. Sob READ COMMITTED, bloqueia a linha da execução pai com FOR UPDATE, confere conversa, estado, etapa, operação, comando e alvo e cria a filha antes da fila. Qualquer filha existente impede outra reserva. Uma nova aprovação da continuação tem a própria execução pai.

Para uma leitura aprovada com uma única etapa pendente, AgentRunOrchestrator confere conversa, identificador da etapa, caminho e decisão AskApproval antes de associar o pedido original à ação. Após a execução, o runner usa esse pedido somente para formatar uma resposta de código com evidência correspondente. Sem correspondência, mantém a mensagem de execução padrão.

A seleção inicial de FileRead também pode ser local. TryPlanSingleCodeRead exige pedido explícito, caminho absoluto de arquivo regular sem link diretamente na raiz, nome simples, ausência de execução pai e modo real. A decisão passa por ValidateDecision, classificação, política e validações comuns. Pedidos fora desse recorte continuam com o modelo.

RunApprovedActionAsync trata o resultado terminal e depois falha ou ausência de progresso antes de criar o contexto de continuação. Uma falha preserva a observação e segue para a persistência final, sem repetir automaticamente a ação aprovada.

Após o primeiro passo concluído, AgentActionRunner.TryCompleteSingleCodeRead pode produzir uma decisão de conclusão a partir de uma única evidência válida de FileRead. O despacho inicial passa pelo planejador, política e validação de resultado. A decisão local usa a mesma verificação final, persistência e memória do caminho normal. Não se aplica a prévias.

LlamaClient preserva fragmentos de espaços na geração incremental. Texto parcial pode aparecer no progresso. Chat e decisões estruturadas compartilham a leitura que exige `done` verdadeiro para retornar o resultado final. A contabilização de bytes também ocorre em erro.

AgentActionRunner mede com Stopwatch a preparação e as tentativas até o primeiro despacho de cada ciclo real de planejamento. First dispatch ocorre após detectar o tipo e antes da política e da execução. Não indica sucesso.

Antes de aceitar conclusão fora da prévia, AgentActionRunner chama ValidateCheckpointCompletion após aplicar a revisão do plano. Checkpoints pendentes geram uma decisão inválida e usam o limite de novas tentativas existente. A correlação ainda depende do texto de Action.Objective e da descrição da etapa.

A CLI interativa usa ApplicationStopping para interromper a espera por entrada, seleção de modelo, turno e aprovações. A primeira geração depende de uma solicitação do operador. O worker continua com WaitForShutdownAsync.

O ProjectDocumentationIndexer busca em largura até 256 diretórios e 10 mil entradas, com cancelamento. Prioriza README.md da raiz e Markdown diretamente em docs. Seleciona até 15 arquivos de até 100 KiB, ignorando links e subárvores bin, obj, .git e node_modules em todos os níveis.

## Supervisão local em 2026-12-15

O worker de [autonomia](autonomy.md) usa um escopo de DI por ciclo. AutonomyJobRunner inicia a execução via AgentRunOrchestrator. A fila em memória entrega o pedido e o token para AgentRunBackgroundService, que executa o agente em outro escopo. PostgreSQL persiste jobs, objetivos e runs. A fila em memória se perde quando o processo termina.

O worker lê o run sem rastreamento do EF para observar mudanças externas. Cada consulta alimenta a renovação condicional da reserva. O intervalo de consulta é limitado pelo HeartbeatInterval. Tokens e bytes vêm de UsageCallback mesmo se a consulta retornar nulo. A quantidade de passos continua sendo uma aproximação das chamadas de ferramentas.

Uma renovação recusada cancela o token local. A recuperação de reservas expiradas marca o job como Abandoned e o worker avalia se o objetivo pode voltar a Ready. Falha de supervisão aciona cancelamento e tenta registrar Failed. As gravações de job e objetivo são separadas. O cancelamento depende da cooperação do executor e não desfaz efeitos anteriores.

## Outros fluxos

A fila de execução comporta 64 itens no processo. Ao atingir o limite, a entrada aguarda espaço com cancelamento. A confirmação de entrada é separada da criação do registro em agent_runs. Uma recusa gera tentativa de gravação de Failed ou Cancelled. GetStatusAsync consulta a persistência quando disponível e mantém o cache local como alternativa para registros ausentes. MaxSteps retorna zero quando o processo não conhece o limite original.

No planejamento, uma revisão é validada em memória antes de substituir o plano da sessão. Dependências desconhecidas, duplicação de IDs e ciclos entram no fluxo de retry. Quando o objetivo da ação corresponde à descrição de uma etapa, a sessão exige o sucesso dos pré-requisitos. Uma descrição diferente pode impedir a associação. A política de segurança das ferramentas continua independente do plano.

Web, MAUI e CLI usam o núcleo de agentes, o cliente Ollama e os serviços locais. O projeto separa [identidade](identity-and-presence.md), [memória autobiográfica](autobiographical-memory.md) e [pesquisa opcional](research-searxng.md). Consulte AGENTS.md para o mapa da solução e docs/progress.md para o alcance da validação.

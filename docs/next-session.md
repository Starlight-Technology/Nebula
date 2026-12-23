# Continuidade em 2026-12-22

## Última atualização

No ensaio de `build-run-fixture-v1` em `eec38e3`, o build e a execução
passaram, mas o modelo repetiu o comando até o timeout. O runner agora pode
encerrar pedidos explícitos de build, execução e resposta só com o marcador
após dois comandos com saída de processo zero, mesmo projeto absoluto dentro
do workspace, marcador de uma linha e plano concluído. A verificação final
continua ativa. Cinco testes cobrem os dois idiomas, projeto divergente,
saída multilinha e tarefa adicional. Agent 1.094 aprovados e oito integrações
ignoradas. Solução completa com Android e JDK 21 compilou com três avisos.

Em `eec38e3`, o caso real de escrita concluiu com três FileWrites antes
do FileRead. Para pedidos simples de criar um único .txt com código explícito,
ler e devolver só o código, o runner agora propõe FileRead após a primeira
escrita confirmada no caminho solicitado. Mantém validação, política, plano
e verificação final. O encerramento local exige leitura posterior do mesmo
arquivo, snapshot inalterado e código exato. Testes em português e inglês
usam uma decisão do modelo. Pedido aberto continua no planejador. Agent
passou 1.089 testes com oito integrações ignoradas e o CLI compilou sem avisos.

No ensaio de escrita de 22/12, o binário de `eec38e3` gravou 26 bytes para
o marcador de 23 bytes de `write-read-marker-v1`. O prefixo era o BOM UTF-8
(`EF BB BF`). A leitura como texto removia esse prefixo. O teste
`file_write_content_is_inferred_from_echo_redirection_when_missing` passou a
comparar bytes, falhou antes da correção e passou após mudar o FileWrite do
runner para a sobrecarga UTF-8 sem BOM. A mudança vale também para regravações.
No Toolbox passaram 1.087 testes Agent, com oito integrações opcionais ignoradas.
O CLI compilou sem erros ou avisos.

O executor de benchmarks agora prepara somente os arquivos de cada caso.
`write-read-marker-v1` começa vazio. O CLI usa a raiz temporária durante a
execução e restaura a configuração anterior ao sair. Execute os casos em
série, pois a raiz do runtime é compartilhada no processo.

O runner reconhece escrita literal com `mkdir && echo`, exige leitura posterior
à escrita quando solicitada e preserva a verificação de leituras repetidas.
Para projetos .NET, o runner resolve o diretório do projeto e cobra evidência de
`dotnet run` quando solicitado. A política verifica a existência e a contenção
do projeto na raiz ativa. O planejador continua responsável por propor a execução.

Próxima validação em ambiente descartável com Ollama e PostgreSQL: começar por
`write-read-marker-v1` e `build-run-fixture-v1`, depois executar os três casos
de alteração de código. Conferir artefatos e respostas exatas além das métricas.
O teste do runner usa terminal simulado e política real. O ensaio anterior com
modelo real cobriu somente `read-marker-v1`.

Validação no Toolbox `dotnet-dev` em 22/12/2026 com
`dotnet build Nebula.slnx --no-restore -p:JavaSdkDirectory=/opt/microsoft-jdk-21`.
Build completo com Android em 97,74 s, zero erros e três avisos (XA0033 na
detecção da versão do JDK e dois XA0141 do SkiaSharp para páginas de 16 KB).
Agent 1.087, Autonomy 63, App 58, Web 27 e Habitat 16 passaram. As 13 integrações
opcionais de PostgreSQL e container foram ignoradas. O CLI listou os seis casos.

## Histórico

Web liveness/readiness implementados. `/health/live` não depende de serviços; `/health/ready` confere AgentRunBackgroundService (1 s), PostgreSQL e Ollama (2 s), saída anônima e sem exceções. Compose consulta o endpoint via Bash da imagem ASP.NET (30 s/5 s/3 tentativas, período inicial 180 s); `bash -n` e parse PyYAML passaram no Toolbox. Testes Web passaram (27). O build integral mais recente compilou os projetos .NET, mas Android falhou com XA0030: Toolbox tem JDK 25.0.4.1 e Android exige JDK 21. `sudo` requer senha; tentativa de forçar net10.0 foi inválida por assets/cache, não usar. Repetir build em Toolbox/container com JDK 21. O worker de autonomia roda em processo CLI separado do Web; health compartilhado exige heartbeat persistente e política que não marque como defeito quando a autonomia estiver desativada. `docker compose config` ainda precisa validação quando o plugin estiver disponível.

`TempTestProject` testa .NET console (build + `dotnet test`), API (build/test + chamada HTTP TestServer), Python script (`py_compile`) e import/execução + metadata TOML do Python package. O extra pytest é opcional e o README documenta venv/instalação em Linux/macOS e PowerShell. `ProjectScaffolder` grava UTF-8 sem BOM e rejeita symlink de `src` que escaparia do target mesmo se existirem diretórios sob o link. `PathContainment` foi corrigido para resolver todos os componentes; antes, um subdiretório existente escondia o symlink e o teste reproduziu aceitação indevida. E2E determinístico percorre `AgentActionRunner`, scaffolda o console, edita `Program.cs`, compila/testa/executa e confere a saída. Suíte Agent: 1.036 pass, 8 skips sem PostgreSQL/runtime de container. `pytest` e Node/npm não estão instalados no Toolbox; os runners completos ainda não foram executados.

Parsing do CLI extraído para `AgentRunBenchmarkSelectionParser`; 8 testes passaram para input válido, desconhecido, inválido, GUID vazio, duplicata de run/case e lote vazio. Build CLI passou sem warnings/errors; smoke check rejeitou case desconhecido antes de conectar a PostgreSQL. A validação ponta a ponta do caminho válido já foi concluída na etapa anterior.

CI configurado para iniciar PostgreSQL 15 no job, preparar `mcr.microsoft.com/dotnet/sdk:10.0` e executar Agent, Autonomy, App, Web e Habitat. PyYAML confirmou os cinco steps, o serviço DB e os opt-ins. Últimos resultados disponíveis em execuções separadas: Agent 1.039 aprovados/8 skips, Autonomy 63/5 (integrações PostgreSQL sem conexão), App 54, Web 27 e Habitat 16; total 1.199 aprovações e 13 skips sem falhas. Agent inclui resolução symlink por componente, escapes com ancestral externo existente, dangling links, limite exato e excessivo de profundidade. Web inclui health endpoints/worker. A validação GitHub Actions depende de um push autorizado e ainda não foi observada; não fazer push sem autorização.

Build `Nebula.slnx` com Android passou antes das alterações recentes no scaffolder: 0 erros, 4 avisos CS8981 existentes em migrations, 44 s. A suíte Agent posterior compilou e testou o serviço alterado; o build integral/Android deve ser repetido antes de fechar a próxima etapa ampla.

Teste opt-in de integração real do supervisor implementado e validado: 8 testes passaram (7 unitários + 1 container). Execução pelo Docker CLI 29.8.2 ligado ao Podman rootless 6.2.1, imagem SDK local, rede `none`, limites do perfil IsolatedLab e confirmação do marcador no arquivo e stdout. A imagem/runtime de teste são controlados por env vars e o teste é ignorado sem imagem configurada. Suíte Agent combinada com PostgreSQL 15 descartável e sandbox habilitado: 1.029 passaram, zero falhas/ignorados, duração 10 s; todos os containers e binários temporários foram removidos. Próxima prioridade: criar um teste reproduzível para o comando de avaliação CLI com AgentRun PostgreSQL real; o resultado hosted do workflow CI aguarda push autorizado.

O CLI agora lista (`--list-agent-benchmarks`) e avalia runs existentes (`--evaluate-agent-benchmark <workspace> <case-id>=<run-guid>`) usando critérios determinísticos e relatório persistido, sem disparar agente. Build passou com 0 warnings/errors; smoke checks confirmaram os 3 casos e rejeição de case desconhecido antes da conexão ao PostgreSQL. A avaliação real de `read-marker-v1` passou com fixture AgentRun e PostgreSQL descartáveis: exit 0, um caso aprovado, relatório criado sem copiar a resposta, limpeza concluída.

Fixture .NET 10 executado com sucesso pelo socket da API rootless do Podman (exit 0, marcador correto; rede `none`, 512 MiB, 0,5 CPU, 64 PIDs, capacidades removidas). Container e diretório temporário removidos. As tentativas iniciais foram limpas; corrigidos relabel SELinux `:z` e fonte C# gerada. Isso valida runtime/opções do container, não o caminho de produção do `NebulaComputerProcessSupervisor`. A próxima prioridade é tornar o supervisor testável de ponta a ponta com sandbox real no ambiente de desenvolvimento (por exemplo, backend que use o socket/API ou CI com CLI), sem reduzir as garantias de segurança.

## Atividade atual

Estágio mais recente (2026-12-20): primeiro caso real do executor de benchmarks validado; estágio anterior (2026-12-19) implementou e validou com testes determinísticos. `AgentRunBenchmarkExecutor` seleciona o modelo, materializa cada caso em workspace descartável, executa pelo orquestrador Agent normal sem autoaprovação, aguarda término com timeout/settle, persiste relatório por caso em workspace de resultados separado (`EvaluateAndPersistAsync`), agrega a suíte e só apaga o workspace após término confirmado. Cancelamento/timeout não confirmado, erro de status e `AwaitingApproval` preservam o workspace e falham fechado. O CLI expõe `--execute-agent-benchmark <results-workspace> <model> <case-id> [...]` com opções `Nebula:Benchmarks:*`; o parser rejeita argumentos/casos inválidos antes de abrir o banco. Validação: filtro `AgentRunBenchmark` 54; Agent 1.075/8 skips, Autonomy 63/5, App 58, Web 27, Habitat 16; build completo/Android com 0 avisos/erros em 45,20 s; smoke do CLI exit 2 para uso/case inválido e listagem de seis casos. Em 2026-12-20, o primeiro ensaio real (`read-marker-v1`, `qwen2.5-coder:3b`, PostgreSQL 15 e Ollama descartáveis) passou com exit 0, resposta exata, duas ações, zero retries/aprovações e 319,465 s, após corrigir a ausência da linha `requests` antes do despacho. Próximos passos: outros cinco casos, agregação real entre modelos e dimensões operacionais (continuidade, recuperação de memória, iniciativa, pesquisa, custo e satisfação), mantendo a revisão humana separada das métricas determinísticas.

Estágio anterior (2026-12-19): o corpus v2 de benchmarks está implementado e validado. `AgentRunBenchmarkCorpus` define seis casos e dez fixtures .NET sem dependências externas: leitura, escrita/leitura, build/run, correção de bug (`fix-bug-v1`), criação de testes (`write-tests-v1`) e refactor (`refactor-v1`), cada um com operações/artefatos/termos, limites e checklist humana separada. Um teste focado materializa as fixtures e executa `dotnet run` para confirmar o bug inicial, o marcador do refactor e o contrato de testes. Validação: filtro `AgentRunBenchmark` com 40 testes, Agent 1.061 (8 integrações ignoradas), App 58, Web 27, build completo/Android com 0 avisos/erros e smoke do CLI listando os seis IDs. Próxima prioridade: execução controlada do corpus em workspaces descartáveis e dimensões operacionais (continuidade, recuperação de memória, qualidade de iniciativa, pesquisa, custo e satisfação), mantendo a revisão humana separada das métricas determinísticas e sem executar tarefas fora de workspace descartável.

Implementado e validado: `AgentRunBenchmarkEvaluator` define critérios e métricas determinísticas; `AgentRunBenchmarkService` recebe IDs explícitos, filtra por modo/workspace, limita lote e salva relatório versionado atomicamente, sem incluir resposta completa. Seis testes de benchmark passaram. Build completo incluindo Android passou sem avisos/erros. Com PostgreSQL 15 passaram Agent 1.017, Autonomy 70, App 54, Web 24 e Habitat 16 (1.181 total, sem falhas/skips). Este estágio está documentado e pronto para commit.

Atividade atual em andamento: fixture .NET do corpus foi compilado/executado dentro do Toolbox via `dotnet run` em diretório temporário, marcador correto e limpeza concluída. Full build Android passou sem avisos/erros e as suítes passaram: Agent 1.028, Autonomy 70, App 54, Web 24, Habitat 16 (1.192 total). Documentar e commitar. Isso não substitui validação do computador sandbox; o binário Podman/Docker não existe em `dotnet-dev`, apesar do socket montado. Próxima prioridade independente: obter um runtime acessível no ambiente de teste ou CI para exercitar o sandbox real, sem alterar serviço externo ativo.

Etapa validada, pronta para commit: `AgentRunBenchmarkWorkspace.CreateAsync` materializa fixtures em diretório temporário único com limite de 32 arquivos/512 KiB, bloqueia traversal e devolve handle de limpeza que confirma a raiz criada. Testes focados (14) passaram. Build completo Android sem avisos/erros; PostgreSQL 15: Agent 1.025, Autonomy 70, App 54, Web 24, Habitat 16 (1.189 no total, sem falhas/skips). O serviço continua avaliando runs existentes; nenhuma tarefa é executada automaticamente. A próxima prioridade após o commit é estudar integração com o supervisor de processos isolados para rodar build/teste sob timeout e sem rede, sem conceder auto-aprovação.

Atividade subsequente em andamento: corrigido o caminho de execução do computador virtual. `NebulaComputerProcessSupervisor` agora exige sandbox computer-aware em vez de executar comandos no host, deriva mounts/rede pelo perfil, limita recursos e encaminha timeout (300 s padrão, 3.600 s máximo). Build Android e suítes com PostgreSQL 15 passaram: Agent 1.027/1.027, Autonomy 70, App 54, Web 24, Habitat 16 (1.191). O sandbox fake confirma que um IsolatedLab com claims forjados de rede/mounts e limites acima do perfil não recebe acesso adicional. A integração real ainda não foi testada: `dotnet-dev` tem socket Podman mas não o executável. Próximo: finalizar documentação/commit deste hardening; depois disponibilizar runtime container dentro do Toolbox ou CI isolado para validação real. Fixture `dotnet build/run` requer imagem sandbox configurada com .NET 10 SDK; a imagem default PowerShell pode não incluir SDK.

A reserva anterior à fila e a retomada de FileRead foram validadas com PostgreSQL 15 e três processos da CLI. Ver PendingReadApproval, PostgresApprovalReservationTest e TryReserveApprovalAsync. Use `/retomar-leitura <id-da-execução>` no mesmo banco e workspace, confira o alvo e confirme uma vez.

## Objetivo e estado

Reduzir o tempo até uma ação útil e preservar a evidência e o formato da resposta em aprovações. O histórico de ensaios e commits está em docs/progress.md e AGENTS.md. Usar `git log -6 --oneline`. Nenhum push ou deploy.

A leitura explícita de um código no diretório raiz do workspace teve mediana de 379,053 ms em três processos CLI. O primeiro ensaio com uma única leitura ainda dependia do planejamento do modelo e levou 188,780 s. Para tarefas gerais, o custo do prompt permanece relevante.

A última etapa preservou o pedido original de uma leitura aprovada. O ensaio de CLI com Ollama e PostgreSQL 15 confirmou AwaitingApproval sem leitura, aprovação simulada Once e execução filha Completed com resposta exata. Ver AgentRunOrchestrator.RunApprovedCommandAsync, AgentActionRunner.RunApprovedActionAsync e approved_read_returns_exact_code_only_for_matching_parent. Falhas aprovadas já encerram a tentativa antes da continuação de sucesso.

Em `bb12498`, o teste `transient_heartbeat_failure_renews_deadline_without_restarting_the_runner` cobre uma falha transitória no refresh: a tarefa segue ativa e o runner não é duplicado quando o heartbeat volta. Validação completa nesta sessão: build da solução e Android passou com quatro avisos CS8981 existentes; 1.005 Agent, 70 Autonomy, 54 App, 24 Web, 16 Habitat (1.169, zero falhas/skips) com PostgreSQL 15. O endereço funcional no Toolbox atual é `127.0.0.1:55439`; `host.containers.internal` não resolve.

Após essa validação, `ValidateToolArguments` foi alterado para rejeitar parâmetros sem binding e conferir campos obrigatórios e enum. As regressões para `experiment` sem `hypothesis` e `feedback` sem `feedbackTargetKind` passaram; Agent passou com PostgreSQL 15 (1.007, sem skips). O build incremental completo da solução Android passou com zero avisos e erros.

`AgentRunOrchestrator.BuildResumeContext` agora lista até 12 etapas persistidas como sucesso e orienta a não repeti-las. Para registros sem sucesso, exige inspeção de estado antes de retry por possível efeito colateral. `resume_async_must_build_resume_context_and_enqueue` verifica ambos os casos; Agent 1.007/1.007 e build Android da solução passaram. Isso é orientação ao planner, não garantia exactly-once em falha de processo no intervalo entre ferramenta e persistência.

A migração `20261217002650_add_agent_step_outcome_unknown` e os campos `OutcomeUnknown`/`ToolIdempotent` tornam a intenção de execução durável antes do despacho. O store falhando agora impede a chamada; um resultado completa a etapa; a retomada bloqueia ação incerta não idempotente. Agent 1.011, Autonomy 70, App 54, Web 24, Habitat 16 (1.175 total, zero falhas/skips) e build solução/Android sem avisos/erros. PostgreSQL descartável em 127.0.0.1:55439.

O build incremental da solução com Android passou sem avisos. Passaram 1.004 Agent, 70 Autonomy, 54 App, 24 Web e 16 Habitat, total de 1.168 sem casos ignorados. A coleção PostgresTestDatabase serializa as classes Agent com migrações. Usar um banco descartável por processo. Contêineres temporários encerrados.

## Próxima prioridade

A migração 20261216154026_add_agent_run_heartbeat e AgentRunBackgroundService foram validados com duas instâncias. Atualizar workers juntos. O segundo worker preservou a execução ativa e detectou a queda após 99,7 s sem atividade. Na perda prolongada do banco, o prazo local de 60 s cancelou a geração e a reconciliação ocorreu aos 100,5 s. A migração de resultado incerto também foi aplicada e validada com PostgreSQL. A aprovação com modelo local e dois workers segue bloqueada enquanto o Ollama disponível permanecer em container `network=none`, sem porta publicada; não reconfigurar esse serviço. A agregação determinística de relatórios por caso/modelo, o dashboard com histórico por caso/modelo e o corpus v2 (incluindo bug, testes e refactor) já foram implementados; a próxima prioridade é a execução controlada do corpus em workspaces descartáveis e dimensões operacionais reais, preservando a revisão humana separada das métricas automáticas.

Permanecem pendentes Android em dispositivo, o aviso histórico de páginas de 16 KB do SkiaSharp e a validação conjunta com MongoDB e SearXNG. FullFlowIntegrationTest.create_folder_and_verify falhou em uma execução anterior e passou nas repetições. Sem bloqueio de autorização para os ensaios isolados.

## Comandos na raiz

Usar PostgreSQL descartável e definir NEBULA_TEST_POSTGRES_CONNECTION dentro do Toolbox antes da suíte para incluir as integrações. Sem a variável, o xUnit informa os casos ignorados. As migrações são aplicadas no banco de teste.

```bash
toolbox run -c dotnet-dev -- bash -c 'dotnet restore Nebula.slnx --disable-parallel -m:1 -p:JavaSdkDirectory="$HOME/.local/jdk-17" -p:AndroidSdkDirectory="$ANDROID_HOME"'
toolbox run -c dotnet-dev -- bash -c 'dotnet build Nebula.slnx --no-restore -m:1 -p:JavaSdkDirectory="$HOME/.local/jdk-17" -p:AndroidSdkDirectory="$ANDROID_HOME"'
toolbox run -c dotnet-dev -- bash -c 'set -e; for project in *.Test; do dotnet test "$project" --no-build -m:1 -v minimal; done'
toolbox run -c dotnet-dev -- bash -c 'dotnet list Nebula.slnx package --vulnerable --include-transitive --no-restore'
git diff --check
```

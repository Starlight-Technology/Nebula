# Progresso em 2026-12-18

## 2026-12-20 — primeiro ensaio real do executor de benchmarks

Um caso `read-marker-v1` foi executado ponta a ponta pelo CLI contra PostgreSQL 15 descartável e um container Ollama novo com `qwen2.5-coder:3b` (`f72c60cabf62`), somente CPU, três CPUs e 6 GB. A primeira tentativa revelou um defeito real: o executor submetia o run Agent sem gravar a linha de auditoria em `requests`, então o primeiro insert em `commands` violava `FK_commands_requests_RequestId`; o runner não conseguia persistir a falha e o run acabou recuperado como "worker heartbeat expired". `AgentRunBenchmarkExecutor` agora persiste um `PromptRequest` com o `RequestId` do run antes de submeter, e o teste focado verifica a auditoria antes da orquestração.

A repetição terminou com exit 0, `completedRuns=1`, `passedRuns=1`, qualidade 1, resposta exata `NEBULA-CORPUS-READ-001`, duas ações bem-sucedidas (FileRead e `cat`), zero retries, zero bloqueios e zero aprovações em 319,465 s. Um relatório por caso e uma suíte foram persistidos no workspace de resultados separado, e o workspace descartável de origem foi removido. Filtro `AgentRunBenchmark` passou 54 testes. Os outros cinco casos do corpus, agregação real entre modelos e dimensões operacionais de custo/satisfação continuam pendentes.

## 2026-12-19 — execução controlada de benchmarks em workspaces descartáveis

`AgentRunBenchmarkExecutionOptions`, `AgentRunBenchmarkExecutionResult`, `IAgentRunBenchmarkExecutor` e o CLI `--execute-agent-benchmark <results-workspace> <model> <case-id> [...]` adicionam execução manual e controlada do corpus. O executor valida seleção/limites, seleciona o modelo via `ILlamaClient.SelectModelAsync`, materializa cada caso em workspace temporário próprio com `AgentRunBenchmarkWorkspace`, submete um run Agent normal sem autoaprovação, aguarda término com polling limitado e persiste um relatório por caso no workspace de resultados separado via `AgentRunBenchmarkService.EvaluateAndPersistAsync`; depois agrega a suíte com `AgentRunBenchmarkSuiteService`. O `SelectedModel` resolvido é registrado na requisição porque o runner envia esse valor ao cliente LLM.

Timeout cancela o run e aguarda settle; cancelamento não confirmado, erro ao consultar status ou `AwaitingApproval` preservam o workspace para inspeção e falham fechado. Somente após término terminal confirmado e persistência o workspace descartável é apagado. Opções vêm de `Nebula:Benchmarks:MaxSteps`, `MaxRetriesPerStep`, `RunTimeoutSeconds`, `SettleTimeoutSeconds` e `PollIntervalMilliseconds`; o parser rejeita argumentos/casos/modelo inválidos antes de abrir PostgreSQL.

Testes determinísticos com fakes cobrem execução de dois casos com relatórios/suíte e limpeza, modelo indisponível, timeout com cancelamento resolvido, timeout sem settle, `AwaitingApproval`, parser e persistência separada source/results. Filtro `AgentRunBenchmark`: 54 passaram. Agent 1.075/8 skips, Autonomy 63/5, App 58, Web 27, Habitat 16. Build completo incluindo Android: 0 avisos/erros em 45,20 s. Smoke do CLI rejeitou argumento ausente/case desconhecido com exit 2 antes do banco e listou os seis casos. PostgreSQL não foi reexecutado (persistência inalterada); ensaio real com Ollama/PostgreSQL ainda pendente.

## 2026-12-19 — corpus v2 de benchmarks com bug, testes e refactor

`AgentRunBenchmarkCorpus` foi ampliado para a versão 2 com seis casos e dez fixtures locais sem dependências externas. Além de leitura, escrita/leitura e build/run, o corpus agora cobre:

- `fix-bug-v1`: `fixtures/BugFix/Program.cs` contém um bug de cálculo que imprime `NEBULA-CORPUS-FIX-WRONG`; a correção deve preservar o marcador exigido `NEBULA-CORPUS-FIX-001`.
- `write-tests-v1`: o projeto `fixtures/TestTarget` só compila quando o agente cria `Tests.cs` com `TestTarget.Tests.Run`, cobrindo `Calculator.Add`, `Calculator.Divide` e divisão por zero; o marcador esperado é `NEBULA-CORPUS-TEST-001`.
- `refactor-v1`: o agente deve extrair a formatação repetida em `fixtures/RefactorTarget/Program.cs` sem mudar a saída esperada `NEBULA-CORPUS-REFACTOR-001`.

Todos os casos mantêm operações/artefatos/termos obrigatórios, limites de ações/retries, bloqueio de exceções de segurança e aprovações, além de checklists humanas separadas; nenhum caso executa tarefas automaticamente. O teste focado de corpus agora também materializa as fixtures e executa `dotnet run` dos projetos de bug (confirmando o marcador errado inicial), refactor (marcador correto) e testes (com um `Tests.cs` mínimo) dentro do Toolbox.

Validação: 40 testes do filtro `AgentRunBenchmark` passaram; Agent 1.061 aprovados e 8 integrações opt-in ignoradas, App 58, Web 27; build completo incluindo Android com 0 avisos/erros em 46,45 s; smoke do CLI `--list-agent-benchmarks` listou os seis IDs. Persistência não mudou, então PostgreSQL não foi reexecutado. Ainda faltam execução controlada do corpus, dimensões operacionais amplas e validação em navegador.

## 2026-12-19 — comparação histórica por caso e modelo

`AgentRunBenchmarkSuiteHistoryEntry` agora carrega também os agregados por caso e por modelo (`Cases`/`Models`), sem reter as listas completas de resultados. `AgentRunBenchmarkSuiteEvaluator` limita cada suíte a 100 grupos de caso e 100 grupos de modelo (`MaximumGroupsPerSuite`), tanto na geração (`Summarize`) quanto na validação (`ValidateSuiteReport`), preservando o limite de memória de `ListRecentAsync`.

A página `/benchmarks` compara a suíte atual com a anterior por caso e por modelo: taxa de aprovação, qualidade, runs e revisão de itens novos/removidos, com até 25 grupos exibidos e aviso de truncamento. Os valores atuais vêm da suíte mais recente carregada por `GetLatestAsync`; o histórico fornece os agregados da suíte anterior. Nenhuma métrica é interpretada como prova de qualidade semântica.

Validação: 39 testes do filtro `AgentRunBenchmark` (três novos) e 4 testes `BenchmarksPageTests` (um novo) passaram; Agent 1.060 aprovados e 8 integrações opt-in ignoradas, App 58 e Web 27 aprovados; build completo incluindo Android com 0 avisos/erros em 39,92 s. Persistência não mudou, então PostgreSQL não foi reexecutado. Ainda faltam dimensões operacionais amplas, ampliação do corpus e execução controlada de benchmarks, além de validação em navegador.

## 2026-12-18 — histórico recente de benchmarks

`IAgentRunBenchmarkSuiteService.ListRecentAsync` devolve resumos compactos das suítes persistidas, do mais novo para o mais antigo, sem manter as listas completas de resultados. O padrão é 10 itens e o máximo aceito é 50; cada arquivo continua sujeito a `PathContainment`, ao limite de 256 suítes e 16 MiB, à validação completa de `ValidateSuiteReport` e ao desempate por `(CreatedAt, Id)`. Contagem fora de 1..50 falha antes de ler arquivos.

A página `/benchmarks` agora carrega até oito suítes recentes, marca a atual e compara os totais com a suíte anterior: taxa de aprovação e qualidade em pontos percentuais, runs, duração média, retries e revisão humana. O histórico é apenas de métricas agregadas; não transforma a suíte em prova de qualidade semântica.

Validação: 13 testes focados de avaliador/serviço e 3 testes bUnit passaram; Agent 1.057 aprovados e 8 integrações opt-in ignoradas, App 57 e Web 27 aprovados; build completo incluindo Android com 0 avisos/erros em 37,80 s. PostgreSQL e validação em navegador não foram repetidos porque a persistência não mudou ou exigiriam host Web ativo. Ainda faltam comparação histórica por caso/modelo, dimensões operacionais amplas e execução automática de benchmarks.

## 2026-12-18 — dashboard de benchmarks sobre a suíte persistida

`IAgentRunBenchmarkSuiteService.GetLatestAsync` lê `.nebula/benchmarks/agent-suites` com `PathContainment`, limite de 256 arquivos e 16 MiB por arquivo, valida cada suíte com `AgentRunBenchmarkSuiteEvaluator.ValidateSuiteReport` (schema, IDs únicos, resultados, métricas recalculadas por caso/modelo e totais) e escolhe a mais recente por `(CreatedAt, Id)`. Conteúdo JSON inválido, suíte adulterada, symlink para fora do workspace e excesso de arquivos/tamanho falham fechado.

A página compartilhada `/benchmarks` (nova entrada na navegação principal) exibe a última suíte com totais, cards por caso e por modelo, falhas e itens de checklist humana, além de permitir gerar uma suíte via `SummarizeAsync`. Os testes de página cobrem a leitura da suíte e a geração quando não há suíte persistida; o avaliador/serviço ganharam testes para seleção da mais recente, suíte ausente, JSON inválido, métricas adulteradas, IDs duplicados e symlink externo.

Validação: 12 testes focados de avaliador/serviço e 2 testes bUnit passaram; Agent 1.056 aprovados e 8 integrações opt-in ignoradas, App 56 e Web 27 aprovados; build completo incluindo Android com 0 avisos/erros em 39,60 s. PostgreSQL e validação em navegador não foram repetidos porque a persistência não mudou ou exigiriam host Web ativo. Ainda faltam dimensões operacionais amplas e comparação por caso/modelo no histórico.

## 2026-12-18 — agregação determinística de relatórios de benchmark

`AgentRunBenchmarkSuiteEvaluator` transforma relatórios persistidos de `agent-runs` em métricas por caso, modelo e totais: valida schema, IDs, resumo recalculado e limites de 100 resultados por relatório; escolhe a avaliação mais recente de cada `RunId` por `(CreatedAt, Id)` e conta duplicatas; ordena resultados e calcula conclusão, aprovação, qualidade média, ações, retries, bloqueios, aprovações, revisão humana e duração. `AgentRunBenchmarkSuiteService` lê até 256 relatórios de até 16 MiB com `PathContainment`, rejeita JSON inválido ou relatório inconsistente sem gravar suíte e persiste atomicamente `.nebula/benchmarks/agent-suites/{id}.json`. O CLI oferece `--summarize-agent-benchmarks <workspace>`, imprime o relatório em JSON e retorna exit 1 para zero runs ou runs reprovados e exit 2 para uso/relatório inválido.

Validação: 9 testes focais de avaliador/serviço passaram; a suíte Agent sem PostgreSQL/container configurado passou com 1.053 aprovados e 8 integrações opt-in ignoradas; build completo incluindo Android passou com 0 avisos e 0 erros em 44,78 s. Smoke real do CLI em workspace temporário com um relatório persistido retornou exit 0, JSON esperado e um arquivo de suíte; workspace vazio retornou exit 1. Persistência e Web não foram reexecutados porque não foram alterados. A agregação é a base da suíte; ainda faltam casos/dimensões de continuidade, recuperação de memória, iniciativa, pesquisa, custo, segurança e satisfação, além de execução e dashboard.

## 2026-12-18 — conclusão determinística de listagem e 404 de API

O pedido real de listagem com `qwen2.5-coder:3b` continuou repetindo `ls` mesmo após a regra de prompt orientar conclusão quando a saída já satisfaz o objetivo; o CLI falhou de novo após `NEBULA_MAX_ACTION_RETRIES=2`. `TryCompleteSingleDirectoryListing` agora conclui pedidos estritos de listagem do workspace (`Liste ... e responda com a lista` / `List ... and answer with the list`) a partir de uma única evidência de listagem de terminal bem-sucedida após o passo 1, exigindo plano todo concluído, comando simples `ls`/`dir`/`Get-ChildItem`/`gci` sem operadores de shell, saída não vazia de até 8.000 caracteres e ausência de dry-run/continuação por aprovação. Pedidos com tarefa extra ou evidência que não seja de listagem continuam no planner. Cinco casos em `AgentActionRunnerTest` cobrem os dois idiomas, dois pedidos com tarefa extra/complemento e evidência de FileRead. No ensaio real com PostgreSQL 15 e Ollama descartáveis, o CLI fez um único `ls -la`, registrou Allow/exit 0 e concluiu com a listagem, sem bloqueios de deduplicação. A regra de prompt e a mensagem de deduplicação continuam para o caminho do planner, mas não são suficientes sozinhas para o modelo pequeno.

A reexecução de status code pages só na API agora usa `UseWhen(context => !context.Request.Path.StartsWithSegments("/api"), ...)`. Com login autenticado, `/api/screenshots/baseline/<guid-inexistente>` retornou 404 de corpo vazio, sem HTML; `/api/capabilities` continuou 200. A suíte completa Agent com PostgreSQL 15 passou com 1.052 aprovados e 1 integração de container opt-in ignorada; Web passou 27; o build integral incluindo Android passou com zero avisos/erros. Autonomy, App e Habitat não foram reexecutados nesta alteração.

## 2026-12-17 — Web/MAUI DI do sandbox e validação Web/CLI

`ICommandSandbox` e `INebulaComputerProcessSupervisor` passaram de singleton para scoped em Web e MAUI, pois as factories resolvem `NebulaRuntimeSettings`, que é scoped por circuito. Como singletons, a resolução acontecia no root provider e derrubava todas as páginas Blazor e a reexecução de 404 com HTTP 500 (`Cannot resolve scoped service 'NebulaRuntimeSettings' from root provider`). Com PostgreSQL 15 descartável em `127.0.0.1:55440` e Ollama em `127.0.0.1:11435`, a Web respondeu 200 em `/health/live`, `/health/ready`, `/`, `/settings`, `/agent-runs`, `/autonomy`, `/habitat`, `/git`, `/capabilities`, `/perception`, `/audit`, `/runtime` e `/not-found`; login/logout, 302/401 sem autenticação, 400 sem antiforgery, `/api/capabilities` com 23 entradas, pesquisa com provider `Disabled` e screenshot ausente 404 foram conferidos. Suítes: App.Web 27 e App 54 passaram; solução completa incluindo Android com zero avisos/erros. O avaliador de benchmark do CLI retornou relatório estruturado e exit 1 para o caso de prompt divergente. No ensaio real do planner, um pedido de terminal executou `ls` uma vez, mas o modelo repetiu o mesmo comando; a deduplicação bloqueou as retentativas e o run falhou após `NEBULA_MAX_ACTION_RETRIES=2`. Falta orientar melhor o planner a concluir quando a saída já satisfaz o pedido.

## 2026-12-16 — health liveness/readiness para Web

Web agora expõe `/health/live` (independente de dependências) e `/health/ready` (PostgreSQL `CanConnectAsync` + Ollama `/api/version`), com timeout de 2 s por check e respostas anônimas sanitizadas sem mensagens/exceções internas. Dois testes verificam acesso sem login, 503 quando uma dependência falha, liveness 200 e ausência de detalhes sensíveis. Suíte Web: 26 passaram, zero falhas/skips. Build integral da solução/Android: zero warnings e erros (38 s, incremental). Checks de Worker de autonomia/pesquisa/stores/Habitat continuam pendentes.

Readiness também verifica `AgentRunBackgroundService.ExecuteTask` (1 s), distinguindo worker ativo de não iniciado/parado/falhado. Um novo teste inicia e encerra o worker para verificar ambas as transições. Suíte Web completa: 27 passaram, zero falhas/skips; build integral/Android: zero warnings/erros (37 s).

O Compose agora consulta `/health/ready` do `nebula-web` via Bash já presente na imagem ASP.NET, sem instalar utilitários adicionais. Configuração: intervalo 30 s, timeout 5 s, três tentativas e período inicial de 180 s. `bash -n` no Toolbox validou a sintaxe do comando e PyYAML extraído temporariamente dentro do Toolbox validou a estrutura completa do arquivo e do healthcheck. `docker compose config` ainda não foi executado porque o plugin Compose não está instalado no ambiente local.

## 2026-12-16 — fixture e compilação real de projeto gerado

`TempTestProject` usa o scaffolder de produção para criar o template `dotnet-console` em workspace descartável, compila o app e executa `dotnet test` no projeto de testes gerado, com timeout de 2 minutos, captura de saída e encerramento da árvore de processos em cancelamento/timeout. A prova revelou um defeito real: faltava `using Xunit` em `UnitTest1.cs`; corrigido no template. Teste focal passou (1/1); suíte Agent passou com 1.029 testes, 8 integrações ignoradas por não haver configuração PostgreSQL/runtime de container nesta execução. A primeira execução também mostrou que saída localizada do SDK não deve ser comparada com texto em inglês; asserções usam código de saída e assembly produzido.

A mesma fixture agora exercita o template `dotnet-api`: gera os arquivos, restaura dependências, compila API/testes e executa o teste HTTP via `WebApplicationFactory`/TestServer. A execução revelou outro `using Xunit` ausente em `HealthEndpointTest.cs`, corrigido no template. Testes focais Console/API passaram; suíte Agent passou com 1.030 testes e 8 integrações ignoradas (sem PostgreSQL/runtime de container).

O template `python-script` também ganhou validação real com `python3 -m py_compile` e confirmação do `.pyc` no workspace temporário. Focal passou; suíte Agent passou com 1.031 testes e 8 integrações ignoradas. Python vem da imagem Toolbox e nenhum pacote foi instalado no projeto gerado.

O template `python-package` ganhou smoke test sem dependências externas: importa `package.core` a partir de `src` e valida `greet("Nebula")`. Passou; suíte Agent: 1.032 aprovados, 8 integrações ignoradas. `pytest` não está instalado no Toolbox, então o runner pytest gerado ainda não foi executado.

Adicionado um E2E pelo loop real do `AgentActionRunner`: decisão estruturada solicita scaffold .NET, o `ProjectScaffolder` de produção grava no workspace temporário, o runner conclui com evidência de scaffold e a fixture executa `dotnet build` + `dotnet test` no resultado. Teste focal passou (1/1); suíte Agent passou com 1.033 aprovados e 8 integrações ignoradas. A seleção da decisão é determinística, sem chamada a modelo externo.

O mesmo cenário agora usa a segunda decisão para editar `src/App/Program.cs`, valida build e xUnit, e executa o binário por `dotnet run --no-build`, confirmando a saída escrita pela edição. Teste focal e suíte Agent passaram (1.033 aprovados, 8 integrações ignoradas). O runner de autonomia/LLM não é chamado; a sequência controlada percorre o AgentActionRunner real.

O template Python package declara `pytest>=8` no extra opcional `test` e README documenta venv/instalação/teste em Linux/macOS e PowerShell. A prova valida a metadata com `tomllib` e encontrou BOM UTF-8 nos arquivos gerados; o parser rejeitou `pyproject.toml`. `ProjectScaffolder` agora grava UTF-8 sem BOM. O smoke Python e a suíte Agent passaram (1.034 aprovados, 8 integrações ignoradas). O runner pytest ainda não foi executado porque pytest não está instalado no Toolbox.

Validação integral subsequente: `dotnet build Nebula.slnx --no-restore` compilou Core, Services, Agent, CLI, Web e testes, mas o target Android falhou com XA0030 porque o Toolbox só tem JDK 25.0.4.1; o SDK Android exige JDK 21. `sudo` requer senha e não foi usado. A tentativa de substituir globalmente os targets por `net10.0` também falhou (NETSDK1005: assets MAUI não contêm esse target, além de conflito de cache Static Web Assets), portanto não é uma validação válida. O build Android precisa ser repetido em container com JDK 21.

Adicionada regressão específica no `ProjectScaffolder`: se `src` no workspace for um symlink para fora do alvo, o scaffold deve falhar antes de escrever qualquer arquivo externo. A execução confirmou rejeição e diretório externo vazio. Suíte Agent passou com 1.035 aprovados e 8 integrações ignoradas.

Aprofundando a regressão, o teste falhou quando o destino externo já continha `App/`: `PathContainment` examinava apenas o ancestral existente mais profundo e não percebia o symlink anterior. O resolvedor agora percorre cada componente, expande links relativos/absolutos em cadeia e falha fechado se a resolução falhar ou exceder 8 links; o cenário de escrita externa e a suíte Agent passaram (1.036 aprovados, 8 integrações ignoradas). Essa política também protege os demais chamadores de `PathContainment`.

Validação cruzada após a alteração no Core: Autonomy 63 aprovados/5 skips (integrações PostgreSQL sem conexão), App 54, Web 27 e Habitat 16 aprovados. Somados aos 1.036 Agent pass/8 skips, são 1.196 aprovações e 13 skips em execuções separadas, sem falhas. A suíte Agent compila Core e Services atualizados; o build Android permanece bloqueado pelo JDK 25 no Toolbox, descrito acima.

Testes adicionais cobrem o limite de oito symlinks (cadeia mais longa falha fechado) e link dangling que aponta para fora, sem exigir que o alvo exista. A suíte Agent passou novamente com 1.038 aprovados e 8 integrações ignoradas; com as outras quatro suítes da validação cruzada, o acumulado fica em 1.198 aprovados e 13 skips em execuções separadas.

Confirmado também que uma cadeia de exatamente oito links, cujo destino permanece no workspace, continua aceita. Agent passou com 1.039 aprovados e 8 skips; total acumulado com Autonomy/App/Web/Habitat: 1.199 aprovados e 13 skips em execuções separadas.

## 2026-12-16 — parsing testável para seleção de benchmarks

Seleções `case-id=run-guid` foram extraídas para `AgentRunBenchmarkSelectionParser`, que agora rejeita case desconhecido, GUID vazio/inválido, run duplicado, definição de case duplicada e lote vazio antes de qualquer acesso ao PostgreSQL. Oito testes focados passaram; CLI compilou com zero warnings/errors e smoke check de case desconhecido retornou exit 2 sem conectar ao banco.

## 2026-12-16 — CI configurado para integrações Agent

`.github/workflows/ci.yml` agora cria PostgreSQL 15 com health check no job, puxa a imagem SDK .NET 10 e executa Agent com PostgreSQL + supervisor-container, Autonomy com PostgreSQL e também App, Web e Habitat. Credenciais ficam no serviço descartável do job. PyYAML validou o arquivo, os cinco steps de teste e as variáveis de integração. As suítes locais passaram: Agent 1.029, Autonomy 70, App 54, Web 27, Habitat 16; 1.196 no total, zero falhas/skips. Os testes Web incluem liveness/readiness e transições do worker Agent. O workflow hosted ainda não foi executado nesta sessão, portanto o primeiro resultado Actions permanece pendente.

Build integral posterior da solução e Android passou em 44 s com zero erros e quatro avisos CS8981 já existentes nos tipos lowercase de migrations PostgreSQL.

## 2026-12-16 — integração real do supervisor com Podman

Adicionado teste de integração opt-in que executa escrita/leitura real através de `NebulaComputerProcessSupervisor`, `DockerCommandSandbox` e runtime CLI, usando imagem local configurada por `NEBULA_TEST_COMPUTER_SANDBOX_IMAGE`; verifica estado, exit code, stdout e arquivo no computador isolado. Passou com Docker CLI 29.8.2 usando API rootless Podman 6.2.1, imagem `mcr.microsoft.com/dotnet/sdk:10.0`, rede desativada e limites do perfil IsolatedLab. Os sete testes unitários do supervisor mais integração passaram (8 total, 0 falhas/ignorados). O teste opt-in fica ignorado por padrão se nenhuma imagem local for configurada. A comunicação usou somente socket local; nenhum daemon foi reconfigurado.

A suíte Agent completa após a inclusão passou com 1.020 testes e 8 ignorados pelas condições opt-in de PostgreSQL e container sandbox. Sem falhas; duração 9 s.

Validação combinada seguinte: suíte Agent com PostgreSQL 15 descartável novo e teste de container habilitado no mesmo processo; 1.029 passaram, zero falhas e zero ignorados, duração 10 s. PostgreSQL foi iniciado via API Podman rootless, porta aleatória restrita a `127.0.0.1`, limite de 1 GiB/1 CPU; Docker CLI foi extraído temporariamente do pacote Fedora e conectado ao mesmo socket para o teste de supervisor. Banco, container, pacote extraído e credencial aleatória foram descartados ao final.

## 2026-12-16 — avaliação determinística acessível no CLI

O CLI agora lista os três casos locais em JSON (`--list-agent-benchmarks`) e avalia somente os runs indicados (`--evaluate-agent-benchmark <workspace> <case-id>=<run-guid>`). IDs/cases são validados antes da conexão ao banco; a avaliação existente restringe modo Agent e workspace, salva relatório versionado e retorna exit code 1 quando critérios determinísticos falham, sem invocar LLM ou iniciar tarefa. Build de `Nebula.Cli` passou com zero warnings/errors. Smoke checks no Toolbox confirmaram listagem dos três casos e exit 2 para case desconhecido. Cobertura: casos inválidos foram exercitados via processo CLI; caminho válido depende de PostgreSQL com AgentRuns apropriados.

Validação CLI ponta a ponta realizada em PostgreSQL 15 descartável: gravei um AgentRun concluído de `read-marker-v1`, invoquei o comando com seu GUID, recebi exit 0 e `passedRuns=1`, confirmei o relatório JSON em `.nebula/benchmarks/agent-runs` e que ele não contém a resposta completa. Banco, workspace e fixture de seed foram apagados. O arquivo de relatório atual persiste propriedades PascalCase e a saída de console usa camelCase conforme opções Web; ambos carregam o mesmo schema versionado.

## 2026-12-16 — smoke test de runtime via API Podman rootless

Como `dotnet-dev` não tem CLI Docker/Podman, usei a API compatível com Docker no socket rootless já montado para criar um container descartável com a imagem local `mcr.microsoft.com/dotnet/sdk:10.0`. Um fixture .NET 10 foi executado com sucesso e imprimiu `NEBULA-CORPUS-BUILD-001` (exit 0), com rede `none`, 512 MiB, 0,5 CPU, 64 PIDs, capacidades removidas e `no-new-privileges`. A montagem temporária exigiu relabel SELinux `:z`; container e diretório de fixture foram removidos. Duas tentativas anteriores falharam antes da validação (rótulo SELinux e escape na fonte C# gerada) e também foram limpas. Isso confirma runtime e opções do container nesse smoke test, mas não passa pelo `NebulaComputerProcessSupervisor` nem pelo backend de produção; integração end-to-end segue pendente.

## 2026-12-16 — build e execução do fixture .NET do corpus

Um teste agora materializa as fixtures do corpus em workspace temporário e executa apenas o sample local de `PassingBuild` com `dotnet run`, timeout de 90 s e encerramento da árvore de processos no timeout. O processo imprimiu `NEBULA-CORPUS-BUILD-001`, saiu com código 0 e o workspace foi removido. Teste focado passou. Build completo e as cinco suítes com PostgreSQL 15 passaram: Agent 1.028, Autonomy 70, App 54, Web 24, Habitat 16 (1.192 no total, sem falhas/skips); solução/Android com zero avisos/erros. Essa execução ocorreu dentro do Toolbox e não valida o backend Docker/Podman do computador virtual.

## 2026-12-16 — execução do computador virtual passa pelo sandbox

Auditoria encontrou que `NebulaComputerProcessSupervisor` chamava `ShellExecutor` diretamente no host embora o perfil declarasse rede desligada e limites. Agora exige `IComputerAwareCommandSandbox`, deriva mounts/rede da enumeração de perfil (não confia em claims de capacidade/mounts fornecidos pelo chamador), limita recursos aos máximos do perfil, seleciona o shell e aplica timeout padrão de 300 s (máximo 3.600 s). CPU percentual é convertida em cores fracionárias antes de chegar ao container. Registros Web/MAUI/CLI ajustados para compartilhar backend sandbox. Testes verificam montagens, rede, limites, timeout, truncamento de limites forjados e falta de backend. Build solução/Android: zero warnings/errors. PostgreSQL 15: Agent 1.027, Autonomy 70, App 54, Web 24, Habitat 16 (1.191, sem falhas/skips). Integração live não foi possível: Toolbox `dotnet-dev` tem socket Podman montado, mas não executáveis Docker/Podman. Não afirmar que o container real foi validado.

## 2026-12-16 — workspace temporário para fixtures

`AgentRunBenchmarkWorkspace.CreateAsync` materializa até 32 fixtures/512 KiB num diretório aleatório novo sob raiz temporária existente. Rejeita caminhos absolutos, traversal Unix/Windows, duplicatas e payload excessivo. O handle `IAsyncDisposable` apaga apenas se o caminho ainda resolver exatamente para o diretório isolado criado; substituição por symlink/caminho diferente bloqueia a limpeza ao invés de deletar um destino alheio. Não executa build, processo ou tarefa Agent. Cinco casos verificam materialização/remoção e rejeições de caminhos. Testes focados: 14 passaram. Build completo da solução incluindo Android passou com zero avisos/erros. Com PostgreSQL 15 passaram Agent 1.025, Autonomy 70, App 54, Web 24 e Habitat 16, total 1.189, sem falhas/skips.

## 2026-12-16 — corpus inicial e evidência de artefatos

`AgentRunBenchmarkCorpus` agora define três casos locais versionados: ler marcador, criar/verificar saída e construir/executar um app .NET sem dependências externas. As fixtures são descritas; o corpus não escreve no workspace nem dispara runs. `RequiredArtifactPaths` confere caminhos relativos com evidência de artefato do mesmo run e do mesmo workspace; rejeita caminho absoluto, traversal com `/` ou `\\` e drive Windows. Termos de comando só passam com etapa TerminalCommand bem-sucedida e exit code zero. Checklist exige inspeção humana do conteúdo integral/efeitos colaterais. A checagem identificou que `AgentActionSession` associava artefatos ao RequestId, não ao RunId persistido quando ambos diferem; agora usa `Request.RunId ?? Request.RequestId`, com regressão no patch multi-arquivo. Build completo da solução e Android passou sem avisos/erros; PostgreSQL 15: Agent 1.020, Autonomy 70, App 54, Web 24 e Habitat 16, total 1.184, sem falhas/skips.

## 2026-12-16 — relatórios reproduzíveis para benchmarks de AgentRun

`IAgentRunBenchmarkService` recebe casos e pares explícitos de case/run ID, limita cada lote a 100, rejeita IDs de run duplicados, exige execução em modo Agent dentro do workspace escolhido e grava JSON com schema versionado por arquivo temporário + rename atômico em `.nebula/benchmarks/agent-runs`. O relatório contém resultados e métricas, não as respostas completas persistidas no histórico. Três testes cobrem round-trip/ausência de resposta, escopo entre workspaces e rejeição de run duplicado antes de carregar ou gravar. Testes focados: 6 passaram. Build completo, Android incluso: zero avisos/erros. Suítes com PostgreSQL 15: Agent 1.017, Autonomy 70, App 54, Web 24, Habitat 16; 1.181 no total, sem falhas/skips. Corpus executável, comparação de estratégias/modelos e dashboard seguem pendentes.

## 2026-12-16 — avaliação determinística de execuções do agente

`AgentRunBenchmarkEvaluator` agora mede runs persistidos com critérios declarativos: status de conclusão e timestamps válidos, prompt exato, operações bem-sucedidas, termos obrigatórios/proibidos, limites de ações, retries e duração, bloqueios e pedidos de aprovação. O resumo separa conclusão de aprovação, agregando qualidade dos critérios, ações, retries, eventos de segurança/aprovação e duração. Checklists são expostas como revisão humana pendente, sem serem marcadas como aprovadas pelo modelo. O avaliador é puro e não executa tarefas nem persiste relatórios; corpus, comparação de estratégias e dashboard seguem pendentes. O teste de falha combina prompt divergente, timestamp invertido e todos os limites para garantir rejeição de duração negativa. O build completo da solução incluindo Android passou com zero avisos e erros. PostgreSQL 15 e as suítes passaram: Agent 1.014, Autonomy 70, App 54, Web 24 e Habitat 16; total 1.178, zero falhas ou skips.

## 2026-12-16 — perda de conexão durante inferência

Após renovação aos 14,9 s, o banco descartável recusou novas conexões e desconectou a CLI. Quatro ciclos de manutenção falharam. O worker sinalizou falha aos 60 s sem confirmação e o Ollama cancelou a tarefa. O banco indisponível impossibilitou a gravação terminal imediata. Outro worker marcou Failed aos 100,5 s da última atividade, com zero etapas executadas. Um teste reutilizando o banco revelou que execuções antigas interferiam na contagem inicial de recuperações. O teste agora verifica seus próprios registros na primeira varredura. Passaram 1.168 testes com PostgreSQL 15 e o build incremental da solução incluindo Android.

## 2026-12-16 — queda durante inferência local

No ensaio Podman com PostgreSQL 15 e Ollama em CPU, o segundo worker iniciou quando o run tinha 35,8 s. O run permaneceu Running e renovou a atividade aos 44,9 s e 59,9 s. A CLI de teste terminou abruptamente com saída 137. Sem reinício, o segundo worker marcou Failed e FinishedAt após 99,7 s desde a última renovação. O banco manteve um run e nenhuma etapa. PostgresRunRecoveryTest também verificou preservação de aprovações e rejeição de gravações tardias por contextos novos e antigos. O EF confirmou que o modelo corresponde à migração.

## 2026-12-16 — falha da fila após reserva

Com PostgreSQL 15 real, duas instâncias disputaram a mesma aprovação enquanto a fila de teste lançou IOException. Uma única filha foi persistida como Failed, com FinishedAt, sem etapas. A outra instância e uma tentativa após reabrir o contexto não enfileiraram a ação novamente. Passaram os 1.001 testes Agent. O cenário cobre falha observável da fila, não queda abrupta do processo.

## 2026-12-16 — retomada entre processos

Com qwen2.5-coder:3b e PostgreSQL 15 isolados, o primeiro processo deixou a execução 7517dcdf-acf4-4137-95a2-96350c25345f em AwaitingApproval sem leitura. O segundo usou /retomar-leitura e confirmou uma vez o arquivo sintético em /etc. A filha 93f23385-4ef5-4d06-9bc9-a31facbed8fe concluiu com ZENITH-7351, saída zero e aprovação manual. Outra tentativa no mesmo processo e uma no terceiro processo foram recusadas. O banco manteve uma filha e uma aprovação. A solução compilou e passaram 1.164 testes sem casos ignorados.

## 2026-12-16 — reserva de aprovação

PostgresApprovalReservationTest abriu contextos independentes no PostgreSQL 15. Conversa e caminho incorretos foram rejeitados. Duas aprovações concorrentes produziram uma única filha e uma entrada na fila. Outra tentativa após reabrir o contexto foi rejeitada. CLI compilada e 1.000 testes Agent passaram sem casos ignorados.

## 2026-12-16 — estado da execução no histórico

A tela ao vivo e o histórico usavam apenas o status, mesmo após FinishedAt. IsLiveRun agora considera término e cancelamento. Eventos finais desativam a retomada. Sete casos de AgentRunStateTests cobrem os estados, sem ensaio visual em dispositivo. A validação final passou com 1.163 testes e PostgreSQL 15. Build incremental da solução incluindo Android sem erros nem avisos.

## 2026-12-16 — retomada de FileRead na CLI

Em contêiner isolado, o modelo pediu acesso a um arquivo sintético em /etc. A aprovação Once simulada gerou uma filha Completed com stdout correto e resposta genérica. Após recuperar o pedido da etapa original, repetimos o ensaio em banco novo. A filha d3b162d1-8ba5-422f-9669-2abc3308ec75 referenciou 4cfad8ca-4468-40ab-88d3-1f44763ee0b7 e armazenou exatamente CLOUD_0942. Houve um registro de aprovação e nenhum auto-approve. Build completo incremental sem avisos. 1.156 testes passaram com PostgreSQL 15.

## 2026-12-16 — seleção determinística de FileRead

Três processos CLI usaram DELTA-6239, SUN-8092 e CLOUD_0942 com o pedido de referência. Os tempos registrados pelo PostgreSQL foram 406,571 ms, 368,565 ms e 379,053 ms. Cada execução teve uma leitura bem-sucedida, sem cat, e retornou exatamente o código. Ollama recebeu apenas GET /api/tags. Passaram 995 testes Agent com PostgreSQL 15, incluindo bloqueio, aprovação pendente sem evidência e leitura permitida.

## 2026-12-16 — ação aprovada com falha

O teste failed_approved_migration_cannot_start_a_success_continuation reproduziu uma consulta ao planejador após falha do serviço de migração simulado. O runner agora devolve Failed, registra a causa e mantém a evidência sem anunciar sucesso ou consumir outra decisão. Passaram 992 testes Agent com PostgreSQL 15 descartável.

## 2026-12-16 — evitar migrações concorrentes nos testes

As quatro classes Agent que usam o banco descartável compartilham uma coleção xUnit. Passaram 991 testes em um banco PostgreSQL 15 novo e 46 testes filtrados em outro banco limpo. Nenhum caso ignorado. A coleção não altera o paralelismo das demais classes.

## 2026-12-16 — leitura única com resposta exata

A execução 25205ae7-3b05-43ee-93f3-bf9e127a2b8e com qwen2.5-coder:3b, contexto 8192 e PostgreSQL 15 descartável confirmou um FileRead, saída 0, Allow, sem aprovação automática e resposta exatamente ORBIT-5728. Primeiro despacho em 185,639 s e total de 188,780 s. O modelo recebeu 5.427 tokens, portanto o número de 2.050 da medição anterior não se repetiu. CLI compilada e 987 testes Agent passaram com quatro integrações ignoradas. Seis novos casos cobrem pedidos simples, tarefas adicionais, conteúdo ambíguo e caminho diferente.

## Leitura repetida de arquivo inalterado

O ensaio real havia registrado sete FileRead do mesmo arquivo. `AgentActionSession` agora guarda tamanho e data de modificacao de cada arquivo lido no run; `ExecuteFileReadAsync` bloqueia nova leitura quando o arquivo nao mudou, registra `DeduplicationBlocked` sem criar evidencia e devolve o controle ao planner. O decision prompt lista "Files already read in this run" para o modelo reutilizar a observacao. Se o arquivo mudar (tamanho ou mtime), a leitura e permitida e a impressao digital e atualizada. Duas tentativas repetidas ainda sao toleradas; a terceira encerra o run com "Repeated file read without progress".

Tres testes em `AgentActionRunnerTest` cobrem: bloqueio sem nova evidencia e prompt com a lista; liberacao apos alteracao do arquivo; limite que falha o run. `Nebula.Agent.Test` passou com 975 casos e 4 integracoes PostgreSQL ignoradas (979 no total). Com PostgreSQL 15 descartavel, os quatro testes de integracao passaram quando executados isoladamente com banco limpo; executa-los em paralelo no mesmo banco disputa as migracoes (3 falhas), portanto rode-os em sequencia ou com bancos separados. Autonomy 70, App 47, Web 24 e Habitat 16 passaram. Build de `Nebula.slnx` com Android via Toolbox concluiu sem erros.

O ensaio real foi repetido com `qwen2.5-coder:3b` (digest `f72c60cabf62`), CPU-only, volume Ollama local e PostgreSQL 15 descartavel. Tres execucoes:

| Marcador | Resultado | Tempo total | Primeiro passo | Comandos |
| --- | --- | ---: | ---: | --- |
| 7741 | Failed | 409,002 s | 66,394 s | 4 FileRead + 2 terminal |
| 8822 | Completed | 514,264 s | 63,382 s | 3 FileRead + 3 terminal |
| 9914 | Completed | 150,389 s | 45,117 s | 1 FileRead + 1 terminal |

A execucao final nao gerou bloqueio de duplicata e recuperou o marcador (`O conteúdo de evidence.txt é: NEBULA-LIVE-9914`), mas a resposta ainda incluiu prefixo alem do codigo pedido. A primeira execucao falhou apos tres FileRead inalterados; a intermediaria concluiu sem o marcador. A reducao de 7 FileRead e 826,380 s para 1 FileRead e 150,389 s e direcional.

## Resposta verbatim e caminho do FileRead

Pedidos explicitos para responder apenas com o codigo/conteudo agora passam por um guard deterministico no fechamento: quando o nome do arquivo aparece no pedido e ha um FileRead bem-sucedido de uma linha so (ate 200 caracteres), a resposta final e substituida pelo conteudo exato do arquivo e a traducao e ignorada. Um FileRead sem `targetPath` tambem passa a inferir o caminho a partir do comando (`read-file`, `cat`, `type`, `get-content`) ou de um caminho absoluto no pedido antes da classificacao; isso evita o encerramento Unsafe observado quando o modelo omitia o alvo.

Cinco testes em `AgentActionRunnerTest` cobrem a normalizacao verbatim, a preservacao quando o pedido nao exige apenas o conteudo e as duas formas de inferencia de caminho. O ensaio real com o marcador `NEBULA-VERBATIM-6613` concluiu em 294,032 s (primeiro passo 48,246 s) com 1 FileRead bem-sucedido, 1 `cat` e 2 leituras duplicadas bloqueadas; o PostgreSQL registrou a resposta exata `NEBULA-VERBATIM-6613`.

O prompt principal de decisao foi medido em 2.050 tokens (2.046 avaliados em cerca de 30 s) contra 5.307 tokens do baseline, e o run usou tres decisoes principais em vez de nove. O tamanho do contexto varia com workspace e historico, entao a reducao e direcional.

## Leitura corretiva redundante

No ensaio `NEBULA-VERBATIM-6613` o verificador de saida marcou o `cat` como `Mismatch` e propos `FileRead` como correcao, mas o arquivo ja havia sido lido e estava inalterado. O retry corretivo era bloqueado pela deduplicacao, consumia tentativas e podia encerrar o run por leitura repetida sem progresso. O runner agora reconhece uma correcao de FileRead para um arquivo ja lido e inalterado, ignora o retry impossivel e conclui o passo com a evidencia existente, registrando a decisao na observacao.

`TryExtractFileReadTarget` tambem reconhece `FileRead`, `file-read` e `fileread`, formatos usados pelo validador. Um teste em `AgentActionRunnerTest` cobre o `cat` corrigido para FileRead e confirma a conclusao, exige apenas um FileRead e nenhum evento `DeduplicationBlocked`. Sem codigo de persistencia alterado, nao houve nova execucao das quatro integracoes PostgreSQL: Agent passou com 981 aprovados e 4 ignorados (985), Autonomy 63 aprovados e 5 ignorados, App 47, Web 24 e Habitat 16. O build de `Nebula.slnx` com Android concluiu com zero avisos e zero erros.

## Medição real com qwen2.5-coder:3b em CPU

No commit 83c0de0, a CLI compilou no Toolbox com quatro avisos CS8981 e executou em Podman sem rede externa. O despacho levou 223,754 s, dos quais 171,315 s foram avaliação do prompt. O primeiro FileRead já retornou o marcador correto. Após sete FileRead, um cat e uma nova decisão por divergência na validação, o PostgreSQL registrou Completed em 826,380 s. A resposta incluiu uma frase além do marcador. O ensaio confirma recuperação e falha no formato exato. AGENTS.md contém os tempos, o pedido e o método de verificação. Os contêineres de ensaio foram encerrados.

## Gerações incompletas

O cliente aceitava fim de conexão sem confirmação e descartava fragmentos inválidos. Quatro casos de LlamaClientTest verificam a rejeição de fluxo vazio, truncado, JSON inválido e null. Com PostgreSQL 15 descartável no Toolbox passaram 976 Agent, 70 Autonomy, 47 App, 24 Web e 16 Habitat. Total de 1.133 sem falhas ou casos ignorados. Build com quatro avisos CS8981 preexistentes. Banco temporário encerrado.

## Integridade do texto do Ollama

Com fragmentos simulados, o teste stream_preserves_standalone_whitespace_in_code_and_reasoning reproduziu `if ready:run()` e palavras coladas. Após preservar espaços e quebras isoladas no cliente, a saída e o progresso mantêm a indentação. Agent teve 968 aprovações e quatro integrações ignoradas sem PostgreSQL.

## Latência até o primeiro despacho

O teste revelou que o tipo proposto pode estar ausente. A medição agora registra o tipo detectado pelo executor. Passaram 115 testes AgentActionRunnerTest no Toolbox. Não houve nova medição com modelo real nesta etapa.

Validação final após corrigir a revisão de checkpoints no Toolbox com PostgreSQL 15 descartável. Build incremental da solução incluindo Android sem erros ou avisos. Passaram 971 Agent, 70 Autonomy, 47 App, 24 Web e 16 Habitat, total de 1.128 sem casos ignorados.

## Validação de checkpoints

O teste unrelated_success_and_model_revision_cannot_skip_checkpoint reproduziu a promoção indevida por revisão aplicada diretamente na sessão. A correção preserva o estado existente se a revisão tenta declarar conclusão. O runner exige conclusão dos checkpoints antes do resultado final fora da prévia.

O segundo ensaio da CLI com limite externo de 100 s também persistiu Cancelled. Nenhum registro de ação foi criado nos ensaios com o modelo. A leitura e a aprovação continuam sem evidência de ponta a ponta. Os contêineres temporários da CLI, Ollama e banco de ensaio foram encerrados, preservando o volume de modelos.

## Cancelamento com Ollama local

Com qwen2.5-coder:3b em CPU, o prompt de decisão de 5.362 tokens ainda não havia produzido ação no limite externo de 210 s. SIGTERM iniciou a parada do host, mas a CLI perdeu o processo após mais 5 s (137), com run Running. O próximo início reconciliou esse registro como Failed. Após vincular os tokens, `timeout -k 5s 12s` retornou 124, o servidor cancelou a geração e a consulta confirmou Cancelled com FinishedAt. Os limites pertencem ao ensaio em Podman sem rede externa. A solução e as cinco suítes passaram com o novo indexador, 1.127 casos com PostgreSQL 15. O ajuste posterior da CLI teve build próprio sem avisos e ensaio real.

## Recuperação de registros de desenvolvimento

A varredura recursiva filtrava apenas saídas na raiz e consumia vagas com arquivos grandes. Para testar a hipótese de perda de evidências, criamos vinte documentos concorrentes e verificamos a recuperação do comando `dotnet test` de docs/progress.md em workspace temporário. Os seis testes de ProjectDocumentationIndexerTest passaram, inclusive exclusão de links Linux. É recuperação por conteúdo, sem treinamento ou confirmação automática de conhecimento.

Dois processos CLI acompanharam uma continuação registrada em Running no banco de teste. Depois do vínculo, o banco descartável recusou novas conexões por 3,2 segundos e a conexão de controle marcou a continuação como Completed. Ambos registraram falha transitória no ciclo do worker, retomaram a consulta e encerraram sem exceção não tratada. Verificação SQL confirmou job e objetivo Completed, LastRunId igual ao RunId do job e uma notificação. O PostgreSQL temporário foi encerrado. A simulação usou registros de teste, sem execução de ferramentas pelo modelo.

CLI e Web passaram a usar o retry com novo escopo por tentativa. No teste com acesso local ao PostgreSQL atrasado seis segundos, a CLI encerrou na primeira falha porque o EF encapsulou o erro transitório. Depois de examinar a causa interna, houve três tentativas malsucedidas seguidas de inicialização e desligamento normal. A suíte focada de retry passou em seis casos.

Dois workers CLI em banco vazio revelaram migração concorrente da coluna Response após corrigir a presença. O lock por banco permitiu iniciar e encerrar os dois processos em outro banco vazio. A primeira consulta do EF ao histórico ainda registrou tabela ausente antes da criação. Com o banco migrado, dois workers reconciliaram uma continuação de teste previamente concluída. O banco mostrou objetivo e job Completed, RunId correspondente, uma notificação e zero advisory locks restantes. Não houve chamada ao modelo.

O teste de identidade supunha uma linha total em nebula_state. Após o teste de processos, havia também linhas de presença legítimas por escopo. O teste passou a exigir uma única linha default e a comparar chaves e versões de todas as demais antes e depois das gravações.

Após a verificação consolidada, dois processos CLI --autonomy-worker para o mesmo usuário de teste reproduziram violação 23505 de PK_nebula_state na inicialização e conflito de concorrência no desligamento. O teste de processos não executou objetivos reais.

## Verificação consolidada

SDK 10.0.111 no Toolbox dotnet-dev, JDK 17, Android SDK local e PostgreSQL 15 descartável via Podman. O último build incremental de Nebula.slnx registrou zero erros e zero avisos. As cinco suítes com NEBULA_TEST_POSTGRES_CONNECTION passaram sem falhas nem testes ignorados.

| Suíte | Linha de base reportada | Com integrações habilitadas |
| --- | --- | --- |
| Agent | 944 | 968 |
| Autonomy | 48 | 70 |
| App | 47 | 47 |
| Web | 24 | 24 |
| Habitat | 16 | 16 |
| Total | 1.079 | 1.125 |

Na linha de base os testes condicionais retornavam sem exercitar o banco. Não comparar as contagens como medida de evolução do modelo. Não houve treino, importação de memória nem inferência real de Ollama nesta validação.

O teste de recuperação de reservas reproduziu a promoção indevida de Running para Ready quando outro run já havia assumido o objetivo. O worker agora exige correspondência com o run expirado e preserva os estados Paused, Blocked e NeedsReview. Em caso de falha do worker, um novo escopo lê o job vigente antes de tentar registrar Failed. Cada instância recebe um WorkerId próprio por padrão.

## Registro dos ciclos em ordem inversa

A fila foi drenada com cancelamento em teste de desligamento. Dois novos casos de autonomia falharam antes de conferir a reserva antes do envio e limitar a espera de admissão pelo orçamento. Depois passaram 67 testes Autonomy. A validação da dependência antes da ação e o desbloqueio após sucesso passaram na suíte de 967 testes Agent.

Reutilizar o mesmo pedido misturava os IDs do run e da fila. BindToRun preserva o pedido anterior ao reenviar. Passaram 13 testes do orquestrador. O worker passou a limitar a fila em 64 itens, aguardar espaço com cancelamento e verificar o token antes de chamar o executor. Os dois novos testes inicialmente falharam e depois passaram com os 11 testes do serviço.

O buffer global acumulava 2.049 eventos no teste de carga curta e o descarte do publisher gerava ChannelClosedException. Agora ficam 512 eventos globais e 256 por run ou leitor, com contadores de descarte. A suíte completa passou com 958 Agent, 65 Autonomy, 47 App, 24 Web e 16 Habitat. Depois, três regressões no orquestrador mostraram status obsoleto e runs presos em Running quando a fila falhava. Os 12 testes focados passaram após consultar a persistência e salvar o desfecho da recusa.

Dois testes do serviço em segundo plano falharam ao simular gravação recusada e resposta ausente. A confirmação do resultado agora precede o evento de conclusão quando há store. Os nove testes de AgentRunBackgroundService passaram.

Build da solução e 1.105 testes passaram com PostgreSQL 15 habilitado (953 Agent, 65 Autonomy, 47 App, 24 Web e 16 Habitat). O objetivo acompanha o LastRunId da continuação aprovada. Uma continuação antiga não encerra um objetivo com run mais novo. A pausa libera o job mesmo sem filho. Sem conexão, o xUnit passou a registrar quatro testes Agent e quatro métodos Autonomy como ignorados em vez de sucesso.

Autonomy passou em 63 testes com PostgreSQL 15. Três casos de reinício verificaram a reconciliação idempotente de objetivos Running após job concluído, falho ou cancelado. O UPDATE troca a versão e ignora outro usuário, outro run e gravações recentes.

Autonomy passou em 60 testes com PostgreSQL 15. Quatro regressões reproduziram a perda de uma continuação observada primeiro como Running e a reabertura de jobs terminais sem proprietário explícito. O runner consulta o run vinculado quando não encontra novo filho. Uma segunda aprovação gera um único aviso nos ciclos sequenciais.

Agent passou em 953 testes com PostgreSQL 15. Duas falhas reproduzidas e corrigidas na fronteira do modelo foram a aceitação de completed sem execução e a exceção em command nulo para leitura de arquivo. A sessão conserva o estado concluído registrado pelo executor.

Agent teve uma falha intermitente em FullFlowIntegrationTest.create_folder_and_verify, sem causa isolada. Passou isolado e depois em suíte com PostgreSQL. App 47, Web 24 e Habitat 16 passaram. Seis novas regressões de plano falharam antes do ajuste. A revisão agora valida o grafo completo antes de substituir a lista, aceita dependsOn nulo e preserva etapas concluídas. Agent passou em 950 testes. Um teste adicional confirmou retry de plano cíclico sem chamar o shell.

Os três casos de pausa, cancelamento do objetivo e pausa simultânea ao desligamento falharam antes da correção. O runner confere status e LastRunId durante a supervisão e preserva a decisão do operador. Autonomy passou em 58 testes com PostgreSQL 15.

Build completo com o JDK 17 indicado no guia e Android SDK local passou. A auditoria NuGet identificou GHSA-g27p-qf6j-c96c e GHSA-rqwp-67g9-2w53. Após atualizar Blazor para 10.0.16 e restaurar a solução, a consulta de vulnerabilidades incluindo dependências transitivas não indicou pacotes afetados nas fontes configuradas. Permanecem avisos de compilação, inclusive XA0141 em SkiaSharp 2.88.6.

O teste Worker_observes_completion_saved_by_another_context reproduziu Running após gravação de Completed por outro contexto. Com AsNoTracking nas consultas de PostgresAgentRunStore, a leitura por ID e por conversa refletiu a conclusão. Autonomy passou em 55 testes com PostgreSQL 15. O build sem propriedades Android encontrou XA0030 com JDK 25.

P0 e P1. Quatro cenários falharam antes da correção de supervisão e orçamento. Com o run ainda ausente, 11 tokens para limite 10 ou 101 bytes para limite 100 interrompem a execução. Erro de leitura cancela o run e registra falha com RunId no job e estado Failed no objetivo ativo. O intervalo efetivo de consulta respeita o heartbeat. Autonomy passou em 54 testes com PostgreSQL 15.

O runner passou a cancelar o token vinculado ao perder a reserva ou falhar na supervisão e consultar o estado persistido após uma escrita recusada. As regressões de perda de reserva e erro de leitura falharam antes da correção. Depois passaram os 51 testes Autonomy com PostgreSQL 15, incluindo desligamento.

Base 46e47ae, master dois commits à frente, árvore limpa. SDK 10.0.111 no Toolbox. Suítes sem conexão de integração explícita passaram com Agent 944, App 47, Web 24, Autonomy 48 e Habitat 16. Testes condicionais podem retornar cedo. Apenas dotnet-dev estava ativo no Podman. Ollama, MongoDB, SearXNG e fluxo completo da aplicação ainda sem validação nesta sessão.

## Experiência reutilizável sobre reservas de jobs

Um heartbeat atrasado podia renovar uma reserva vencida. A hipótese de estado antigo no rastreamento do EF foi testada mantendo o contexto A aberto enquanto B recuperava a reserva. As regressões em AutonomyStoresTest e PostgresAutonomyStoreIntegrationTest falharam antes da alteração. A renovação condicional em uma instrução SQL, bloqueios de linha nas transições e rejeição de escrita em estado terminal passaram nos 49 testes Autonomy com PostgreSQL 15. Em filas com renovação periódica, verificar também se o consumidor cancela a tarefa ao receber uma recusa.

## Renovação transitória de heartbeat

Uma falha de conexão durante a atualização de heartbeat não deve encerrar imediatamente uma tarefa ativa nem iniciar outra execução. O teste `transient_heartbeat_failure_renews_deadline_without_restarting_the_runner` injeta uma falha na primeira atualização e sucesso na seguinte: o prazo não é renovado após a falha, passa a ser renovado após a recuperação e o runner é chamado uma única vez. É uma validação determinística, sem afirmar recuperação em uma interrupção real curta. No Toolbox `dotnet-dev`, o build completo incluindo Android passou com quatro avisos CS8981 preexistentes; com PostgreSQL 15 descartável passaram 1.005 Agent, 70 Autonomy, 54 App, 24 Web e 16 Habitat (1.169, sem skips). `host.containers.internal` não resolve nesse Toolbox; usar `127.0.0.1:55439` para o container publicado localmente.

## Validação fail-closed dos parâmetros de ferramenta

`ValidateToolArguments` considerava válidos por padrão nomes de parâmetro sem regra de binding; por isso o contrato de `experiment` aceitava uma decisão sem `hypothesis`. A validação agora exige binding explícito para cada parâmetro registrado, verifica presença de obrigatórios e converte campos enum para a checagem de valores permitidos. `generate_next_step_must_reject_experiment_without_required_hypothesis` verifica a rejeição ainda na validação da decisão. A suíte Agent completa passou no Toolbox com PostgreSQL 15: 1.006 testes, sem falhas ou skips. O build incremental completo da solução incluindo Android passou com zero avisos e zero erros.

O contrato de `feedback` também exige `feedbackTargetKind`, `feedbackTargetId` e `feedbackAction` antes do despacho. `generate_next_step_must_reject_feedback_without_required_target_kind` cobre a ausência do tipo de alvo. Na verificação ampliada, os testes focados passaram, Agent passou com PostgreSQL 15 (1.007, zero skips) e o build de solução/Android passou sem avisos ou erros. A validação de aprovação com modelo real e dois workers permanece pendente porque o Ollama disponível está isolado em `network=none` e sem porta publicada; não foi reconfigurado.

## Continuidade sem repetição de etapas persistidas

`BuildResumeContext` apresentava apenas a última etapa. Agora informa até 12 ações bem-sucedidas já persistidas e instrui explicitamente a não repeti-las. Quando existem ações persistidas sem sucesso confirmado, também orienta a inspecionar estado e evidências antes de repetir, pois um erro não prova que não houve efeito externo. `resume_async_must_build_resume_context_and_enqueue` verifica os dois avisos. Agent passou com PostgreSQL 15 (1.007 testes, zero skips) e o build completo da solução, incluindo Android, passou com zero avisos e erros. Isso melhora a decisão do planner; não oferece garantia exactly-once para uma falha abrupta entre o efeito externo e a gravação da evidência.

## Intenção persistente e efeitos externos incertos

Havia um intervalo entre iniciar uma ferramenta e persistir sua etapa: após crash, o histórico poderia não mostrar a chamada e uma retomada tentaria executá-la de novo. `AgentActionRunner` agora grava a intenção (`OutcomeUnknown`, operação e `ToolIdempotent`) antes do despacho de cada ferramenta assíncrona. Se a gravação falha, a ferramenta não é chamada. O resultado retornado limpa a marca antes da persistência seguinte. `AgentRunOrchestrator.ResumeAsync` recusa automaticamente ações não idempotentes ou de idempotência desconhecida cujo resultado continua incerto; leituras idempotentes recebem orientação de verificar o alvo. A migração `20261217002650_add_agent_step_outcome_unknown` foi aplicada pelo teste PostgreSQL `uncertain_action_marker_must_survive_postgres_restart_round_trip`. Regressões provam persistência antes da chamada, limpeza após resultado, recusa de despacho quando o banco falha e bloqueio da retomada ambígua. Agent passou com PostgreSQL 15 (1.011), Autonomy 70, App 54, Web 24 e Habitat 16: 1.175 testes, sem falhas/skips. Build da solução e Android passou com zero avisos/erros. Isso é uma barreira contra repetição automática, não exactly-once nem rollback de efeitos externos.

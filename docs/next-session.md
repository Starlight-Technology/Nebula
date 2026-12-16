# Continuidade em 2026-12-15

Medição em 83c0de0 com Ollama local e PostgreSQL 15. Primeiro despacho em 223,754 s e conclusão em 826,380 s. Sete FileRead e um cat recuperaram o marcador, mas a resposta incluiu texto extra. A seção Live FileRead measurement em AGENTS.md contém o cenário e os intervalos. A repetição de FileRead sobre arquivo inalterado foi corrigida com bloqueio determinístico e tres testes em `AgentActionRunnerTest`. O ensaio real foi repetido em 2026-12-15: a execução final fez 1 FileRead + 1 cat, concluiu em 150,389 s (primeiro passo 45,117 s) e recuperou o marcador, mas a resposta ainda incluiu prefixo alem do codigo. A execução intermediária concluiu em 514,264 s sem o marcador e a primeira falhou apos tres FileRead inalterados. A correspondência exata foi corrigida com um guard deterministico e validada no ensaio `NEBULA-VERBATIM-6613`: 294,032 s, primeiro passo 48,246 s, 1 FileRead + 1 cat e resposta armazenada exatamente `NEBULA-VERBATIM-6613`. O prompt principal de decisao mediu 2.050 tokens contra 5.307 do baseline, com tres decisoes principais em vez de nove.

## Objetivo e estado

Última validação no Toolbox com PostgreSQL 15 habilitado. Build incremental de Nebula.slnx incluindo Android sem erros; a compilação anterior mantinha quatro avisos CS8981 nas migrações antigas. Passaram 984 testes Agent (980 mais as quatro integrações PostgreSQL), 70 Autonomy, 47 App, 24 Web e 16 Habitat, total de 1.141. Sem PostgreSQL, Agent reporta 980 aprovados e 4 ignorados, e Autonomy reporta 63 aprovados e 5 ignorados. Os quatro testes de integração PostgreSQL do Agent passaram isoladamente com banco limpo; em paralelo no mesmo banco eles disputam as migrações.

Fortalecer a continuidade das tarefas locais após falhas. Commits locais por etapa em master a partir de 46f5ece. Consultar `git log -5 --oneline`. Não houve push, deploy nem alteração interna do submódulo Corona.

O ensaio de SIGTERM durante geração com qwen2.5-coder:3b no Ollama reproduziu um run preso em Running. Em Nebula.Cli/Program.cs, o token do host passou a cancelar o turno e removemos a conversa sintética Hello. A CLI recompilada no Toolbox registrou Cancelled com FinishedAt e o modelo liberou o processamento. ProjectDocumentationIndexerTest passou nos seis cenários. A suíte final inclui os ajustes da CLI e a validação de checkpoints em AgentActionRunner.cs e Domain/AgentActionSession.cs. O teste PlansTest.unrelated_success_and_model_revision_cannot_skip_checkpoint falhou antes da correção e passou depois. Todos os contêineres temporários foram encerrados.

Um ciclo anterior validou dois processos CLI no mesmo PostgreSQL 15, com criação concorrente do esquema, presença, interrupção de conexões e retomada de uma continuação de teste. Os dois processos encerraram e o contêiner de teste foi removido ao parar. Ver PostgresDatabaseInitializer.cs, PostgresNebulaPresenceStore.cs, AutonomyJobRunner.cs e [progresso](progress.md).

## Próxima prioridade

A deduplicação de FileRead e a correspondência exata da resposta final estao concluídas e validadas em ensaio real. O guard verbatim substitui a resposta pelo conteudo exato de um FileRead de uma linha quando o pedido exige apenas o codigo/conteudo; o caminho do FileRead tambem e inferido do comando ou do pedido quando o modelo omite `targetPath`. No ensaio `NEBULA-VERBATIM-6613` a resposta armazenada foi exatamente o marcador em 294,032 s. O prompt principal de decisao mediu 2.050 tokens contra 5.307 do baseline, com tres decisoes principais em vez de nove. O proximo foco e reduzir o loop de ferramentas do modelo 3B (ele ainda alterna para `cat`) e validar aprovacao/retomada real.

Validar a interação da deduplicação com `ResultValidator` quando o validador propõe uma ação corretiva que relê o mesmo arquivo; o bloqueio conta para o limite e não gera nova evidência. No ensaio real, o validador marcou `cat` como mismatch e impediu a conclusão do passo, o que manteve o contador de leituras; revisar essa interação.

Validar o ciclo de aprovação e retomada com um modelo local e execução real no workspace isolado. No teste de processos, o resultado da continuação foi preparado por uma conexão de controle. Revisar Nebula.Postgres.Context/PostgresAutonomyObjectiveRecovery.cs, PostgresAutonomyJobStore.cs e Nebula.Autonomy.Test/PostgresAutonomyStoreIntegrationTest.cs.

O teste FullFlowIntegrationTest.create_folder_and_verify falhou uma vez e passou nas repetições. Se ocorrer novamente, capturar o status, o motivo e os eventos com dados sensíveis removidos. Permanecem pendentes a validação de Ollama, MongoDB e SearXNG em conjunto, o teste Android em dispositivo e o aviso de páginas de 16 KB do SkiaSharp. Sem bloqueio de autorização conhecido para testes locais isolados.

## Comandos na raiz

Usar PostgreSQL descartável e definir NEBULA_TEST_POSTGRES_CONNECTION dentro do Toolbox antes da suíte para incluir as integrações. Sem a variável, o xUnit informa os casos ignorados. As migrações são aplicadas no banco de teste.

```bash
toolbox run -c dotnet-dev -- bash -c 'dotnet restore Nebula.slnx --disable-parallel -m:1 -p:JavaSdkDirectory="$HOME/.local/jdk-17" -p:AndroidSdkDirectory="$ANDROID_HOME"'
toolbox run -c dotnet-dev -- bash -c 'dotnet build Nebula.slnx --no-restore -m:1 -p:JavaSdkDirectory="$HOME/.local/jdk-17" -p:AndroidSdkDirectory="$ANDROID_HOME"'
toolbox run -c dotnet-dev -- bash -c 'set -e; for project in *.Test; do dotnet test "$project" --no-build -m:1 -v minimal; done'
toolbox run -c dotnet-dev -- bash -c 'dotnet list Nebula.slnx package --vulnerable --include-transitive --no-restore'
git diff --check
```

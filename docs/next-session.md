# Continuidade em 2026-12-15

A CLI e o agente já têm instrumentação de latência. Correlacionar Planning, Decision e First dispatch com agent_step_records. Os tempos começam em RunCoreAsync. LlamaClientTest cobre indentação, EOF prematuro e JSON inválido com HTTP simulado. Validar em seguida com Ollama real.

## Objetivo e estado

Última validação no Toolbox com PostgreSQL 15 habilitado. Build incremental de Nebula.slnx incluindo Android sem erros e com quatro avisos CS8981 nas migrações antigas. Passaram 976 testes Agent, 70 Autonomy, 47 App, 24 Web e 16 Habitat, total de 1.133 sem casos ignorados.

Fortalecer a continuidade das tarefas locais após falhas. Commits locais por etapa em master a partir de 46f5ece. Consultar `git log -5 --oneline`. Não houve push, deploy nem alteração interna do submódulo Corona.

O ensaio de SIGTERM durante geração com qwen2.5-coder:3b no Ollama reproduziu um run preso em Running. Em Nebula.Cli/Program.cs, o token do host passou a cancelar o turno e removemos a conversa sintética Hello. A CLI recompilada no Toolbox registrou Cancelled com FinishedAt e o modelo liberou o processamento. ProjectDocumentationIndexerTest passou nos seis cenários. A suíte final inclui os ajustes da CLI e a validação de checkpoints em AgentActionRunner.cs e Domain/AgentActionSession.cs. O teste PlansTest.unrelated_success_and_model_revision_cannot_skip_checkpoint falhou antes da correção e passou depois. Todos os contêineres temporários foram encerrados.

Um ciclo anterior validou dois processos CLI no mesmo PostgreSQL 15, com criação concorrente do esquema, presença, interrupção de conexões e retomada de uma continuação de teste. Os dois processos encerraram e o contêiner de teste foi removido ao parar. Ver PostgresDatabaseInitializer.cs, PostgresNebulaPresenceStore.cs, AutonomyJobRunner.cs e [progresso](progress.md).

## Próxima prioridade

Medir o tempo até a primeira ação sem encerrar a inferência prematuramente. Recriar um ambiente Podman sem rede externa com banco PostgreSQL 15 vazio, Ollama com volume de modelos somente leitura e uma cópia do build da CLI em um contêiner sem privilégios. Usar LLAMA_MODEL=qwen2.5-coder:3b e arquivo de teste em /tmp/nebula-check. Conferir agent_runs e agent_step_records. Os ensaios de 210 s e 100 s não produziram evidência de FileRead.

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

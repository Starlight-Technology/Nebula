# Continuidade em 2026-12-16

A reserva anterior à fila e a retomada de FileRead foram validadas com PostgreSQL 15 e três processos da CLI. Ver PendingReadApproval, PostgresApprovalReservationTest e TryReserveApprovalAsync. Use `/retomar-leitura <id-da-execução>` no mesmo banco e workspace, confira o alvo e confirme uma vez.

## Objetivo e estado

Reduzir o tempo até uma ação útil e preservar a evidência e o formato da resposta em aprovações. O histórico de ensaios e commits está em docs/progress.md e AGENTS.md. Usar `git log -6 --oneline`. Nenhum push ou deploy.

A leitura explícita de um código no diretório raiz do workspace teve mediana de 379,053 ms em três processos CLI. O primeiro ensaio com uma única leitura ainda dependia do planejamento do modelo e levou 188,780 s. Para tarefas gerais, o custo do prompt permanece relevante.

A última etapa preservou o pedido original de uma leitura aprovada. O ensaio de CLI com Ollama e PostgreSQL 15 confirmou AwaitingApproval sem leitura, aprovação simulada Once e execução filha Completed com resposta exata. Ver AgentRunOrchestrator.RunApprovedCommandAsync, AgentActionRunner.RunApprovedActionAsync e approved_read_returns_exact_code_only_for_matching_parent. Falhas aprovadas já encerram a tentativa antes da continuação de sucesso.

Em `bb12498`, o teste `transient_heartbeat_failure_renews_deadline_without_restarting_the_runner` cobre uma falha transitória no refresh: a tarefa segue ativa e o runner não é duplicado quando o heartbeat volta. Validação completa nesta sessão: build da solução e Android passou com quatro avisos CS8981 existentes; 1.005 Agent, 70 Autonomy, 54 App, 24 Web, 16 Habitat (1.169, zero falhas/skips) com PostgreSQL 15. O endereço funcional no Toolbox atual é `127.0.0.1:55439`; `host.containers.internal` não resolve.

Após essa validação, `ValidateToolArguments` foi alterado para rejeitar parâmetros sem binding e conferir campos obrigatórios e enum. As regressões para `experiment` sem `hypothesis` e `feedback` sem `feedbackTargetKind` passaram; Agent passou com PostgreSQL 15 (1.007, sem skips). O build incremental completo da solução Android passou com zero avisos e erros.

`AgentRunOrchestrator.BuildResumeContext` agora lista até 12 etapas persistidas como sucesso e orienta a não repeti-las. Para registros sem sucesso, exige inspeção de estado antes de retry por possível efeito colateral. `resume_async_must_build_resume_context_and_enqueue` verifica ambos os casos; Agent 1.007/1.007 e build Android da solução passaram. Isso é orientação ao planner, não garantia exactly-once em falha de processo no intervalo entre ferramenta e persistência.

O build incremental da solução com Android passou sem avisos. Passaram 1.004 Agent, 70 Autonomy, 54 App, 24 Web e 16 Habitat, total de 1.168 sem casos ignorados. A coleção PostgresTestDatabase serializa as classes Agent com migrações. Usar um banco descartável por processo. Contêineres temporários encerrados.

## Próxima prioridade

A migração 20261216154026_add_agent_run_heartbeat e AgentRunBackgroundService foram validados com duas instâncias. Atualizar workers juntos. O segundo worker preservou a execução ativa e detectou a queda após 99,7 s sem atividade. Na perda prolongada do banco, o prazo local de 60 s cancelou a geração e a reconciliação ocorreu aos 100,5 s. Ver PostgresRunRecoveryTest e missed_renewal_deadline_stops_running_tool_and_reports_failure. A falha transitória de refresh e a continuidade sem duplicar runner agora têm teste determinístico. A aprovação com modelo local e dois workers está bloqueada enquanto o Ollama disponível permanecer em container `network=none`, sem porta publicada; não reconfigurar esse serviço. Próxima prioridade: avaliar como persistir uma intenção de ação antes de executar ferramentas não idempotentes, para que a recuperação possa marcar resultados incertos e evitar repetição automática após crash. Considerar migração, política de retomada e interface para resolução humana; não afirmar garantia exactly-once.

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

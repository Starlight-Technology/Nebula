# Nebula Autonomy (Phase 16)

The autonomy layer lets Nebula work on persistent objectives without an open
Web/MAUI session. It is intentionally conservative: suggestions never authorize
execution, autonomy is disabled by default, and every state transition is
persisted in PostgreSQL.

## Components

- `Nebula.Core/Autonomy/NebulaAutonomy.cs` — domain contracts: initiatives,
  jobs, budgets/usage, schedules, notifications, watch subscriptions, supervisor
  verdicts, and store interfaces.
- `Nebula.Core/Identity/NebulaIdentity.cs` — expanded `NebulaObjective` with
  priority, dependencies, origin, risk, initiative, attempts, and version.
- `Nebula.Services/Identity/NebulaObjectiveService.cs` — objective lifecycle,
  approval of system suggestions, dependency validation, and cycle detection.
- `Nebula.Postgres.Context/PostgresAutonomyJobStore.cs` — atomic claim with
  `FOR UPDATE SKIP LOCKED`, leases, heartbeats, abandoned-job recovery.
- `Nebula.Autonomy/AutonomyWorker.cs` — scheduling loop, daily/concurrency caps,
  quiet hours, activity windows, lease recovery, watch scanning.
- `Nebula.Autonomy/AutonomyJobRunner.cs` — starts an agent run through the
  existing `IAgentRunOrchestrator`, polls it, enforces budgets, records presence,
  notifications, and the final supervisor verdict.
- `Nebula.Autonomy/AutonomySupervisor.cs` — pre-run and post-run checks.
- `Nebula.Autonomy/AutonomyWatchService.cs` — bounded file/git/HTTP watch with
  debounce, notification, and a proposed (never auto-approved) objective.
- `Nebula.Autonomy/AutonomyControlService.cs` — UI-facing operations.
- `Nebula.App.Shared/Pages/Autonomy.razor` — `/autonomy` operator screen.

The worker does not create a second execution queue. It reuses
`AgentRunBackgroundService` through `IAgentRunOrchestrator`, so there is a single
in-process run scheduler.

## Running the worker

The current standalone host is the CLI in worker mode:

```bash
dotnet run --project Nebula.Cli/Nebula.Cli.csproj -- --autonomy-worker
```

Compose profile (opt-in):

```bash
docker compose --profile autonomy up -d
```

The container runs `Nebula.Cli --autonomy-worker`, waits for PostgreSQL, and
shares the host `${HOME}/nebula-tmp:/tmp` volume with `nebula-web`.

Key settings:

| Key | Default | Meaning |
| --- | --- | --- |
| `Nebula:Autonomy:Enabled` | `true` (worker process) | Worker process starts; persisted settings still gate work. |
| `Nebula:UserId` | `default` | Owner of settings, objectives, and jobs. |
| `Nebula:WorkspaceRoot` | empty | Default workspace for objectives. |
| `Nebula:AutonomyProfile` | `Standard` | Budget/initiative defaults. |
| `Nebula:Autonomy:PollIntervalSeconds` | `15` | Idle worker poll. |
| `Nebula:Autonomy:LeaseDurationSeconds` | `120` | Job lease before recovery. |
| `Nebula:Autonomy:MaxStepsPerRun` | `30` | Agent step cap. |
| `Nebula:Autonomy:HeartbeatIntervalSeconds` | `20` | Upper bound on polling and queue admission time, capped at half the lease. |
| `Nebula:Autonomy:RunPollIntervalSeconds` | `3` | Active run polling interval, bounded by the heartbeat interval. |
| `Nebula:Autonomy:WorkerId` | generated per instance | Lease owner identity. Use a distinct value per simultaneous worker when overriding it (128 characters maximum). |

Persisted settings (edited in `/autonomy`) are authoritative for enabled/paused,
initiative level, daily limits, concurrency, cooldowns, attempts, quiet hours,
activity windows, watch mode, and budgets. Autonomy starts disabled/paused by
default.

## Lifecycle

1. The operator creates a user-delegated objective (ready) or approves a system
   suggestion (proposed → ready).
2. The worker recovers expired leases, applies schedule windows and limits,
   scans watch subscriptions, and selects runnable objectives by effective
   priority. Priority grows by two points per waiting hour (capped at 120) so a
   continuously refreshed backlog cannot starve older objectives.
3. A job is enqueued with a deduplication key based on objective id/version.
4. The worker claims the job atomically, evaluates the pre-run supervisor
   (approval, initiative, risk, attempts, resources), and starts an agent run.
5. While the run executes, the worker heartbeats the lease and accumulates
   steps, tool calls, elapsed time, tokens, and network bytes reported by the
   LLM client.
6. The post-run supervisor decides: approve, pause for approval, retry, or fail.
   The decision is recorded in the job, objective, and notifications.
7. The operator can cancel a leased job from `/autonomy`; the worker cancels the
   running agent run and leaves the job in `Cancelled` state. Queued runs that
   have not started are marked `Cancelled` and are skipped when dequeued.
8. Approval continuations are linked by `ParentRunId`; the worker follows the
   newest continuation automatically, resumes waiting jobs, and pauses again when
   the continuation requests another approval.

## Budgets and accounting

- Duration, steps, and tool calls are measured from the persisted run.
- Prompt/completion tokens are read from Ollama's final stream chunk
  (`prompt_eval_count`/`eval_count`) through `LlamaUsageTracking`.
- Network bytes count Ollama streams and HTTP request/response payloads made by
  research and watch clients through `NetworkUsageTracking`; the sandbox sidecar
  HTTP call remains outside the budget.
- CPU/memory checks use the telemetry source when available and are advisory.

Limitations are explicit: a token/network budget can stop an ongoing run, but
sandbox sidecar traffic is not included yet. CPU/RAM values are snapshots, not
per-job enforcement.

## Safety

- `Block` decisions remain terminal; autonomy never overrides deterministic or
  operation policy.
- System suggestions stay proposed until an operator approves them.
- Initiative level must be at least the objective's level.
- High/critical risk objectives require low-risk-local initiative, which is the
  most permissive level.
- Migrations still require a manual one-time approval.
- Watch targets are explicit; HTTP watch rejects loopback/private addresses.
- Content read by watch is treated as data, never as instructions.

## Known gaps

- Approval continuations are followed automatically through `ParentRunId`, but a
  continuation that asks for another approval still waits for the operator.
- Subtasks do not run in parallel; concurrency limits are enforced across jobs.
- Multi-worker claims and lease fencing are covered by PostgreSQL integration
  tests; stress with many simultaneous workers remains a manual exercise.
- A dedicated `Nebula.Autonomy.Host` executable is not present; the CLI is the
  worker host and the Compose service packages it.

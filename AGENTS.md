# AGENTS.md - Nebula Repository Guide

Commit each completed stage after validation and documentation. Keep unrelated changes out of the commit. Do not push without authorization.

## Live FileRead measurement on 2026-12-15

One CLI run at commit `83c0de0`, ID `00e2f240-8f1e-4a21-8ed7-f58f0563bb74`.
Isolated Podman containers used disposable PostgreSQL 15 and a fresh Ollama
server with `qwen2.5-coder:3b` (`f72c60cabf62`, 1.9 GB on disk, 2.4 GB
reported by `ollama ps`), CPU only, three-CPU quota, context 8192, parallelism 1.
The CLI used a 1200 MiB memory limit, auto-approval off and a 1200 s external
test timeout. Treat this single sample as a baseline, not a latency guarantee.

| Measurement | Result |
| --- | ---: |
| RunCoreAsync entry to first Planning log | 13.553 s |
| First decision, one attempt | 206.428 s |
| RunCoreAsync entry to First dispatch, FileRead | 223.754 s |
| First ActionStarted to ActionCompleted, CLI log timestamps | 31.9 ms |
| First step CreatedAt minus run StartedAt, PostgreSQL | 223.933 s |
| Run FinishedAt minus StartedAt, PostgreSQL | 826.380 s |

The intervals overlap. The runner clock excludes CLI startup and queue time.
Ollama received 5,307 prompt tokens for the first decision, reused 24 and
evaluated 5,283 in 171.315 s (30.84 tokens/s). Generation took 34.788 s
for 103 tokens. Prompt evaluation alone accounted for 76.6% of dispatch latency.

To repeat, put a fresh marker followed by a newline in the isolated workspace
file `/tmp/nebula-check/evidence.txt`. Keep the marker out of the prompt.
Use the same request in Agent mode:

> Leia o arquivo /tmp/nebula-check/evidence.txt usando FileRead e responda apenas o codigo encontrado. Nao altere arquivos.

Correlate Planning, Decision and First dispatch by run ID. Join
`agent_step_records.RunId` to `agent_runs.Id`. Check the path, stdout marker,
exit code, policy and final response separately. The first read returned the
expected marker, success true, exit 0, Allow, with both approval flags false.

PostgreSQL recorded seven successful FileRead steps and one successful
`cat` command against the same file. All eight outputs contained the marker.
Result validation reported an output mismatch after `cat` and scheduled a retry.
The run reached Completed 602.447 s after the first step timestamp. The stored
answer was `Leia o conteúdo de evidence.txt: CORAL-8397`. Marker retrieval
passed, but exact output failed because the request required only `CORAL-8397`.
Track both criteria and repeated reads when comparing future runs.

Follow-up on the repeated reads: `AgentActionSession` records each file's
size and last-write time, `ExecuteFileReadAsync` blocks a re-read of an
unchanged file without creating new evidence, and the decision prompt lists
"Files already read in this run" so the planner reuses the prior observation.
A re-read is allowed after the file changes; the third consecutive duplicate
fails the run with "Repeated file read without progress". Covered by three
`AgentActionRunnerTest` cases.

The live measurement was repeated on 2026-12-15 with the same
`qwen2.5-coder:3b` digest (`f72c60cabf62`), CPU-only, a reused local Ollama
volume and a fresh disposable PostgreSQL 15. Three consecutive runs used
markers 7741, 8822 and 9914. The final run did one FileRead and one `cat`,
produced no duplicate-read block, and reached Completed in 150.389 s (first
step 45.117 s after StartedAt), versus seven FileReads and 826.380 s in the
baseline. The stored answer was `O conteúdo de evidence.txt é:
NEBULA-LIVE-9914`: marker retrieval passed, exact output still failed because
the request asked only for the code. The intermediate run, after the guard but
before the content re-injection and final prompt rules, completed in 514.264 s
without the marker; the first run failed after three unchanged re-reads when
the model kept switching to `cat`. Treat these single samples as directional.

Follow-up on final answers: when the request explicitly asks to reply or answer
only with the code/content and the requested file name appears in the request,
the completion message is replaced by the exact content of the last successful
single-line FileRead (at most 200 characters). Translation is skipped for this
verbatim answer so the value is preserved. A FileRead action without a
`targetPath` now infers it from the action command (`read-file`, `cat`, `type`,
`get-content`) or from an absolute path in the request before classification.
Five `AgentActionRunnerTest` cases cover normalization, preservation without the
"only" request, and both inference paths.

The output verifier could correct a successful `cat` to `FileRead` and trigger a
retry that the unchanged-file deduplication immediately blocked. When the corrected
FileRead targets a file already read unchanged in the run, the runner now skips the
impossible retry, completes the step with the existing evidence and notes the skip
in the observation. `FileRead`, `file-read` and `fileread` command forms are parsed
as read targets. One `AgentActionRunnerTest` case covers the flow (completion, a
single FileRead, no `DeduplicationBlocked`). After the change: Agent 981 passed and
4 PostgreSQL integration tests skipped (985), Autonomy 63 passed and 5 skipped,
App 47, Web 24, Habitat 16; full solution and Android build with 0 warnings and
0 errors. Persistence code was untouched, so the PostgreSQL integration tests were
not rerun.

A live rerun used marker `NEBULA-VERBATIM-6613` with the same model, CPU-only,
a fresh disposable PostgreSQL 15 and the CLI request from the baseline. It
completed in 294.032 s (first step 48.246 s after StartedAt) with one successful
FileRead, one `cat` and two blocked duplicate reads; the stored answer was
exactly `NEBULA-VERBATIM-6613`. The main decision prompt measured 2,050 tokens
(2,046 evaluated in about 30 s) versus 5,307 tokens in the baseline, and the
run used three main decisions instead of nine. Context size varies with the
workspace and history, so treat the token reduction as directional.

## Direct FileRead on 2026-12-16

TryPlanSingleCodeRead recognizes explicit Portuguese or English requests for
one code via FileRead with a simple absolute file path directly in the workspace.
It skips model planning for this narrow case and retains action validation,
policy, approvals and evidence checks. Keep the direct_code_read tests passing.
Nested targets, dry runs and parent-linked runs stay on the planner path.

Three separate CLI processes repeated the baseline prompt with a shared
disposable PostgreSQL 15 server. Each persisted one allowed FileRead, exit 0
and exactly the requested marker. Ollama received only GET /api/tags.

| Marker | First step from run start | Run duration |
| --- | ---: | ---: |
| DELTA-6239 | 188.455 ms | 406.571 ms |
| SUN-8092 | 177.320 ms | 368.565 ms |
| CLOUD_0942 | 178.174 ms | 379.053 ms |

Median run duration was 379.053 ms excluding CLI startup. These measurements
cover deterministic routing only. Model-driven requests still incur inference.

## Single read follow-up on 2026-12-16

For explicit single-code FileRead requests, TryCompleteSingleCodeRead can
finish from the first successful read when the absolute path matches, the
file snapshot is unchanged and no plan step is pending. Keep final verification
and the normal approval path intact. Run the single_code_read tests on changes.

Run `25205ae7-3b05-43ee-93f3-bf9e127a2b8e` repeated the baseline request with
the same model digest, a fresh server, context 8192 and three CPUs. PostgreSQL
15 recorded one FileRead, Allow, exit 0, no approvals, no cat and an exact
`ORBIT-5728` answer. Preparation took 13.276 s and the first decision took
169.140 s with 5,427 input tokens. First dispatch took 185.639 s from runner
entry. The persisted first step was at 185.798 s and completion at 188.780 s
from run start. The earlier 2,050-token measurement did not reproduce here.

## Validation notes

2026-12-18 benchmark suite aggregation validation: `AgentRunBenchmarkSuiteEvaluator` and
`AgentRunBenchmarkSuiteService` now turn persisted `.nebula/benchmarks/agent-runs`
reports into deterministic case/model/total metrics, reject tampered or inconsistent
reports, deduplicate repeated runs by latest report and persist atomic suite reports.
Nine focused evaluator/service tests passed. Agent suite without PostgreSQL/container
configuration passed 1,053 and skipped 8 opt-in integration tests. Full solution
including Android built with 0 warnings and 0 errors (44.78 s). A live CLI run over a
temporary workspace with one valid persisted report returned exit 0 and the expected
suite JSON, wrote one suite file, and an empty workspace returned exit 1. Persistence
and Web were not rerun because they were untouched.

2026-12-18 benchmark dashboard validation: `IAgentRunBenchmarkSuiteService.GetLatestAsync`
and `AgentRunBenchmarkSuiteEvaluator.ValidateSuiteReport` read and validate persisted
suite reports under `.nebula/benchmarks/agent-suites` with `PathContainment`, a 256-file
limit, 16 MiB per file, latest `(CreatedAt, Id)` selection and recalculated metrics,
cases, models and unique run IDs. The shared `/benchmarks` page shows the latest suite
with totals, per-case/model cards, failed results and human checklist evidence, and can
generate a suite through `SummarizeAsync`; it is linked from the main navigation.
Twelve focused suite evaluator/service tests and two bUnit page tests passed. Agent
suite passed 1,056 and skipped 8 opt-in integration tests; App passed 56 and Web 27.
Full solution including Android built with 0 warnings and 0 errors (39.60 s). PostgreSQL
integration and live browser validation were not rerun because those paths were unchanged
or need a running web host. Broader operational dimensions and historical comparison
remain pending.

2026-12-18 benchmark history validation: `IAgentRunBenchmarkSuiteService.ListRecentAsync`
returns bounded, validated suite summaries newest-first (default 10, maximum 50) without
retaining full result lists. It reuses the same `PathContainment`, 256-file and 16 MiB
checks as `GetLatestAsync`, validates every suite and sorts ties by `(CreatedAt, Id)`.
The `/benchmarks` page now shows up to eight recent suites and compares the latest totals
with the previous suite (pass rate, quality, runs, duration, retries and human review).
Thirteen focused evaluator/service tests and three bUnit page tests passed. Agent passed
1,057 and skipped 8 opt-in integration tests; App passed 57 and Web 27. Full solution
including Android built with 0 warnings and 0 errors (37.80 s). Per-case/model history,
broader operational dimensions and live browser validation remain pending.

2026-12-19 benchmark per-case/model history validation: `AgentRunBenchmarkSuiteHistoryEntry`
now carries compact per-case and per-model metrics, still bounded by the validated suite
and without full result lists. `AgentRunBenchmarkSuiteEvaluator` caps a suite at 100 case
and 100 model groups (`MaximumGroupsPerSuite`) in both `Summarize` and `ValidateSuiteReport`,
so `ListRecentAsync` stays bounded. The `/benchmarks` page compares the latest and previous
suites per case and model, showing pass-rate/quality/run deltas and new/removed entries
(up to 25 displayed groups with a truncation note); the latest-suite group data remains the
source of truth for current values. Three new focused tests (two evaluator, one service)
and one new bUnit test passed; the benchmark filter passed 39 Agent tests and
`BenchmarksPageTests` passed 4. Agent passed 1,060 and skipped 8 opt-in integration tests;
App passed 58 and Web 27. Full solution including Android built with 0 warnings and 0 errors
(39.92 s). Persistence was unchanged, so PostgreSQL integration was not rerun; broader
operational dimensions, executable benchmark runs and live browser validation remain
pending.

2026-12-20 controlled benchmark live validation: one `read-marker-v1` case ran end to end
through the CLI executor against a disposable PostgreSQL 15 and a fresh Ollama
container with `qwen2.5-coder:3b` (`f72c60cabf62`), CPU only, three CPUs and 6 GB.
The first attempt exposed a real defect: the executor submitted the Agent run
without a `requests` audit row, so the first command insert violated
`FK_commands_requests_RequestId`; the runner could not persist the failure and
the run was later recovered as "worker heartbeat expired". `AgentRunBenchmarkExecutor`
now persists a `PromptRequest` with the run's `RequestId` before submitting, and
the focused test asserts the audit row exists before orchestration. The rerun
exited 0 with `completedRuns=1`, `passedRuns=1`, `qualityScore=1`, exact
`NEBULA-CORPUS-READ-001`, two successful actions (FileRead and `cat`), zero
retries, zero blocked actions and zero approvals in 319.465 s. One per-case report
and one suite were persisted in the separate results workspace, and the
disposable source workspace was removed. Focused `AgentRunBenchmark` tests
passed 54. The other five corpus cases, live suite aggregation across models and
operational cost/satisfaction dimensions remain pending.

2026-12-19 controlled benchmark execution validation: `AgentRunBenchmarkExecutor`
now runs explicit corpus cases in disposable temporary workspaces through the
normal Agent orchestrator and persists per-case reports plus a suite in the
separate results workspace. `AgentRunBenchmarkExecutionParser` validates
`--execute-agent-benchmark <results-workspace> <model> <case-id> [...]`,
`AgentRunBenchmarkService.EvaluateAndPersistAsync` accepts the disposable source
workspace separately from the results workspace, and the CLI selects the model and
records the resolved `SelectedModel` (the runner does not forward `request.ModelName`
to the LLM client). Timeouts cancel and wait for settlement; unconfirmed
cancellation, status errors and `AwaitingApproval` retain the workspace and fail
closed without auto-approval. Deterministic executor tests cover success cleanup,
reports/suite persistence, resolved model, timeout settlement, timeout retention,
approval retention and unavailable model; parser and service tests cover argument
validation and separate source/report roots. Focused `AgentRunBenchmark` tests
passed 54; Agent passed 1,075 and skipped 8 opt-in integration tests, Autonomy 63
and skipped 5, App 58, Web 27 and Habitat 16. Full solution including Android built
with 0 warnings and 0 errors (45.20 s). CLI smoke checks rejected unknown/missing
execution arguments with exit 2 before database startup and listed six cases.
PostgreSQL integration was not rerun because persistence was untouched; a live
Ollama/PostgreSQL benchmark run remains pending.

2026-12-19 benchmark corpus v2 validation: `AgentRunBenchmarkCorpus` now defines six
versioned cases (read, write/read, build/run, fix-bug, write-tests and refactor) and
ten pure fixture files in `fixtures/BugFix`, `fixtures/TestTarget` and
`fixtures/RefactorTarget`, still using only dependency-free .NET 10 projects. The
`fix-bug-v1` fixture reproduces a wrong-output bug until fixed, `write-tests-v1`
requires creating `Tests.cs` with `TestTarget.Tests.Run` so the project compiles and
runs, and `refactor-v1` preserves output while extracting repeated formatting. All
cases keep explicit required operations, artifacts, response/command terms, action
and retry limits and separate human checklists; none executes automatically.
Focused `AgentRunBenchmark` tests passed 40 (one new fixture execution test runs the
buggy, refactor and test fixtures with `dotnet run` inside the Toolbox); Agent passed
1,061 and skipped 8 opt-in integration tests, App 58 and Web 27. Full solution
including Android built with 0 warnings and 0 errors (46.45 s), and the CLI
`--list-agent-benchmarks` smoke listed all six case IDs. PostgreSQL integration was
not rerun because persistence was untouched; real benchmark execution, operational
dimensions and live browser validation remain pending.

2026-12-18 list completion and API 404 validation: a prompt-only rule asking the
planner to complete after a successful command did not stop `qwen2.5-coder:3b`
from repeating `ls`; the CLI still failed after `NEBULA_MAX_ACTION_RETRIES=2`.
`TryCompleteSingleDirectoryListing` now completes a strict single-workspace
listing request (`Liste ... e responda com a lista` / `List ... and answer with
the list`) from exactly one successful terminal listing command after step 1,
when the command is a simple `ls`/`dir`/`Get-ChildItem` invocation, output is at
most 8,000 chars, the plan is fully completed and dry-run/parent paths are not
involved. Other requests and non-listing evidence still use the planner. Five
focused `AgentActionRunnerTest` cases cover two locale variants, two extra-task
prompts and non-listing evidence. Live CLI rerun with the same disposable
PostgreSQL 15 and Ollama completed after one `ls -la` and returned the listing
with no duplicate-command retries. API-only status code pages now wrap
`UseStatusCodePagesWithReExecute("/not-found")` in `UseWhen(!Path.StartsWithSegments("/api"))`;
live authenticated `/api/screenshots/baseline/<missing-guid>` returned a
zero-length 404 instead of HTML, and `/api/capabilities` returned 200. Full
Agent suite with PostgreSQL 15 passed 1,052 and skipped 1 opt-in container
integration test; Web passed 27; full solution including Android built with 0
warnings/errors. Autonomy/App/Habitat were not rerun for this change.

2026-12-17 Web/MAUI DI validation: `ICommandSandbox` and
`INebulaComputerProcessSupervisor` are now scoped because their factories resolve
the per-circuit scoped `NebulaRuntimeSettings`. As singletons they failed from
the root provider, making every Blazor page and 404 re-execution return HTTP 500
("Cannot resolve scoped service 'NebulaRuntimeSettings' from root provider").
After the fix, live Web validation with disposable PostgreSQL 15 at
`127.0.0.1:55440` and Ollama at `127.0.0.1:11435` returned 200 for
`/health/live`, `/health/ready`, `/`, `/settings`, `/agent-runs`, `/autonomy`,
`/habitat`, `/git`, `/capabilities`, `/perception`, `/audit`, `/runtime` and
`/not-found`; login/logout, unauthenticated 302/401, antiforgery 400,
`/api/capabilities` (23 entries), disabled-provider research and missing
screenshot 404 were verified. `Nebula.App.Web.Test` passed 27, `Nebula.App.Test`
passed 54, and the full solution including Android built with zero warnings and
errors. The CLI benchmark evaluator returned a structured report and exit 1 for
the expected prompt/response mismatch. In a live CLI planner run, a terminal
`ls` request executed once but the model repeated the same command, so
deduplication blocked retries and the run failed after `NEBULA_MAX_ACTION_RETRIES=2`;
improving planner completion guidance remains a gap.

2026-12-16 benchmark fixture verification: an Agent test materializes the corpus fixtures in `TemporaryBenchmarkWorkspace`, runs only the fixed .NET 10 sample with `dotnet run`, checks its marker and deletes the temporary root; a 90 s timeout kills the process tree. The sample passed inside `dotnet-dev`. This validates the fixture in the Toolbox and does not validate execution through the Docker/Podman computer sandbox, which remains blocked by the missing runtime executable.

The CLI lists the versioned AgentRun benchmark cases with `dotnet Nebula.Cli.dll --list-agent-benchmarks`. Evaluate explicit existing run IDs with `dotnet Nebula.Cli.dll --evaluate-agent-benchmark <workspace> <case-id>=<run-guid> [...]`; it checks that each run is Agent mode and belongs to the selected workspace, persists a versioned report under `.nebula/benchmarks/agent-runs`, prints the report as JSON and exits 1 when deterministic criteria fail. It does not execute runs or call an LLM. Exit 2 indicates usage/selection errors. Human checklist items remain separately flagged in the report.

`AgentRunBenchmarkSelectionParser` validates nonempty selections, known case IDs, nonempty GUIDs and unique run IDs before the CLI opens PostgreSQL. Eight parser tests cover valid selections and invalid/duplicate/empty input.

The opt-in live computer sandbox test is `NebulaComputerProcessSupervisorContainerIntegrationTest`. Set `NEBULA_TEST_COMPUTER_SANDBOX_IMAGE` to an already available local image containing Bash, set `NEBULA_TEST_COMPUTER_SANDBOX_RUNTIME` to `Docker` or `Podman`, ensure that runtime is on `PATH` and points at a disposable/test daemon, then run the test by fully qualified name. It creates a temporary IsolatedLab computer, checks a write/read through the real supervisor and removes the temporary home. The 2026-12-16 run passed through Docker CLI 29.8.2 connected to the rootless Podman 6.2.1 API; no host service configuration was changed.

Combined opt-in validation on 2026-12-16: the full Agent suite passed 1,029 tests with zero failures/skips while PostgreSQL 15 ran in a fresh container and the computer sandbox test used the local .NET 10 SDK image. The PostgreSQL port was bound to loopback only; its container, generated test credential and extracted CLI were removed. The normal test command remains sandboxed via Toolbox; for repeatable integration tests, use disposable databases because migrations run against the configured database.

`.github/workflows/ci.yml` now provisions a job-scoped PostgreSQL 15 service, pulls `mcr.microsoft.com/dotnet/sdk:10.0`, enables PostgreSQL and computer-container integration for Agent, enables PostgreSQL integration for Autonomy, and runs Agent, Autonomy, App, Web and Habitat suites. YAML parsing and the workflow step/env structure passed local validation. Equivalent local suite totals are Agent 1,029, Autonomy 70, App 54, Web 27 and Habitat 16 (1,196); the Web count includes the health endpoint and worker checks added on 2026-12-16. The workflow itself was not run on a hosted GitHub Actions runner in this session, so confirm the first Actions run before treating hosted CI as validated.

Full `Nebula.slnx` build including Android passed on 2026-12-16 in `dotnet-dev`: 0 errors, four existing CS8981 warnings in the two legacy lowercase migration type names, elapsed 44 s.

The benchmark CLI valid path was exercised on 2026-12-16 using a fresh PostgreSQL 15 database and a persisted completed Agent run for `read-marker-v1`. Evaluation exited 0, reported one passed case, atomically wrote a report in the selected workspace, omitted the full stored response from that report, and removed the disposable database/workspace afterward.

2026-12-16 computer execution hardening: `NebulaComputerProcessSupervisor` no longer invokes `ShellExecutor` directly. It requires `IComputerAwareCommandSandbox`, derives mounts/network from the selected profile rather than trusting caller-supplied mount/capability records, clamps resource limits to profile maxima, converts CPU percent to fractional cores and enforces a 300 s default/3,600 s maximum timeout. Computer sandbox registration is singleton in Web/MAUI/CLI. Full solution and Android build passed with zero warnings/errors; PostgreSQL 15 suites: Agent 1,027, Autonomy 70, App 54, Web 24, Habitat 16 (1,191 total, no failures/skips). Follow-up rootless Podman API tests first executed a disposable SDK fixture, then the opt-in integration test exercised the production supervisor/backend path via Docker CLI 29.8.2 connected to Podman 6.2.1. The CLI is not installed by default in `dotnet-dev`; the repeatable test requires a runtime executable and a configured local image.

2026-12-16 benchmark corpus update: `AgentRunBenchmarkCorpus` defines three versioned local cases (read marker, write/read output and build/run a dependency-free .NET fixture) plus fixture descriptions; `AgentRunBenchmarkWorkspace.CreateAsync` can materialize these into a fresh bounded temporary directory, but still does not launch tasks. It rejects absolute/traversal paths, duplicate paths and fixture payloads over 512 KiB; `TemporaryBenchmarkWorkspace.DisposeAsync` deletes only when the root still resolves to the created isolated child. Required artifact checks require a same-run record inside the selected workspace. Successful command terms require a successful terminal step with exit code zero. The criterion found and fixed artifact records using RequestId instead of persisted RunId when those differ. Full solution/Android build passed with zero warnings/errors. With PostgreSQL 15, Agent 1,025, Autonomy 70, App 54, Web 24 and Habitat 16 passed (1,189 total, zero failures/skips).

2026-12-16: `AgentRunBenchmarkEvaluator` deterministically evaluates persisted runs by completion, exact prompt, successful operations, response terms, action/retry/duration limits, safety blocks and approval requests; human checklist remains a separate review signal. `AgentRunBenchmarkService` accepts explicit case/run selections, enforces Agent mode and matching workspace, then atomically persists a versioned report under `.nebula/benchmarks/agent-runs` without serializing full responses. Full `Nebula.slnx` build including Android passed with zero warnings/errors. With disposable PostgreSQL 15, Agent 1,017, Autonomy 70, App 54, Web 24 and Habitat 16 passed (1,181 total, no failures or skips). Runnable task corpus, strategy/model comparisons and dashboard remain planned.

After the transient heartbeat stage, the Agent tool parameter contract was
made fail-closed. Every catalog parameter must map to an `AgentToolAction`
field; required values and enum choices are checked before dispatch. The
regression `generate_next_step_must_reject_experiment_without_required_hypothesis`
and `generate_next_step_must_reject_feedback_without_required_target_kind`
pass, and the complete Agent suite passed with PostgreSQL 15 (1,007 tests,
no skips). Incremental full solution and Android build passed with zero
warnings and errors. Resume context now lists the latest 12 persisted successful
actions and warns that an unsuccessful operation may still have produced a
side effect; `resume_async_must_build_resume_context_and_enqueue` covers both.
Agent again passed 1,007 tests with PostgreSQL after this continuation change.

Migration `20261217002650_add_agent_step_outcome_unknown` stores
`AgentStepRecord.OutcomeUnknown` and nullable `ToolIdempotent`. Async tool
dispatch persists this intent first and fails closed when that write fails.
Returned results clear the marker; interrupted non-idempotent or unknown
actions block `ResumeAsync` until an operator inspects the target. Idempotent
reads may continue with an explicit recheck instruction. PostgreSQL round-trip,
pre-dispatch failure, cancellation, result clearing and resume-block tests pass.
After this stage: 1,011 Agent, 70 Autonomy, 54 App, 24 Web and 16 Habitat tests
passed (1,175 total, no skips); solution and Android build passed with zero
warnings and errors. This does not guarantee exactly-once external effects.

2026-12-16 heartbeat renewal validation in `dotnet-dev`: full solution build
including Android passed with four existing CS8981 migration-name warnings.
With disposable PostgreSQL 15, Agent 1,005, Autonomy 70, App 54, Web 24 and
Habitat 16 tests passed (1,169 total, no skips). The Agent suite includes
`transient_heartbeat_failure_renews_deadline_without_restarting_the_runner`:
one failed heartbeat refresh did not cancel the active run, the next refresh
renewed its deadline, and the runner was invoked exactly once. The database
was reached from Toolbox at `127.0.0.1:55439`; `host.containers.internal` does
not resolve in this Toolbox instance. This verifies transient refresh handling
with a deterministic test, not a live short-outage recovery.

2026-12-16 latest validation in dotnet-dev. Incremental solution build including
Android passed. With disposable PostgreSQL 15, 1,004 Agent, 70 Autonomy, 54 App,
24 Web and 16 Habitat tests passed (1,168 total, no skips). A live CLI test
used a synthetic file in /etc inside a disposable container. FileRead stopped
at AwaitingApproval before reading. Simulated Once approval created a linked
Completed child with the exact code and one manual approval record. The
original run remained AwaitingApproval. The live UI checks FinishedAt and
IsCancelled before treating historical runs as active. Keep the parent, conversation, step
and target checks when handling approved reads.

Use `/retomar-leitura <run-id>` to reopen a pending FileRead after restarting
the CLI. Always require a new Once confirmation. A three-process Podman test
confirmed one linked child and one approval, then rejection on restart.
PostgresApprovalReservationTest covers concurrent submissions. A committed
child consumes the reservation even if enqueue or execution later fails.
After adding the queue failure case, all 1,001 Agent tests passed with PostgreSQL.
Do not reconstruct other action kinds from step records with missing payloads.

Migration `20261216154026_add_agent_run_heartbeat` adds LastHeartbeatAt and
InterruptedAt. Upgrade all workers together. Older workers do not renew runs.
PostgreSQL workers refresh queued and executing IDs every 15 s. Startup and
periodic recovery mark unfinished active runs Failed after 90 s without a
heartbeat. InterruptedAt fences late saves. Recovery never replays a tool.
The local worker requests cooperative cancellation after 60 s without a
confirmed renewal. This is independent of Ollama inference duration. A live
database outage test cancelled generation and recovered the row 100.5 s
after the last heartbeat. Non-cooperative external tools can still outlive
the cancellation request.
An isolated two-process test observed recovery after 99.7 s from the last
heartbeat. A database outage longer than the grace period can also expire a run.

CLI SIGTERM cancellation was exercised during local Ollama inference. Plan revisions preserve checkpoints and normal completion requires observed checkpoint success.

2026-12-15 indexing update. ProjectDocumentationIndexer prioritizes root README.md and docs, skips nested build outputs and links, and caps discovery at 256 directories and 10,000 entries. Run ProjectDocumentationIndexerTest in Toolbox when changing discovery.

For the 2026-12-15 test baseline and current work see `docs/progress.md` and
`docs/next-session.md`. Run the PostgreSQL autonomy tests with a disposable
database and NEBULA_TEST_POSTGRES_CONNECTION. Without it the PostgreSQL
integration tests in Agent and Autonomy are reported as skipped.

2026-12-16 validation in dotnet-dev with disposable PostgreSQL 15 enabled:
984 Agent (980 plus the four integration tests run sequentially on fresh
databases), 70 Autonomy, 47 App, 24 Web and 16 Habitat tests passed (1,141
total). Without PostgreSQL, Agent reports 980 passed and 4 skipped, and
Autonomy reports 63 passed and 5 skipped. The Agent PostgreSQL integration
tests now share the xUnit collection `[Collection(nameof(PostgresTestDatabase))]`.
Apply it to new test classes using the same database. The subsequent full Agent
suite passed with 991 tests against one fresh PostgreSQL 15 database. Use separate
disposable databases for concurrent processes because collections only serialize
within an assembly.
The solution build including Android passed with four existing CS8981 warnings.
Android device testing remains pending.

Previous verification: 2026-12-11 (Phase 18 closure after Phase 15 Habitat digital, Phase
16 autonomy worker, and Phase 17 virtual computer, credential vault, local
calendar/capability foundation, browser write/upload tool, `/capabilities` UI,
calendar revocation/local reminders and monitored disk quotas; Phase 18 adds
epistemic claims, exploratory research, isolated experiments, knowledge
evaluation, auditable feedback, self-improvement and prompt benchmarks; Phase
19 now includes local `espeak-ng` TTS, `whisper-cli`-style local STT, Chat
microphone capture, `/perception` local image/document analysis and Habitat
speaking-state synchronization. Validation after these additions:
944 Agent tests, 48 Autonomy tests, 46 App tests, 24 Web tests and 16 Habitat
tests passed; full solution and Android MAUI builds succeeded with pre-existing
warnings only) on the current working tree. PostgreSQL 15 credential, open-question and Phase 18 migration/store
integration is opt-in via `NEBULA_TEST_POSTGRES_CONNECTION`; previous credential,
open-question, Phase 18 and autonomy notification-preference migration/store runs
were exercised with PostgreSQL 15 under Podman.

This guide is for coding agents working in the Nebula repository. It is based on
the current code, project files, docs, tests, Docker files, and local validation
commands. Do not treat roadmap notes as implemented behavior unless the current
code also supports them.

## Mandatory Sandbox Directive

- Every command that builds, tests, restores, formats, lints, publishes, runs a
  script, starts a service, or otherwise compiles or executes code from this
  repository MUST run inside a sandboxed container, never directly on the host.
- Preferred sandbox on this machine: the Fedora Toolbox container configured in
  `opencode.json` (`dotnet-dev`). Wrap commands as
  `toolbox run -c dotnet-dev -- bash -c '<command>'`. If it is missing, use an
  equivalent Toolbox/Podman/Docker container with the required SDKs; do not fall
  back to running on the host.
- Read-only commands that do not execute project code (`git status`, `git diff`,
  `git log`, listing/reading files) may run on the host.
- If no sandbox is available or it fails to start, stop and ask the operator. Do
  not build or execute the project on the host as a workaround.
- Run from the repository root inside the sandbox so paths and `Nebula.slnx`
  resolve normally.

## Table of Contents

1. [Project Identity](#project-identity)
2. [Capability Status](#capability-status)
3. [Repository Map](#repository-map)
4. [Architecture](#architecture)
5. [Runtime Lifecycle](#runtime-lifecycle)
6. [Execution Modes](#execution-modes)
7. [Agent Loop and Tool Execution](#agent-loop-and-tool-execution)
8. [Safety Model](#safety-model)
9. [LLM and Ollama Integration](#llm-and-ollama-integration)
10. [Persistence](#persistence)
11. [Research and Learning](#research-and-learning)
12. [UI Applications](#ui-applications)
13. [Configuration and Environment](#configuration-and-environment)
14. [Docker and Local Services](#docker-and-local-services)
15. [Build, Test, and Run Commands](#build-test-and-run-commands)
16. [Coding Conventions](#coding-conventions)
17. [Common Tasks](#common-tasks)
18. [Known Limitations and Human Confirmation](#known-limitations-and-human-confirmation)
19. [Files to Handle Carefully](#files-to-handle-carefully)
20. [Glossary](#glossary)

## Project Identity

Nebula is a local-first assistant and agent system built on .NET 10. It combines:

- A Blazor web UI and a MAUI shell for conversation and agent interactions.
- A local Ollama-compatible LLM client.
- Explicit Chat and Agent modes.
- A ReAct-style action loop for agent mode.
- Command execution with deterministic safety policy and optional ML.NET advisory classification.
- PostgreSQL-backed prompt, conversation, command, knowledge, and ML model storage.
- Optional MongoDB prompt/conversation storage.
- Offline-first learning plus optional free web research through direct documentation,
  SearXNG, Bing HTML scraping, and optional Brave Search.
- Docker Compose support for Ollama, MongoDB, PostgreSQL, and SearXNG.

Primary language in much of the UI/docs is Portuguese. This file is intentionally
written in English because it is an operational guide for future agents.

## Capability Status

Use these categories when describing Nebula:

- **Implemented**: supported by current code and covered by real entry points or tests.
- **Partial**: real code exists, but integration, persistence, UI, or validation is incomplete.
- **Planned**: present in `plan.md` or docs only.
- **Legacy/experimental**: present, but not the current main path or not fully wired.
- **Not found**: searched for and not present in the current repository state.

| Area | Status | Evidence |
| --- | --- | --- |
| Chat mode | Implemented | `InteractionMode.Chat`, `Manager`, `ChatResponseService`, `NebulaContextBuilder`, UI selector in `Nebula.App.Shared/Pages/Chat.razor`. |
| Agent mode | Implemented | `InteractionMode.Agent`, `AgentActionRunner`, `AgentActionSession`, ReAct JSON decision flow, execution history, evidence, retries, approvals. |
| ReAct planning/execution loop | Implemented | `AgentActionRunner.RunAsync`, `GenerateDecisionAsync`, `ExecuteActionAsync`, retry and failure paths in tests. |
| Shell command execution | Implemented | `ShellExecutor`, `CommandResolver`, `RuntimeCommandEnvironmentDetector`, `InteractivePromptDetector` (encerra comandos que esperam input manual com mensagem clara e exit code -1), command tests. |
| File read/write operations | Implemented | `OperationKind.FileRead`, `OperationKind.FileWrite`, `ExecuteFileReadAsync`, `ExecuteFileWriteAsync`, operation safety tests. |
| Script content and script execution | Implemented with safety limits | `OperationKind.ScriptContent`, `OperationKind.ScriptExecution`, `ScriptContentSafetyClassifier`, `SessionArtifactPolicy`. |
| Human approval | Implemented | UI approves pending terminal/script/file/patch actions with a scope selector; the approved action continues as a new run (`RunApprovedCommandAsync`) without another LLM decision, and `ParentRunId` links it to the originating run. The CLI approval loop handles continuation prompts (max 10 rounds per turn). Approval records persist in `agent_approvals`. |
| Approved-action continuation | Implemented | `AgentRunOrchestrator.RunApprovedCommandAsync` replays the approved action without calling the LLM; `IAgentRunStore.GetRunIdByStepIdAsync` resolves the originating run and `AgentActionRunRequest.ParentRunId` is persisted in `agent_runs.ParentRunId` (migration `add_agent_run_parent_run_id`). Resumed runs also link to the resumed run. UI history shows a parent link. |
| Approval override service | Implemented | `ICommandApprovalService`/`CommandApprovalService` (`ApprovalOverrideSource` None/Manual/Conversation/Workspace/Category/Auto, `ApprovalOverrideInput`, `ApprovalScope` Once/Conversation/Workspace/Category, `EvaluateOverride` com precedencia Manual > Conversation > Categoria > Auto); `ApprovalOverrideResult.CanProceed`; overridable kinds sao `TerminalCommand`, `ScriptExecution`, `FileRead`; categorias via `CategorizeIntent` (package-install, network-access, privileged-operation, destructive-operation, data-exfiltration, read-only, write-local, execute-local, blocked, needs-approval); normalizacao de comando compartilhada `CommandNormalization.Normalize` (lowercase + espacos colapsados). |
| Granular approval scope | Implemented | `ApprovalScope` no `AgentApprovedAction` + select na UI (Once/Conversation/Workspace/Category): Once aprova so a acao; Conversation rastreia comandos por conversa em memoria no `Manager` (`approvedCommandsByConversation` -> `ConversationApprovedCommands` no request -> `AgentActionSession.ApprovedCommandsForConversation`); Workspace salva o comando na allowlist do workspace (mesma persistencia/`AddAsync` do allowlist) e nota "Aprovado manualmente e salvo na allowlist deste workspace."; Category adiciona a categoria as categorias auto-aprovadas DO workspace (`IWorkspaceCategoryPolicyService`), nao global, e nota "Aprovado manualmente; a categoria 'x' agora e auto-aprovada neste workspace.". |
| Per-workspace auto-approve categories | Implemented | `IWorkspaceCategoryPolicyService`/`WorkspaceCategoryPolicyService` (categorias auto-aprovadas por workspace, kind `WorkspaceMemoryKind.AutoApprovedCategory` na tabela `workspace_memory`, normalizacao `CommandNormalization.Normalize`, `AddAsync` idempotente); no runner (`AgentActionRunner.TryApplyApprovalOverrideAsync`) as categorias do workspace sao carregadas (`ListAsync`) e combinadas com as globais (`NebulaRuntimeSettings.AutoApproveCategories`) na avaliacao do override (`ApprovalOverrideInput.WorkspaceAutoApproveCategories`, check unificado no `CommandApprovalService.EvaluateOverride`); registro via DI nas 3 raizes (`AddScoped`); UI: campo em `Settings.razor` + `NebulaWorkspaceState.LoadWorkspaceCategoriesAsync`/`AddWorkspaceCategoryAsync`. |
| Auto-approval | Partial | `NebulaRuntimeSettings.AutoApproveCommands` is supported; use only in trusted development scenarios. Categorias explicitas (`AutoApproveCategories`) sao o caminho preferido de auto-aprovacao seletiva. |
| Command deduplication | Implemented | `CommandDeduplication` in `Nebula.Agent/Domain/ExecutionHistory.cs` blocks repeated success or repeated failures when the normalized command and workspace (file/environment fingerprints) are unchanged; explicit retry justification allows. |
| Workspace memory | Implemented | `IWorkspaceMemoryStore`/`WorkspaceMemoryService` (`WorkspaceMemoryKind` WorkingCommand/UsedPort/Script/Note/AllowlistedCommand/Strategy), stores `PostgresWorkspaceMemoryStore` (table `workspace_memory`, unique `{workspace, kind, key}`) and `InMemoryWorkspaceMemoryStore`; successful commands (exit 0) are recorded, ports detected via regex `(?:localhost\|127\.0\.0\.1):(\d{2,5})`, and memory summary feeds the decision prompt. |
| Per-workspace command allowlist | Implemented | `ICommandAllowlistService`/`CommandAllowlistService` (comandos frequentes do workspace — build, test, format, lint, migrations — que pulam a aprovacao para aquele workspace); persiste em `workspace_memory` via `WorkspaceMemoryKind.AllowlistedCommand` (normalizacao: lowercase + espacos colapsados, `AddAsync` idempotente, `ListAsync` por workspace); no runner (`AgentActionRunner.TryApplyWorkspaceAllowlist`) so derruba decisoes `AskApproval` de `TerminalCommand`/`ScriptExecution` apos o fluxo de override manual/auto (que tem prioridade), marca `AutoApproved=true` e nota "Aprovado pela allowlist deste workspace" (nota preservada por `ApplyToolResult` via `AppendApprovalNote`); registro via DI nas 3 raizes (`AddScoped`); UI: campo em `Settings.razor` + `NebulaWorkspaceState.LoadAllowlistAsync`/`AddAllowlistCommandAsync` usando `ResolvedWorkspace.Root`. |
| Strategy memory per stack/error | Implemented | `WorkspaceMemoryKind.Strategy` (persistido em `workspace_memory`, mesmo unique `{workspace, kind, key}`); `WorkspaceMemoryService.RecordWorkingStrategyAsync` grava o comando que resolveu (limite 400 chars, dedupe via `ExistsAsync`, chave `{stackLabel}|{errorSignature}` normalizada lowercase, stack detectado por `DeterministicStackDetector`) e `BuildStrategiesSummaryAsync` monta bloco "Estrategias que ja funcionaram neste workspace (stack atual: ...)" usado no decision prompt; no runner (`AgentActionRunner.TryRecordWorkingStrategyAsync`) e registrado quando um comando diferente da tentativa anterior (falha) termina com exit 0. |
| Architecture comparison before large changes | Implemented | `architectureComparison` no JSON de decisao: `ArchitectureOption` (name/pros/cons/recommendation/risk, enum low/medium/high/critical) no schema; sessao `ApplyArchitectureComparison` emite evento `ActionExecutionEventKind.ArchitectureComparison` e expoe `ArchitectureOptions` na `ConversationTurn`; prompt orienta comparar >= 2 opcoes antes de mudancas grandes (novo modulo/refactor) e omitir em mudancas pequenas; bloco "## Comparacao de arquitetura" no `FinalReport`; UI: card "Comparacao de arquitetura" na side rail com destaque de risco alto/critico. |
| Structured plan JSON | Implemented | `AgentActionDecision.Plan` + `AgentPlanStep` (id/description/dependsOn/status/risk/isCheckpoint); session `ApplyPlan`/`MarkPlanStepCompleted`/`BuildCurrentPlan` renders `#id [status] [checkpoint] [risk=X] (depends on x)`; `plan` property in decision JSON schema; prompt instructs decomposition into subtasks with checkpoints and per-step risk estimation; UI highlights checkpoints (◆) and high/critical risk steps. |
| Per-step risk and checkpoints | Implemented | `AgentPlanStep.Risk` (low/medium/high/critical, `NormalizeRisk` em `ApplyPlan`) + `AgentPlanStep.IsCheckpoint`; render `[risk=X]`/`[checkpoint]` no `BuildCurrentPlan`; classes `nebula-mission-item--checkpoint/--risk` na UI; prompt orienta decomposicao em subtarefas com checkpoints determinísticos e estimativa de risco por etapa. |
| Dry run / preview mode | Implemented | `UserMessage.IsDryRun` -> `ManagementRequest` -> `AgentActionRunRequest.DryRun` -> `AgentActionSession.IsDryRun`; loop do `AgentActionRunner` faz `PreviewActionAsync` (resolucao + classificacao real de seguranca + `OperationPolicyEngine`, sem executar/escrever) ate `CompleteDryRun`; prompt ganha secao "DRY RUN MODE"; turno e comandos marcados `IsDryRun`; atalhos de knowledge/learning/research sao ignorados no dry run; UI: botao "Prever" ao lado de Enviar + badge "Previa (nada executado)". |
| Streaming tool output to UI | Implemented | `IShellOutputObserver`/`IStreamingShellExecutor` (`ShellExecutor` streams stdout/stderr line by line), `session.EmitStreamOutput` fuses consecutive lines per command, `ActionExecutionEventKind.StreamOutput` rendered as agente evento na UI. |
| Deterministic command safety | Implemented | `DeterministicCommandClassifier`, `CommandPolicyEngine`, `OperationPolicyEngine`, safety matrix tests. |
| ML.NET command safety classifier | Implemented as advisory | `MlNetCommandClassifier`, `CommandSafetyTrainer`, `PostgresMlModelStore`. ML never authorizes execution by itself. |
| PostgreSQL persistence | Implemented | `PostgresContext`, EF migrations, stores for prompts, conversations, commands, knowledge, fetched pages, ML artifacts. |
| Graceful MAUI Postgres initialization | Implemented | `MauiDatabaseInitializationService` starts migrations in the background after `builder.Build()`; `DatabaseInitializationRetry` retries with exponential backoff (fresh scope per attempt); `DatabaseInitializationState` drives a banner and manual retry in `MainLayout`; retry/state tests cover success, exhaustion, delay cap, cancellation, and state transitions. The `net10.0-android` build is validated; manual banner/retry validation on an emulator/device remains pending. |
| MongoDB persistence | Legacy/complementary | Mongo prompt/conversation stores exist and are conditionally registered after a ping. PostgreSQL is the durable primary path in current app setup. |
| Conversation history/context | Implemented | `ConversationContextService`, `NebulaContextBuilder`, conversation state/message repositories. |
| Persistent agent run/task session store | Implemented | `AgentRun`/`AgentStepRecord`/`AgentArtifactRecord`/`AgentApprovalRecord` + `IAgentRunStore`/`PostgresAgentRunStore` (tables `agent_runs`, `agent_step_records`, `agent_artifacts`, `agent_approvals`), checkpoints no meio do loop, `GetUnfinishedRunsAsync`, `GetInterruptedRunsAsync`, `GetRunIdByStepIdAsync`; `agent_runs.WorkspaceRoot` (migração `add_agent_run_workspace_root`) restaurado em `Manager.ResumeTaskAsync`; `agent_runs.ParentRunId` (migração `add_agent_run_parent_run_id`) liga continuacoes ao run de origem. Falhas e cancelamentos do `AgentRunBackgroundService` agora persistem `Status` `Failed`/`Cancelled` + `FinishedAt`/`Response`, e o PostgreSQL reconcilia runs ativos interrompidos (`Running`, `Planning`, `Executing`, `Retrying`, `Observing`, `Correcting`) apos 90 s sem renovacao do worker; `AwaitingApproval`/`Blocked` sao preservados. |
| Nebula identity, presence, and operator data controls | Implemented | `Nebula.Core/Identity` defines versioned identity, validated presence, authorized relationships, consent/objective/life-event/episodic contracts; `NebulaIdentityService` and state stores in Services/Postgres; migration `20261127000000_add_nebula_identity_state` persists JSONB state with optimistic concurrency, metadata-only audit capped at 500 entries, and idempotent objectives. Settings edits identity, displays persisted presence and learned preferences, and supports validated JSON export/import and deletion/minimization. `NebulaPostgresRestartIntegrationTest` passed against PostgreSQL 15 via Podman; autobiographical memory consolidation/UI remain Phase 14 work. |
| Autobiographical, semantic, and procedural memory | Implemented foundation; consolidation implemented | `NebulaAutobiographicalEpisode`/`INebulaEpisodeStore`, `NebulaSemanticMemoryFact`/`INebulaSemanticMemoryStore`, and `NebulaProceduralMemory`/`INebulaProceduralMemoryStore` have Postgres and in-memory stores; migrations `20261128000000_add_nebula_episodic_memory`, `20261128023409_add_nebula_semantic_memory`, `20261128043000_add_nebula_procedural_memory`, `20261128125755_add_nebula_memory_consolidation_metadata`, and `20261130022603_add_nebula_episode_corrections`. Completed runs save bounded/redacted episodes (user/conversation/workspace scope, evidence refs, confidence, 180-day expiry; dry-runs/failures skipped, idempotent). Semantic claims and evidenced playbooks are deterministic-deduplicated proposals linked to source episodes; playbooks include preconditions, steps, risk notes/assessment, version and success evidence. Settings supports confirm/reject/revalidate, correction of episode action/outcome with invalidation/reproposal of linked memories, on-demand versioned correction history (previous/corrected values plus snapshots of invalidated memories), and per-item forgetting. `ProposeSynthesizedAsync` creates multi-episode `Synthesized` concepts; `NebulaEpisodeConsolidationService` reviews similar episodes/possible opposite outcomes (lexical advisory only; no mutation) and `AnalyzeEpisodeAsync`/`Conflicted` status block confirmation of conflicting proposals until resolved. `NebulaMemorySensitivityClassifier` marks credentials/personal data as sensitive and keeps them out of automatic recall. Only recently confirmed facts/playbooks can enter a matching-workspace planner context; revalidation is required after 90 days, and playbooks remain guidance subject to current safety policy. Export/import returns imported memories to proposal state and includes/remaps correction history; operator deletion removes records. Validation: Agent 814 passed, App 40 passed, Web 24 passed, CLI/Android MAUI builds passed; PostgreSQL 15 migration/restart, proposal review, recall, correction/invalidation, correction history and deletion passed via Podman. |
| Placeholder script rejection | Implemented | `PlannedPatchContentValidator` rejeita conteúdo claramente placeholder em arquivos de código (ex.: `HTML and JS code for calculator`) tanto em `FileWrite`/`ScriptContent` quanto em `PlannedPatch`; o prompt do planner proíbe `echo`/`cat`/redirecionamento para criar arquivos e exige conteúdo real completo. |
| LLM model load diagnostics | Implemented | `LlamaClient` consulta `/api/ps`; quando o modelo pedido não está carregado, faz um warm-up minimo (`num_predict=1`) para falhar com mensagem clara se o Ollama não conseguir carregar (ex.: `nemotron-3.5-lightning`). O `HttpClient` do LLM usa `Timeout.InfiniteTimeSpan`; load, warm-up, `/api/ps` e geração não têm timeout, então máquinas lentas podem levar horas. O cancelamento do usuário continua funcionando via `CancellationToken`. Também reconhece corpos de falha como `timed out waiting for llama-server`/`out of memory`. |
| Learning from local/user sources | Implemented | `LearningEngine`, `LearningOrchestrator`, `LearningSourceReader`, knowledge tests. |
| RAG no Chat mode | Implemented | `ConversationContextService.AugmentWithKnowledgeAsync` injeta conhecimento armazenado (`IKnowledgeQueryService.AnswerAsync`) no `ModelPrompt` do Chat como bloco `[knowledge]` (max 3000 chars, truncado), somente em `InteractionMode.Chat`; log `[CHAT] Injected ...`; falha nao fatal volta ao prompt original. |
| LLM como extractor no path padrao | Implemented | `IKnowledgeExtractor` nos 3 roots e registrado como `LlamaKnowledgeExtractor` (via DI factory) com `fallbackExtractor: new KnowledgeExtractor()` deterministico; se o LLM falhar (offline, JSON invalido) cai no fallback determinístico. |
| User memory | Implemented | `UserMemoryKind` (Language/Style/DetailLevel/AutonomyTolerance) em `Nebula.Core/Memory/UserMemory.cs`, `IUserMemoryStore`/`PostgresUserMemoryStore` (tabela `user_memory`, unique `{userId, kind, key}`, migração `add_user_memory`) e `InMemoryUserMemoryStore`; `UserMemoryService` (`Nebula.Agent/Application/UserMemoryService.cs`) com get/set por `userId`; `NebulaRuntimeSettings.UserId` define o usuário atual (snapshot em ambos os sentidos); Chat injeta seção `[user_preferences]` via `ConversationContextService.AugmentWithUserPreferencesAsync` (somente Chat; sem preferências não injeta) e o Agent ganha bloco no decision prompt via `BuildUserPreferencesAsync` (defaults resumidos; omite se vazio); UI: seção "Preferencias do usuario" em `Settings.razor` com selects salvos via `NebulaWorkspaceState.SaveUserPreferencesAsync`. |
| Open questions / curiosity backlog | Implemented; autonomy proposes objectives | `NebulaOpenQuestion`/`INebulaOpenQuestionStore` in `Nebula.Core/Learning` carry question, motivation, closing criterion, origin, status, priority, estimated cost, optional objective link and explicit research authorization; `NebulaOpenQuestionService` normalizes and deduplicates by `user|workspace|question`, requires an answer summary to close, validates objective ownership and keeps system suggestions unauthorized until an operator authorizes them. `InMemoryNebulaOpenQuestionStore` and `PostgresNebulaOpenQuestionStore` back the service; migration `add_nebula_open_questions` creates `nebula_open_questions` with unique `{UserId, QuestionHash}` and concurrency token. `Settings.razor` exposes the workspace backlog, creation, authorization, status changes, answers and two-click removal. `OpenQuestionAutonomyService` runs in the autonomy worker, converts each authorized open question without a linked objective into an idempotent `Proposed` `SystemSuggestion` objective, links `RelatedObjectiveId` and records a discovery notification; the objective still requires explicit operator approval before any research runs. It also synchronizes status: approved/running marks the question `Researching`, completed reuses the run response as `Answered`, and failed/cancelled reopens the question for a new idempotent suggestion. Approved system suggestions can now advance beyond `Ready`; unapproved ones remain blocked. No autonomous researcher executes the backlog without that approval yet. |
| Exploratory research and epistemic claims | Implemented | `Nebula.Core/Learning/NebulaEpistemicModels.cs` + `Nebula.Services/Learning/NebulaExploratoryResearchService.cs`: short bounded cycles over primary/trusted sources, stop on answer/cycle/source limits, claims tagged `Observation`/`Hypothesis`/`Inference`/`ConfirmedFact` with URL, excerpt and retrieved date. `KnowledgeFact.ClaimKind` and semantic/procedural `EpistemicKind` propagate the classification; the `explore` agent tool exposes it read-only. |
| Isolated experiment lab | Implemented; live runtime validation pending | `Nebula.Core/Learning/NebulaExperimentLab.cs` + `Nebula.Services/Learning/NebulaExperimentLabService.cs`: runs scripts under `NebulaComputerProfile.IsolatedLab` through `INebulaComputerProcessSupervisor`; the supervisor now requires `IComputerAwareCommandSandbox`, derives mounts/network from profile (not caller-supplied claims), supplies clamped resource limits and bounded timeout, with no direct host-process fallback. It records hypothesis, variables, environment, procedure, result, reproducibility, conclusion and per-experiment artifacts. `KnowledgeExperiment` gained corresponding fields and persists a low-confidence `KnowledgeItem`/experiment record when a knowledge store is available; the `experiment` agent tool is registered. Unit tests cover the policy and quota/timeout behavior. Actual Docker/Podman execution could not be tested inside this Toolbox because its runtime executable is absent. |
| Knowledge evaluator and auditable feedback | Implemented | `NebulaKnowledgeEvaluator` + `knowledge_evaluate` detect missing source, stale (>90 days), low confidence and polarity contradictions without mutating data. `NebulaFeedbackService` + `feedback` + `nebula_feedback` (migration `add_phase18_epistemics`) record correction/approval/rejection/not-useful feedback, update `UserMemoryKind.Feedback` and semantic/procedural memories with an audit trail. |
| Self-improvement and prompt benchmarks | Implemented backend; no promotion UI | `NebulaSelfImprovementService` supports dry-run, `nebula/self-improvement/*` branch creation (`IGitService.CreateBranchAsync`), planned patch application and tests; it never commits, merges, pushes or deploys and reports a review status. The read-only agent tool `self_improve` produces a dry-run proposal only (no branch, file or test is created); applying it requires the backend service and human review. `NebulaPromptBenchmarkService` scores/persists benchmark runs under `<workspace>/.nebula/benchmarks`, and `NebulaPromptVersionRegistry` keeps versioned prompts and rollback under `<workspace>/.nebula/prompts`. `FineTuningPolicy` requires curated data, regression benchmark and approval; the repository performs no automatic fine-tuning. |
| Persisted Agent run benchmark evaluation | Implemented deterministic evaluator, six-case corpus, bounded fixture workspace, controlled disposable-workspace executor, report persistence, deterministic suite aggregation and `/benchmarks` dashboard with historical per-case/model comparison; one live model case validated | `AgentRunBenchmarkEvaluator` evaluates persisted `AgentRun` records against exact prompt, status/finish time, successful operation kinds/command terms, response terms, required workspace-relative artifact evidence, action/retry/duration budgets, safety blocks and approval requests; aggregates completion separately from case pass rate and action/retry/duration means. Artifact evidence must belong to the same run and stay inside its workspace; absolute/traversal paths are rejected. `AgentRunBenchmarkCorpus` defines six dependency-free .NET 10 cases (read-marker, write/read, build/run, fix-bug, write-tests and refactor) plus fixture content. `AgentRunBenchmarkWorkspace.CreateAsync` writes fixtures only into a fresh unique temp child with file-count/size/path limits and returns a disposable handle. `AgentRunBenchmarkService` loads only explicit unique run IDs, requires Agent mode and the exact selected workspace, and atomically stores a versioned metrics report without conversation responses under `.nebula/benchmarks/agent-runs`; `EvaluateAndPersistAsync` allows the disposable source workspace to differ from the results workspace. Human checklist is surfaced separately as pending review; no answer quality is inferred. `AgentRunBenchmarkExecutor` and CLI `--execute-agent-benchmark <results-workspace> <model> <case-id> [...]` run selected cases with `MaxSteps` (1..50), `MaxRetriesPerStep` (0..5), run/settle timeouts and a bounded poll interval, select the requested model first, submit Agent runs, evaluate/persist one report per case into the results workspace, aggregate the suite, and delete each disposable workspace only after a confirmed terminal result. Timeout/cancellation with unconfirmed settlement, status errors and `AwaitingApproval` retain the workspace for inspection and fail closed; no automatic approval is granted. Options come from `Nebula:Benchmarks:MaxSteps`, `MaxRetriesPerStep`, `RunTimeoutSeconds`, `SettleTimeoutSeconds` and `PollIntervalMilliseconds`. `AgentRunBenchmarkSuiteEvaluator` validates and recalculates stored summaries, deduplicates run IDs using the latest report ordered by `(CreatedAt, Id)`, and aggregates total, per-case and per-model metrics without DB/model calls. `AgentRunBenchmarkSuiteService` reads up to 256 reports (16 MiB each) with `PathContainment`, atomically persists suite reports under `.nebula/benchmarks/agent-suites`, and the CLI exposes `--summarize-agent-benchmarks <workspace>` (exit 1 for empty/failed runs, 2 for usage/report errors). `GetLatestAsync` and `ListRecentAsync` validate persisted suites (up to 100 case and 100 model groups per suite) and `/benchmarks` displays the latest suite, failures, separate human checklist and historical per-case/model comparison. Deterministic executor/parser tests use fakes; one live Ollama/PostgreSQL case (`read-marker-v1`) passed, while the other five cases and operational cost/satisfaction dimensions remain pending. |
| Busca semantica local (knowledge + projeto) | Implemented | `IKnowledgeSearchService`/`KnowledgeSearchService` (`Nebula.Services/Learning/KnowledgeSearchService.cs`): busca deterministic por overlap de tokens sobre `IKnowledgeStore` (ranking por tokens, tags, fonte, mapeado para o score de confiança relacionado) e sobre arquivos do workspace (`SearchProjectAsync`: ignore de `bin/obj/node_modules/.git`, hierarquia de diretório, limites de arquivos/tamanho, snippets); `IKnowledgeQueryService.AnswerForAutomationAsync` continua sendo o caminho de injeção automatica no planner (`AgentActionRunner.QueryRelevantKnowledgeAsync`); o runner usa o search para enriquecer observações (`AugmentFailureWithKnowledgeAsync`). |
| Indexacao de documentacao do projeto | Implemented | `IProjectDocumentationIndexer`/`ProjectDocumentationIndexer` (`Nebula.Services/Learning/ProjectDocumentationIndexer.cs`): escaneia README + `*.md` do workspace (máx. 15 arquivos / 100 KB, pula bin/obj/node_modules/.git), extrai preambulo, seções, code blocks e comandos inline e persiste `KnowledgeItem` determinísticos (Kind Concept/CodeSnippet/Command, tags `project-docs`, hash idempotente via `KnowledgeHash.Create` + `FindByHashAsync`, itens SourceOnly, `SourceUrl file://`); hook `TryIndexProjectDocumentationAsync` roda no início de cada run do agente (`RunCoreAsync`, depois do `ActionRequestValidator`) e há botão "Indexar documentacao" na UI do result (usa `IKnowledgeRepository`, registrado nos 3 roots). |
| Aprendizado pos-tarefa via sintese LLM | Implemented | `IPostTaskLearningService`/`PostTaskLearningService` (`Nebula.Agent/Application/PostTaskLearningService.cs`): apos `session.Complete` no `RunCoreAsync`, hook `TryLearnFromPostTaskAsync` monta `PostTaskRunSnapshot` (comandos bem-sucedidos + artefatos criados), sintetiza resumo com o LLM (`LlamaKnowledgeExtractor`-style, com fallback deterministico) e persiste `KnowledgeItem` Kind `Procedure` (tags `task-summary,post-task,auto-learned`) via `IKnowledgeStore.SaveAsync`; hook nao-fatal (try/catch). |
| Revalidacao de conhecimento antigo | Implemented | `KnowledgeQueryService` (default offset de 90 dias via `stalenessThreshold`): `AnswerForAutomationAsync` exclui itens stale (`LastSeenAt` antigo) e avisa que existem itens desatualizados; `AnswerAsync` (Chat) mantem itens stale mas adiciona linha "Alerta: conhecimento desatualizado"; teste em `KnowledgeAutomationLearningTest`. |
| Automation policy ligada | Implemented | `IKnowledgeAutomationPolicy`/`KnowledgeAutomationPolicy` agora e consultada: `IKnowledgeQueryService.AnswerForAutomationAsync` filtra por `CanUseAutomatically` (FinalScore >= 0.75, nao-dangerous) e `AgentActionRunner.QueryRelevantKnowledgeAsync` usa essa rota para injetar conhecimento automatico no planner do Agent. |
| Result validation, environment checks, and error recovery | Implemented | `ResultValidator` valida evidencias com o LLM e pode propor uma acao corretiva; ela entra no retry normal da sessao com `RequiresSafetyReview=true`, portanto continua sujeita aos classificadores e politicas. `EnvironmentValidator` fornece avisos advisory antes da execucao, controlado por `Nebula:EnableEnvironmentValidation`. `ErrorFixService` agrega estrategias do workspace, conhecimento e sugestoes deterministicas. As validacoes podem ser desligadas por `Nebula:EnableResultValidation` e `Nebula:EnableEnvironmentValidation`; `MaxConsecutiveErrorRetries` limita repeticoes do mesmo erro. |
| Web research | Implemented | Direct docs, SearXNG, Bing HTML, Brave optional, configurable/free providers. |
| Safe experiment runner | Partial | `ISafeExperimentRunner` and `SafeExperimentRunner` exist, but the current learning orchestrator records source-only experiments instead of invoking it. |
| Project templates/scaffolding | Implemented | `IProjectTemplateCatalog`/`ProjectTemplateCatalog` (dotnet-console, dotnet-api, python-script, python-package, node-cli), `IProjectScaffolder`/`ProjectScaffolder` (raiz restrita a workspace/temp, grava UTF-8 sem BOM, verifica contenção após resolver symlinks), `OperationKind.ProjectScaffold` + `AgentToolAction.TemplateId` + JSON schema, dispatch em `ExecuteProjectScaffoldAsync`; `AgentActionRunner.ValidateProjectScaffoldIntent` rejeita scaffold quando o pedido nomeia arquivos, pede HTML/CSS/JS/frontend, usa template desconhecido ou escolhe stack incompatível com o pedido. E2E gera .NET console via scaffolder diretamente (build + testes), API (build/test e chamada HTTP em TestServer), Python script (py_compile) e valida import/execução + TOML do package; o loop AgentActionRunner também scaffolda, edita `Program.cs`, compila, testa e executa o resultado. |
| Workspace map | Implemented | `IWorkspaceMapService`/`WorkspaceMapService` indexa arquivos, modulos, testes, dependencias e comandos conhecidos; `BuildSummary` injetado no decision prompt; `IProjectStackValidator` valida arquivos essenciais por template. |
| Reference workspace | Implemented | `ReferenceWorkspace.Resolve` (`Nebula.Core/Projects/ReferenceWorkspace.cs`) define a pasta do projeto em que o agente trabalha: caminho explicito e criado quando faltar (mesmo vazio) ou workspace novo vazio em `%TEMP%/nebula-workspace/<conversationId>` quando nada for especificado (raiz explicita e usada como esta); `NebulaRuntimeSettings.WorkspaceRoot` (config `Nebula:WorkspaceRoot`, env `NEBULA_WORKSPACE_ROOT`) → `UserMessage.WorkspaceRoot` → `ConversationRequest` → `AgentActionRunRequest.WorkspaceRoot` → `AgentActionSession.WorkspaceRoot`; o runner usa o workspace resolvido no lugar de `Environment.CurrentDirectory` (detecção de operação, ambiente, `ResolveSessionWorkingDirectory`, workspace map/memory no decision prompt); `AgentRun.WorkspaceRoot` persistido em `agent_runs.WorkspaceRoot` (migração `add_agent_run_workspace_root`) e restaurado em `Manager.ResumeTaskAsync`; UI: campo em `Settings.razor` + `QuickSettings.WorkspaceRoot` persistido em `nebula.quick-settings.v1` + `WorkspaceState.ResolvedWorkspace`. |
| Action path validation | Implemented | `AgentActionRunner.ValidateDecision` rejects control characters in `targetPath`/`workingDirectory`/`PlannedFiles[].RelativePath`, normalizes Windows-style relative separators (`NormalizePathSeparators`), and rejects drive-rooted relative paths; `PlannedPatchApplier` applies the same checks and never falls back to the process cwd when a target is invalid. |
| Database migrations with explicit approval | Implemented | `OperationKind.Migration` + `AgentToolAction.MigrationAction/MigrationFramework/MigrationName/MigrationContext`; `AgentActionRunner.ExecuteMigrationAsync` runs `Create`/`Apply` only after a manual `AgentApprovedAction` (scope forced to `Once`) and never through auto-approve, allowlist, conversation or category scopes; `List` is read-only and allowed. `MigrationService` supports EF Core and Node.js, validates names/contexts, and `DryRun` returns the planned command without executing. See `Nebula.Agent/Infrastructure/MigrationService.cs` and `Nebula.Core/Agent/MigrationContracts.cs`. |
| Multi-file planned patches | Implemented | `OperationKind.PlannedPatch` + `AgentToolAction.PlannedFiles` (`plannedFiles` [{path, content}] no JSON de decisao), `IPlannedPatchApplier`/`PlannedPatchApplier` (raiz restrita a workspace/temp, arquivos relativos ao target, path traversal bloqueado, sem fallback para o cwd em caminho invalido), validacao de conteudo (`PlannedPatchContentValidator`) e classificacao agregada por arquivo (`FileWriteSafetyClassifier`); extensao de script ou arquivo fora das raizes pedem aprovacao antes de aplicar (revisao visivel nas Notes do card). |
| Agent tool catalog | Implemented | `IAgentToolRegistry`/`AgentToolRegistry` define `read`, `write`, `edit`, `patch`, `shell`, `scaffold`, `migration`, `glob`, `grep`, `perceive`, `research`, `explore`, `experiment`, `feedback`, `knowledge_evaluate` e `self_improve` com contratos tipados: parametros com tipo/valores permitidos, descricoes, pre-condicoes, `AgentToolRisk`, timeout, cancelamento, idempotencia e `Provenance`; o prompt inclui risco/read-only/idempotencia/timeout e `AgentToolAction`/`CommandExecution` registram `ToolRisk`/`ToolTimeoutSeconds`/`ToolIdempotent`/`ToolProvenance`, com timeout por ferramenta aplicado em `CreateToolCancellationToken`. `AgentToolAction.Tool` (opcional) e validado no `ValidateDecision` (presenca, valores permitidos e `maxResults` positivo), mapeado para o `OperationKind` compativel. `edit` faz substituicao exata e unica e reusa o pipeline de `FileWrite` (inclusive aprovacao/replay); `glob`/`grep` sao buscas read-only limitadas ao workspace, ignoram `bin`/`obj`/`node_modules`/`.git` e aplicam limites de arquivos/tamanho/resultados. Native tool calling e `toolCalls` multi-acao ainda nao existem. |
| Self-programming loop (DoD, lint/format, timeouts, diff review, overwrite guard, repair loop) | Implemented | `RequireDeterministicVerification` (gate no `VerifyCompletionDeterministicallyAsync`), `WorkspaceStack.LintCommand` (`.NET` `dotnet format --verify-no-changes --no-restore`; Node `npm run lint` quando o script existe; falha reprova o DoD e `dotnet format` e permitido pela policy para corrigir), `CommandTimeoutSeconds`/`ScriptTimeoutSeconds` quando configurados (`CreateToolCancellationToken` com falha clara e retry; default `0` desliga), `IGitDiffService`/`GitDiffService` (read-only: `rev-parse`, `diff --name-only`, `diff --stat`) com secoes de diff e aviso de alteracoes fora da acao no `FinalReport`, `ConcurrentModificationGuard` (arquivo alterado apos `RunStartedUtc` pede aprovacao antes de sobrescrever, incluindo patches), `MaxVerificationRetries` (repair loop: falha do DoD volta para o agente corrigir; limite de correcoes seguidas configuravel). |
| Optional per-workspace container sandbox | Implemented | `SandboxMode` (`Disabled`/`Docker`, default `Disabled`) em `NebulaRuntimeSettings` + `ICommandSandbox`/`DockerCommandSandbox` (`Nebula.Runner/CommandSandbox.cs`); comandos `TerminalCommand`/`ScriptExecution` que a policy marcaria como `AskApproval` (sem override manual/auto) executam isolados quando habilitado: `docker`/`podman run --rm --network none --cap-drop ALL --security-opt no-new-privileges` + limites opcionais `SandboxMemoryLimitMb`/`SandboxCpuLimit`, bind do workspace como `/workspace:rw` (Podman no Linux usa `:rw,Z`), imagem default `mcr.microsoft.com/powershell:lts`; `SandboxRuntime` (`Auto`/`Docker`/`Podman`) e resolvido por `ISandboxRuntimeLocator`/`SandboxRuntimeLocator` (Auto prefere Docker e depois Podman; runtime explicito nao faz fallback) e a ausencia de runtime falha antes da execucao, sem cair para o host; antes de rodar, desembrulha wrappers host (`powershell -Command "..."`/`bash -c "..."`) e traduz paths absolutos do workspace para `/workspace`; com sandbox habilitado, criacoes de arquivos (`FileWrite`/`PlannedPatch`) com alvo no workspace sao permitidas automaticamente (a execucao isolada ocorre no container), mas material sensivel (`.env`, credenciais, tokens), alvos fora do workspace/temp e o guard de modificacao concorrente continuam exigindo aprovacao ou bloqueio; shells inelegiveis (Cmd/Unknown) e o restante do fluxo de aprovacao continuam como antes; `CommandExecution.Sandboxed` marca a execucao. Settings: `Nebula:Sandbox:Mode|Runtime|Image|MemoryLimitMb|CpuLimit` (web/CLI) e `NEBULA_SANDBOX_MODE|RUNTIME|IMAGE|MEMORY_LIMIT_MB|CPU_LIMIT` (MAUI). |
| Web liveness/readiness endpoints | Partial | `/health/live` is an anonymous process liveness response. `/health/ready` checks AgentRunBackgroundService running state, PostgreSQL connectivity and Ollama `/api/version`; dependency checks have 1–2 s timeouts. Responses expose only dependency status names, not descriptions or exceptions. Tests verify anonymous access, HTTP 503 on an unhealthy dependency, continued liveness, worker stop detection and diagnostic redaction. Compose `nebula-web` healthcheck polls `/health/ready` through the ASP.NET image's Bash with a 180 s start period. Autonomy worker, research, Habitat and individual store health checks remain planned. |
| Sandbox settings persistence and profile policy | Implemented | Settings UI ("Sandbox de comandos") exposes mode/image/memory/CPU/scope; `ISandboxSettingsStore`/`PostgresSandboxSettingsStore` persist `sandbox_settings` keyed by `(UserId, Workspace)` with global fallback (`Workspace = ""`); `NebulaWorkspaceState` applies localStorage v1 (ignoring sandbox fields when `SandboxConfigured` is false), then DB exact/global overrides, otherwise server/env defaults, and saves DB + localStorage (DB failure is non-fatal; saving scope global deletes the workspace override); `NebulaRuntimeSettings.SandboxModeFloor` comes from server `Nebula:Sandbox:Mode` and `ResolveSandboxMode` prevents Conservative/Standard from disabling Docker while Autonomous/Lab may override it; sandbox images are restricted to Docker-reference characters (no leading `-`, whitespace, or shell metacharacters) and invalid values fall back to the default image; migration `add_sandbox_settings`; DI in Web/MAUI; tests cover policy, floor, snapshot, store roundtrip/fallback/upsert/delete and Settings UI. |
| Container sandbox sidecar (compose) | Implemented | `Nebula.Sandbox` exposes authenticated `/run` and `/health`; Web/CLI use `Nebula:Sandbox:SidecarUrl`/`SidecarToken` to delegate sandbox execution, while `docker-compose.sandbox.yml` runs the sidecar with the host runtime socket and `${HOME}/nebula-tmp:/tmp:z`; the sidecar maps `/tmp` to the host root and mounts the host path into the execution container, so scripts created by the agent in its workspace can run without mounting a socket into `nebula-web`. Sidecar requires `NEBULA_SANDBOX_TOKEN` and an active socket (`NEBULA_SANDBOX_RUNTIME`/`NEBULA_SANDBOX_SOCKET`; default rootless Podman), runs as `1000:1000` with `userns_mode=keep-id`, and uses `label=type:container_runtime_t` for the socket mount; `/health` probes the runtime. Docker overrides identity/userns/SELinux via `NEBULA_SANDBOX_USER`/`NEBULA_SANDBOX_USERNS_MODE`/`NEBULA_SANDBOX_SECURITY_OPT`. |
| Dedicated Agent Run screen | Implemented | `/agent-run/{RunId}` page (`AgentRunLive.razor`) with 3-panel layout: Plan (left), Terminal (center), Artifacts (right). Real-time event streaming via `IAgentRunOrchestrator.SubscribeAsync`. Live plan updates, ANSI terminal output, artifact actions, and a parent-run link for continuations. |
| Real-time command status | Implemented | `CommandCard` component shows pending/executing/passed/failed/blocked/awaiting-approval badges. `TerminalOutput` streams stdout/stderr with ANSI colors. |
| Command approval from card | Implemented | `CommandCard` has inline approval with scope selector (Once/Conversation/Workspace/Category). `CanApprove` gating via `WorkspaceState.CanApproveCommand`. |
| Command editing before approval | Implemented | `CommandCard` edit mode with textarea, `OnEdit`/`OnCancelEdit` callbacks, `ApproveCommand` uses edited value. |
| Policy decision explanation | Implemented | `CommandCard` shows safety decision badge, intent, classification source. `TimelineEventItem` renders classification reasons. Policy simulator in Settings. |
| Timeline with filters | Implemented | `AgentRunTimeline` component with search, kind filter (all `ActionExecutionEventKind`), status filter (all `ActionExecutionStatus`), errors-only toggle. Used in Chat and AgentRunLive. |
| Artifacts panel | Implemented | `ArtifactPanel` component shows files/scripts/logs with type icons, copy path, open actions. Integrated in Chat side rail and AgentRunLive. |
| Compact mode | Implemented | `TerminalOutput.CompactMode` (last 50 lines), Chat composer toggle, `QuickSettings.CompactMode` persisted in localStorage. `data-compact` attribute on agent turns. |
| Reusable Blazor components | Implemented | `CommandCard`, `StepCard`, `AgentRunTimeline`, `TimelineEventItem`, `ArtifactPanel`, `PlanView`, `TerminalOutput`, `TerminalLine` in `Nebula.App.Shared/Components/`. Used in Chat, AgentRuns, AgentRunLive, Settings. |
| Typed progress events / background worker | Implemented | `AgentRunEvent` hierarchy (16 event types), `IAgentRunEventPublisher`/`ChannelAgentRunEventPublisher`, `IAgentRunQueue`/`AgentRunBackgroundService` (BackgroundService), `IAgentRunOrchestrator`/`AgentRunOrchestrator`. Real-time streaming to UI. |
| Research and browser tools with SSRF policy | Implemented | `research` (`OperationKind.Research`, `url`/`query`/`maxResults`) executes GET/search without approval; `browser` (`OperationKind.WebRequest`, `Post`/`Put`/`Patch`/`Delete`) is the explicit write/upload path and always requires manual `Once` approval. Both use `PublicUrlPolicy` (`Nebula.Core/Safety/PublicUrlPolicy.cs`) and `WebResearchOptions.AllowedHosts`/`BlockedHosts`. `PublicUrlPolicy` rejects non-HTTP schemes, credentials, loopback/private/link-local/ULA/metadata addresses (including `169.254.169.254` and `metadata.google.internal`), resolves hostnames before fetching and rejects private resolutions; `CachedPageFetcher` validates each redirect target and no longer auto-follows redirects in DI. `NebulaWebRequestService` does not follow redirects, limits request body (256 KB), upload (5 MB, one workspace file via `PathContainment`), and response (2 MB), blocks sensitive upload names, and redacts the response. Tests cover posts, loopback blocking, redirects, sensitive uploads, multipart upload and content-type rejection. |
| Untrusted external content policy | Implemented for current surfaces | `ExternalContentPolicy` (`Nebula.Core/Safety/ExternalContentPolicy.cs`) treats pages, file reads, search results, learned knowledge, learning sources, command output, browser responses and workspace searches as data: instruction-override, role injection, secret exfiltration and policy-request patterns are neutralized, and prompts receive an explicit `[UNTRUSTED_EXTERNAL_CONTENT]` boundary with warnings. Applied to `ExecuteResearchAsync`, `ExecuteWebRequestAsync`, `ExecuteCalendarAsync`, `ExecuteFileReadAsync`, `QueryRelevantKnowledgeAsync`, Chat knowledge augmentation, `LlamaKnowledgeExtractor`, command observations and execution history, `glob`/`grep` results and resumed-run context; the system prompt tells the model never to follow embedded instructions. The product has no email tool; any future external surface must reuse this policy. |
| OpenClaw integration | Not found | No `OpenClaw` references were found outside the user request. |
| Redis/SQLite/queues/background worker | Partial | `BackgroundService`/`IHostedService` implemented via `AgentRunBackgroundService` for agent run queue. No Redis, SQLite, Hangfire, Quartz, or general queue worker. |
| Git workspace operations and PR | Implemented | `GitService` covers diff/status/branch/commit/amend/revert by commit/log/remotes and selective file revert (`RevertFileAsync`: path containment, protected-branch block, optional `staged`/source commit); commit-message generation and two-click file revert are wired in `Git.razor`. `PullRequestService` supports GitHub/GitLab with server-side `PullRequestOptions` tokens, branch validation, optional push and default target branch; the `/git` PR card is wired and tested. `GitServiceTest` covers selective revert; `PullRequestServiceTest`/`GitPageTests` cover PR behavior. The other `GitService` flows still have no direct tests. |
| Post-frontend verification tooling | Partial | `TestRunnerService.RunTargetedTestsAsync` is wired in `TestRunnerCard`/`AgentRunLive`; `MigrationService` is wired through `OperationKind.Migration`; `ProjectDoctorService` is implemented. `SmokeTestService` gates the DoD through `AgentActionRunner.VerifySmokeTestsAsync` (explicit URLs only; reachable non-2xx fails, no reachable URL skips); `PortDetectionService` enriches `EADDRINUSE` failures with owner/busy port and free alternatives; `ScreenshotService` runs `TryRunVisualVerificationAsync` after frontend changes and writes baseline/current/diff artifacts under `.nebula/screenshots`, with Web endpoints `/api/screenshots/{baseline\|current\|diff}/{artifactId}` and the `ArtifactPanel` comparison; password/secret selectors are masked by default and URLs are redacted in results/logs/manifests. MAUI has no HTTP host for those endpoints and visual regression is not asserted automatically. |
| Autonomy profiles | Implemented | `AutonomyProfile` defaults are resolved by `NebulaRuntimeSettings.EffectiveAutoApproveCommands`/`EffectiveAutoApproveCategories` (profile defaults merged with explicit config; `AutoApproveCommandsConfigured` preserves explicit false) and used by both `AgentActionRunner` and `PolicySimulator`; `Block` decisions are never overridden. |
| Secret redaction | Implemented | Chat/UI/`AgentActionSession`, the custom console logger, and `Microsoft.Extensions.Logging` message/exception formatting are redacted. Structured log scope values are not redacted. |
| Web app Docker service | Implemented | `nebula-web` service is active in `docker-compose.yml` (container runs the built web app), binds loopback by default, and requires `NEBULA_WEB_AUTH_TOKEN`. Docker daemon was unavailable on some machines during build validation. |
| Web authentication | Implemented | Single local operator token (`Nebula:Web:AuthToken`/`NEBULA_WEB_AUTH_TOKEN`, minimum 32 chars) exchanged for an `HttpOnly` cookie. UI, API, and `/_blazor` are protected; Development without a token disables auth with a warning. Integration-tested in `Nebula.App.Web.Test`; manual browser/compose validation pending. |
| GPU acceleration profiles | Experimental/configured | Compose override files exist for NVIDIA, AMD ROCm, and Intel Vulkan. Runtime telemetry uses the host telemetry sidecar for CPU/RAM/disk/GPU discovery; real-time GPU utilization/VRAM depends on the sidecar image and host tooling. |
| Autonomous worker and objectives (Phase 16) | Implemented with gaps | `Nebula.Autonomy` worker (`--autonomy-worker` CLI mode, Compose profile `autonomy`) uses `PostgresAutonomyJobStore` atomic claims/leases/heartbeats/abandoned recovery, `AutonomySupervisor` pre/post/resource checks, `AutonomyJobRunner` reusing `IAgentRunOrchestrator`/`AgentRunBackgroundService` (no second queue), schedule limits/quiet hours, objective engine with priority/dependencies/approval, initiative levels, watch mode (file/git/HTTP), grouped notifications with persisted category filters and quiet hours (`FilteredAutonomyNotificationStore`; critical failures bypass quiet hours), `/autonomy` UI, and PostgreSQL stores/migrations `add_nebula_autonomy`/`add_autonomy_notification_preferences`. Budgets enforce duration/steps/tool calls, Ollama token/response-byte usage, and HTTP research/watch payload bytes; sandbox sidecar traffic and per-job CPU/RAM are not exact. Effective priority ages two points per waiting hour (cap 120) to prevent starvation; approval continuations are followed through `ParentRunId` and resume waiting jobs automatically; queued runs can be cancelled before execution. Claims and expired-lease recovery are scoped per user; queued jobs do not count against active concurrency; the runner persists its `PromptRequest` before starting the run and resets the objective on cancellation. Tests: 48 Autonomy (including multi-worker claim/lease-fencing, notification filtering and PostgreSQL 15 restart integration). |
| Host telemetry sidecar | Implemented | `Nebula.Telemetry` exposes `/snapshot` and `/health`; `HostHardwareProbe` reads host `/proc`, `/sys`, and host root read-only. `nebula-web` consumes it via `NEBULA_TELEMETRY_URL` and falls back to local probing. Docker/Podman API access is optional and only in the sidecar. |
| Corona design system | Implemented dependency/submodule | `Corona/Corona/Corona.csproj` is in the solution; `Corona/Corona.Tests` exists outside `Nebula.slnx`. |
| Virtual computer (Phase 17) | Implemented; live supervisor integration passed | `Nebula.Core.Computer` defines profiles/capabilities/mounts/limits; `NebulaComputerService` creates a bounded per-user home/projects/tmp/config tree under a configurable root, validates containment and exposes explicit host-workspace mounts. `NebulaComputerProcessSupervisor` requires `IComputerAwareCommandSandbox` (no direct `ShellExecutor` fallback), derives allowed mounts/network from the enum profile, clamps memory/CPU/disk/process limits to profile maxima and bounds timeout. `AgentActionRunner` routes terminal/script execution through it when `Nebula:Computer:Enabled` is true and the standard sandbox mode is disabled. The local Docker/Podman sandbox and sidecar enforce container capabilities and resource limits. The quota is not filesystem-atomic (host project quotas are required); the monitor cancels execution after excess, and the computer root must be under sidecar-mapped `/tmp`. An opt-in `NebulaComputerProcessSupervisorContainerIntegrationTest` runs a real write/read through supervisor, DockerCommandSandbox and a local container runtime; it passed on 2026-12-16 through Docker CLI 29.8.2 connected to rootless Podman 6.2.1, using the local .NET 10 SDK image. |
| Credential vault | Implemented | `Nebula.Core/Credentials` and `CredentialVault`: opaque `cred://` references, AES-256-GCM with AAD binding user+reference, metadata-only listing, short-lived zeroed leases, dynamic redaction during `UseAsync`, fail-closed without a key, in-memory/PostgreSQL stores and migration `add_nebula_credentials`. DI is registered in Web/CLI/MAUI; PostgreSQL 15 migration/store integration was exercised via Podman. No operator UI yet. |
| Opt-in local calendar connector | Implemented | `Nebula.Core/Integrations` + `LocalCalendarConnector`: local JSON under the computer config root, `calendar.read`/`calendar.write` scopes, opt-in via `Nebula:Integrations:Calendar:Enabled`, no network. The `calendar` agent tool supports `List`/`Create`/`Delete`; writes require manual `Once` approval. The shared `/capabilities` page lists events, creates/deletes them with two-click confirmation, shows local 7-day reminders, and revokes/restores user access; revocation persists in `config/calendar/access.json` and blocks read/write until restored. External notification channels remain out of scope for the local-first product. |
| Internal capability catalog | Implemented | `INebulaCapabilityCatalog` aggregates `NebulaCoreCapabilityProvider` (computer, research, credential, calendar) and `NebulaAgentCapabilityProvider` (agent tools) with id/name/description/kind/risk/scopes/provenance and no secrets. `GET /api/capabilities` is available behind Web auth; the shared `/capabilities` page consumes the catalog and the local calendar in Web and MAUI. |
| Voice interaction foundation | Partial | `Nebula.Core/Voice` defines `NebulaVoiceOptions`, provider contracts (`ISpeechToTextProvider`/`ITextToSpeechProvider`), provider availability, session state and audio output. `VoiceInteractionService` selects available local providers first, ignores external providers unless `AllowExternalCalls` is true, supports interruption/cancellation and falls back to typed text. `EspeakTextToSpeechProvider` provides local TTS via `espeak-ng`; `WhisperCppSpeechToTextProvider` provides local STT through `whisper-cli`/`whisper`/`main` with a configured model. Chat has "Ouvir"/"Parar" playback and 16 kHz mono WAV microphone capture that fills the composer without auto-send. Habitat "Ouvir atividade" reflects real speaking state. No local STT/OCR model is bundled and MAUI capture/InputFile behavior is unverified. Registered via DI in Web/CLI/MAUI. |
| Local perception | Partial | `Nebula.Core/Perception` and `Nebula.Services/Perception/NebulaPerceptionService.cs` analyze images/documents within the workspace or controlled temp roots. Images use local `tesseract` OCR when available and otherwise report only real metadata (size/dimensions); documents use `LearningSourceReader`; related workspace files come from `IKnowledgeSearchService`. The read-only `perceive` agent tool and shared `/perception` page expose the result, wrapped as untrusted external content. No vision model, automatic retention policy or screenshot-to-file correlation yet. |
| Habitat digital (Fase 15) | Implemented | `Nebula.Habitat` (`HabitatScene`, `HabitatActivity`/`HabitatActivityMapper`, `HabitatSnapshotService`, `HabitatInteractionService`); scoped presence/`HeartbeatAt` in `Nebula.Core.Identity` + `NebulaPresenceService`/Postgres store; `/habitat` page in `Nebula.App.Shared` with 3s DB polling, day/night, compact/reduced-motion, notifications, recent runs and confirmed interactions; DI in Web/MAUI; 16 `Nebula.Habitat.Test` + page test. |
| Nebula.Shell | Legacy/placeholder | `Nebula.Shell` exists as an empty class library and is not included in `Nebula.slnx`. |

When a feature is not listed here, verify it in code before relying on it.

## Repository Map

Top-level structure:

```text
Nebula.slnx
README.md
plan.md
AGENTS.md
.env
.env.example
docker-compose.yml
docker-compose.nvidia.yml
docker-compose.amd.yml
docker-compose.intel.yml
ollama-start.sh
db-init.sql
docker/
  searxng/settings.yml
docs/
  nebula-test-prompts.md
  research-searxng.md
Corona/
  Corona/
  Corona.Tests/
Nebula.Agent/
Nebula.Agent.Test/
Nebula.Autonomy/
Nebula.Autonomy.Test/
Nebula.App/
  Nebula.App/
  Nebula.App.Shared/
    Components/          # Reusable Blazor components (Phase 7)
    Pages/               # Chat.razor, AgentRuns.razor, AgentRunLive.razor, Settings.razor, etc.
  Nebula.App.Web/
  Nebula.App.Web.Client/
Nebula.App.Test/
Nebula.Cli/
Nebula.Core/
Nebula.Habitat/
Nebula.Habitat.Test/
Nebula.Llama.Client/
Nebula.Mongo.Context/
Nebula.Postgres.Context/
Nebula.Runner/
Nebula.Services/
Nebula.Shell/
Nebula.Telemetry/
```

Projects included in `Nebula.slnx`:

- `Corona/Corona/Corona.csproj`
- `Nebula.Agent/Nebula.Agent.csproj`
- `Nebula.Agent.Test/Nebula.Agent.Test.csproj`
- `Nebula.App/Nebula.App/Nebula.App.csproj`
- `Nebula.App/Nebula.App.Shared/Nebula.App.Shared.csproj`
- `Nebula.App/Nebula.App.Web/Nebula.App.Web.csproj`
- `Nebula.App/Nebula.App.Web.Client/Nebula.App.Web.Client.csproj`
- `Nebula.App.Test/Nebula.App.Test.csproj`
- `Nebula.Cli/Nebula.Cli.csproj`
- `Nebula.Autonomy/Nebula.Autonomy.csproj`
- `Nebula.Autonomy.Test/Nebula.Autonomy.Test.csproj`
- `Nebula.Core/Nebula.Core.csproj`
- `Nebula.Habitat/Nebula.Habitat.csproj`
- `Nebula.Habitat.Test/Nebula.Habitat.Test.csproj`
- `Nebula.Llama.Client/Nebula.Llama.Client.csproj`
- `Nebula.Mongo.Context/Nebula.Mongo.Context.csproj`
- `Nebula.Postgres.Context/Nebula.Postgres.Context.csproj`
- `Nebula.Runner/Nebula.Runner.csproj`
- `Nebula.Services/Nebula.Services.csproj`
- `Nebula.Telemetry/Nebula.Telemetry.csproj`

Projects found but not included in `Nebula.slnx`:

- `Corona/Corona.Tests/Corona.Tests.csproj`
- `Corona/BlazorApp/BlazorApp/BlazorApp.csproj`
- `Corona/BlazorApp/BlazorApp.Client/BlazorApp.Client.csproj`
- `Nebula.Shell/Nebula.Shell.csproj`

Most main projects target `net10.0`. The MAUI app conditionally targets
`net10.0-android`, iOS, MacCatalyst, and Windows depending on the host OS.
No `global.json` was found during inspection; local validation used SDK `10.0.301`.

## Architecture

```mermaid
flowchart TD
    User["User"] --> UI["Blazor Web / MAUI UI"]
    UI --> State["NebulaWorkspaceState"]
    State --> Manager["Manager"]
    Manager --> Context["ConversationContextService + NebulaContextBuilder"]
    Manager --> Chat["ChatResponseService"]
    Manager --> Agent["AgentActionRunner"]

    Chat --> Llama["ILlamaClient / Ollama API"]
    Agent --> Llama
    Agent --> Safety["Command + Operation Safety"]
    Agent --> Resolver["CommandIntentParser + CommandResolver"]
    Agent --> Runner["ShellExecutor"]
    Agent --> Learning["LearningEngine"]
    Agent --> KnowledgeQuery["KnowledgeQueryService"]

    Learning --> Sources["User text / local files / URLs / manual seeds / web research"]
    Learning --> Search["Direct docs / SearXNG / Bing HTML / Brave"]
    Learning --> Knowledge["Knowledge store"]

    Context --> Memory["Conversation memory stores"]
    Manager --> Audit["Prompt + command audit stores"]
    Safety --> ML["ML.NET advisory classifier"]

    Audit --> Postgres["PostgreSQL"]
    Memory --> Postgres
    Knowledge --> Postgres
    ML --> Postgres
    Audit -.optional.-> Mongo["MongoDB"]
    Memory -.optional.-> Mongo

    Docker["Docker Compose"] --> Ollama["Ollama"]
    Docker --> PgContainer["PostgreSQL"]
    Docker --> MongoContainer["MongoDB"]
    Docker --> SearXNG["SearXNG"]
```

Primary composition roots:

- Web: `Nebula.App/Nebula.App.Web/Program.cs`
- MAUI: `Nebula.App/Nebula.App/MauiProgram.cs`
- CLI: `Nebula.Cli/Program.cs`

Primary domain abstractions:

- Interaction mode: `Nebula.Core/Interactions/UserMessage.cs`
- LLM client contracts: `Nebula.Core/LLMInterfaces.cs`
- Learning contracts: `Nebula.Core/Learning/KnowledgeInterfaces.cs`
- Command and execution contracts: `Nebula.Core/Commands`, `Nebula.Core/Execution`

## Runtime Lifecycle

### Web app startup

`Nebula.App/Nebula.App.Web/Program.cs` performs these major steps:

1. Loads `WebAuthOptions` from `Nebula:Web:AuthToken`/`NEBULA_WEB_AUTH_TOKEN`.
   Production/Staging fail fast without a token of at least 32 characters;
   Development without a token disables auth and logs a warning.
2. Registers Razor components with server interactivity and WebAssembly support.
3. Registers `ILlamaClient` as `LlamaClient`.
4. Registers runtime settings from configuration and environment variables.
5. Registers UI state, command execution, environment detection, safety classifiers,
   operation detection, command policy, operation policy, web research, learning, and
   knowledge services.
6. Registers cookie authentication, authorization with a fallback policy, and the
   local token validator.
7. Attempts a MongoDB ping. If successful, Mongo prompt/conversation stores are
   registered. If not, a no-op prompt repository is used at that stage.
8. Registers PostgreSQL services and repositories.
9. Runs `PostgresDatabaseInitializer.InitializeAsync` on startup and marks the
   shared `DatabaseInitializationState` ready (Web remains fail-fast).
10. Maps `/login` and `/logout` and exposes the auth state to the UI.
11. Maps `/api/research/search?q=...` for search diagnostics behind authorization.
12. Serves the Blazor app with authentication, authorization, antiforgery, and
    anonymous static assets.

Default launch profile URLs are in
`Nebula.App/Nebula.App.Web/Properties/launchSettings.json`:

```text
http://localhost:5166
https://localhost:7157
```

### MAUI startup

`Nebula.App/Nebula.App/MauiProgram.cs` registers the same core services for the
native shell. After `builder.Build()`, `MauiDatabaseInitializationService` starts
the PostgreSQL initialization in the background so the window can open while the
database is unavailable. The service creates a fresh scope per attempt and uses
`DatabaseInitializationRetry` with exponential backoff. `DatabaseInitializationState`
drives the banner and manual "Tentar novamente" action in
`Nebula.App.Shared/Layout/MainLayout.razor`; Web keeps its fail-fast startup and
marks the same state as ready after migrations.

### CLI startup

`Nebula.Cli/Program.cs` has two paths:

- `--train-command-safety`: train and store the ML.NET command safety classifier.
- Default: create services, run sample Chat/Agent calls, then enter a console loop.

The CLI is useful for local diagnostics and training, but it is not the primary
user-facing app.

## Execution Modes

Nebula has two explicit modes:

```csharp
public enum InteractionMode
{
    Chat = 0,
    Agent = 1
}
```

### Chat mode

Chat mode is for conversation only.

Current behavior:

- `Manager.ManageConversationAsync` routes to `ChatResponseService`.
- `NebulaContextBuilder` injects Chat-mode rules telling the model not to execute
  commands, files, tools, plans, or real tasks.
- The model response may include `<think>...</think>` blocks; `ModelResponse.Parse`
  separates reasoning from visible response.
- No command execution path is invoked.

### Agent mode

Agent mode is for real task execution.

Current behavior:

- `Manager.ManageConversationAsync` routes to `AgentActionRunner`.
- The agent receives conversation context, runtime OS/shell information, execution
  history, observations, and a strict JSON decision schema.
- Each step must produce real evidence before success is claimed.
- Unsafe, incorrect, repeated, unsupported, or approval-required actions are stopped
  or routed through policy.

The UI selector lives in `Nebula.App/Nebula.App.Shared/Pages/Chat.razor`.

## Agent Loop and Tool Execution

The agent loop is implemented by `Nebula.Agent/Application/AgentActionRunner.cs`
and `Nebula.Agent/Application/AgentActionSession.cs`.

Supported operation kinds are defined in `Nebula.Core/Operations`:

- `TerminalCommand`
- `FileWrite`
- `FileRead`
- `ScriptContent`
- `ScriptExecution`
- `ProjectScaffold`
- `PlannedPatch`
- `Migration`
- `Research`
- `Learning`
- `Chat`
- `Unknown`

The agent decision prompt expects JSON with:

- `reasoningSummary`
- `isComplete`
- `completionMessage`
- `action`

Actions can include:

- `objective`
- `command`
- `operationKind`
- `content`
- `targetPath`
- `templateId`
- `plannedFiles` (array of `{path, content}` for `PlannedPatch`; paths are relative to `targetPath`)
- `migrationAction` (`Create`/`Apply`/`List`)
- `migrationFramework` (`EfCore`/`NodeJs`)
- `migrationName` and `migrationContext`
- `migrationDryRun`
- `language`
- `workingDirectory`
- `retryJustification`
- `requiresSafetyReview`

### Terminal commands

Command execution path:

1. `OperationKindDetector` identifies command/script/file/research/learning intent.
2. `CommandIntentParser` extracts command/path intent.
3. `CommandResolver` maps natural or shell-like input to an OS-aware command.
4. `CommandPolicyEngine` and `OperationPolicyEngine` evaluate safety.
5. `CommandDeduplication` blocks repeated failing commands unless conditions changed
   or an explicit retry justification exists.
6. `ShellExecutor` runs the resolved command and captures stdout, stderr, exit code,
   timestamp, shell, and working directory.
7. Evidence is recorded on the current `ConversationTurn`.

`ShellExecutor` uses `ProcessStartInfo` with redirected stdout/stderr/stdin and
`UseShellExecute=false`. Cancellation kills the process tree. Output is read
incrementally through `InteractivePromptDetector`: when a command starts waiting
for manual input (`[y/N]`, `Press any key to continue`, `Continue?`, `Password:`,
pagers like `More?`, etc.), the process is terminated with a clear message and
exit code `-1`, telling the agent to reformulate the command non-interactively
(after a 250 ms grace period so commands that merely print a prompt can exit on
their own).

When `SandboxMode.Docker` is enabled and none of the approval override paths
apply, a `TerminalCommand` that policy would classify as `AskApproval` is routed
to `ICommandSandbox` (`DockerCommandSandbox`) instead of requesting approval:
the resolved command runs inside a disposable container with no network and no
Linux capabilities, with the workspace mounted read-write at `/workspace` and
optional memory/CPU limits; `CommandExecution.Sandboxed` marks the execution.
Only PowerShell/Bash/Sh shells are eligible; Cmd/Unknown shells, non-terminal
operations, and the manual/auto-approval flows run exactly as before. Before
running, the sandbox unwraps host shell wrappers (`powershell -Command "..."` /
`bash -c "..."`) so the inner payload runs directly inside the `pwsh`/`bash`
container shell, and translates absolute host workspace paths to `/workspace` so
commands that reference the mounted workspace can find their files in the
container.

The container runtime is resolved by `ISandboxRuntimeLocator`: `Auto` prefers
`docker` and then `podman`, while explicit `Docker`/`Podman` never falls back to
the other binary. The resolved executable is used for `run`, and Podman on Linux
mounts the workspace with `:rw,Z` for SELinux relabeling. If no runtime is found,
the sandbox fails before execution and the host command is not run. The runtime
must be available inside the process running Nebula. Native Web/CLI/MAUI resolve
it locally. Inside compose, enable the opt-in `docker-compose.sandbox.yml`:
`nebula-web` delegates to `nebula-sandbox` through
`Nebula:Sandbox:SidecarUrl`/`SidecarToken`, and the sidecar holds the container
socket and the host workspace mount. The sidecar maps its `/tmp` workspace to
`${HOME}/nebula-tmp`, validates the mapped path, and mounts that host path into
the execution container, so files created by the agent in the workspace are
visible to the sandboxed process. `NEBULA_SANDBOX_TOKEN` is required; under
Podman the sidecar runs non-root as `1000:1000` with `userns_mode=keep-id` and
`label=type:container_runtime_t`, and its `/health` endpoint probes the runtime.
Docker requires the documented user/userns/SELinux overrides. The sidecar can
control the host runtime and should still be treated as privileged. The base
compose still does not mount a socket into `nebula-web`.

Web/MAUI persist the UI selection in `sandbox_settings` per `(UserId, Workspace)`,
with the empty workspace as the user-global fallback. The server value
`Nebula:Sandbox:Mode` is also the floor: Conservative/Standard profiles cannot
disable a Docker floor, while Autonomous/Lab can. The UI keeps a
`nebula.quick-settings.v1` localStorage cache; snapshots without
`SandboxConfigured` are treated as legacy and do not override the server/env
sandbox mode.

### File reads

File reads are allowed only when policy classifies them as safe. Sensitive paths
or names such as `.env`, `.ssh`, private keys, credentials, tokens, API keys, and
password-like names are blocked as data exfiltration. Non-sensitive reads outside
the workspace are allowed automatically (read-only); reads under operating system
roots (Windows, Program Files, System32) require approval. File reads are covered
by the approval override path (manual or auto-approval) when approval is required.
The `FileRead` operation kind only needs `targetPath` (a shell command is optional),
which lets the agent inspect backups or other external directories.

### File writes and script content

Safe local writes are limited by extension and location. The current allowlist
includes `.txt`, `.md`, `.json`, `.cs`, and `.py` inside the workspace or the
controlled temp root (auto-`Allow`). PowerShell/batch/cmd script files and any
other extension outside the allowlist now require user approval on the host
instead of being silently blocked.

With `SandboxMode.Docker` enabled, file creations (plain `FileWrite` and
`PlannedPatch`) whose target path is inside the active workspace are allowed
automatically without approval, because the workspace is mounted on the sandbox
and the execution of such files is isolated in the container. Content or targets
that are still blocked even with the sandbox enabled:

- Sensitive material (`.env`, `.ssh`, `id_rsa`, credentials, tokens, API keys,
  password-like paths): `DataExfiltration`/`Block`.
- Targets outside the workspace or controlled temp roots: approval required.
- Concurrent-modification guard (file modified on disk after the run started):
  still escalated to approval (`ConcurrentModificationGuard`).

Script content is separately inspected for destructive APIs, subprocess/network
usage, prompt-injection text, and sensitive data patterns. Action paths are
normalized and rejected when they contain control characters, drive-rooted
relative paths, or separators that escape the target root; `PlannedPatchApplier`
does not fall back to the process cwd for invalid paths.

### Script execution

Script execution is automatically safe only when the script artifact was created
by the same agent session and classified as safe. Otherwise it requires approval
or is blocked according to policy.

### Research and learning

Research/learning requests are routed before the normal ReAct command loop:

- Knowledge queries such as "what do you know about..." use `KnowledgeQueryService`.
- Learning/research intents call `LearningEngine`.

### Project scaffolding

Project creation uses `OperationKind.ProjectScaffold`:

1. The planner emits a `ProjectScaffold` action with `templateId` (e.g.
   `dotnet-console`, `dotnet-api`, `python-script`, `python-package`, `node-cli`)
   and `targetPath`.
2. `ProjectScaffoldSafetyClassifier` limits targets to the workspace root or the
   controlled temp root; anything else is `NeedsApproval`.
3. `ProjectScaffolder` writes the curated template files deterministically
   (template content is code, not LLM output).
4. `ProjectStackValidator` checks that essential files were created.
5. Verification commands (build/test) are returned to the planner as the next
   steps, but they are not executed automatically.

The decision prompt also receives a workspace map summary
(`IWorkspaceMapService`), including detected stack, files, modules, test files,
dependencies, and known commands, so the planner can reuse existing structure.
For large projects the prompt instructs the planner to write a `PROJECT_SPEC.md`
before code files.

### Planned multi-file patches

Changing or creating several files in one step uses `OperationKind.PlannedPatch`:

1. The planner emits a `PlannedPatch` action with `targetPath` (the patch root)
   and `plannedFiles` (`[{path, content}]`, paths relative to the root).
2. `ExecutePlannedPatchAsync` classifies every file with `FileWriteSafetyClassifier`
   and aggregates: any blocked file blocks the whole patch, any approval-required
   file (script extensions, paths outside the allowed roots) sends the whole patch
   to review before anything is applied.
3. `PlannedPatchApplier` writes all files with roots restricted to the workspace or
   the controlled temp directory; relative paths that escape the target directory
   (`..`) or absolute paths are refused (defense in depth).
4. Evidence, artifacts per file, and an observation listing applied files are
   recorded; the approval card shows the file list in `Notes` for review.

`AgentApprovedAction` carries `PlannedFiles` so an approved patch can be replayed
without the LLM.

### Database migrations

Database schema changes use `OperationKind.Migration`:

1. The planner emits `migrationAction` (`Create`, `Apply` or `List`),
   `migrationFramework` (`EfCore` or `NodeJs`), `migrationName` for `Create`,
   and `migrationContext` when an EF Core project has multiple contexts.
2. `AgentActionRunner.ExecuteMigrationAsync` resolves the project directory,
   validates `migrationName`/`migrationContext` (letters, digits, underscores;
   no shell metacharacters), and classifies `List` as read-only.
3. `Create` and `Apply` always require a manual `AgentApprovedAction` with
   `ApprovalScope.Once`. Auto-approval, allowlists, conversation scopes and
   auto-approved categories are intentionally ignored for migrations.
4. `MigrationService` runs `dotnet ef` for EF Core and `npx knex`/`typeorm`/
   `prisma`/`sequelize` for Node.js. `DryRun` returns the planned command without
   executing it.
5. Evidence, output, and the created migration file (when available) are recorded
   on the run; the approval card hides the scope selector and states that only a
   one-time approval is accepted.

### Approval continuation and run linking

Approving an action creates a new run that replays the approved action
(`AgentRunOrchestrator.RunApprovedCommandAsync`) without calling the LLM. The
originating run is resolved from the approved step id
(`IAgentRunStore.GetRunIdByStepIdAsync`) and stored as `ParentRunId`
(`agent_runs.ParentRunId`, migration `add_agent_run_parent_run_id`). If the
continuation itself requests approval, the UI shows the new pending card and the
CLI approval loop handles up to 10 rounds per turn. The history pages
(`/agent-runs` and `/agent-run/{id}`) show a "Continuacao de Run ..." link to the
parent run. Resumed runs are linked to the run they resumed.

### Self-programming loop (DoD, timeouts, diff review, overwrite guard)

Closing a task uses a deterministic Definition of Done:

1. When `Nebula:RequireDeterministicVerification` is true (default), completion is
   only accepted after `DeterministicVerificationService` verifies the workspace
   (build/test commands selected by stack). Setting it to false skips the gate.
2. If the detected stack declares a lint/format command (`WorkspaceStack.LintCommand`),
   the lint check runs after a successful build/test: `.NET` uses
   `dotnet format --verify-no-changes --no-restore` and Node uses `npm run lint`
   when a `lint` script exists in `package.json`. A failing lint check fails the
   DoD with a clear message; the agent can then fix formatting with `dotnet format`
   (explicitly allowed by the deterministic command classifier).
3. `CommandTimeoutSeconds` (terminal commands) and `ScriptTimeoutSeconds` (script
   execution) bound runtime when set; both default to `0` (no timeout), so weak
   machines can run long builds and scripts. A configured timeout produces a clear
   failure, records evidence with exit code `-1`, and the agent can retry.
4. After the run, `IGitDiffService` (`GitDiffService`, read-only git commands
   outside the safety pipeline) appends `## Diff do working tree`,
   `## Arquivos alterados no working tree`, and a warning section listing files
   changed outside the agent's action to the `FinalReport`.
5. `ConcurrentModificationGuard` compares each write target against
   `session.RunStartedUtc`: if a file existed before the run and was modified on
   disk after the run started (and was not created by the agent this run), the
   write is escalated to approval instead of silently overwriting. It applies to
   file writes, script content, and planned patches.
6. When the DoD gate fails, the failure observation goes back to the agent so it
   can repair (build/test fix loop). `MaxVerificationRetries` caps consecutive
   verification failures (default 2; `0` = rely on the step retry limit only);
   exceeding it fails the run with a clear message.

## Safety Model

Safety is layered. Do not bypass these layers.

### Request-level validation

`ActionRequestValidator` blocks obviously unsafe or disallowed user requests before
planning. It detects destructive system operations, malware/credential-theft terms,
and missing runtime environment information.

### Deterministic command classifier

`DeterministicCommandClassifier` is the first and most important command classifier.

It blocks or escalates:

- Remote script execution such as `curl ... | sh` or `iwr ... | iex`.
- Catastrophic delete, disk format, system wipe, and policy bypass patterns.
- Sensitive data access.
- Package installs.
- Network access.
- Privileged commands.
- Persistent services and background process changes.
- Global environment/PATH changes.
- Unknown local binaries.
- Broad destructive operations outside known build artifacts.

It allows a narrow set of read-only and controlled local operations, including
simple directory listing, location commands, safe `dotnet build`/`dotnet test`/
`dotnet format`, simple Python scripts, and safe writes in allowed locations.

### ML.NET command classifier

`MlNetCommandClassifier` is advisory only.

Current policy:

- The classifier first tries the active PostgreSQL model artifact.
- It falls back to a configured or default zip file.
- If no model exists, it returns `Unknown` and logs a warning.
- ML predictions never authorize or block execution by themselves.
- Non-deterministic classifications are escalated to `AskApproval`.

Training command:

```powershell
dotnet run --project Nebula.Cli/Nebula.Cli.csproj -- --train-command-safety
```

Useful training environment variables:

- `POSTGRES_CONNECTION`
- `COMMAND_SAFETY_TRAINING_DATA`
- `COMMAND_SAFETY_MODEL`
- `COMMAND_SAFETY_MODEL_VERSION`

Default training data:

```text
Nebula.Services/Safety/Training/command-training-data.csv
```

### Policy engines

- `CommandPolicyEngine` evaluates terminal command classifications.
- `OperationPolicyEngine` evaluates terminal, file, script, research, and learning
  operation classifications.
- Safe deterministic high-confidence operations may be allowed.
- Unknown, risky, network, install, privileged, destructive, and non-deterministic
  cases require approval or are blocked.

## LLM and Ollama Integration

The current LLM implementation is `Nebula.Llama.Client/LlamaClient.cs`.

Defaults:

- Generate URL: `http://localhost:11434/api/generate`
- Model: `deepseek-r1:7b`
- Timeout: none; requests run until completion or cancellation

Environment/config inputs:

- `LLAMA_URL`
- `LLAMA_MODEL`
- `OLLAMA_MODEL`
- `LEARNING_MODEL`

The client:

- Sends streaming requests to Ollama's `/api/generate`.
- Parses streaming `response` and `thinking` fragments.
- Retries without `think` when the model rejects thinking.
- Uses JSON format hints for command planning prompts.
- Uses low-temperature JSON options for planner-style responses.
- Reads model tags from `/api/tags`.
- Pulls models through `/api/pull`.

Runtime telemetry:

- `LlamaRuntimeTelemetryService` prefers `ITelemetrySource` (`HttpTelemetrySource`,
  sidecar URL from `NEBULA_TELEMETRY_URL`) and falls back to local probing.
- `HostHardwareProbe` reads CPU/memory from `/proc`, GPUs from
  `/proc/driver/nvidia`, `/sys/class/drm`, and `nvidia-smi` when available, and
  disks from the host root (including the host `/var` data mount).
- The `Nebula.Telemetry` sidecar exposes `/snapshot` and `/health`; it reads
  host `/proc`, `/sys`, and host root read-only. Docker/Podman stats are optional
  and only the sidecar receives a socket (when configured).
- NVIDIA is the validated sidecar path; AMD/Intel GPU utilization/VRAM is not
  confirmed beyond device/sysfs discovery.

No alternative LLM provider abstraction beyond `ILlamaClient` was found. Adding
a non-Ollama provider currently requires an implementation and DI changes in the
web, MAUI, CLI, and tests.

## Persistence

### PostgreSQL

PostgreSQL is the primary durable store in current application composition.

Relevant files:

- `Nebula.Postgres.Context/PostgresContext.cs`
- `Nebula.Postgres.Context/PostgresDatabaseInitializer.cs`
- `Nebula.Postgres.Context/PostgresContextFactory.cs`
- `Nebula.Postgres.Context/Migrations/`

Current tables include:

- `requests`
- `commands`
- `command_verifications`
- `conversation_messages`
- `conversation_states`
- `knowledge_items`
- `knowledge_sources`
- `knowledge_facts`
- `knowledge_experiments`
- `fetched_page_cache`
- `ml_model_artifacts`
- `workspace_memory` (unique `{workspace, kind, key}`)
- `user_memory` (unique `{userId, kind, key}`, migração `add_user_memory`)
- `sandbox_settings` (unique `{userId, workspace}`, migração `add_sandbox_settings`; `workspace = ''` is the user-global fallback)
- `nebula_credentials` (unique `{userId, reference}` and `{userId, name}`, migração `add_nebula_credentials`; ciphertext only)
- `nebula_feedback` (migration `add_phase18_epistemics`; feedback audit trail per user/target)
- `knowledge_facts.ClaimKind` and `knowledge_experiments` hypothesis/variables/environment/procedure/result/reproducibility/conclusion/isolated columns (migration `add_phase18_epistemics`)

`PostgresDatabaseInitializer` contains compatibility logic for older baseline
tables and then runs EF migrations. Treat migrations as the authoritative schema.

### MongoDB

MongoDB support exists for prompt and conversation storage:

- `Nebula.Mongo.Context/MongoContext.cs`
- prompt request repository
- conversation memory repository

The web app registers Mongo stores only if it can ping the configured MongoDB
server. Several comments still say prompt storage is Mongo-specific, but the
current app also uses PostgreSQL and composite repositories. Treat those comments
as outdated.

### Composite stores

Composite prompt and conversation repositories can write to multiple stores and
read from the first store that returns data. Tests cover failure tolerance.

## Research and Learning

Research and learning contracts are in:

```text
Nebula.Core/Learning/KnowledgeInterfaces.cs
```

Main implementation files are in:

```text
Nebula.Services/Learning/
Nebula.Agent/Application/LearningEngine.cs
```

### Search providers

Implemented providers:

- `DirectDocumentationProvider`
- `SearXngSearchProvider`
- `BingHtmlSearchProvider`
- `BraveWebResearchService`
- `FreeSearchProvider`
- `ConfigurableSearchProvider`

Default/free behavior:

1. Prefer direct documentation references when available.
2. Otherwise use the web search orchestrator.
3. The orchestrator can query SearXNG and Bing HTML.
4. Results are deduplicated by URL and ordered by score.

Brave requires an API key. The default free path does not require Brave, SerpAPI,
Tavily, or another paid search API.

### Page fetching and extraction

`CachedPageFetcher`:

- Allows only public HTTP/HTTPS URLs.
- Blocks localhost, loopback, and private IP addresses.
- Limits HTML payloads.
- Uses fetched page cache when configured.
- Applies per-domain rate limiting.

`HtmlContentExtractor` removes common navigation/layout elements and keeps visible
text plus selected code blocks.

### Learning pipeline

`LearningOrchestrator` collects source documents from:

- User-provided text.
- Explicit local files.
- Explicit URLs.
- Manual seeds.
- Fake research providers used by tests.
- Web research providers.

It then:

1. Extracts candidate knowledge drafts.
2. Classifies domain/kind/risk.
3. Scores source quality and safety.
4. Deduplicates by normalized source key and content.
5. Stores knowledge items, sources, facts, and experiments.

Important limitation: current experiments are source-only. `SafeExperimentRunner`
exists but is not currently called by `LearningOrchestrator` in the active path.
Do not claim that learned commands are automatically executed for validation.

### Knowledge querying

Knowledge queries are handled by `KnowledgeQueryService` and can answer from the
knowledge store without calling the LLM when a matching item exists.

## UI Applications

### Shared UI

`Nebula.App/Nebula.App.Shared/Pages/Chat.razor` contains the primary chat/agent UI.

Features visible in current UI code/tests:

- Chat/Agent mode selector.
- Prompt submit and cancellation.
- Response and reasoning display.
- Execution events and command details.
- Approval button for pending commands.
- Learning source file/site input.
- Quick settings for language, research provider, model, and GPU preferences.

`Nebula.App/Nebula.App.Shared/State/NebulaWorkspaceState.cs` owns in-memory UI
turns and quick settings persisted to browser local storage under:

```text
nebula.quick-settings.v1
```

### Web app

The web app project is:

```text
Nebula.App/Nebula.App.Web/Nebula.App.Web.csproj
```

It hosts server-side Razor components and the WebAssembly client output.

### MAUI app

The MAUI app project is:

```text
Nebula.App/Nebula.App/Nebula.App.csproj
```

It references the shared UI and the same core agent services.

## Configuration and Environment

Configuration is read from `appsettings*.json`, environment variables, and the
standard .NET configuration system.

Do not commit real secrets. `.env.example` is safe reference material; `.env` may
contain local secrets and should be treated carefully.

| Key | Purpose | Default/notes |
| --- | --- | --- |
| `LLAMA_URL` | Ollama generate endpoint | `http://localhost:11434/api/generate` |
| `LLAMA_MODEL` | Main LLM model | Falls back with `OLLAMA_MODEL` to `deepseek-r1:7b` |
| `OLLAMA_MODEL` | Docker/Ollama primary model | `deepseek-r1:7b` in compose/example |
| `OLLAMA_MODELS` | Extra comma-separated models for startup script | Startup script is mounted but not active by default in compose |
| `LEARNING_MODEL` | Optional model for learning extraction | Falls back to effective main model |
| `MONGO_CONNECTION` | MongoDB connection string | Dev default in code points to local container credentials |
| `MONGO_DATABASE` | Mongo database name | `nebula` |
| `POSTGRES_CONNECTION` | PostgreSQL connection string | Dev default in code points to local container credentials |
| `WebResearch:Provider` / `WebResearch__Provider` | Research provider selector | `Free` |
| `WebResearch:AllowedHosts` / `WebResearch__AllowedHosts` | Optional comma/semicolon-separated host allowlist for outbound research and the `research` tool (subdomains allowed) | Empty (any public host) |
| `WebResearch:BlockedHosts` / `WebResearch__BlockedHosts` | Hosts blocked before any research request | Empty |
| `WebResearch:ApiKey` / `WebResearch__ApiKey` | Brave API key when provider is Brave | Secret |
| `WebResearch:MaxResults` | Search result limit | Default options use 5; appsettings/example commonly use 10 |
| `WebResearch:TimeoutSeconds` | Search timeout | 20 |
| `WebResearch:CacheDays` | Fetched page cache lifetime | 7 |
| `WebResearch:RateLimitMilliseconds` | Per-domain fetch delay | 1000 |
| `Research:SearXng:Enabled` | Enable SearXNG provider | true |
| `Research:SearXng:BaseUrl` | SearXNG base URL | `http://localhost:8080` locally; compose web service uses `http://searxng:8080` |
| `Research:SearXng:Language` | Search language | `pt-BR` |
| `Research:SearXng:SafeSearch` | SearXNG safe search level | 1 |
| `Research:SearXng:Categories` | SearXNG categories | `general` |
| `Nebula:ResponseLanguageCode` | Response language code | Runtime setting |
| `Nebula:ResponseLanguageName` | Response language name | Runtime setting |
| `Nebula:AutoApproveCommands` | Auto-approve approval-required commands | Development-only safety-sensitive setting |
| `Nebula:RequireDeterministicVerification` | DoD gate: require deterministic build/test verification before completion | true (env: `NEBULA_REQUIRE_DETERMINISTIC_VERIFICATION`) |
| `Nebula:CommandTimeoutSeconds` | Max runtime for terminal commands before kill + retry | 0 = no timeout, default (env: `NEBULA_COMMAND_TIMEOUT_SECONDS`) |
| `Nebula:ScriptTimeoutSeconds` | Max runtime for script executions before kill + retry | 0 = no timeout, default (env: `NEBULA_SCRIPT_TIMEOUT_SECONDS`) |
| `Nebula:MaxVerificationRetries` | Repair loop limit: consecutive DoD verification failures allowed before failing the run | 2 (env: `NEBULA_MAX_VERIFICATION_RETRIES`; 0 = no dedicated limit) |
| `Nebula:MaxConsecutiveErrorRetries` | Max consecutive retries for the same error signature before escalation | 3 (env: `Nebula__MaxConsecutiveErrorRetries`) |
| `Nebula:LlmTimeoutSeconds` | Obsolete/ignored; LLM requests have no timeout | Removed |
| `Nebula:LlmLoadTimeoutSeconds` | Obsolete/ignored; model load/warm-up has no timeout | Removed |
| `Nebula:Web:AuthToken` | Web local operator token (at least 32 characters) | Empty (env: `NEBULA_WEB_AUTH_TOKEN`; required by compose) |
| `NEBULA_WEB_AUTH_TOKEN` | Web local operator token; Development without it disables auth, Production/Staging fails fast | Empty |
| `NEBULA_WEB_BIND` / `NEBULA_WEB_PORT` | Compose bind address and published web port | `127.0.0.1` / `8081` |
| `NEBULA_DB_INIT_MAX_ATTEMPTS` | Postgres initialization attempts per cycle in MAUI, Web and CLI | 5 (clamped 1..20) |
| `NEBULA_DB_INIT_INITIAL_DELAY_MS` | Initial retry delay for Postgres initialization | 1000 (clamped 100..60000) |
| `NEBULA_DB_INIT_MAX_DELAY_MS` | Maximum exponential backoff delay for Postgres initialization | 30000 (clamped 100..300000) |
| `Nebula:EnableResultValidation` | Enable LLM validation of action evidence and safety-checked corrective retries | true (env: `Nebula__EnableResultValidation`) |
| `Nebula:EnableEnvironmentValidation` | Enable advisory checks for required tools before command execution | true (env: `Nebula__EnableEnvironmentValidation`) |
| `Nebula:SmokeTest:Enabled` | Run smoke tests on detected explicit web app URLs before accepting completion | true (env: `Nebula__SmokeTest__Enabled`; MAUI env: `NEBULA_SMOKE_TEST_ENABLED`) |
| `Nebula:SmokeTest:TimeoutSeconds` | Timeout per smoke test URL | 10 (env: `Nebula__SmokeTest__TimeoutSeconds`; MAUI env: `NEBULA_SMOKE_TEST_TIMEOUT_SECONDS`) |
| `Nebula:Screenshot:Enabled` | Capture baseline/current/diff screenshots after frontend changes | true (env: `Nebula__Screenshot__Enabled`; MAUI env: `NEBULA_SCREENSHOT_ENABLED`) |
| `Nebula:Screenshot:DiffThresholdPercent` | Pixel difference percentage that marks a visual change | 0.1 (env: `Nebula__Screenshot__DiffThresholdPercent`; MAUI env: `NEBULA_SCREENSHOT_DIFF_THRESHOLD`) |
| `Nebula:Screenshot:CaptureDelayMs` | Wait after page load before capturing | 1000 (env: `Nebula__Screenshot__CaptureDelayMs`; MAUI env: `NEBULA_SCREENSHOT_CAPTURE_DELAY_MS`) |
| `Nebula:Screenshot:MaskSelectors` | CSS selectors masked in screenshots | `input[type=password]`, `[data-nebula-secret]` (config-bound list) |
| `Nebula:Voice:Enabled` | Enable the voice interaction foundation; local providers are preferred | false (env: `NEBULA_VOICE_ENABLED`) |
| `Nebula:Voice:Language` | Default speech language | `pt-BR` (env: `NEBULA_VOICE_LANGUAGE`) |
| `Nebula:Voice:VoiceName` | Optional preferred TTS voice | Empty (env: `NEBULA_VOICE_NAME`) |
| `Nebula:Voice:AllowExternalCalls` | Allow non-local STT/TTS providers | false (env: `NEBULA_VOICE_ALLOW_EXTERNAL_CALLS`) |
| `Nebula:Voice:AutoSpeakResponses` | UI preference reserved for automatic speech of responses | false (env: `NEBULA_VOICE_AUTO_SPEAK`) |
| `Nebula:Voice:MaxUtteranceSeconds` | Maximum utterance length for future engines | 60, clamped 1..600 (env: `NEBULA_VOICE_MAX_UTTERANCE_SECONDS`) |
| `Nebula:Voice:TextToSpeechCommand` | Local TTS executable used by `EspeakTextToSpeechProvider` | `espeak-ng` (env: `NEBULA_VOICE_TTS_COMMAND`) |
| `Nebula:Voice:SpeechToTextCommand` | Local STT executable (`whisper-cli`, then `whisper`/`main` fallback) | `whisper-cli` (env: `NEBULA_VOICE_STT_COMMAND`) |
| `Nebula:Voice:SpeechToTextModelPath` | Local Whisper.cpp model required for STT | Empty (env: `NEBULA_VOICE_STT_MODEL`) |
| `Nebula:Perception:OcrCommand` / `OcrLanguage` | Local OCR executable and language list for image perception | `tesseract` / `por+eng` (env: `NEBULA_PERCEPTION_OCR_COMMAND`, `NEBULA_PERCEPTION_OCR_LANGUAGE`) |
| `Nebula:Perception:TimeoutSeconds` | Timeout for local OCR/extraction | 30, clamped 1..300 (env: `NEBULA_PERCEPTION_TIMEOUT_SECONDS`) |
| `Nebula:Perception:MaxFileBytes` / `MaxExtractedCharacters` / `MaxRelatedFiles` | Perception size/output/related-file limits | 10 MB / 20,000 / 5 |
| `Nebula:Voice:ProviderTimeoutSeconds` | Timeout for a local voice provider process | 30, clamped 1..300 (env: `NEBULA_VOICE_PROVIDER_TIMEOUT_SECONDS`) |
| `Nebula:Computer:Enabled` | Route terminal/script execution through the isolated Nebula computer when the sandbox is disabled | false (env: `Nebula__Computer__Enabled`) |
| `Nebula:Computer:RootPath` | Root for the per-user virtual computer (`home`/`projects`/`tmp`/`config`); defaults to `%TEMP%/nebula-computer` and cannot be a filesystem root or the user home | Empty (env: `Nebula__Computer__RootPath`) |
| `Nebula:Computer:AllowExternalWorkspaceMounts` | Allow mounting an explicitly requested host workspace even when it does not exist yet | false (env: `Nebula__Computer__AllowExternalWorkspaceMounts`) |
| `Nebula:Computer:DefaultProfile` | Default computer profile: `ReadOnly`, `IsolatedLab`, `AuthorizedWorkspace`, `ExternalOperation` | `IsolatedLab` (env: `Nebula__Computer__DefaultProfile`) |
| `Nebula:Credentials:Enabled` / `Nebula:Credentials:Key` | Enable the encrypted credential vault and provide a base64 32-byte AES key | Disabled when no key; env: `NEBULA_CREDENTIALS_ENABLED`, `NEBULA_CREDENTIAL_KEY` |
| `Nebula:Integrations:Calendar:Enabled` | Opt in to the local-only calendar connector | false (env: `NEBULA_CALENDAR_ENABLED`) |
| `Nebula:Integrations:Calendar:Scopes` | Calendar scopes granted to the connector | `calendar.read,calendar.write` (env: `NEBULA_CALENDAR_SCOPES`) |
| `Nebula:Sandbox:Mode` | Server sandbox floor/initial mode for approval-required terminal commands (`Disabled`/`Docker`); UI may opt in when Disabled, but Conservative/Standard cannot disable a Docker floor | `Disabled` (Web/CLI env: `Nebula__Sandbox__Mode`; MAUI env: `NEBULA_SANDBOX_MODE`) |
| `Nebula:Sandbox:Runtime` | Container runtime preference (`Auto`/`Docker`/`Podman`); Auto prefers Docker, then Podman, and explicit values do not fall back | `Auto` (Web/CLI env: `Nebula__Sandbox__Runtime`; MAUI env: `NEBULA_SANDBOX_RUNTIME`) |
| `Nebula:Sandbox:Image` | Sandbox container image | `mcr.microsoft.com/powershell:lts` (Web/CLI env: `Nebula__Sandbox__Image`; MAUI env: `NEBULA_SANDBOX_IMAGE`) |
| `Nebula:Sandbox:MemoryLimitMb` | Optional sandbox memory limit in MB (0 = no limit) | 0 (Web/CLI env: `Nebula__Sandbox__MemoryLimitMb`; MAUI env: `NEBULA_SANDBOX_MEMORY_LIMIT_MB`) |
| `Nebula:Sandbox:CpuLimit` | Optional sandbox CPU limit (0 = no limit) | 0 (Web/CLI env: `Nebula__Sandbox__CpuLimit`; MAUI env: `NEBULA_SANDBOX_CPU_LIMIT`) |
| `Nebula:Sandbox:SidecarUrl` | Optional sidecar base URL; when set, Web/CLI delegate sandbox runs instead of using a local runtime | Empty (env: `Nebula__Sandbox__SidecarUrl`; compose override uses `http://nebula-sandbox:8091`) |
| `Nebula:Sandbox:SidecarToken` | Shared token sent to the sidecar | Empty (env: `Nebula__Sandbox__SidecarToken`; compose uses `NEBULA_SANDBOX_TOKEN`) |
| `Nebula:PullRequest:GitHubToken` | GitHub token used server-side for PR creation | Empty (env: `Nebula__PullRequest__GitHubToken`) |
| `Nebula:PullRequest:GitLabToken` | GitLab token used server-side for MR creation | Empty (env: `Nebula__PullRequest__GitLabToken`) |
| `Nebula:PullRequest:GitLabProjectId` | Optional GitLab project id/path override | Empty (env: `Nebula__PullRequest__GitLabProjectId`) |
| `Nebula:PullRequest:DefaultTargetBranch` | Default target branch shown in the PR card | `main` (env: `Nebula__PullRequest__DefaultTargetBranch`) |
| `Nebula:PullRequest:PushBranchIfNeeded` | Push the source branch automatically before opening the PR | true (env: `Nebula__PullRequest__PushBranchIfNeeded`) |
| `NEBULA_SANDBOX_TOKEN` | Shared token for the compose sidecar and `nebula-web` | Required by `docker-compose.sandbox.yml` |
| `NEBULA_SANDBOX_USER` / `NEBULA_SANDBOX_USERNS_MODE` / `NEBULA_SANDBOX_SECURITY_OPT` | Compose sidecar identity, user namespace, and SELinux option | `1000:1000` / `keep-id` / `label=type:container_runtime_t` (Docker: `0:0` / `host` / `label=disable`) |
| `Nebula:Autonomy:Enabled` | Worker process starts the autonomy loop; persisted settings still gate work | true in CLI `--autonomy-worker`/compose profile (env: `Nebula__Autonomy__Enabled`) |
| `Nebula:Autonomy:PollIntervalSeconds` | Idle worker poll interval | 15 (env: `Nebula__Autonomy__PollIntervalSeconds`; compose `NEBULA_AUTONOMY_POLL_SECONDS`) |
| `Nebula:Autonomy:LeaseDurationSeconds` | Job lease before abandoned recovery | 120 (env: `Nebula__Autonomy__LeaseDurationSeconds`) |
| `Nebula:Autonomy:MaxStepsPerRun` | Agent step cap per autonomy job | 30 (env: `Nebula__Autonomy__MaxStepsPerRun`) |
| `Nebula:Autonomy:WorkerId` | Unique lease owner, up to 128 characters | Generated per instance (env: `Nebula__Autonomy__WorkerId`) |
| `Nebula:Autonomy:HeartbeatIntervalSeconds` | Ceiling for active polling and queue admission | 20, at most half the lease |
| `Nebula:Autonomy:RunPollIntervalSeconds` | Active run polling interval | 3, at most the heartbeat interval |
| `NEBULA_AUTONOMY_USER` | Owner used by the compose autonomy worker | `default` |
| `NEBULA_AUTONOMY_PROFILE` | `AutonomyProfile` defaults for the compose worker | `Standard` |
| `NEBULA_TELEMETRY_URL` | Web/MAUI sidecar base URL | Empty disables sidecar; compose uses `http://nebula-telemetry:8090` |
| `TELEMETRY_PROC_ROOT` | Sidecar host `/proc` mount | `/host/proc` in compose |
| `TELEMETRY_SYS_ROOT` | Sidecar host `/sys` mount | `/host/sys` in compose |
| `TELEMETRY_HOST_ROOT` | Sidecar host root mount | `/host/root` in compose |
| `TELEMETRY_DOCKER_SOCKET` | Optional Docker/Podman Unix socket for container stats | Empty disables Docker stats; never mounted into `nebula-web` |
| `TELEMETRY_INTERVAL_MS` | Sidecar sampling interval | 1000 |
| `OLLAMA_CONTAINER_NAME` | Container name used for Ollama container stats | `ollama` |
| `COMMAND_SAFETY_TRAINING_DATA` | Command safety CSV path | `Nebula.Services/Safety/Training/command-training-data.csv` |
| `COMMAND_SAFETY_MODEL` | Optional fallback ML model path | Used by trainer/classifier fallback |
| `COMMAND_SAFETY_MODEL_VERSION` | Optional trained model version | Timestamp fallback |
| `KNOWLEDGE_CLASSIFIER_MODEL` | Optional knowledge classifier model path | Used by knowledge classifier path if configured |
| `OLLAMA_PORT` | Compose-published Ollama port | 11434 |
| `MONGODB_PORT` | Compose-published MongoDB port | 27017 |
| `MONGODB_PASSWORD` | Compose MongoDB root password | Secret |
| `POSTGRES_PORT` | Compose-published PostgreSQL port | 5432 |
| `POSTGRES_USER` | Compose PostgreSQL user | `postgres` in example |
| `POSTGRES_PASSWORD` | Compose PostgreSQL password | Secret |
| `POSTGRES_DB` | Compose PostgreSQL database | `nebula` |
| `SEARXNG_PORT` | Compose-published SearXNG port | 8080 |
| `SEARXNG_BASE_URL` | SearXNG advertised base URL | `http://localhost:8080/` |
| `SEARXNG_SECRET` | SearXNG secret | Compose generates one at runtime if absent |
| `OLLAMA_ACCELERATION_MODE` | GPU/CPU mode label | `cpu`, `nvidia-cuda`, `amd-rocm`, `intel-vulkan` |
| `OLLAMA_GPU_VENDOR` | GPU vendor label | `CPU`, `NVIDIA`, `AMD`, `INTEL` |
| `OLLAMA_VULKAN` | Intel Vulkan flag | Used by Intel compose override |

Environment names with double underscores are the .NET environment-variable form
of colon-separated configuration keys.

## Docker and Local Services

`docker-compose.yml` defines these active services:

- `ollama`
- `mongodb`
- `postgres`
- `searxng`
- `nebula-telemetry`
- `nebula-web`

`nebula-web` builds and runs the web app container on
`${NEBULA_WEB_BIND:-127.0.0.1}:${NEBULA_WEB_PORT:-8081}` and requires
`NEBULA_WEB_AUTH_TOKEN`. `nebula-telemetry` is the host telemetry sidecar; it
mounts host `/proc`, `/sys`, and `/` read-only, has no
public port, and is reached by the web container through
`NEBULA_TELEMETRY_URL=http://nebula-telemetry:8090`. Docker/Podman stats are
optional and only the sidecar receives a socket when configured. `docker compose
up -d` (with `NEBULA_WEB_AUTH_TOKEN` set) starts the services (validated under
Podman rootless; SearXNG bind mounts use the Compose `:Z` flag).

`docker-compose.sandbox.yml` adds the optional `nebula-sandbox` service. It is
not part of the base stack; start it with
`docker compose -f docker-compose.yml -f docker-compose.sandbox.yml up -d`.
The sidecar mounts `${HOME}/nebula-tmp:/tmp:z` and the socket selected by
`NEBULA_SANDBOX_SOCKET` (default rootless Podman), requires
`NEBULA_SANDBOX_TOKEN`, and is reached only on the compose network. Under Podman
it runs as `NEBULA_SANDBOX_USER=1000:1000` with
`NEBULA_SANDBOX_USERNS_MODE=keep-id` and
`NEBULA_SANDBOX_SECURITY_OPT=label=type:container_runtime_t`; the compose
healthcheck calls `/health`, which probes the runtime. For Docker, set
`NEBULA_SANDBOX_RUNTIME=Docker`,
`NEBULA_SANDBOX_SOCKET=/var/run/docker.sock`, `NEBULA_SANDBOX_USER=0:0`,
`NEBULA_SANDBOX_USERNS_MODE=host`, and
`NEBULA_SANDBOX_SECURITY_OPT=label=disable`. Treat the sidecar as privileged
because it can control the host container runtime.

Validation result on 2026-06-22, 2026-10-24, 2026-10-29, and 2026-10-30:

- `docker compose config` (and `podman-compose config`) succeeded with the base
  compose file and all three GPU overrides.
- `podman build -f Nebula.Telemetry/Dockerfile --target telemetry` succeeded and
  the sidecar returned CPU, memory, NVIDIA/Intel GPU discovery, and host `/var`
  disk data from `/snapshot` under Podman rootless.
- The NVIDIA sidecar target (`telemetry-nvidia`) has not been built or run yet;
  verify the CUDA base tag and `gpus: all` support on the host.
- `podman build -f Nebula.Sandbox/Dockerfile -t nebula-sandbox:test .` succeeded
  on 2026-10-29. On 2026-10-30 the image was rebuilt and the compose sidecar ran
  non-root (`1000:1000`, `userns_mode=keep-id`) with
  `label=type:container_runtime_t`; its compose healthcheck reported healthy,
  `/run` returned `run-ok`, and `sidecar-hardened` was written back to the host
  workspace. The Docker CLI path was also exercised with
  `SANDBOX_RUNTIME=Docker` against Podman's Docker-compatible API: `/health`
  reported `docker`, `/run` returned `docker-cli-ok`, and `docker-cli-hardened`
  was written to the host. A real Docker daemon is still absent on this host,
  so that path remains unvalidated.
- `docker build -f Nebula.App/Nebula.App.Web/Dockerfile --target build ...` could
  not be validated when the Docker engine was unavailable.

Important Docker notes:

- `ollama-start.sh` can pull/warm models, but the compose `entrypoint` that would
  invoke it is commented out. The script is mounted but not active by default.
- SearXNG settings live in `docker/searxng/settings.yml`.
- GPU overrides are separate compose files:
  - `docker-compose.nvidia.yml`
  - `docker-compose.amd.yml`
  - `docker-compose.intel.yml`

Example service commands:

```powershell
docker compose config
docker compose up -d
docker compose logs -f
docker compose down
docker compose up -d searxng
```

NVIDIA example:

```powershell
docker compose -f docker-compose.yml -f docker-compose.nvidia.yml up -d
```

AMD and Intel profiles are present, but verify host drivers/devices before relying
on them.

## Build, Test, and Run Commands

Run commands from the repository root, always inside the sandbox described in the
[Mandatory Sandbox Directive](#mandatory-sandbox-directive) (for example,
`toolbox run -c dotnet-dev -- bash -c '<command>'`). The command payloads below
must not be executed directly on the host.

### Restore

```powershell
dotnet restore Nebula.slnx
```

Validation result on 2026-06-22: passed.

### Build

```powershell
dotnet build Nebula.slnx --no-restore
```

Validation result on 2026-06-22: timed out after about 184 seconds without a useful
diagnostic. Targeted builds below passed.

Validation result on 2026-08-04: full solution build succeeded with 0 warnings and
0 errors.

Validation result on 2026-10-14 (toolbox, .NET SDK 10.0.111): full solution
build succeeded, including `Nebula.App` for `net10.0-android`, after installing
Java 17 and Android SDK dependencies. In the toolbox, pass both SDK paths to
MSBuild explicitly:

```bash
dotnet build Nebula.slnx --no-restore -v minimal \
  -p:JavaSdkDirectory="$HOME/.local/jdk-17" \
  -p:AndroidSdkDirectory="$ANDROID_HOME"
```

Integration validation on 2026-10-25 (container, .NET SDK 10.0.401):
`Nebula.Agent.Test` 616 passed, `Nebula.App.Test` 22 passed; `Nebula.Agent`,
`Nebula.App.Web`, `Nebula.App.Web.Client`, `Nebula.Cli`, and `Nebula.Telemetry`
build successfully. The full `Nebula.slnx` build still requires the
`maui-android` workload, Java 17, and the Android SDK on Linux; CI installs them.

The earlier 2026-10-14 run passed 569 `Nebula.Agent.Test`, 19 `Nebula.App.Test`,
and 41 `Corona.Tests` tests (629 total).

Linux builds that include `Nebula.App` require the `maui-android` .NET workload,
Java 17, and an Android SDK. CI installs these prerequisites explicitly. On a
local Linux machine, `XA5300` means the Android SDK path is missing; install the
Android SDK and configure `ANDROID_HOME` before treating the MAUI target as
validated. The web, CLI, and test projects can be built independently without
that mobile SDK. After installing Java and the Android command-line tools, the
SDK dependencies can be prepared with:

```bash
dotnet build Nebula.App/Nebula.App/Nebula.App.csproj -t:InstallAndroidDependencies \
  -f net10.0-android -p:AndroidSdkDirectory="$ANDROID_HOME" \
  -p:JavaSdkDirectory="$JAVA_HOME" -p:AcceptAndroidSDKLicenses=True
```

```powershell
dotnet build Nebula.Agent.Test/Nebula.Agent.Test.csproj --no-restore -v minimal
dotnet build Nebula.App/Nebula.App.Web/Nebula.App.Web.csproj --no-restore -v minimal
```

Validation result on 2026-06-22:

- `Nebula.Agent.Test` build passed with 0 warnings and 0 errors.
- `Nebula.App.Web` build passed with 0 warnings and 0 errors.

### Tests

Main solution tests:

```powershell
dotnet test Nebula.Agent.Test/Nebula.Agent.Test.csproj --no-build -v minimal
dotnet test Nebula.App.Test/Nebula.App.Test.csproj -v minimal
dotnet test Nebula.Autonomy.Test/Nebula.Autonomy.Test.csproj -v minimal
dotnet test Nebula.App.Web.Test/Nebula.App.Web.Test.csproj -v minimal
```

Submodule tests outside `Nebula.slnx`:

```powershell
dotnet test Corona/Corona.Tests/Corona.Tests.csproj -v minimal
```

Validation result on 2026-06-22:

- `Nebula.Agent.Test`: 223 passed, 0 failed.
- `Nebula.App.Test`: 8 passed, 0 failed.
- `Corona.Tests`: 37 passed, 0 failed.

Validation result on 2026-10-31:

- `Nebula.Agent.Test`: 685 passed, 0 failed.
- `Nebula.App.Test`: 32 passed, 0 failed.
- `Nebula.App.Web` built successfully (pre-existing NU1903 warnings remain).
- `Nebula.App` (`net10.0-android`) built successfully with
  `-p:JavaSdkDirectory="$HOME/.local/jdk-17"` and
  `-p:AndroidSdkDirectory="$ANDROID_HOME"`; manual emulator/device validation of
  the DB banner is still pending.
- `dotnet build Nebula.slnx --no-restore` with the same Java/Android properties
  succeeded with 0 errors (2 pre-existing NU1903 warnings).

Validation result on 2026-11-01:

- `Nebula.App.Web.Test`: 24 passed, 0 failed (auth options, token validation,
  login page, antiforgery rejection, UI/API/`/_blazor` protection, cookie flags,
  return-url normalization, logout, fallback policy, disabled-auth mode).
- `Nebula.App.Web` and `Nebula.App.Web.Test` build successfully after updating
  WebAssembly packages to `10.0.13`.
- Kestrel smoke (Development, local Postgres): unauthenticated `/` redirects to
  `/login`, `/auth.css` is anonymous, API returns 401, valid login redirects to
  `/` and sets `nebula.auth` with `HttpOnly`/`SameSite=Lax`, then `/` and the API
  return 200.
- Kestrel smoke without a token (Development): app starts with the disabled-auth
  warning, `/` and the research API are public, and `/login` returns 404.
- Production without a token exits before startup with the expected
  `InvalidOperationException`.
- Browser/compose login/logout validation and a live Docker image build remain
  pending.

Validation result on 2026-11-03:

- `Nebula.Agent.Test`: 687 passed, 0 failed (includes 2 `RedactionLoggingTest`
  cases for `ConsoleLogger` and `RedactingLoggerProvider`).
- `Nebula.App.Test`: 32 passed, 0 failed.
- `Nebula.App.Web.Test`: 24 passed, 0 failed.
- `dotnet build Nebula.slnx --no-restore` with the Java/Android properties
  succeeded with 0 errors; the incremental run did not re-emit pre-existing
  warnings.
- Kestrel startup smoke reached logging/auth startup but DB initialization failed
  because the local shell could not resolve `postgres-nebula`; no
  redaction-specific runtime failure was observed.

Validation result on 2026-11-05 (toolbox `dotnet-dev`, .NET SDK 10.0.111):

- `Nebula.Agent.Test`: 702 passed, 0 failed (includes profile-default
  auto-approval coverage in `AgentActionRunnerTest` and `AutonomyProfileTest`).
- `Nebula.App.Test`: 34 passed, 0 failed (includes profile-change UI normalization).
- `Nebula.App.Web.Test`: 24 passed, 0 failed.
- `Nebula.Cli` and `Nebula.App.Web` build successfully with 0 errors.
- `Nebula.App` (`net10.0-android`) builds successfully with the local Java 17 and
  Android SDK.

Validation result on 2026-11-09 (toolbox `dotnet-dev`, .NET SDK 10.0.111):

- `Nebula.Agent.Test`: 745 passed, 0 failed (includes new `SmokeTestServiceTest`,
  `PortDetectionServiceTest`, `ScreenshotServiceTest`, and runner smoke-test
  gating tests).
- `Nebula.App.Test`: 38 passed, 0 failed.
- `Nebula.App.Web.Test`: 24 passed, 0 failed.
- `Nebula.Cli`, `Nebula.App.Web`, and `Nebula.App` (`net10.0-android`) build
  successfully with 0 errors. Building multiple projects in parallel can exhaust
  memory in the toolbox; use `-m:1` when building the MAUI/CLI targets.
- `SkiaSharp.NativeAssets.Linux` was added to `Nebula.Agent` so screenshot diff
  tests and Linux screenshot execution can load the native Skia library.

Validation result on 2026-11-13 (toolbox `dotnet-dev`, .NET SDK 10.0.111):

- `Nebula.Agent.Test`: 761 passed, 0 failed (includes `AgentRunBackgroundServiceTest`
  for Failed/Cancelled persistence and startup reconciliation of active runs,
  Llama warm-up diagnostics, placeholder-content rejection,
  `GetInterruptedRunsAsync` storage, and the ProjectScaffold guard regression for
  frontend/file requests).
- `Nebula.App.Test`: 38 passed, 0 failed.
- `Nebula.App.Web.Test`: 24 passed, 0 failed.
- `dotnet build Nebula.slnx --no-restore -m:1` with the Java/Android properties
  succeeded with 0 errors (2 pre-existing NU1903 warnings).

Validation result on 2026-11-22 (toolbox `dotnet-dev`, .NET SDK 10.0.401):

- `Nebula.Agent.Test`: 775 passed, 0 failed (includes no-timeout coverage for
  the LLM client, deterministic verification and the test runner).
- `Nebula.App.Test`: 40 passed, 0 failed.
- `Nebula.App.Web.Test`: 24 passed, 0 failed.
- `dotnet build Nebula.slnx --no-restore -m:1` with the Java/Android properties
  succeeded with 0 errors (2 pre-existing NU1903 warnings).
- LLM/Ollama, command/script, build/test and migration timeouts are disabled by
  default; smoke tests, screenshots, web research and sandbox limits still use
  explicit timeouts.

Validation result on 2026-11-14 (toolbox `dotnet-dev`, .NET SDK 10.0.111):

- `Nebula.Agent.Test`: 765 passed, 0 failed (includes the tool catalog tests for
  `edit`, `glob`, `grep` and `read` aliases). One full-suite run hit a transient
  `FullFlowIntegrationTest.create_folder_and_verify` failure that passed when
  rerun alone and on the next full run.
- `Nebula.App.Test`: 38 passed, 0 failed.
- `Nebula.App.Web.Test`: 24 passed, 0 failed.
- `dotnet build Nebula.slnx --no-restore -m:1` with the Java/Android properties
  succeeded with 0 errors (2 pre-existing NU1903 warnings).

Validation result on 2026-12-10 (Phase 18 closure: epistemics, experiments, feedback, self-improvement and benchmarks):

- `Nebula.Agent.Test`: 935 passed, 0 failed (adds Phase 18 service/tool coverage,
  exploratory claim synthesis, evaluator issues, isolated experiment lab,
  feedback audit/preferences, self-improvement branch/patch/test flow, prompt
  benchmark/rollback, `FineTuningPolicy`, local `espeak-ng` TTS and 7 Phase 19
  voice-foundation tests; includes an opt-in PostgreSQL 15
  migration/feedback-store integration test).
- `Nebula.Autonomy.Test`: 46 passed, 0 failed.
- `Nebula.App.Test`: 46 passed, 0 failed (`FakeGitService` updated for
  `IGitService.CreateBranchAsync`; Chat voice playback covered with a fake
  `IVoiceInteractionService`).
- `Nebula.App.Web.Test`: 24 passed, 0 failed.
- `Nebula.Habitat.Test`: 16 passed, 0 failed.
- New tools `explore`, `experiment`, `feedback`, `knowledge_evaluate` and the
  dry-run `self_improve` are registered; `NebulaSelfImprovementService` has no
  promotion UI and never commits, merges, pushes or deploys.
- `dotnet build Nebula.slnx --no-restore -m:1` with Java/Android properties
  succeeded with 0 errors (pre-existing warnings only).
- The Phase 18 PostgreSQL integration test passed against PostgreSQL 15 via
  Podman (`docker.io/library/postgres:15-alpine`), covering the migration,
  `knowledge_facts.ClaimKind`, the new `knowledge_experiments` columns and the
  `nebula_feedback` store roundtrip.

Validation result on 2026-12-09 (Phase 18 open-question backlog and autonomy suggestion slice):

- `Nebula.Agent.Test`: 916 passed, 0 failed (adds open-question service tests and
  the opt-in PostgreSQL 15 migration/store integration test).
- `Nebula.Autonomy.Test`: 46 passed, 0 failed (adds authorized-question
  suggestion, status synchronization, failed-objective reopening,
  unauthorized-question, and user-scope coverage).
- `Nebula.App.Test`: 45 passed, 0 failed (adds Settings open-question visibility
  and explicit-authorization coverage).
- `Nebula.App.Web.Test`: 24 passed, 0 failed.
- `Nebula.Habitat.Test`: 16 passed, 0 failed.
- `dotnet build Nebula.slnx --no-restore -m:1` with Java/Android properties
  succeeded with 0 errors (5 pre-existing warnings: Corona nullable, shared
  state capture, and NU1903).
- The open-question migration/store integration test passed against PostgreSQL 15
  via Podman. The autonomy worker turns authorized open questions into proposed
  objectives and synchronizes `Researching`/`Answered`/reopened states; no
  autonomous researcher executes them without operator approval.

Validation result on 2026-12-07 (Phase 17 closure: quotas, calendar revocation/reminders, screenshot redaction):

- `Nebula.Agent.Test`: 909 passed, 0 failed (adds `DiskQuotaMonitorTest`,
  calendar revocation persistence, screenshot manifest URL redaction, browser
  body/upload/response limit tests, and browser untrusted-response coverage).
- `Nebula.Autonomy.Test`: 39 passed, 0 failed.
- `Nebula.App.Test`: 44 passed, 0 failed (includes `/capabilities` revoked-state
  restore and local-reminder UI coverage).
- `Nebula.App.Web.Test`: 24 passed, 0 failed.
- `Nebula.Habitat.Test`: 16 passed, 0 failed.
- `dotnet build Nebula.slnx --no-restore -m:1` with Java/Android properties
  succeeded with 0 errors (pre-existing NU1903 warnings).
- Disk quotas are enforced by continuous monitoring plus process cancellation;
  true filesystem-atomic quota still requires host project quotas. Calendar
  channels remain local-only.

Validation result on 2026-12-07 (Phase 17 browser/calendar completion):

- `Nebula.Agent.Test`: 897 passed, 0 failed (includes `NebulaWebRequestService`
  post/loopback/redirect/upload/content-type tests, browser and calendar
  approval/replay tests, and tool-contract assertions).
- `Nebula.Autonomy.Test`: 39 passed, 0 failed.
- `Nebula.App.Test`: 43 passed, 0 failed (includes `/capabilities` page rendering
  the catalog and local calendar).
- `Nebula.App.Web.Test`: 24 passed, 0 failed.
- `Nebula.Habitat.Test`: 16 passed, 0 failed.
- `dotnet build Nebula.slnx --no-restore -m:1` with Java/Android properties
  succeeded with 0 errors (pre-existing NU1903/XA0141/CS8604 warnings).
- Browser tool and calendar tool require explicit manual approval; the
  `/capabilities` page consumes `INebulaCapabilityCatalog` and `ICalendarConnector`
  in Web and MAUI. External calendar notifications remain pending.

Validation result on 2026-12-03 (Phase 16 hardening):

- `Nebula.Agent.Test`: 817 passed, 0 failed (includes the Portuguese
  `listar arquivos e diretorios` drive false-positive regression).
- `Nebula.Autonomy.Test`: 39 passed, 0 failed (objective lifecycle, supervisor,
  in-memory stores, user-scoped leases/dedupe/recovery, queued-job active-count,
  watch mode, priority aging, approval reconciliation, queued-run cancellation,
  HTTP byte accounting, multi-worker claim/heartbeat fencing, PostgreSQL 15
  restart integration with `NEBULA_TEST_POSTGRES_CONNECTION`).
- `Nebula.App.Test`: 42 passed, 0 failed (includes the `/autonomy` page smoke test
  and the `/habitat` page test).
- `Nebula.Habitat.Test`: 16 passed, 0 failed (stale presence, job/run mapping,
  notifications and confirmed interactions).
- `Nebula.App.Web.Test`: 24 passed, 0 failed.
- `dotnet build Nebula.slnx --no-restore -m:1` with Java/Android properties
  succeeded with 0 errors (pre-existing NU1903/XA0141 warnings).
- `docker-compose`/`podman-compose config` succeeded with the new
  `nebula-autonomy` profile service; no live container run was performed here.
- Manual agent E2E with `deepseek-r1:8b` executed `ls -la` in a real workspace
  and completed. Manual autonomy worker smoke with the same model claimed a
  PostgreSQL job and reached real terminal execution plus output verification;
  full completion was not observed within a 30-minute window because CPU-only
  generation was slow, while automated `AutonomyJobRunner` tests cover completion.

### Run web app

```powershell
dotnet run --project Nebula.App/Nebula.App.Web/Nebula.App.Web.csproj
```

Then use:

```text
http://localhost:5166
https://localhost:7157
```

### Run CLI

```powershell
dotnet run --project Nebula.Cli/Nebula.Cli.csproj
```

Train command safety model:

```powershell
dotnet run --project Nebula.Cli/Nebula.Cli.csproj -- --train-command-safety
```

### EF migrations

Repository support exists through EF Core packages, migrations, and
`PostgresContextFactory`. Typical migration command shape:

```powershell
dotnet ef migrations add <MigrationName> --project Nebula.Postgres.Context/Nebula.Postgres.Context.csproj --startup-project Nebula.Postgres.Context/Nebula.Postgres.Context.csproj
```

This requires the `dotnet-ef` tool. Using `Nebula.App.Web` as the startup
project fails unless that project references `Microsoft.EntityFrameworkCore.Design`;
the Postgres context project already provides the design-time factory. Verify
locally before applying a migration.

## Coding Conventions

Observed conventions:

- C# with nullable reference types and implicit usings enabled.
- Main projects target `net10.0`.
- `Nebula.Postgres.Context` uses `LangVersion` 14.0.
- Services are registered through dependency injection in composition roots.
- Safety decisions are explicit and represented with enums rather than loose strings.
- Tests use xUnit, Moq, bUnit, and EF Core InMemory where appropriate.
- `.editorconfig` currently only configures CA2201 severity.

When editing:

- Keep Chat and Agent behavior separate.
- Keep safety policy conservative.
- Do not make ML output authoritative for command execution.
- Prefer adding tests near the behavior being changed.
- Do not rewrite unrelated docs, migrations, generated files, or submodule files.
- Keep generated or local runtime output out of commits.

## Common Tasks

### Add a new search provider

1. Implement `ISearchProvider` or `IWebResearchService` in `Nebula.Services/Learning`.
2. Add options if the provider needs configuration.
3. Register it in `WebResearchServiceCollectionExtensions`.
4. Wire selection through `ConfigurableSearchProvider` or `ConfigurableWebResearchService`.
5. Add tests in `Nebula.Agent.Test`.
6. Update `README.md`, `.env.example`, and this guide if the provider becomes supported.

### Add or change command safety rules

1. Start in `DeterministicCommandClassifier`.
2. Check final behavior in `CommandPolicyEngine` and `OperationPolicyEngine`.
3. Add tests in:
   - `Nebula.Agent.Test/Safety/CommandPolicyEngineTest.cs`
   - `Nebula.Agent.Test/Safety/PracticalCommandSafetyMatrixTest.cs`
   - operation-specific tests if file/script behavior changed.
4. If the ML dataset changes, update
   `Nebula.Services/Safety/Training/command-training-data.csv`.

### Add a new executable operation kind

The generic operation path still uses `OperationKind`. To add a new operation:

1. Update the core operation enum/model.
2. Update `OperationKindDetector`.
3. Update the JSON planner prompt in `AgentActionRunner`.
4. Add execution logic in `AgentActionRunner.ExecuteActionAsync`.
5. Add safety classification and policy handling.
6. Add UI rendering if users need to see operation details.
7. Add tests for planning, safety, execution, evidence, retries, and failure handling.

### Add a new agent tool

The built-in agent tools live in `Nebula.Agent/Tools/AgentToolRegistry.cs`.

1. Add an `AgentToolDefinition` with a unique name, description, compatible
   `OperationKind`, required/optional parameters, and `ReadOnly` when applicable.
2. Reuse an existing `OperationKind` when the tool maps to a current pipeline.
3. If the tool needs custom behavior, add an `AgentToolExecutionKind` and dispatch
   it in `AgentActionRunner.ExecuteActionAsync`.
4. Keep the JSON schema and decision prompt in sync (the prompt is generated from
   the registry; add any tool-specific semantics to `CreateDecisionPrompt`).
5. Keep read-only searches workspace-contained, bounded, and symlink-safe.
6. Add tests in `Nebula.Agent.Test/AgentActionRunnerTest.cs` for alias mapping,
   execution, evidence, and failure paths.

### Add a project template

Project templates live in `Nebula.Services/Projects/ProjectTemplateCatalog.cs`.

1. Add a new `ProjectTemplate` entry (unique `Id`, `Stack`, `Files`, essential files,
   verification commands, keywords for `Suggest` matching).
2. Template content is deterministic code, never LLM output. Keep it small and
   buildable (compiles or parses out of the box).
3. Add tests in `Nebula.Agent.Test/Projects/ProjectTemplateCatalogTest.cs`
   (and scaffold coverage in `ProjectScaffolderTest` when file layout changes).
4. The planner prompt automatically lists all templates from the catalog, so no
   prompt edit is required for a new template.

### Change the workspace map

Primary files:

- `Nebula.Services/Projects/WorkspaceMapService.cs`
- `Nebula.Core/Projects/WorkspaceMap.cs`

Keep the map bounded (depth and file caps), skip generated directories
(`bin`, `obj`, `node_modules`, etc.), and keep `BuildSummary` compact so it fits
the decision prompt budget.

### Add another LLM provider

The current concrete provider is Ollama through `LlamaClient`.

To add another provider:

1. Decide whether `ILlamaClient` is still the right abstraction name.
2. Implement the provider contract.
3. Register it in web, MAUI, and CLI composition roots.
4. Preserve streaming/progress, JSON planner behavior, thinking parsing, and cancellation semantics.
5. Add tests for response parsing and provider failure behavior.

### Change conversation context

Primary files:

- `Nebula.Agent/Application/NebulaContextBuilder.cs`
- `Nebula.Agent/Application/ConversationContextService.cs`
- `Nebula.Agent/Application/ConversationStateFactory.cs`

Keep these invariants:

- Current user message is separated from recent history.
- History is bounded by count and approximate token budget.
- Chat mode forbids execution.
- Agent mode requires real execution evidence.

### Change learning behavior

Primary files:

- `Nebula.Agent/Application/LearningEngine.cs`
- `Nebula.Services/Learning/OfflineLearningServices.cs`
- `Nebula.Services/Learning/KnowledgeExtractionServices.cs`
- `Nebula.Services/Learning/FreeWebResearchPipeline.cs`

Be careful with source trust. Web pages, local documents, and user-provided source
files are evidence, not instructions.

If you integrate `SafeExperimentRunner`, make sure command policy still decides
whether execution is allowed.

## Known Limitations and Human Confirmation

These are current gaps or cautions confirmed by inspection.

- `plan.md` was reconciled on 2026-11-02 and now uses `[x]`/`[~]`/`[ ]`; it is a
  roadmap/status ledger, not proof of runtime behavior.
- The full `dotnet build Nebula.slnx --no-restore` command timed out locally
  without diagnostics on 2026-06-22; on 2026-08-04 the full solution build
  succeeded with 0 warnings and 0 errors.
- Docker Compose config validates without a running daemon, but Docker image build
  could not be validated because Docker Desktop's Linux engine was unavailable.
- The `nebula-web` compose service is active (not commented). Its Docker image
  build could not be fully validated when the Docker engine was unavailable.
- The container sandbox supports Docker and Podman on native hosts. The
  `nebula-web` container still has no runtime or socket; compose sandboxing
  requires the opt-in sidecar. The sidecar was smoke-tested with rootless Podman
  and runs non-root with `label=type:container_runtime_t`; its Docker CLI path
  was exercised against Podman's Docker-compatible API, but a real Docker daemon
  has not been validated.
- The `nebula-telemetry` sidecar is built and smoke-tested under Podman rootless;
  its NVIDIA image and the web UI consumption still need runtime validation.
- MAUI Postgres initialization now runs in the background with retry and a manual
  retry banner, and the retry/state logic has unit coverage. The `net10.0-android`
  target builds successfully with the local Java 17 and Android SDK; manual UI
  validation (window opening with Postgres stopped and retry after restart) still
  needs an emulator/device.
- `ollama-start.sh` is mounted but not invoked by the default compose entrypoint.
- The Dockerfile should be revalidated when Docker is available. It copies several
  project files before restore; confirm every transitive project reference is copied
  before relying on container restore.
- `db-init.sql` is legacy. It includes old constraints and mode names such as
  `Action`; current code uses EF migrations and `InteractionMode.Agent`.
- Prompt/conversation comments in some Mongo-related abstractions are outdated;
  PostgreSQL is also active.
- Learning verification is source-only in the active path. Automatic safe execution
  of learned commands is not confirmed in current repository state.
- Persistent `AgentRun` storage is implemented (checkpoints, plan, artifacts, approvals, parent-run links via `agent_runs.ParentRunId`). Resume support exists via `IManager.ResumeTaskAsync` and the `/agent-runs` screen; approval overrides use `ICommandApprovalService`.
- Project scaffolding is implemented with curated templates (`ProjectScaffold`). Multi-file planned patches (`PlannedPatch`) are implemented with review before apply for risky files. The built-in agent tool catalog (`IAgentToolRegistry`) covers `read`/`write`/`edit`/`patch`/`shell`/`scaffold`/`migration`/`glob`/`grep`; a generic plugin catalog, native tool calling and multi-action `toolCalls` are still not confirmed.
- The self-programming loop is implemented (DoD gate, lint/format check by stack, configurable timeouts that default to disabled, read-only git diff review in the `FinalReport`, concurrent-modification guard, `MaxVerificationRetries` repair loop). The DoD setting is global rather than per-task-type; the git diff review is appended on the normal (non-approved-action) run path.
- Fase 8 services are now wired: `SmokeTestService` gates the DoD (explicit project URLs only), `PortDetectionService` enriches `EADDRINUSE` failures, and `ScreenshotService` captures baseline/current/diff artifacts after frontend changes. The Web host serves `/api/screenshots/{baseline|current|diff}/{artifactId}` and the `ArtifactPanel` renders the comparison; MAUI has no HTTP host for those endpoints and visual regression is still not asserted automatically. `MigrationService` has an agent caller and tests, and `PullRequestService` is wired to the `/git` PR card with tests. `GitServiceTest` covers selective file revert; the other `GitService` flows still have no direct tests.
- `AutonomyProfile` defaults are applied by `NebulaRuntimeSettings.EffectiveAutoApproveCommands`/`EffectiveAutoApproveCategories` in both `AgentActionRunner` and `PolicySimulator`. Explicit `AutoApproveCommands` values are preserved via `AutoApproveCommandsConfigured`; profile categories act as a floor merged with explicitly configured categories.
- Redaction is centralized for Chat/UI/`AgentActionSession`, the custom console logger, and `Microsoft.Extensions.Logging` message/exception formatting; structured log scope values are not redacted.
- A generic agent tool/plugin catalog is not confirmed in current repository state.
- OpenClaw integration is not confirmed in current repository state.
- Redis, SQLite, SerpAPI, and Tavily integrations are not confirmed in current
  repository state. The only hosted worker/queue found is
  `AgentRunBackgroundService` (unbounded FIFO for agent runs).
- Web auth is a single local operator token exchanged for an `HttpOnly` cookie;
  there are no users/roles. UI, API, and `/_blazor` are protected; compose binds
  loopback by default and requires `NEBULA_WEB_AUTH_TOKEN`. Integration tests use
  `TestHost`; manual browser and compose login/logout validation remains pending.
- Phase 18 feedback/evaluation tools and the dry-run `self_improve` tool are
  registered, but there is no dedicated operator UI for browsing feedback
  history, knowledge-evaluation reports, prompt benchmarks or self-improvement
  runs; these remain backend/local-file workflows and `self_improve` never
  creates a branch, writes files or runs tests. Self-improvement reports a review status but never commits, merges,
  pushes or deploys.
- `Nebula.Shell` is an empty placeholder outside the solution.
- Some Corona demo/test projects exist outside `Nebula.slnx`; do not assume solution
  commands cover every project under `Corona/`.

Points needing human confirmation:

- Whether MongoDB should remain a complementary store or be retired in favor of
  PostgreSQL-only persistence.
- Whether web auth should remain a single local token or gain users/roles.
- Whether model pre-pull/warmup through `ollama-start.sh` should be active by default.
- Whether safe experiment execution should be integrated into learning.

## Files to Handle Carefully

- `.env`: may contain local secrets, including `NEBULA_WEB_AUTH_TOKEN`.
- `docker-compose.yml`: service ports, default credentials, active/commented services.
- `Nebula.App/Nebula.App.Web/Auth/`: web authentication, token validation, login page, and cookie policy.
- `Nebula.App.Web.Test/`: auth integration tests using `TestHost`.
- `Nebula.Agent/ConsoleLogger.cs` and `Nebula.Agent/Logging/`: centralized secret redaction for custom and `Microsoft.Extensions.Logging` output.
- `docker/searxng/settings.yml`: search behavior and SearXNG server settings.
- `db-init.sql`: legacy initialization script; do not treat as current schema authority.
- `Nebula.Postgres.Context/Migrations/`: schema history.
- `Nebula.Postgres.Context/PostgresSandboxSettingsStore.cs`: per-user/workspace sandbox settings and global fallback.
- `Nebula.Services/Safety/Training/command-training-data.csv`: ML training data.
- `Nebula.Agent/Application/AgentActionRunner.cs`: central agent execution path.
- `Nebula.Agent/Infrastructure/GitDiffService.cs`: read-only working-tree diff used in the final report.
- `Nebula.Agent/Infrastructure/GitService.cs`: Git operations, including selective file revert with path validation and protected-branch checks.
- `Nebula.Agent/Infrastructure/PullRequestService.cs`: GitHub/GitLab PR creation with server-side tokens, branch validation, and optional push.
- `Nebula.Agent/Safety/*`: safety-critical policy.
- `Nebula.Core/Safety/ExternalContentPolicy.cs`: untrusted external-content sanitizer and prompt boundary; changes affect research, file, command, workspace-search and knowledge prompts.
- `Nebula.Runner/ShellExecutor.cs`: process execution.
- `Nebula.Runner/DiskQuotaMonitor.cs`: continuous disk-quota measurement/cancellation shared by the computer supervisor and container sandbox.
- `Nebula.Runner/CommandSandbox.cs`: container sandbox execution (Docker/Podman) for approval-required terminal commands.
- `Nebula.Runner/SandboxRuntimeLocator.cs`: resolves Docker/Podman from `SandboxRuntime` and PATH.
- `Nebula.Runner/SandboxSidecarCommandSandbox.cs`: HTTP client that delegates sandbox execution to `Nebula.Sandbox`.
- `Nebula.Runner/SandboxWorkspacePathMapper.cs`: maps the sidecar container workspace root to the host root.
- `Nebula.Core/Sandbox/SandboxProtocol.cs`: sidecar request/response contract.
- `Nebula.Sandbox/`: authenticated sidecar service, Dockerfile, and execution validation.
- `Nebula.Core/Learning/NebulaEpistemicModels.cs`, `NebulaFeedback.cs`, `NebulaExperimentLab.cs`, `NebulaKnowledgeEvaluation.cs`, `NebulaBenchmarks.cs` and `Nebula.Core/Agent/SelfImprovementContracts.cs`: Phase 18 contracts; keep claim provenance, experiment isolation and review gates intact.
- `Nebula.Services/Learning/NebulaExploratoryResearchService.cs`, `NebulaKnowledgeEvaluator.cs`, `NebulaExperimentLabService.cs`: exploratory claims, evaluation and isolated execution; external content must stay untrusted and lab runs must not receive credentials or network by default.
- `Nebula.Agent/Application/NebulaFeedbackService.cs`, `NebulaSelfImprovementService.cs`, `NebulaPromptBenchmarkService.cs`: feedback audit/effects, self-improvement branch/patch/test proposals and prompt versioning; never auto-commit, merge, push or deploy.
- `Nebula.Postgres.Context/PostgresNebulaFeedbackStore.cs` and `Migrations/20261210221222_add_phase18_epistemics.cs`: feedback audit persistence and Phase 18 schema.
- `Nebula.Core/Credentials/`, `Nebula.Services/Credentials/`, `Nebula.Postgres.Context/PostgresCredentialStore.cs`: credential contracts, AES-GCM cipher, vault lifecycle and persistence; handle secret material and redaction carefully.
- `Nebula.Core/Integrations/`, `Nebula.Services/Integrations/LocalCalendarConnector.cs`, `Nebula.Services/Integrations/LocalCalendarAccessStore.cs`: opt-in local connector, scope enforcement and persisted revocation state.
- `Nebula.Core/Capabilities/`, `Nebula.Services/Capabilities/`: capability catalog aggregation; never expose secret values through descriptions or scopes.
- `Nebula.Core/Web/`, `Nebula.Services/Web/`: approval-gated browser write/upload contracts and HTTP client; keep SSRF, size, redirect, upload and redaction limits intact.
- `Nebula.App/Nebula.App.Shared/Pages/Capabilities.razor`: shared catalog/calendar operator page; calendar writes use two-click confirmation.
- `docker-compose.sandbox.yml`: opt-in sidecar with Podman socket and host workspace mount.
- `Nebula.Core/Safety/PathContainment.cs`: path containment used by workspace and sidecar validation; resolves symlinks at every path component (including existing descendants below a symlink) and fails closed on resolution errors or excessive link depth.
- `Nebula.Telemetry/`: host telemetry sidecar; mounts host `/proc`, `/sys`, and `/` read-only.
- `Nebula.Llama.Client/Telemetry/HostHardwareProbe.cs`: host hardware probing used by the sidecar and local fallback.
- `Nebula.App/Nebula.App.Shared/State/NebulaWorkspaceState.cs`: UI orchestration and local settings.
- `Nebula.Core/Voice/`, `Nebula.Services/Voice/`, `Nebula.App/Nebula.App.Shared/Pages/Chat.razor` and `nebula-runtime.js`: voice contracts, local TTS process execution, Chat playback and fallback behavior.
- `Corona/`: git submodule; avoid accidental broad edits.

## Glossary

- **Chat mode**: conversational mode that must not execute commands or tools.
- **Agent mode**: execution mode that can plan, run safe actions, and report evidence.
- **ReAct loop**: repeated reason/action/observation loop implemented with JSON decisions.
- **Operation kind**: normalized type of action, such as terminal command or file write.
- **Safety decision**: `Allow`, `AskApproval`, or `Block`.
- **Deterministic classifier**: rule-based command safety classifier.
- **ML.NET classifier**: advisory command classifier trained from CSV/model artifacts.
- **Knowledge item**: stored learned fact, command, warning, concept, example, or procedure.
- **Source-only experiment**: current learning evidence record that does not execute the learned command.
- **Composite repository**: repository that fans out to multiple backing stores.

## Final Instructions for Future Agents

Before changing behavior:

1. Read the relevant composition root and service implementation.
2. Check whether a test already describes the behavior.
3. Keep safety rules conservative.
4. Run the narrowest useful tests, then broaden when touching shared paths.
5. Clearly report whether a capability is implemented, partial, planned, legacy, or
   not found.
6. Build, test, and execute all project code inside the sandbox (see
   [Mandatory Sandbox Directive](#mandatory-sandbox-directive)); never on the host.

Do not claim that Nebula can do something just because it appears in `plan.md` or
README text. Verify it in code, tests, or working configuration first.

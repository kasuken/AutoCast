# Runbook: Production health signals (stuck, failing, or delayed)

TASK-OBS-05 (GitHub issue #138). This covers the application-level detection and signal-emission
`AutoCast.Application.Workflow.Diagnostics.ProductionHealthDetector`/`ProductionHealthSignalEmitter`
implement, and how an operator diagnoses each condition from the emitted signal alone — no direct
database access required. Provisioning an actual Azure Monitor alert rule against the metric below is
out of scope for this epic (there is no infrastructure-as-code in this repo yet — see `EPIC-AZURE`);
this runbook covers what an operator does once such a rule fires, or when checking these signals
directly today.

## Where the signal lives

Every detection cycle (a recurring Hangfire job, `autocast-production-health-monitor`, on the cron
schedule configured under `ProductionHealthMonitor:CronSchedule`, default every 5 minutes) emits, for
each condition found:

- **A structured warning log** (`ProductionHealthSignalEmitter`), one line per condition, carrying a
  log scope with `autocast.workflow.health_signal.kind`, `autocast.channel.id`,
  `autocast.production.id`, `autocast.workflow_step.id`, `autocast.workflow_step.key`,
  `autocast.workflow_step.attempt`, and `autocast.calendar_slot.id` (only the fields that apply to
  that condition are populated). The log message itself is a secret-free, human-readable sentence
  that repeats the same ids in prose.
- **A counter increment** on `autocast.workflow.health_signal` (the shared `AutoCast.Workflow` Meter
  already registered with the OpenTelemetry pipeline — see `docs/DEVELOPMENT.md` "Observability"),
  tagged by `autocast.workflow.health_signal.kind` and, where applicable,
  `autocast.channel.id`/`autocast.production.id`/`autocast.workflow_step.id`. This is the metric a
  future Azure Monitor alert rule attaches to (e.g. "fire when
  `autocast.workflow.health_signal{kind="RetryBudgetExhausted"}` > 0 over 5 minutes").

Both carry the Production/step/channel **id**, never any content from the idea/script/research
itself — see `docs/DEVELOPMENT.md`'s "Credential and sensitive-payload redaction" section for the
full list of allowed correlation fields.

## Noise safeguard

The emitter does not re-alert on the exact same condition (same de-duplication key: a stuck step's
own `WorkflowStep` id, a failed Production's `WorkflowStep` id, a `CalendarSlot` id, or the single
global backlog-growth condition) more than once per `ProductionHealthMonitor:ReArmInterval` (default
1 hour) — except that a condition which disappears between cycles and then recurs is always treated
as new and re-alerted immediately, since that is a genuine state change (it was fixed, then broke
again), not noise.

## The five conditions

### 1. `StuckRunningStep`

**What it means:** A `WorkflowStep` has been `Running` longer than
`ProductionHealthMonitor:StuckRunningStepThreshold` (default 30 minutes) with no progress — the
provider call the stage effect is waiting on has hung, or the worker processing it died without
marking the step failed.

**Find the Production:** The log/metric carries `autocast.production.id` and
`autocast.workflow_step.id`/`autocast.workflow_step.key` directly. In the Web UI, open that
Production's detail page (its workflow history lists every step, its key, and its current status) —
the affected step is the one still shown `Running` past the logged timestamp.

**What to do:** Check the Hangfire dashboard (`/hangfire`, operator-authenticated) for a job matching
that step's dispatch — if it is not there at all, the step's dispatch itself was lost and the step
needs a manual retry (`WorkflowStepRetryCommand`, from the Production's review page); if it is there
and still processing, decide whether to wait (the underlying provider is just slow) or cancel and
retry.

### 2. `StuckWaitingForApprovalStep`

**What it means:** A `WorkflowStep` has been `WaitingForApproval` longer than
`ProductionHealthMonitor:StuckWaitingForApprovalThreshold` (default 24 hours) — a pending approval
(topic/script/video/metadata gate) nobody has reviewed yet.

**Find the Production:** Same ids as above (`autocast.production.id`, `autocast.workflow_step.id`).
Open the Web UI's pending-approvals queue; the affected approval is the one whose Production id
matches.

**What to do:** Review and decide the pending approval (approve, reject, or request regeneration). If
Full Auto mode was intended for this channel and an approval gate was left enabled by mistake, that
is a channel-configuration issue, not a workflow bug.

### 3. `RetryBudgetExhausted`

**What it means:** The Production's currently active failure (`Production.State == Failed`) is not
retryable — either its failure category never was (Validation/Configuration/Permanent), or a
transient/rate-limited failure exhausted `WorkflowRetryPolicy.MaxAttempts` attempts ("poison work").
It will **not** retry automatically; it needs a human.

**Find the Production:** `autocast.production.id` and `autocast.workflow_step.id` identify the
Production and its failed step directly; the log message also repeats the Production's
`FailureReason` (already secret-free — see the redaction section referenced above).

**What to do:** Open the Production, read the failure reason, fix the underlying cause (a
misconfigured provider, a genuinely invalid input) and issue a manual retry, or reject the Production
if it cannot be salvaged.

### 4. `QueueBacklogGrowth`

**What it means:** The workflow-step dispatch backlog (Hangfire's own enqueued + scheduled +
processing job count, read via `IWorkflowBacklogProbe`/`JobStorage.Current.GetMonitoringApi()` — no
new counter was introduced for this) exceeds `ProductionHealthMonitor:QueueBacklogThreshold` (default
50). This is a single, channel/Production-independent condition: dispatch is falling behind
production, not any one Production failing.

**Find the affected work:** This signal carries no Production/step id (it is not about one
Production) — check the Hangfire dashboard (`/hangfire`) directly for which job type/stage is piling
up.

**What to do:** Check whether a provider outage (see the readiness health check, `/health/ready`) is
stalling every step of one stage, throttling the whole pipeline; check Hangfire server capacity
(worker count) versus configured concurrency.

### 5. `MissedPublishingCadence`

**What it means:** A `CalendarSlot` is still `Planned` more than
`ProductionHealthMonitor:MissedCadenceGrace` (default 1 hour) past its own `ScheduledAtUtc` — the
channel's editorial cadence commitment for that slot was missed.

**Find the slot:** `autocast.calendar_slot.id` and `autocast.channel.id` identify it directly. In the
Web UI's Content Calendar page, the slot with a matching id and a scheduled time in the past while
still showing "Planned" is the affected one.

**What to do:** Check whether the slot has an assigned idea/Production at all (an empty placeholder
slot missing cadence points at a content-planning gap, not a pipeline failure); if it does, check that
Production's own state — it likely also has a `RetryBudgetExhausted` or stuck-step signal explaining
why it never reached `Published` in time.

# DISC-03: Default channel approval policy

Status: Decided (MVP). Resolves kasuken/autocast#21 so `TASK-APPROVAL-01` is unblocked
(`TASK-CHANNEL-03`, which stores `ApprovalMode` and per-gate configuration on the channel, is already
implemented).

## Defaults for a newly created channel

- **Mode**: `ApprovalMode.ReviewMode` — Full Auto is an explicit opt-in once an operator trusts the
  pipeline, not the out-of-the-box default, since it removes every human checkpoint.
- **Gates enabled by default in Review Mode**:
  - `ApprovalGate.Script` — **on**. A bad script is the most expensive stage to discover late (it
    drives research reuse, narration, and every scene).
  - `ApprovalGate.Video` — **on**. The most expensive stage to redo (render cost/time) and the
    hardest to fix after the fact.
  - `ApprovalGate.Topic` — **off**. Cheap to regenerate; the operator reviews it indirectly via the
    calendar/idea queue already built in `EPIC-PLAN`.
  - `ApprovalGate.Metadata` — **off**. Low-risk and easy to edit post-hoc via `TASK-META-07`'s UI
    before publishing.
- Every gate remains individually togglable per channel (already persisted by `TASK-CHANNEL-03`); these
  are only the initial values for a new channel, not a fixed policy.

## Full Auto overrides gates

When `ApprovalMode.FullAuto` is set, no gate is evaluated regardless of its individual on/off value —
`TASK-APPROVAL-01`'s stage-gate evaluation short-circuits to "no approval required" for every gate.
Switching a channel to Full Auto does not need to also clear its gate flags; they're simply ignored
until the channel switches back to Review Mode, at which point they resume applying as configured.

## Effect of a mode/gate change on in-flight work

A mode or gate-configuration change takes effect only for approval evaluations that happen **after**
the change — it is read fresh at each stage transition, never retroactively applied to a Production
already past that gate. A Production currently paused at `WaitingForApproval` for a gate that is then
disabled resumes normally the next time its approval is evaluated (i.e., disabling a gate can release
an existing pause; enabling one only affects Productions that haven't reached that stage yet).

## Migration

Any channel row created before this decision (i.e., before per-gate defaults existed) is backfilled to
the same defaults above via a one-time data migration, not left with nulls that `TASK-APPROVAL-01`
would have to special-case.

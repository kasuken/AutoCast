# DISC-04: Generated-data retention and deletion policy

Status: Decided (MVP). Resolves kasuken/autocast#20 so `TASK-STORAGE-02` is unblocked.

## Data classes and retention

| Class | Examples | Default retention | Deletion trigger |
|---|---|---|---|
| Canonical current artifact | The latest version of `topic.json`, `research.json`, `script.json`, `narration.mp3`, `video.mp4`, `thumbnail.png`, `captions.srt`, `metadata.json` per Production | Indefinite while the Production/Channel exists | Only on explicit Production/Channel deletion (cascades) |
| Superseded artifact version | A prior script/thumbnail/metadata version after a newer one is accepted | 90 days after being superseded | Scheduled cleanup sweep (recurring job) once past the window |
| Failed render output | A failed/cancelled scene clip or render attempt | 30 days | Scheduled cleanup sweep; kept just long enough to diagnose a failure |
| Raw provider prompt/response trace | The literal request/response payload logged for a provider call (not the canonical structured artifact derived from it) | 30 days | Scheduled cleanup sweep; secrets are redacted at write time (`TASK-OBS-06`), not just at read time |

The canonical current artifact is the audit record and is never subject to time-based deletion —
only versioned/failed/raw-trace data is. This keeps `docs/PRD.md`'s "auditable" requirement intact
while bounding storage growth.

## Mechanics

- Every canonical and superseded blob is written once (checksum-idempotent, `TASK-STORAGE-03`) and
  never mutated in place; "deletion" always means removing a blob version, never rewriting one.
- A **14-day recovery window** applies via Blob Storage soft-delete before a swept blob is purged
  permanently, so an accidental early sweep is still recoverable.
- Ownership of the retention decision (what counts as "superseded", when a render counts as
  "failed") lives with the domain layer (`ProductionAsset`, `VideoRender` status), not with the
  storage adapter — the adapter only executes the sweep the domain layer decides.
- No end-user (viewer) personal data is stored in any of these artifacts by design; operator account
  data is governed separately by ASP.NET Core Identity's own lifecycle, out of scope for this policy.

## Revisiting

Retention windows are configuration (`AutoCast.Application.Storage.RetentionOptions`), not inline
constants, so they can be tightened/loosened from test-channel/cost observations without a code
change to the sweep job itself.

# DISC-05: FFmpeg execution strategy

Status: Decided (MVP). Resolves kasuken/autocast#23 so `TASK-MEDIA-07` is unblocked.

## Decision

For the MVP, video assembly (`IVideoAssemblyProvider`) shells out to a locally-available `ffmpeg`
binary from within the Worker's own process (the same continuous WebJob host described in
AGENTS.md), rather than provisioning a separate Azure Container Apps job. This avoids extra
orchestration infrastructure while the pipeline is still processing a handful of videos per week
(the MVP success criterion), at the cost of tying assembly CPU/time to the Worker's own resources —
an acceptable trade for MVP scale.

- **Inputs**: per-scene clips and the canonical narration audio are downloaded from Blob Storage to a
  dedicated temp directory scoped to one Production (`{tempRoot}/{productionId}/`).
- **Execution**: `ffmpeg` is invoked via `System.Diagnostics.Process` behind an injectable process-runner
  seam (so unit tests can verify argument construction and exit-code/stderr handling without requiring
  `ffmpeg` to be installed in the test environment); a bounded timeout cancels a hung process.
- **Output**: the assembled `video.mp4` is written to the same temp directory, then uploaded to its
  canonical Blob path; the temp directory is always deleted afterward (success or failure) so disk
  usage never accumulates across renders.
- **Failure handling**: a non-zero exit code, timeout, or unreadable output file fails the job with
  the captured stderr tail as the diagnostic (secrets are never present in ffmpeg arguments, so no
  redaction is needed here) — never a silently-accepted empty/corrupt file.
- **Local/test parity**: the same code path runs locally and in Azure; a test environment without
  `ffmpeg` installed skips (rather than fails) the small number of tests that need a real binary,
  tagged `Category=Integration` consistent with this repo's existing Postgres/Testcontainers
  convention. Command construction, timeout, and error-mapping logic are covered by ordinary unit
  tests using a fake process runner.

## Revisiting

If render volume outgrows the Worker's own CPU/memory, move the same `IVideoAssemblyProvider`
implementation into a dedicated Azure Container Apps job behind an unchanged interface; no caller
changes.

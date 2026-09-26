# DISC-02: MVP script-review and video-validation thresholds

Status: Decided (MVP). Resolves kasuken/autocast#19 so `TASK-CONTENT-05`, `TASK-CONTENT-07`, and
`TASK-MEDIA-09` are unblocked. Thresholds are intentionally simple, numeric, and centrally configured
(`AutoCast.Application.Content.ContentQualityOptions` / `AutoCast.Application.Media.VideoQualityOptions`)
so they can be revised from test-channel observations (`DISC-09`) without a code change to the jobs
that consume them — no automated originality/plagiarism scoring is introduced.

## Narration duration estimation

- Narration pace: **2.5 words per second** (150 wpm), a common neutral spoken-explainer pace.
- Estimated duration (seconds) = total narrated word count (hook + intro + all section narrations +
  conclusion + call-to-action) ÷ 2.5, rounded up.
- Tolerance: estimate must fall within **±15%** of the channel's `TargetDurationSeconds`. Outside that
  band, `TASK-CONTENT-07`'s duration gate returns a specific "too short"/"too long" failure and routes
  the script back to revision instead of silently accepting it.

## Script review disposition mapping (`ReviewDisposition`)

Applied by `ReviewScriptJob` (`TASK-CONTENT-05`) to the review provider's findings:

1. Any finding with `Severity = Critical` → `Reject`.
2. Else any finding with `Severity = High` → `NeedsRevision`.
3. Else more than **3** findings with `Severity = Medium` → `NeedsRevision`.
4. Else (only `Low`/`Medium` findings, ≤3 `Medium`, or none) → `Pass`. Findings are still retained as
   advisory context.
5. A configured `Approval` actor may set `Overridden` on a `Reject`/`NeedsRevision` result, with a
   required reason string persisted alongside the review — a failed review never renders silently.

Factual grounding (every claim must cite an existing research source) and source sufficiency (a
research document must have at least one source and one claim) are enforced earlier, structurally, by
`ArtifactContractException` during artifact deserialization (`TASK-DOM-08`) — a review pass never even
sees an ungrounded claim.

## Repetition / similarity check

- Compare the candidate script's `Hook` against the hooks of the channel's last **10** produced
  scripts using normalized token-set (Jaccard) similarity on lower-cased, punctuation-stripped words.
- Similarity **> 0.75** against any prior hook → a `High` severity finding ("repetition risk"), which
  by the mapping above forces `NeedsRevision`.

## Final-video validation (for `TASK-MEDIA-09`)

- Assembled video duration must be within **±10%** of the script's estimated narration duration.
- Every expected per-scene clip (one per script section) must be present, non-zero-byte, and
  individually decodable; a missing or zero-byte clip is a hard failure, not a warning.
- Failure findings are retained on the `VideoRender` (kind + message + scene reference) rather than
  discarded, so a failed validation is diagnosable without re-running the render.

## Revisiting

Record test-channel observations that motivate a threshold change as an update to this file plus the
`AutoCast.Application.Content.ContentQualityOptions`/`VideoQualityOptions` defaults, not as inline
magic numbers in job code.

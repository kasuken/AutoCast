# DISC-07: RunPod Wan 2.2 endpoint contract and guardrails

Status: Decided (MVP). Resolves kasuken/autocast#25 so `TASK-MEDIA-03` and `TASK-MEDIA-04` are
unblocked. RunPod Serverless's contract is vendor-standard regardless of the exact community/custom
Wan 2.2 worker image deployed to the endpoint, so `IVideoGenerator`'s adapter is written against that
standard shape; the specific worker image is an operational/Key-Vault-configuration concern
(`Providers:RunPod:EndpointId`, `Providers:RunPod:ApiKey`), not a code-level one.

## Request/response contract

- **Submit** — `POST https://api.runpod.ai/v2/{endpointId}/run`, header
  `Authorization: Bearer {apiKey}`, body:
  ```json
  { "input": { "prompt": "<scene visual direction>", "durationSeconds": 6, "seed": 12345 } }
  ```
  Response: `{ "id": "<job-id>", "status": "IN_QUEUE" }`.
- **Status** — `GET https://api.runpod.ai/v2/{endpointId}/status/{jobId}`, same auth header.
  Response: `{ "id": "...", "status": "IN_QUEUE" | "IN_PROGRESS" | "COMPLETED" | "FAILED" | "CANCELLED", "output": { "videoUrl": "..." }, "error": "..." }`.
  `output` is present only on `COMPLETED`; `error` only on `FAILED`.
- The API key is never logged; adapter diagnostics redact it and log only the job id / correlation id.

## Guardrails

- **Per-scene clip length**: capped at **6 seconds** (Wan 2.2 generates short clips, not minutes — see
  AGENTS.md), enforced when building the scene brief (`TASK-MEDIA-02`) before a job is ever submitted.
- **Job concurrency**: at most **3** concurrently in-flight scene submissions per Production, to bound
  spend; additional scenes wait for a slot to free.
- **Poll timeout / stalled-render cleanup**: a submitted job with no terminal status within **20
  minutes** of submission is treated as stalled — marked `Failed` with a "render timed out" reason
  and made retry-eligible, rather than polled forever.
- **Cost cap**: at most **3** render attempts per scene before the scene (and its Production) is
  marked permanently `Failed`, surfaced to the operator instead of retried indefinitely.

## Testability

The adapter is implemented against a typed `HttpClient`; contract tests substitute a fake
`HttpMessageHandler` returning canned pending/completed/failed/malformed/rate-limited/timed-out
payloads per the shapes above — no real RunPod endpoint or API key needed.

## Revisiting

If the deployed worker image's actual payload shape differs once a real endpoint is provisioned,
adjust the request/response DTOs in the adapter only; `IVideoGenerator` callers are unaffected.

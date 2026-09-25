# AutoCast Product Requirements Document

**Product:** AutoCast  
**Tagline:** From idea to upload, automatically.  
**Document status:** Draft for implementation planning  
**Target release:** MVP v0.1  
**Last updated:** 2026-09-25

## 1. Purpose

This document defines the product requirements, architecture constraints, delivery
scope, and implementation backlog for AutoCast. It is the source of truth for:

- deciding whether proposed work belongs in the product;
- creating epics and issues in GitHub;
- tracking MVP progress and dependencies;
- writing acceptance criteria;
- preventing implementation choices that conflict with the product vision.

The checklists in section 16 are planning aids. GitHub issues should become the
authoritative record of execution after they are created.

## 2. Product Summary

AutoCast is an AI-powered YouTube content operations platform that orchestrates
the complete lifecycle of a production:

```text
Channel strategy
  -> Editorial calendar
  -> Topic generation
  -> Research
  -> Script generation
  -> Script review
  -> Audio and video production
  -> Video validation
  -> Thumbnail and metadata generation
  -> Captions
  -> YouTube upload
  -> Scheduled publication
  -> Analytics
  -> Future strategy
```

AutoCast is not merely an AI video generator. Its primary value is reliable,
observable, and resumable orchestration across providers that may fail, time out,
change behavior, or return unusable results.

## 3. Product Vision

A creator configures a YouTube channel once, including its audience, editorial
strategy, publishing schedule, providers, visual identity, calls to action, and
approval requirements. AutoCast then continuously plans, produces, reviews,
publishes, and evaluates content according to that configuration.

The long-term differentiator is the combination of:

- channel memory;
- content strategy;
- workflow orchestration;
- analytics feedback;
- originality and quality controls;
- provider independence.

### 3.1 Product positioning

**Preferred:** An autonomous content operations platform for YouTube.

**Avoid:** A tool that generates AI videos automatically.

## 4. Goals and Success Measures

### 4.1 MVP goals

1. Operate one configured YouTube channel reliably.
2. Produce and schedule three good-quality videos per week without manual
   pipeline operation.
3. Allow a user to inspect progress, failures, generated artifacts, and approval
   requests.
4. Recover from provider and infrastructure failures without restarting a
   production from the beginning.
5. Prevent duplicate YouTube uploads when publishing work is retried.
6. Keep generated content and media reproducible and auditable.

### 4.2 MVP success criteria

The MVP is successful when a real test channel completes four consecutive weeks
with:

- at least three scheduled or published productions per week;
- no duplicate YouTube uploads;
- no lost production state or generated canonical assets;
- transient failures recoverable through automatic or manual retry;
- every failed workflow step showing an actionable failure reason;
- configured approvals blocking the workflow until resolved;
- each published production linked to basic analytics;
- editorial review confirming acceptable factual quality, originality, tone, and
  production quality.

### 4.3 Initial operating metrics

| Metric | Initial target |
|---|---|
| Planned publishing cadence | 3 videos per week |
| Duplicate uploads | 0 |
| Productions requiring direct database repair | 0 |
| Workflow steps with visible status and timestamps | 100% |
| Canonical generated artifacts stored in Blob Storage | 100% |
| Published productions with analytics snapshots | 100% |

Quality thresholds for research, scripts, and rendered video must be established
during test-channel operation before the MVP is declared production-ready.

## 5. Users and Primary Use Cases

### 5.1 Primary persona: channel operator

A solo creator or operator who wants to run a consistent YouTube channel with
minimal repetitive work while retaining editorial control where needed.

The operator needs to:

- define a channel profile and strategy;
- connect providers and YouTube;
- plan or approve an editorial calendar;
- choose Full Auto or Review Mode;
- monitor active and failed productions;
- review structured research, scripts, video, thumbnails, and metadata;
- retry or cancel failed work safely;
- inspect publication and analytics results.

### 5.2 Secondary persona: editorial reviewer

For the MVP, this may be the same person as the channel operator. The reviewer
needs a focused queue of pending approvals, enough context to make a decision,
and the ability to approve, reject, or request regeneration.

### 5.3 Core user journeys

**UJ-01 - Configure a channel**

1. The user creates a channel profile and content strategy.
2. The user configures publishing cadence, approval gates, and provider choices.
3. The user connects YouTube using OAuth.
4. The system validates required configuration before automation can start.

**UJ-02 - Plan content**

1. The system generates structured topic candidates from channel strategy and
   prior content.
2. The user or automation selects candidates for calendar slots.
3. Each accepted calendar item creates or schedules a Production.

**UJ-03 - Run a production**

1. The workflow progresses through independent jobs.
2. Each job records status, attempts, timing, output references, and failures.
3. Configured approval gates pause the workflow.
4. Retries resume from the failed or waiting step without duplicating work.

**UJ-04 - Publish safely**

1. The system uploads the final video and supporting metadata.
2. It stores YouTube identifiers as soon as they are available.
3. Retries reconcile remote state before creating any new upload.
4. The system schedules publication and records the final result.

**UJ-05 - Monitor and recover**

1. The user sees active, waiting, failed, scheduled, and published productions.
2. The user opens a production to inspect its workflow and artifacts.
3. The user retries a failed step, cancels remaining work, or resolves an
   approval request.

**UJ-06 - Review performance**

1. Scheduled jobs collect YouTube analytics.
2. The system stores timestamped snapshots.
3. The user sees basic metrics for each publication and channel.

## 6. Scope

### 6.1 MVP v0.1

| Capability | MVP |
|---|---|
| ASP.NET Core application with Blazor and MudBlazor | Yes |
| ASP.NET Core Identity authentication | Yes |
| One YouTube channel | Yes |
| Channel profile and strategy | Yes |
| Editorial calendar | Yes |
| Scheduled productions | Yes |
| Topic generation | Yes |
| Basic structured research | Yes |
| Structured script generation | Yes |
| Independent script review | Yes |
| One LLM provider | Yes |
| One research provider or LLM-backed implementation | Yes |
| One voice provider | Yes |
| Wan 2.2 video generation on RunPod | Yes |
| Scene assembly into a full video | Yes |
| Video validation | Yes |
| Thumbnail generation | Yes |
| Metadata and captions generation | Yes |
| Azure Blob Storage | Yes |
| YouTube OAuth, upload, and scheduled publication | Yes |
| Full Auto and Review Mode | Yes |
| Topic, script, video, and metadata approval gates | Yes |
| Workflow retries, cancellation, and status | Yes |
| Basic analytics snapshots | Yes |
| OpenTelemetry observability | Yes |
| Azure App Service deployment | Yes |

### 6.2 Explicitly out of scope for MVP

- multiple channels per installation;
- teams, invitations, and role-based editorial workflows;
- YouTube Shorts, podcasts, clips, or non-YouTube destinations;
- automatic strategy optimization from analytics;
- title or thumbnail A/B testing;
- comment automation;
- automatic thumbnail replacement;
- multiple implementations for each provider category;
- advanced channel memory and recommendation models;
- fully automated originality scoring as a publication gate.

These exclusions do not prevent the domain model and provider contracts from
remaining extensible.

## 7. Binding Product and Architecture Principles

1. The central lifecycle entity is `Production`, not `Video`.
2. The application is a workflow orchestrator, never one monolithic background
   operation.
3. Every workflow stage is independent, retryable, observable, resumable,
   idempotent, cancellable where possible, and replaceable.
4. External providers are accessed only through provider abstractions.
5. External services are assumed to fail, hang, change APIs, or return invalid
   output.
6. Generated topics, research, scripts, and metadata are structured data, not
   large Markdown blobs.
7. Research is stored separately from scripts.
8. Script review is a distinct second pass.
9. Canonical generated assets live in Azure Blob Storage, not only on an
   application worker.
10. Publishing retries must never create duplicate YouTube uploads.
11. Quality and originality take priority over maximum production volume.
12. The domain model and workflow engine take priority over broad UI coverage or
    additional providers.

## 8. Technical Baseline

| Area | Technology |
|---|---|
| Runtime / backend | .NET 10, ASP.NET Core |
| Frontend | Blazor with MudBlazor |
| Database | PostgreSQL |
| ORM | Entity Framework Core |
| Scheduler and durable jobs | Hangfire |
| Queue | Azure Service Bus |
| Object storage | Azure Blob Storage |
| Secrets | Azure Key Vault |
| Hosting | Azure App Service for the web app; continuous WebJob for the worker on a Basic-or-higher Always On plan, or separate hosting when isolation is required |
| User authentication | ASP.NET Core Identity |
| YouTube authentication | OAuth 2.0 |
| Observability | OpenTelemetry |
| First video generator | Wan 2.2 on RunPod Serverless |
| Full-video assembly | FFmpeg or equivalent behind an abstraction |

## 9. Domain Model

### 9.1 Aggregate ownership

```text
Channel
  |-- ChannelProfile
  |-- ChannelStrategy
  |-- ContentCalendar
  |-- Productions
  |-- ProviderConfigurations
  |-- AnalyticsSnapshots
  `-- ChannelMemory

Production
  |-- ContentIdea
  |-- ResearchDocuments
  |-- Script
  |-- ProductionAssets
  |-- VideoRender
  |-- Thumbnail
  |-- PublicationMetadata
  |-- Publication
  |-- Approvals
  `-- WorkflowExecution
```

### 9.2 Initial entities

| Entity | Responsibility |
|---|---|
| `User` | Authenticated operator identity |
| `Channel` | Root aggregate for the configured YouTube channel |
| `ChannelProfile` | Audience, language, tone, duration, style, and CTA settings |
| `ChannelStrategy` | Topics, content goals, constraints, and content types |
| `ContentCalendar` | Planned publishing slots and associated content |
| `ContentIdea` | Structured topic, angle, rationale, audience, and duration |
| `Production` | Complete lifecycle and current state of one content item |
| `ResearchDocument` | Structured research package for a Production |
| `ResearchSource` | Source URL, publication data, claims, facts, and quotes |
| `Script` | Structured hook, intro, sections, conclusion, and CTA |
| `ScriptSection` | Narration and visual direction for one script segment |
| `ProductionAsset` | Canonical asset identity, type, URI, checksum, and metadata |
| `VideoRender` | Provider job, scene status, render status, and output |
| `Thumbnail` | Generated candidates, selected candidate, and prompt |
| `PublicationMetadata` | Title candidates, selected title, description, and tags |
| `Publication` | YouTube identifiers, scheduling, status, and remote state |
| `Approval` | Gate type, decision, actor, reason, and timestamps |
| `WorkflowExecution` | One orchestrated Production run |
| `WorkflowStep` | One durable stage attempt and its result |
| `ProviderConfiguration` | Provider selection and non-secret settings |
| `AnalyticsSnapshot` | Timestamped publication or channel metrics |
| `ChannelMemory` | Future persistent editorial and performance knowledge |

### 9.3 Required domain conventions

- Entities use stable identifiers and optimistic concurrency where competing
  workflow updates are possible.
- State transitions occur through domain behavior, not arbitrary status
  assignment.
- Provider job IDs and remote publication IDs are persisted immediately.
- Generated artifacts reference immutable or versioned Blob Storage objects.
- Provider secrets are referenced by Key Vault secret name or configuration key,
  never stored in domain records.
- All timestamps are stored as UTC instants; channel publishing preferences keep
  an IANA/Windows-compatible time-zone identifier separately.
- AI disclosure is stored per Production using:
  `None`, `ProductionAssistance`, `SyntheticVoice`, `SyntheticVisuals`,
  `RealisticSyntheticContent`, and `RequiresPlatformDisclosure`.

## 10. Production State Machine

The Production lifecycle is an explicit state machine:

```text
Idea
  -> Researching
  -> ScriptDraft
  -> ScriptReview
  -> ScriptReady
  -> Rendering
  -> VideoReady
  -> MetadataReady
  -> Uploading
  -> Scheduled
  -> Published

Any active state -> Failed
```

### 10.1 State requirements

**FR-STATE-01:** Only defined transitions are permitted.

**FR-STATE-02:** A transition records its timestamp and originating workflow
step.

**FR-STATE-03:** Invalid transitions fail explicitly and do not modify state.

**FR-STATE-04:** A failed Production retains the last successful state, failed
step, failure reason, and retryability.

**FR-STATE-05:** Approval gates pause progression without marking the Production
as failed.

**FR-STATE-06:** Retrying a step does not repeat completed downstream-irrelevant
work or create duplicate external resources.

The implementation may introduce explicit waiting or cancellation fields if
needed, but must not weaken the defined lifecycle.

## 11. Functional Requirements

### 11.1 Identity and access

**FR-AUTH-01:** Users can register, sign in, sign out, and manage their account
using ASP.NET Core Identity.

**FR-AUTH-02:** All channel, production, asset, provider, approval, publication,
and analytics data is scoped to the authenticated user.

**FR-AUTH-03:** Sensitive operations reject unauthenticated requests and do not
leak resource existence across users.

### 11.2 Channel profile and strategy

**FR-CHANNEL-01:** The user can configure channel name, topic, audience,
language, tone, target duration, publishing frequency, publishing time, time
zone, content types, thumbnail style, CTA, source requirements, and approval
mode.

**FR-CHANNEL-02:** The user can define allowed topics, excluded topics, editorial
constraints, trusted sources, and style guidance.

**FR-CHANNEL-03:** Automation cannot start until all required settings and
provider connections validate successfully.

**FR-CHANNEL-04:** The MVP enforces a single-channel limit in application
behavior.

### 11.3 Provider configuration

**FR-PROVIDER-01:** The system exposes abstractions for `ILLMProvider`,
`IResearchProvider`, `IVoiceProvider`, `IImageProvider`, `IVideoGenerator`, and
`IThumbnailProvider`.

**FR-PROVIDER-02:** Provider configuration stores provider type and non-secret
settings while secrets remain in Azure Key Vault.

**FR-PROVIDER-03:** Provider calls use cancellation and explicit timeouts.

**FR-PROVIDER-04:** Provider failures retain diagnostic context without logging
credentials or sensitive payloads.

**FR-PROVIDER-05:** Provider responses are validated before becoming accepted
domain artifacts.

### 11.4 Editorial calendar and ideas

**FR-PLAN-01:** The user can view planned productions by date.

**FR-PLAN-02:** Topic generation uses channel strategy, existing calendar,
previous topics, audience, and content goals.

**FR-PLAN-03:** A generated idea includes topic, angle, target audience,
rationale, expected duration, and generation provenance.

**FR-PLAN-04:** The user can add, edit, move, accept, reject, or regenerate an
idea before production begins.

**FR-PLAN-05:** Accepting or scheduling an idea creates a Production exactly
once.

### 11.5 Research

**FR-RESEARCH-01:** Research output stores sources, URLs, facts, statistics,
quotes, publication dates, claims, and counterarguments as structured data.

**FR-RESEARCH-02:** Each important claim can reference one or more sources.

**FR-RESEARCH-03:** Research remains independently viewable and auditable after
script generation.

**FR-RESEARCH-04:** Invalid, empty, or insufficiently sourced research fails
validation instead of silently continuing.

### 11.6 Script generation and review

**FR-SCRIPT-01:** A script contains `hook`, `intro`, ordered sections, a
`conclusion`, and `cta`.

**FR-SCRIPT-02:** Each section includes `title`, `narration`, and
`visualDirection`.

**FR-SCRIPT-03:** Script generation uses the accepted idea, research, channel
strategy, target duration, and prior-content context.

**FR-SCRIPT-04:** Script review is a separate workflow step and provider call.

**FR-SCRIPT-05:** Review checks factual support, hallucinations, repetition,
tone, duration, similarity, banned phrases, structure duplication, and source
quality.

**FR-SCRIPT-06:** Review returns structured findings, severity, disposition, and
recommended corrections.

**FR-SCRIPT-07:** A script that does not pass configured quality rules cannot
progress to rendering without an explicit override or approved revision.

### 11.7 Voice, scenes, and video generation

**FR-VIDEO-01:** Narration audio is generated through `IVoiceProvider` and stored
as a canonical asset.

**FR-VIDEO-02:** Visual directions are converted into ordered scene briefs with
duration, prompt, and script-section linkage.

**FR-VIDEO-03:** Wan 2.2 is accessed through `IVideoGenerator`, not directly from
workflow or UI code.

**FR-VIDEO-04:** A RunPod render is submitted asynchronously through `/run`; the
returned job ID is persisted before polling begins.

**FR-VIDEO-05:** Status is checked asynchronously through `/status` in later job
executions. A worker must not block while waiting for a render.

**FR-VIDEO-06:** Before resubmitting, retry logic checks the persisted job ID and
remote status.

**FR-VIDEO-07:** Each short generated clip is stored and linked to its scene.

**FR-VIDEO-08:** A separate assembly step combines clips, narration, transitions,
and captions into the final video.

**FR-VIDEO-09:** Video validation checks file readability, expected duration,
audio presence, dimensions, codec compatibility, scene completeness, and obvious
provider failure artifacts.

**FR-VIDEO-10:** Validation failure retains source clips and diagnostics for
repair or regeneration.

### 11.8 Assets

**FR-ASSET-01:** Canonical assets use this Blob Storage prefix:

```text
/channels/{channelId}/productions/{productionId}/
```

**FR-ASSET-02:** The canonical set supports `topic.json`, `research.json`,
`script.json`, `narration.mp3`, scene clips, `video.mp4`, `thumbnail.png`,
`captions.srt`, and `metadata.json`.

**FR-ASSET-03:** Asset records include type, URI, media type, size, checksum,
creation time, producing step, and version or replacement relationship.

**FR-ASSET-04:** Retrying an upload verifies whether the expected canonical asset
already exists and matches its checksum.

### 11.9 Thumbnails and publication metadata

**FR-META-01:** Metadata generation produces multiple title candidates,
description, tags, hashtags, chapters, playlist recommendation, thumbnail
prompt, pinned-comment draft, short description, and social-promotion text where
applicable.

**FR-META-02:** Every generated title candidate is persisted, including the
selected title.

**FR-META-03:** Thumbnail generation is an independent subsystem that uses the
script, title, visual identity, and thumbnail guidelines.

**FR-META-04:** The system stores multiple thumbnail candidates and one selected
candidate.

**FR-META-05:** Captions are generated or derived from final narration timing and
stored as a canonical asset.

### 11.10 Approvals

**FR-APPROVAL-01:** The user can independently enable gates for topic, script,
video, and metadata.

**FR-APPROVAL-02:** Full Auto proceeds without human gates; Review Mode pauses at
configured gates.

**FR-APPROVAL-03:** An approval records type, artifact version, decision, actor,
reason, and timestamps.

**FR-APPROVAL-04:** Replacing an approved artifact invalidates the applicable
approval.

**FR-APPROVAL-05:** Rejection can request regeneration or return the Production
to the appropriate editable stage.

### 11.11 Workflow engine and jobs

The initial job catalog includes:

```text
GenerateTopicJob
ResearchTopicJob
GenerateScriptJob
ReviewScriptJob
GenerateAudioJob
GenerateVideoJob
PollVideoStatusJob
AssembleVideoJob
ValidateVideoJob
GenerateThumbnailJob
GenerateMetadataJob
GenerateCaptionsJob
UploadVideoJob
UploadThumbnailJob
UploadCaptionsJob
ScheduleVideoJob
CollectAnalyticsJob
```

**FR-WORKFLOW-01:** Each job is independently executable and has a clear input
and output contract.

**FR-WORKFLOW-02:** Each execution records status, attempt number, start and end
time, provider correlation IDs, failure category, failure reason, and output
references.

**FR-WORKFLOW-03:** Jobs are idempotent for the same Production, step, and input
version.

**FR-WORKFLOW-04:** Retry policies distinguish transient, rate-limit, validation,
configuration, cancellation, and permanent failures.

**FR-WORKFLOW-05:** Jobs propagate cancellation where providers support it and
stop scheduling downstream work after cancellation.

**FR-WORKFLOW-06:** A user can retry an eligible failed step without manually
changing database state.

**FR-WORKFLOW-07:** Hangfire schedules durable work; Azure Service Bus decouples
long-running or independently scaled workers where needed.

**FR-WORKFLOW-08:** Concurrent execution is protected against duplicate step
effects.

**FR-WORKFLOW-09:** Workflow progress is derived from persisted executions and
domain state, not transient in-memory state.

### 11.12 YouTube integration and publishing

**FR-YT-01:** The user connects the channel through YouTube OAuth with the
minimum required scopes.

**FR-YT-02:** OAuth tokens are encrypted or held in an appropriate secure token
store and never exposed to the browser or logs.

**FR-YT-03:** Publishing supports video, title, description, tags, thumbnail,
captions, playlist, privacy, and scheduled publication.

**FR-YT-04:** The YouTube video ID and upload/session identifiers are persisted
as soon as they are known.

**FR-YT-05:** Before starting or repeating an upload, the job reconciles local
and remote state to prevent duplicates.

**FR-YT-06:** Partial success is represented explicitly; for example, a video may
exist remotely while thumbnail upload or scheduling still requires retry.

**FR-YT-07:** The system records publication status and actionable API failures.

**FR-YT-08:** AI disclosure settings are applied or surfaced according to
current YouTube requirements.

### 11.13 Analytics

**FR-ANALYTICS-01:** Scheduled jobs collect views, watch time, average view
duration, click-through rate where available, likes, comments, subscribers
gained, retention, and impressions.

**FR-ANALYTICS-02:** Metrics are stored as timestamped snapshots rather than
overwriting history.

**FR-ANALYTICS-03:** The user can view basic publication and channel performance.

**FR-ANALYTICS-04:** Snapshots retain links to Production, Publication, selected
title, thumbnail, content type, duration, and publishing time so later versions
can evaluate performance patterns.

### 11.14 User interface

The initial navigation is:

```text
Channels
Content Calendar
Ideas
Scripts
Productions
Assets
Publications
Analytics
Automations
```

The MVP may combine closely related areas to reduce UI scope, provided all core
journeys remain available.

**FR-UI-01:** The dashboard summarizes active, waiting-for-approval, failed,
scheduled, and published Productions.

**FR-UI-02:** The Production detail view shows state, step history, attempts,
failures, approvals, artifacts, and publication details.

**FR-UI-03:** The UI provides explicit loading, empty, validation, failure, and
success states.

**FR-UI-04:** Destructive or externally visible actions require clear
confirmation.

**FR-UI-05:** The UI is usable at desktop and mobile widths and meets baseline
keyboard and screen-reader accessibility expectations.

## 12. Non-Functional Requirements

### 12.1 Reliability

**NFR-REL-01:** No process depends on in-memory workflow state for recovery.

**NFR-REL-02:** Application restarts do not lose accepted work or remote job IDs.

**NFR-REL-03:** All external calls have bounded timeouts, cancellation, and
documented retry behavior.

**NFR-REL-04:** Poison or permanently failing work becomes visible and does not
retry forever.

### 12.2 Security and privacy

**NFR-SEC-01:** Secrets are stored in Azure Key Vault and supplied through
managed identity where possible.

**NFR-SEC-02:** Logs and telemetry redact OAuth tokens, API keys, credentials,
and sensitive provider payloads.

**NFR-SEC-03:** Authorization is enforced server-side for every user-owned
resource.

**NFR-SEC-04:** OAuth state, redirect validation, token refresh, and revocation
follow current platform guidance.

### 12.3 Observability

**NFR-OBS-01:** OpenTelemetry traces correlate HTTP requests, workflow
executions, jobs, provider calls, and publication operations.

**NFR-OBS-02:** Structured logs include Production, workflow, step, attempt, and
provider correlation identifiers.

**NFR-OBS-03:** Metrics cover job duration, queue delay, retry count, failure
rate, provider latency, render duration, upload duration, and production
throughput.

**NFR-OBS-04:** Health checks distinguish application, database, queue, storage,
and critical provider dependencies where appropriate.

### 12.4 Performance and scale

**NFR-PERF-01:** Interactive pages should return primary content within two
seconds under normal MVP load, excluding external media downloads.

**NFR-PERF-02:** Long-running AI, render, assembly, and upload work never blocks
an HTTP request.

**NFR-PERF-03:** Worker concurrency is configurable to respect provider quotas
and infrastructure capacity.

### 12.5 Maintainability and quality

**NFR-MAIN-01:** Domain, application, infrastructure, provider, worker, and UI
concerns have explicit boundaries.

**NFR-MAIN-02:** Provider contracts and workflow behavior have automated tests
using deterministic fakes.

**NFR-MAIN-03:** State transitions, idempotency, duplicate-upload prevention, and
authorization receive dedicated tests.

**NFR-MAIN-04:** Database schema changes use reviewed migrations.

**NFR-MAIN-05:** The build, tests, formatting, and security checks run in CI.

## 13. Quality and Originality

Quality is a product requirement, not a later optimization.

For MVP, script review must produce enough structured information for a human or
rule-based gate to assess:

- factual support and unsupported claims;
- repeated phrases and sections;
- similarity to previous scripts;
- new-information density;
- source diversity and quality;
- tone and audience fit;
- expected narration duration;
- visual-direction completeness.

Advanced originality scoring and analytics-driven optimization remain post-MVP,
but data required for them must be retained from the beginning.

## 14. Key Risks and Mitigations

| Risk | Mitigation |
|---|---|
| Providers fail or return invalid output | Validate outputs, classify failures, retry safely, preserve diagnostics |
| Long Wan 2.2 rendering time | Submit asynchronously, persist RunPod job ID, poll in later jobs |
| Wan 2.2 produces only short clips | Generate per-scene clips and assemble in a separate step |
| Duplicate YouTube uploads | Persist remote IDs early and reconcile remote state before retry |
| Low-quality or repetitive content | Separate research and review, retain provenance, add quality gates |
| Workflow state corruption | Explicit state machine, transactions, concurrency control, durable executions |
| Lost generated files | Canonical Blob Storage assets with checksums |
| Secret leakage | Key Vault, managed identity, log redaction, server-side token storage |
| Scope expansion delays MVP | Enforce section 6 scope and implementation order |
| Analytics unavailable or delayed | Store partial snapshots and expose collection status explicitly |

## 15. Delivery Strategy and Dependencies

Delivery follows vertical foundations before external integrations:

```text
Foundation
  -> Domain and state machine
  -> Provider contracts
  -> Channel configuration
  -> Calendar and workflow runtime
  -> Content generation
  -> Media production
  -> Asset persistence
  -> YouTube publishing
  -> Approval experience
  -> Analytics
  -> Hardening and test-channel validation
```

Work on downstream stages may use deterministic fake providers before production
integrations are available.

## 16. GitHub Issue Backlog

### How to use this backlog

- Create one GitHub milestone named `MVP v0.1`.
- Create one issue for each `TASK-*` item.
- Create one tracking issue for each `EPIC-*` section and add its tasks as a
  checklist.
- Preserve the IDs in issue titles, for example:
  `[TASK-DOM-01] Create domain project structure`.
- Add requirement IDs from section 11 to each issue body.
- Record dependencies using `Blocked by` and `Blocks`.
- Close a task only when its acceptance criteria and the shared Definition of
  Done are satisfied.

Suggested labels:

```text
type:epic
type:feature
type:infrastructure
type:test
type:documentation
area:domain
area:workflow
area:providers
area:ui
area:storage
area:youtube
area:analytics
priority:p0
priority:p1
priority:p2
status:blocked
```

### EPIC-FOUND - Solution foundation

- [ ] **TASK-FOUND-01:** Define solution architecture and create Domain,
  Application, Infrastructure, Providers, Workers, Web, and test projects.
  Acceptance: project references enforce intended dependency direction; the
  solution builds.
- [ ] **TASK-FOUND-02:** Add baseline configuration and environment validation.
  Acceptance: missing required configuration produces actionable startup or
  readiness errors without exposing secrets.
- [ ] **TASK-FOUND-03:** Add PostgreSQL and Entity Framework Core foundations.
  Acceptance: local database setup works; migrations can be applied
  non-interactively.
- [ ] **TASK-FOUND-04:** Add ASP.NET Core Identity and authenticated app shell.
  Acceptance: registration, sign-in, sign-out, and protected routes work.
- [ ] **TASK-FOUND-05:** Add MudBlazor and the responsive application layout.
  Acceptance: navigation and baseline accessibility work at desktop and mobile
  widths.
- [ ] **TASK-FOUND-06:** Add CI for restore, build, test, formatting, and
  dependency/security checks.
  Acceptance: CI runs on pull requests and blocks merges on failure.
- [ ] **TASK-FOUND-07:** Add test architecture, builders, deterministic clock,
  fake providers, and integration-test database strategy.
  Acceptance: unit and integration tests run locally and in CI.

Depends on: none.

### EPIC-DOM - Domain model and persistence

- [ ] **TASK-DOM-01:** Model `Channel`, `ChannelProfile`, and `ChannelStrategy`.
- [ ] **TASK-DOM-02:** Model `ContentCalendar`, calendar slots, and
  `ContentIdea`.
- [ ] **TASK-DOM-03:** Model `Production` and its aggregate relationships.
- [ ] **TASK-DOM-04:** Model research, scripts, script sections, and review
  findings.
- [ ] **TASK-DOM-05:** Model assets, scenes, video renders, thumbnails, and
  publication metadata.
- [ ] **TASK-DOM-06:** Model publications, approvals, analytics snapshots,
  provider configurations, and AI disclosure.
- [ ] **TASK-DOM-07:** Configure EF Core mappings, ownership, indexes,
  constraints, concurrency, and initial migration.
- [ ] **TASK-DOM-08:** Add domain serialization contracts for structured topic,
  research, script, review, and metadata documents.
- [ ] **TASK-DOM-09:** Test aggregate invariants, ownership, concurrency, and
  persistence round trips.

Acceptance for every domain task: invariants are enforced by domain behavior;
invalid states fail explicitly; persistence mappings and tests are included.

Depends on: `EPIC-FOUND`.

### EPIC-STATE - Production state machine

- [ ] **TASK-STATE-01:** Define Production states and permitted transitions.
- [ ] **TASK-STATE-02:** Implement transition commands with timestamps,
  originating step, and failure context.
- [ ] **TASK-STATE-03:** Model workflow pause, failure, retry eligibility, and
  cancellation without implicit strings.
- [ ] **TASK-STATE-04:** Add exhaustive transition and invalid-transition tests.

Acceptance: only the lifecycle in section 10 is permitted; all transitions are
auditable and covered by tests.

Depends on: `TASK-DOM-03`.

### EPIC-PROV - Provider abstractions and configuration

- [ ] **TASK-PROV-01:** Define common provider result, error, timeout, usage, and
  correlation contracts.
- [ ] **TASK-PROV-02:** Define `ILLMProvider` and `IResearchProvider`.
- [ ] **TASK-PROV-03:** Define `IVoiceProvider`.
- [ ] **TASK-PROV-04:** Define `IImageProvider` and `IThumbnailProvider`.
- [ ] **TASK-PROV-05:** Define `IVideoGenerator` and scene/render contracts.
- [ ] **TASK-PROV-06:** Define video assembly and validation abstractions.
- [ ] **TASK-PROV-07:** Implement provider configuration persistence and Key
  Vault secret references.
- [ ] **TASK-PROV-08:** Implement provider health/configuration validation.
- [ ] **TASK-PROV-09:** Add deterministic fake providers and provider contract
  tests.

Acceptance: application and workflow code depend only on abstractions; all calls
support cancellation, timeout, validation, and typed errors.

Depends on: `EPIC-DOM`.

### EPIC-CHANNEL - Channel setup

- [ ] **TASK-CHANNEL-01:** Build channel profile create/edit UI and validation.
- [ ] **TASK-CHANNEL-02:** Build channel strategy and editorial-constraint UI.
- [ ] **TASK-CHANNEL-03:** Build publishing cadence, time-zone, and approval-mode
  configuration.
- [ ] **TASK-CHANNEL-04:** Build provider selection and connection-status UI
  without exposing secrets.
- [ ] **TASK-CHANNEL-05:** Enforce MVP single-channel behavior and ownership
  authorization.
- [ ] **TASK-CHANNEL-06:** Add channel-readiness validation before automation can
  start.

Acceptance: a user can create a complete, validated channel configuration and
cannot access another user's resources.

Depends on: `EPIC-DOM`, `EPIC-PROV`, `TASK-FOUND-04`.

### EPIC-PLAN - Editorial calendar and topic planning

- [ ] **TASK-PLAN-01:** Implement calendar-slot and scheduling application
  services.
- [ ] **TASK-PLAN-02:** Build month/week calendar views and slot editing.
- [ ] **TASK-PLAN-03:** Implement structured topic-generation prompt and output
  validation.
- [ ] **TASK-PLAN-04:** Implement topic candidate list, accept, reject, edit, and
  regenerate actions.
- [ ] **TASK-PLAN-05:** Create a Production exactly once when an idea is accepted
  or scheduled.
- [ ] **TASK-PLAN-06:** Add calendar and topic-planning tests, including
  time-zone and duplicate-creation cases.

Acceptance: a validated idea can be scheduled and produces one traceable
Production.

Depends on: `EPIC-CHANNEL`, `EPIC-STATE`, `TASK-PROV-02`.

### EPIC-WF - Workflow runtime and job tracking

- [ ] **TASK-WF-01:** Add Hangfire persistence and dashboard authorization.
- [ ] **TASK-WF-02:** Add Azure Service Bus infrastructure and message contracts
  for independently scaled work.
- [ ] **TASK-WF-03:** Implement workflow execution and step-attempt persistence.
- [ ] **TASK-WF-04:** Implement job idempotency keys and concurrency guards.
- [ ] **TASK-WF-05:** Implement typed retry policies and backoff by failure
  category.
- [ ] **TASK-WF-06:** Implement cancellation and downstream scheduling guards.
- [ ] **TASK-WF-07:** Implement manual retry from the failed eligible step.
- [ ] **TASK-WF-08:** Implement approval waiting and resume behavior.
- [ ] **TASK-WF-09:** Build workflow status and step-history UI.
- [ ] **TASK-WF-10:** Add restart, duplicate-delivery, concurrency, retry, and
  cancellation integration tests.

Acceptance: a fake-provider Production can traverse the workflow, survive an app
restart, pause for approval, and recover from injected transient failures.

Depends on: `EPIC-STATE`, `EPIC-PROV`, `TASK-FOUND-03`.

### EPIC-CONTENT - Research, scripts, and review

- [ ] **TASK-CONTENT-01:** Integrate the first LLM provider.
- [ ] **TASK-CONTENT-02:** Implement `ResearchTopicJob` and structured research
  validation.
- [ ] **TASK-CONTENT-03:** Implement source and claim persistence and research
  viewer.
- [ ] **TASK-CONTENT-04:** Implement `GenerateScriptJob` and structured script
  validation.
- [ ] **TASK-CONTENT-05:** Implement `ReviewScriptJob` with structured quality
  findings.
- [ ] **TASK-CONTENT-06:** Implement script editing, versioning, and review UI.
- [ ] **TASK-CONTENT-07:** Implement duration estimation and revision flow.
- [ ] **TASK-CONTENT-08:** Add prompt/version provenance and content-generation
  tests using deterministic responses.

Acceptance: accepted research produces a structured, reviewable script; a script
cannot render until review requirements are satisfied.

Depends on: `EPIC-WF`, `TASK-PROV-02`, `EPIC-PLAN`.

### EPIC-STORAGE - Canonical asset storage

- [ ] **TASK-STORAGE-01:** Implement Azure Blob Storage client using managed
  identity.
- [ ] **TASK-STORAGE-02:** Implement canonical path generation and asset
  metadata.
- [ ] **TASK-STORAGE-03:** Implement checksum-based idempotent upload and
  download.
- [ ] **TASK-STORAGE-04:** Implement structured JSON artifact persistence.
- [ ] **TASK-STORAGE-05:** Build authorized asset list, metadata, preview, and
  download UI.
- [ ] **TASK-STORAGE-06:** Add Blob Storage integration tests, including retries
  and checksum mismatch.

Acceptance: generated artifacts survive worker disposal and can be located from
the Production record.

Depends on: `EPIC-DOM`, `TASK-PROV-07`.

### EPIC-MEDIA - Voice, Wan 2.2, assembly, and validation

- [ ] **TASK-MEDIA-01:** Integrate the first voice provider and implement
  `GenerateAudioJob`.
- [ ] **TASK-MEDIA-02:** Convert script visual directions into versioned scene
  briefs.
- [ ] **TASK-MEDIA-03:** Implement the RunPod Wan 2.2 client with typed
  `/run` and `/status` contracts.
- [ ] **TASK-MEDIA-04:** Implement idempotent render submission and immediate
  RunPod job-ID persistence.
- [ ] **TASK-MEDIA-05:** Implement non-blocking render polling and terminal-state
  handling.
- [ ] **TASK-MEDIA-06:** Store per-scene clips and render diagnostics.
- [ ] **TASK-MEDIA-07:** Integrate FFmpeg or equivalent behind the assembly
  abstraction.
- [ ] **TASK-MEDIA-08:** Implement `AssembleVideoJob` for clips, narration,
  transitions, and captions.
- [ ] **TASK-MEDIA-09:** Implement `ValidateVideoJob` and structured findings.
- [ ] **TASK-MEDIA-10:** Build scene/render progress and final-video review UI.
- [ ] **TASK-MEDIA-11:** Add contract, polling, retry, assembly, validation, and
  cancellation tests.

Acceptance: a script produces traceable scene clips and a validated final video;
retries do not resubmit an active or completed RunPod job.

Depends on: `EPIC-CONTENT`, `EPIC-STORAGE`, `TASK-PROV-03`,
`TASK-PROV-05`, `TASK-PROV-06`.

### EPIC-META - Thumbnail, metadata, and captions

- [ ] **TASK-META-01:** Implement thumbnail prompt and candidate generation.
- [ ] **TASK-META-02:** Implement thumbnail candidate selection and canonical
  storage.
- [ ] **TASK-META-03:** Implement structured metadata generation and validation.
- [ ] **TASK-META-04:** Persist all title candidates and final selection.
- [ ] **TASK-META-05:** Implement chapter generation against validated video
  timing.
- [ ] **TASK-META-06:** Implement SRT caption generation and timing validation.
- [ ] **TASK-META-07:** Build thumbnail and metadata review/edit UI.
- [ ] **TASK-META-08:** Add generation, selection, persistence, and validation
  tests.

Acceptance: each ready video has selected publication metadata, thumbnail, and
valid captions, with all alternatives retained.

Depends on: `EPIC-MEDIA`, `EPIC-STORAGE`, `TASK-PROV-04`.

### EPIC-APPROVAL - Approval gates

- [ ] **TASK-APPROVAL-01:** Implement approval policy evaluation by channel and
  stage.
- [ ] **TASK-APPROVAL-02:** Implement approve, reject, and request-regeneration
  commands.
- [ ] **TASK-APPROVAL-03:** Invalidate approval when its artifact version changes.
- [ ] **TASK-APPROVAL-04:** Build pending-approval queue and review experience.
- [ ] **TASK-APPROVAL-05:** Add Full Auto and Review Mode end-to-end tests.

Acceptance: enabled gates reliably stop downstream work and resume once; Full
Auto requires no human action.

Depends on: `TASK-WF-08`, `EPIC-CONTENT`, `EPIC-MEDIA`, `EPIC-META`.

### EPIC-YT - YouTube connection and publishing

- [ ] **TASK-YT-01:** Register YouTube API credentials and document local/cloud
  setup.
- [ ] **TASK-YT-02:** Implement OAuth connect, callback, refresh, revoke, and
  connection-status flows.
- [ ] **TASK-YT-03:** Implement secure token persistence and redaction tests.
- [ ] **TASK-YT-04:** Implement resumable video upload and persist remote IDs
  immediately.
- [ ] **TASK-YT-05:** Implement remote-state reconciliation and duplicate-upload
  prevention.
- [ ] **TASK-YT-06:** Implement title, description, tags, privacy, playlist, and
  AI-disclosure settings.
- [ ] **TASK-YT-07:** Implement thumbnail and captions upload as independently
  retryable steps.
- [ ] **TASK-YT-08:** Implement scheduled publication and status reconciliation.
- [ ] **TASK-YT-09:** Build publication status and actionable-error UI.
- [ ] **TASK-YT-10:** Add partial-success, retry, token-expiry, and
  duplicate-prevention integration tests.

Acceptance: a validated Production can be scheduled on a test channel, and
replaying every publishing step creates no duplicate video.

Depends on: `EPIC-META`, `EPIC-APPROVAL`, `EPIC-STORAGE`.

### EPIC-ANALYTICS - Basic analytics

- [ ] **TASK-ANALYTICS-01:** Implement YouTube Analytics API client and scopes.
- [ ] **TASK-ANALYTICS-02:** Implement `CollectAnalyticsJob` and collection
  schedule.
- [ ] **TASK-ANALYTICS-03:** Persist immutable publication and channel snapshots.
- [ ] **TASK-ANALYTICS-04:** Build basic publication and channel performance UI.
- [ ] **TASK-ANALYTICS-05:** Link snapshots to title, thumbnail, content type,
  duration, and publishing-time context.
- [ ] **TASK-ANALYTICS-06:** Add delayed, partial, unavailable, and
  rate-limited-data tests.

Acceptance: published videos accumulate timestamped performance history without
overwriting earlier observations.

Depends on: `EPIC-YT`, `EPIC-WF`.

### EPIC-OBS - Observability and operations

- [ ] **TASK-OBS-01:** Configure OpenTelemetry logs, metrics, and traces.
- [ ] **TASK-OBS-02:** Correlate HTTP, workflow, provider, RunPod, storage, and
  YouTube operations.
- [ ] **TASK-OBS-03:** Add job, queue, provider, render, upload, and throughput
  metrics.
- [ ] **TASK-OBS-04:** Add liveness, readiness, and dependency health checks.
- [ ] **TASK-OBS-05:** Add dashboards and alerts for stuck, repeatedly failing,
  or delayed Productions.
- [ ] **TASK-OBS-06:** Verify sensitive-data redaction across logs and traces.

Acceptance: an operator can identify where and why a Production is delayed or
failed without direct database inspection.

Depends on: start after `EPIC-WF`; complete after all external integrations.

### EPIC-AZURE - Azure infrastructure and deployment

- [ ] **TASK-AZURE-01:** Define local development dependencies and secure
  configuration workflow.
- [ ] **TASK-AZURE-02:** Provision PostgreSQL, Service Bus, Blob Storage, Key
  Vault, and required identities.
- [ ] **TASK-AZURE-03:** Provision Azure App Service for the web app and
  package the implemented worker as a continuous WebJob; choose separate
  hosting if media assembly cannot safely share the web plan.
- [ ] **TASK-AZURE-04:** Configure managed identity and least-privilege RBAC.
- [ ] **TASK-AZURE-05:** Configure networking, HTTPS, scale limits, quotas, and
  environment settings.
- [ ] **TASK-AZURE-06:** Add repeatable infrastructure-as-code deployment.
- [ ] **TASK-AZURE-07:** Add database migration and deployment runbook.
- [ ] **TASK-AZURE-08:** Add backup, retention, recovery, and operational
  documentation.

Acceptance: a clean environment can be deployed repeatably without embedding
secrets in source or deployment output.

Depends on: `EPIC-FOUND`; integration validation depends on relevant service
epics.

### EPIC-UX - Dashboard and operational experience

- [ ] **TASK-UX-01:** Build dashboard summary and actionable queues.
- [ ] **TASK-UX-02:** Build Production list with state, date, search, and filters.
- [ ] **TASK-UX-03:** Build Production detail with workflow timeline, artifacts,
  approvals, failures, and publication.
- [ ] **TASK-UX-04:** Add retry, cancel, regenerate, and confirmation
  interactions.
- [ ] **TASK-UX-05:** Add consistent loading, empty, validation, failure, and
  success states.
- [ ] **TASK-UX-06:** Verify responsive behavior, keyboard operation, focus,
  labels, contrast, and reduced-motion preferences using Playwright.

Acceptance: the primary journeys in section 5 can be completed without direct
database, Hangfire, storage-account, or provider-console access.

Depends on: implemented incrementally with each product epic.

### EPIC-HARDEN - End-to-end hardening and MVP validation

- [ ] **TASK-HARDEN-01:** Add complete fake-provider happy-path end-to-end test.
- [ ] **TASK-HARDEN-02:** Add fault-injection tests for every external stage.
- [ ] **TASK-HARDEN-03:** Add restart and deployment-during-work tests.
- [ ] **TASK-HARDEN-04:** Add authorization and tenant-isolation test suite.
- [ ] **TASK-HARDEN-05:** Add publishing idempotency and duplicate-detection
  regression suite.
- [ ] **TASK-HARDEN-06:** Run threat modeling and remediate MVP findings.
- [ ] **TASK-HARDEN-07:** Run accessibility, performance, and browser checks.
- [ ] **TASK-HARDEN-08:** Operate a real test channel for four consecutive weeks.
- [ ] **TASK-HARDEN-09:** Record quality baselines and tune prompts, validation,
  retries, and alerts.
- [ ] **TASK-HARDEN-10:** Complete release, rollback, incident, token-revocation,
  and provider-outage runbooks.
- [ ] **TASK-HARDEN-11:** Review MVP success criteria and document the release
  decision.

Acceptance: all section 4.2 criteria are met and evidence is linked from the
release decision.

Depends on: all MVP epics.

## 17. Shared Definition of Done

Every implementation issue is complete only when:

- acceptance criteria are satisfied and demonstrated;
- domain and authorization rules are enforced server-side;
- errors are explicit and actionable;
- retries and idempotency are considered for external or background work;
- relevant unit, integration, contract, or end-to-end tests are included;
- logs and telemetry contain correlation context without secrets;
- schema, configuration, operational, and user documentation is updated;
- accessibility and responsive behavior are checked for UI changes;
- `dotnet build` and relevant `dotnet test` commands pass;
- no unrelated scope is bundled into the change.

## 18. Issue Body Template

Use this template when creating tasks from section 16:

```markdown
## Objective

Describe the user or system outcome.

## Requirements

- FR-...
- NFR-...

## Scope

- Included:
- Excluded:

## Acceptance criteria

- [ ] Observable behavior or result
- [ ] Error, retry, authorization, or edge-case behavior
- [ ] Automated tests
- [ ] Documentation or telemetry updates

## Dependencies

Blocked by:
Blocks:

## Technical notes

Record constraints, contracts, migration needs, and relevant PRD sections.
Avoid prescribing implementation details that are not product constraints.
```

## 19. Post-MVP Roadmap

### V1 - Production automation

Complete the reliable idea-to-publication pipeline defined by this MVP.

### V2 - Content optimization

- performance-based topic recommendations;
- hook, title, thumbnail, length, and publishing-time analysis;
- advanced Channel Memory;
- originality scoring and publication thresholds;
- controlled A/B testing;
- suggested thumbnail replacement.

### V3 - Autonomous channel

- strategy updates driven by measured outcomes;
- automated editorial calendar optimization;
- experiments with explicit guardrails;
- multiple channels and teams;
- Shorts, podcasts, clips, and additional platforms;
- broader provider choice and automated provider routing.

## 20. Open Product Decisions

These decisions should become short discovery issues before their dependent
implementation begins:

1. Select the first LLM, research, voice, image, and thumbnail providers.
2. Define quantitative script-review and video-validation thresholds for MVP.
3. Define the default approval policy for a newly configured channel.
4. Define retention and deletion policy for prompts, provider responses, scene
   clips, failed renders, and superseded assets.
5. Select the exact FFmpeg hosting and execution strategy; assess whether an
   App Service WebJob can share the web plan or needs isolated hosting.
6. Define YouTube OAuth credential ownership and consent-screen rollout for
   local, test, and production environments.
7. Define RunPod endpoint image, model variant, GPU requirements, concurrency,
   timeout, and cost limits.
8. Decide whether Azure Service Bus is used for all worker dispatch or only
   independently scaled media/provider workloads alongside Hangfire.
9. Establish the test channel, editorial niche, and human quality-review rubric.
10. Define privacy, data export, account deletion, and asset deletion behavior
    required for the first external users.

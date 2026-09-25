# AutoCast — Agent Instructions

AutoCast is an AI-powered YouTube automation platform: an autonomous content operations pipeline covering planning, research, scripting, video production, metadata, publishing, and analytics. Tagline: *From idea to upload, automatically.*

> **Status:** The solution foundation is materialized; the content-production pipeline remains greenfield. The product spec and architectural decisions below are binding. Keep this file current as the codebase grows.

## Tech Stack (decided)

| Area | Technology |
|---|---|
| Runtime / Backend | .NET 10, ASP.NET Core |
| Frontend | Blazor with MudBlazor component library |
| Database | PostgreSQL |
| Scheduler / Jobs | Hangfire |
| Queue | Azure Service Bus |
| Storage | Azure Blob Storage |
| Secrets | Azure Key Vault |
| Hosting | Azure App Service (ASP.NET Core web app); continuous WebJob on the same Always On plan for the worker when implemented |
| Auth | ASP.NET Core Identity; YouTube via OAuth |
| Observability | OpenTelemetry |
| Video generation | Wan 2.2 (open-source T2V/I2V model) running on RunPod (https://www.runpod.io) via its API, behind `IVideoGenerator` |

The solution is `AutoCast\AutoCast.sln`, with projects for Domain, Application, Infrastructure, Providers, Workers, Web, and Tests. Keep dependencies flowing inward: Domain has no project references; Application may reference Domain; Infrastructure and Providers may reference Domain and Application; Web and Workers are composition roots.

Deploy the web project directly to Azure App Service without a container registry. Use an App Service Basic-or-higher plan with Always On for reliable scheduled work; the Free tier is for non-production UI evaluation only. The worker is currently a placeholder and must not be presented as a running production pipeline. When implemented, package and deploy it as a continuous WebJob or use separate hosting if media processing needs independent resources. PostgreSQL, Blob Storage, Key Vault, and Service Bus remain independent services; run database migrations as a controlled deployment step, not on every web startup. See `docs\DEVELOPMENT.md` for deployment considerations.

Run the standard workflow from the repository root:

```powershell
dotnet restore AutoCast\AutoCast.sln
dotnet build AutoCast\AutoCast.sln --configuration Release --no-restore
dotnet test AutoCast\AutoCast.sln --configuration Release
dotnet format AutoCast\AutoCast.sln --verify-no-changes --no-restore
```

PostgreSQL integration tests use Testcontainers and require a running Docker Engine. For unit-only feedback use `dotnet test AutoCast\AutoCast.sln --configuration Release --filter "Category!=Integration"`. Select a single test with `dotnet test AutoCast\AutoCast.sln --filter "FullyQualifiedName~TestName"`. See `docs\DEVELOPMENT.md` for local database, migrations, Identity, CI, and browser-check instructions.

**MCP servers:** Playwright MCP is configured (`.mcp.json` for Claude Code, `.vscode/mcp.json` for VS Code) — use it to verify the Blazor UI in a real browser.

**Agent skills:** Repo skills live in `.claude/skills/` (single location read by both Copilot and Claude Code): `frontend-design`, `csharp-async`, `dotnet-best-practices`, `dotnet-timezone`. Use `frontend-design` for any UI work.

## Core Architecture Principle

AutoCast is a **workflow orchestrator**, not one large AI prompt or a single background method (never `GenerateEverythingAndUpload()`). Every pipeline stage must be:

- independent, retryable, observable, resumable, idempotent
- replaceable and provider-independent
- designed assuming external AI/media services **will** fail, hang, or return garbage

The workflow engine and domain model are the engineering priority — not the UI or the number of AI providers.

## Domain Model

The central entity is **`Production`** (not `Video`) — it represents the full lifecycle of one piece of content and leaves room for Shorts, podcasts, clips, and other platforms.

Key entities: `User`, `Channel`, `ChannelProfile`, `ChannelStrategy`, `ContentCalendar`, `ContentIdea`, `Production`, `ResearchDocument`, `ResearchSource`, `Script`, `ScriptSection`, `ProductionAsset`, `VideoRender`, `Thumbnail`, `PublicationMetadata`, `Publication`, `Approval`, `WorkflowExecution`, `WorkflowStep`, `ProviderConfiguration`, `AnalyticsSnapshot`, `ChannelMemory`.

`Channel` owns profile, strategy, calendar, productions, provider configs, analytics, and memory. `Production` owns idea, research, script, assets, render, thumbnail, metadata, publication, approvals, and workflow execution.

### Production State Machine

Workflow state is an **explicit state machine**, not implicit status strings:

```
Idea → Researching → ScriptDraft → ScriptReview → ScriptReady → Rendering
→ VideoReady → MetadataReady → Uploading → Scheduled → Published | Failed
```

## Provider Abstractions

Never couple to a specific AI/media vendor. All external services sit behind interfaces:

```
ILLMProvider, IResearchProvider, IVoiceProvider,
IImageProvider, IVideoProvider / IVideoGenerator, IThumbnailProvider
```

Pattern example:

```csharp
public interface IVideoGenerator
{
    Task<VideoGenerationResult> GenerateAsync(VideoBrief brief, CancellationToken cancellationToken);
}
```

**First `IVideoGenerator` implementation: Wan 2.2 on RunPod.** The video model is Wan 2.2 (Alibaba's open-source text-to-video/image-to-video model) hosted on a RunPod serverless endpoint. Use the API asynchronously: submit the render job (`/run`), persist the returned job ID on the `VideoRender` entity, then poll `/status` from the workflow job — never block a worker waiting synchronously on a render. The stored job ID makes retries idempotent (check status before resubmitting). API key lives in Azure Key Vault, never in code or config files. Wan 2.2 generates short clips (seconds, not minutes), so `GenerateVideoJob` must split the script's `visualDirection` cues into per-scene clips and a later step must assemble them (e.g., FFmpeg) into the full video.

## Workflow Jobs

Each stage is an independent job (e.g., `GenerateTopicJob`, `ResearchTopicJob`, `GenerateScriptJob`, `ReviewScriptJob`, `GenerateAudioJob`, `GenerateVideoJob`, `ValidateVideoJob`, `GenerateThumbnailJob`, `GenerateMetadataJob`, `UploadVideoJob`, `ScheduleVideoJob`, `CollectAnalyticsJob`).

Every job must support: retries, logging, cancellation, idempotency, status tracking, failure reason, retry count, execution timestamps. Publishing jobs must be retryable **without creating duplicate YouTube uploads**.

## Key Conventions

- **Structured data over prose:** scripts, topics, research, and metadata are structured JSON objects (e.g., script = `hook`, `intro`, `sections[{title, narration, visualDirection}]`, `conclusion`, `cta`) — never one large Markdown blob.
- **Script review is a separate stage** (second AI pass) checking hallucinations, repetition, tone, duration, similarity to previous content, and source quality.
- **Research is stored separately** from generated scripts.
- **Asset storage:** canonical copies of all generated files go to Blob Storage under `/channels/{channelId}/productions/{productionId}/` (`topic.json`, `research.json`, `script.json`, `narration.mp3`, `video.mp4`, `thumbnail.png`, `captions.srt`, `metadata.json`).
- **Approval gates are configurable** per stage (topic, script, video, metadata); both Full Auto and Review Mode must be supported.
- **All generated title candidates are persisted** so analytics can later compare title styles against performance.
- **AI disclosure** is tracked per Production (`None`, `ProductionAssistance`, `SyntheticVoice`, `SyntheticVisuals`, `RealisticSyntheticContent`, `RequiresPlatformDisclosure`).
- **Quality over volume:** originality checks (similarity to previous scripts, repeated phrases, information density) are a product feature, not an afterthought.

## MVP Scope (v0.1)

One channel, one LLM/video/voice provider each, editorial calendar, scheduled production, topic/research/script generation with review, thumbnail + metadata generation, Blob Storage, YouTube upload with scheduled publication, job retries, workflow status, manual approval, basic analytics.

**Out of scope for MVP:** multi-channel, teams, Shorts, automated optimization, A/B testing, comment automation, automatic thumbnail replacement.

Success criterion: one configured channel publishing three good-quality videos per week without manual pipeline operation.

## Development Order

1. Domain model → 2. Production state machine → 3. Provider interfaces → 4. Channel configuration → 5. Content Calendar → 6. Workflow execution + job tracking → 7. First LLM provider → 8. Topic/script generation → 9. First video provider → 10. Blob Storage → 11. YouTube OAuth + publishing → 12. Approval gates → 13. Basic analytics.

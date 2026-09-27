# Development guide

## Solution layout

The solution is in `AutoCast/AutoCast.sln`.

| Project | Responsibility | References |
| --- | --- | --- |
| `AutoCast.Domain` | Vendor-independent domain model and business rules | None |
| `AutoCast.Application` | Use cases and application contracts | Domain |
| `AutoCast.Infrastructure` | PostgreSQL, EF Core, Identity persistence, and database readiness | Domain, Application |
| `AutoCast.Providers` | Adapters for external AI and media providers | Domain, Application |
| `AutoCast.Workers` | Background-job process and its composition root | Application, Infrastructure, Providers |
| `AutoCast.Web` | Blazor UI, Identity pages, and web composition root | Application, Infrastructure, Providers |
| `AutoCast.Tests` | Unit and isolated PostgreSQL integration tests | Projects under test |

Keep provider SDK types and persistence concerns out of `AutoCast.Domain` and `AutoCast.Application`. `AutoCast.Web` and `AutoCast.Workers` are composition roots.

## Prerequisites

- .NET SDK `10.0.401` (pinned by the repository `global.json`)
- Docker Engine with Docker Compose
- PowerShell for the commands below

## Start the local database and web app

The database password is generated locally and is never stored in the repository. The connection string is kept in ASP.NET Core user secrets.

```powershell
$env:POSTGRES_PASSWORD = [guid]::NewGuid().ToString("N")
docker compose up -d postgres

$connectionString = "Host=localhost;Port=5432;Database=autocast;Username=autocast;Password=$env:POSTGRES_PASSWORD"
dotnet user-secrets set "ConnectionStrings:AutoCast" $connectionString --project AutoCast\AutoCast.Web

$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet tool restore
dotnet ef database update --project AutoCast\AutoCast.Infrastructure --startup-project AutoCast\AutoCast.Web
dotnet run --project AutoCast\AutoCast.Web
```

The app requires `ConnectionStrings:AutoCast` and validates the setting at startup without echoing its value. `/health/ready` reports PostgreSQL readiness. To stop the local database, run `docker compose stop postgres`; its local named volume is retained.

For hosted environments, inject `ConnectionStrings__AutoCast` from the platform's secret store. Do not put connection strings, provider credentials, or tokens in `appsettings*.json`, source control, logs, or command-line arguments in deployment automation.

## Azure hosting

Host `AutoCast.Web` as a .NET 10 Azure App Service Web App; it does not require a Dockerfile or container registry. Use Azure Database for PostgreSQL Flexible Server (database `autocast`) with TLS required, a dedicated application credential (not the server administrator), and restricted network access. Supply `ConnectionStrings__AutoCast` as an App Service setting backed by a Key Vault reference where possible; enable the app's managed identity and grant only the permissions it needs. Configure HTTPS-only access and point health monitoring at `/health/ready`, which checks database connectivity (among other dependencies; see "Liveness and readiness" below), **not** whether migrations have run. A new database must receive the existing EF Core migrations as an explicit, controlled release step before the app is functional; do not run migration tooling on each web startup.

An App Service Free (F1) plan is appropriate only for a low-traffic demo. The web app now registers a PostgreSQL-backed Hangfire server, so reliable scheduling needs an **Always On** App Service plan (Basic or higher). `AutoCast.Workers` currently starts an empty host and is **not** deployed or automatically included in a web publish. After implementing the worker, package and deploy it separately as a continuous WebJob on the same plan; if FFmpeg or other media processing competes with the web app for CPU and memory, choose independent hosting. Keep Hangfire data in PostgreSQL and generated media in Blob Storage, not the App Service filesystem. Without Service Bus configuration, workflow-step dispatch falls back to an in-process queue and is **not durable across restarts**: do not rely on it for real publishing. Provision and configure Service Bus before enabling production workflows.

For a cost-sensitive first deployment, use one web app and one PostgreSQL server in the same region, with managed identity, Key Vault, and restrained telemetry. Blob Storage can be provisioned for future artifacts; none of the current web routes need Service Bus or a video-render worker. Restrict PostgreSQL firewall rules to the web app's published outbound IPs rather than enabling **Allow access to Azure services** (which grants access to all Azure services); reassess these rules if App Service outbound addresses change. Private networking is preferable for production and has additional networking cost and setup. Verify service pricing, database backups, budget alerts, and region-specific quotas before deployment.

`infra\main.bicep` creates the initial environment in `westeurope`; `infra\main.parameters.json` contains non-secret settings. The PostgreSQL administrator password must be generated securely at deployment and reused on subsequent Bicep deployments; never check it in, print it, put it in a CLI argument, or write it to a temporary file. Azure CLI accepts a JSON parameters object over standard input with `--parameters '@-'`. The first deployment leaves the PostgreSQL firewall closed. Obtain the web app's `possibleOutboundIpAddresses` from the deployment output and redeploy with those addresses supplied as `allowedWebOutboundIps`; do not substitute `0.0.0.0`. Bicep stores the initial connection string in Key Vault, and the web app reads it with a managed-identity Key Vault reference. Rotate the administrator password and provision a least-privilege app login before accepting real user data; this first-deployment bootstrap uses the admin login until that setup is completed. Deploy web code and run migrations only after the firewall and identity permissions are ready. Disable SCM basic publishing credentials after code deployment, and re-enable them only for deployments that require them. Bicep validation does not verify your subscription's SKU-specific capacity.

## Domain aggregates and artifacts

`Channel` owns its profile, strategy, calendar, ideas, provider configurations, analytics, and editorial memory. `Production` owns the selected idea and its independently versioned research, scripts, assets, renders, thumbnails, publication metadata, publication record, approvals, and workflow executions. The PostgreSQL mapping enforces the channel/production ownership boundary, unique per-owner channel, unique aggregate versions and workflow attempts, and optimistic concurrency on `Channel`, `Production`, and `WorkflowExecution`.

### Production state machine

A new production starts at `Idea`. Advance it with `Production.AdvanceState`, which permits only the next stage and requires a completed workflow step as provenance. State changes are append-only `ProductionStateTransition` records with UTC timestamps, aggregate versions, and workflow-step references; callers cannot set the lifecycle state directly.

`FailWorkflowStep` records `Failed` while retaining the last successful state, failed stage, retry eligibility, and a safe failure summary. Pass a concise, sanitized reason—never exception dumps, provider response bodies, or credentials. `RetryFailedWorkflowStep` creates the next attempt of that exact failed step and resumes its stage. `WaitWorkflowStepForApproval` records an approval pause without failing the production; an approved decision resumes the paused stage. `CancelProduction` is terminal and cancels active, queued, and approval-waiting workflow executions.

Create schema changes with EF Core migrations from the repository root:

```powershell
dotnet ef migrations add <MigrationName> --project AutoCast\AutoCast.Infrastructure --startup-project AutoCast\AutoCast.Web
dotnet ef database update --project AutoCast\AutoCast.Infrastructure --startup-project AutoCast\AutoCast.Web
```

Topic, research, script, script-review, and publication-metadata artifacts use typed JSON contracts with `schemaVersion: 1`. Deserialize with `ArtifactJsonSerializer`; it validates required fields, ownership references within each artifact, enum values, UTC timestamps, supported schema version, and rejects unknown JSON fields instead of silently accepting schema drift. Enum values are camel-case strings. Fixture examples live in `AutoCast\AutoCast.Tests\Domain\Fixtures`; add a fixture and round-trip/invalid-input tests when changing a contract. Persisted generated files belong in Blob Storage at the production's canonical asset path; domain and application records store metadata and references, not file bytes or provider secrets.

## Workflow runtime (Hangfire + Service Bus)

EPIC-WF (see GitHub issue #28, DISC-08) gives Hangfire and Azure Service Bus distinct
responsibilities so that slow or external-API-bound provider calls never block the web/Hangfire
host:

- **Hangfire** (PostgreSQL storage) owns scheduling and orchestration: it decides which workflow
  step runs next by reading persisted `WorkflowExecution`/`WorkflowStep` state, enqueues dispatch,
  and advances status on completion, failure, or cancellation. Hangfire reuses the application's
  existing `DatabaseOptions` connection string — no second connection string is configured.
  Register it with `AddAutoCastHangfire()` (`AutoCast.Infrastructure/DependencyInjection`), called
  after `AddAutoCastInfrastructure()`.
- **Service Bus** owns actual stage-execution dispatch: a Hangfire job publishes a versioned
  `WorkflowStepDispatchMessage` to a queue, and a `ServiceBusProcessor`-based hosted-service worker
  consumes it, checks persisted step state for idempotency before executing, executes the stage via
  a provider, and reports completion back into persisted state.

The Hangfire dashboard is mapped at `/hangfire` and is gated by
`AutoCast.Web.Hangfire.HangfireAuthorizationFilter`, which requires an authenticated Identity user
(MVP single-operator scope — tighten to a role check later without renaming the filter). It does
not use ASP.NET Core's endpoint authorization middleware; Hangfire's dashboard has its own
authorization gate (`DashboardOptions.Authorization`).

Because Hangfire jobs are persisted in PostgreSQL rather than kept in memory, an enqueued job
survives an application restart: `AutoCast.Tests/Infrastructure/HangfireDurabilityIntegrationTests.cs`
proves this by enqueuing a job, letting it complete, then building a second, independent Hangfire
storage/service-provider instance against the same database (simulating a restart) and confirming
the job's persisted history is still readable.

## Observability

`AddAutoCastObservability(configuration, serviceName)` (`AutoCast.Infrastructure/DependencyInjection/ObservabilityServiceCollectionExtensions.cs`) wires OpenTelemetry traces, metrics, and `ILogger`-based logging for both `AutoCast.Web` and `AutoCast.Workers`: ASP.NET Core and outbound HTTP instrumentation, .NET runtime metrics, and Npgsql tracing/metrics. With no `Observability:Otlp:Endpoint` configured, all three signals print to the console, so telemetry is observable locally with no collector, credentials, or Docker required. Set `Observability:Otlp:Endpoint` (e.g. `http://localhost:4317` for a local OpenTelemetry Collector, or a cloud backend's OTLP ingestion URI) to switch to OTLP export instead; this is a configuration-only change, mirroring the optional Key Vault/Service Bus fallback pattern above. Neither the ASP.NET Core nor HTTP client instrumentation captures request/response bodies, and no `Enrich*` callback is registered, so provider payloads, media bytes, connection strings, and Authorization headers never reach telemetry.

### Correlating a workflow-step attempt across boundaries

`AutoCast.Application.Workflow.Diagnostics` (`WorkflowTelemetry`, `WorkflowLogScope`, `WorkflowTraceContext`, `WorkflowCorrelationHttpMessageHandler`) extends the tracing/metrics/logging pipeline above so a single trace follows one Production/WorkflowExecution/WorkflowStep attempt end-to-end, across Hangfire, the Service Bus (or in-process) dispatch transport, and stage-effect execution (TASK-OBS-02; GitHub issue #134):

- `WorkflowStepExecutor.ExecuteAsync` and `WorkflowRetryProcessor.ProcessRetryAsync` each start an `Activity` (source `AutoCast.Workflow`, also registered with the tracing/metrics pipeline above) tagged with the production, workflow execution, workflow step, stage key, attempt number, and outcome, and open a matching `ILogger` scope carrying the same identifiers - `ProcessRetryAsync` is Hangfire's own job-execution entry point (`IBackgroundJobClient.Schedule<IWorkflowRetryProcessor>`), so its activity spans the Hangfire-invoked execution itself rather than only the enqueue call.
- `InProcessWorkflowStepDispatcher`/`ServiceBusWorkflowStepDispatcher` start a Producer-kind activity around the hand-off; its W3C trace context is captured onto the in-process delivery record or the Service Bus message's application properties (`traceparent`/`tracestate` - opaque identifiers only, never a secret or payload) so `InProcessWorkflowStepDispatchProcessor`/`ServiceBusWorkflowStepDispatchProcessor` can start a Consumer-kind activity that resumes the same trace before invoking the executor.
- A stage effect's own duration is recorded both as a log field and as the `autocast.workflow.stage_effect.duration` histogram on the `AutoCast.Workflow` meter (also registered with the metrics pipeline above).
- `WorkflowCorrelationHttpMessageHandler` is forward-looking groundwork for the RunPod (Wan 2.2), YouTube, and Blob Storage HTTP clients later content/media epics will add: it stamps the current activity's trace context and safe correlation identifiers as headers, and records `autocast.workflow.provider_http_call.duration`. No real provider client exists yet - a future one opts in with `services.AddHttpClient("RunPod").AddHttpMessageHandler<WorkflowCorrelationHttpMessageHandler>()`.

### Credential and sensitive-payload redaction

TASK-OBS-06 (GitHub issue #135) closes the gap the sections above leave open: every provider adapter builds its own failure/log messages, so nothing previously *guaranteed* one of them could never interpolate a raw credential into a message that then flows into logs, trace attributes, or a persisted failure reason. `AutoCast.Providers.Common.SecretRedactor` is the fix — a single, small, shared utility:

- `SecretRedactor.Redact(text)` pattern-matches the credential shapes this codebase's HTTP diagnostics can produce (an Azure Storage/Service Bus connection string's `AccountKey`/`SharedAccessKey`/`SharedAccessSignature` segment, an `Authorization: Bearer` value, a `sig=` SAS query parameter, a key-value or JSON field named like an API key/subscription key/client secret/access token/password) and replaces only the sensitive value with `[REDACTED]`.
- `ProviderFailure.Create` calls `Redact` on every message it is given, unconditionally — this is the single choke point every adapter's `ProviderFailure.Create` call already passes through, so every `ProviderFailure.Message` in the system gets this safety net whether or not the adapter that produced it remembered to redact anything itself. From there it is safe by construction wherever it is read: `WorkflowStepExecutor.ExecuteAsync` sets the failed step's `Activity` status and the persisted `WorkflowStep`/`Production` failure reason directly from `failure.Message`.
- `SecretRedactor.RedactKnownSecrets(text, knownSecrets...)` is the stronger, adapter-level guarantee: `AzureOpenAiLlmProvider`/`AzureOpenAiResearchProvider` (via the shared `AzureOpenAiChatCompletionClient`), `AzureOpenAiThumbnailProvider`, `AzureSpeechVoiceProvider`, and `RunPodVideoGenerator` each call it with their own configured API key before embedding a bounded response-body excerpt into a validation-category failure message (the one case where an upstream 4xx response could echo the credential it just rejected back verbatim) or, for RunPod, before surfacing a job's provider-reported error string as `VideoRender.FailureReason`.

**Allowed correlation fields.** Only these ever appear in a log record, trace attribute/span tag, or `ProviderFailure`/health-check message: the `Production`/`WorkflowExecution`/`WorkflowStep` id, the workflow stage key, the provider name (a fixed adapter identifier, e.g. `"RunPod"`), a correlation id, an HTTP status code, and a retry/attempt count. A key/token/connection string, or a full request/response body verbatim, is never one of them — see `WorkflowTelemetry`'s and `ProviderTelemetry`'s own tag documentation for the exact bounded set. `/health/live` and `/health/ready` never serialize a health check's `Exception` or `Data`, only its bounded `Status` string and a hand-written, secret-free `Description`.

**Data-minimization principle.** Every signal this system emits is scoped to what an operator needs to *locate and triage* a Production/step without ever needing the payload that caused the failure: an id to look the record up by, a category to know whether retrying makes sense, and a human-readable but credential-free description of what went wrong. Anything with a longer useful life than that — the literal provider request/response that produced a failure — belongs in DISC-04's "raw provider prompt/response trace" retention class, which is itself redacted at write time (not just at read time) and swept after 30 days; it is never assumed safe to fall back to logs or traces instead.

Not in scope here: secure persistence of a YouTube OAuth token (`TASK-YT-03`, a separate, not-yet-implemented epic (`EPIC-YT`)) — this section covers the provider adapters and workflow/observability surfaces that exist today, not that future token store.

### Detecting stuck, failing, or delayed Productions

TASK-OBS-05 (GitHub issue #138) adds the application-level detection/emission a future Azure Monitor
alert rule would attach to (actual alert-rule provisioning is out of scope — there is no
infrastructure-as-code in this repo yet, see `EPIC-AZURE`). `AutoCast.Application.Workflow.Diagnostics.ProductionHealthDetector`
runs on a recurring Hangfire job (`autocast-production-health-monitor`, registered by
`AddAutoCastProductionHealthMonitoring`, on the `ProductionHealthMonitor:CronSchedule` cron — default
every 5 minutes) and reports five conditions, each past a configurable threshold under the
`ProductionHealthMonitor` configuration section: a `WorkflowStep` stuck `Running` or
`WaitingForApproval`, a Production whose failure has exhausted its retry budget
(`WorkflowRetryPolicy`), workflow-step dispatch backlog growth (read from Hangfire's own monitoring
API via `IWorkflowBacklogProbe` — no new counter was introduced), and a `CalendarSlot` that missed its
scheduled cadence. `ProductionHealthSignalEmitter` (a singleton, so its de-duplication state persists
across cycles) turns each into a structured log record and a count on the `autocast.workflow.health_signal`
metric (the same `AutoCast.Workflow` Meter `WorkflowTelemetry` already registers, not a parallel one),
applying a re-arm interval so a persistently stuck condition does not re-alert every single cycle,
while a condition that recovers and later recurs always re-alerts immediately. See
`docs/RUNBOOK-production-health-signals.md` for what each condition means and how to locate the
affected Production/step/slot from the emitted signal alone.

### Liveness and readiness

`AutoCast.Web` exposes two unauthenticated health endpoints (`AddAutoCastHealthChecks()` in `AutoCast.Infrastructure/DependencyInjection/HealthChecksServiceCollectionExtensions.cs`, mapped in `Program.cs`), each returning a small JSON body (`{"status": "...", "checks": [{"name": "...", "status": "...", "description": "..."}]}`) with no connection string, secret, or exception detail:

- **`/health/live`** confirms only that the process is running; it makes no external call, so it never fails because a dependency is slow or down. Point a process-restart probe at this endpoint.
- **`/health/ready`** checks PostgreSQL connectivity (`AutoCast.Infrastructure/HealthChecks/DatabaseHealthCheck.cs`), the configured workflow-dispatch transport (`WorkflowDispatchHealthCheck.cs`; the unconfigured in-process fallback is a known, non-durable configuration, not a failure), and the MVP-critical provider kinds (LLM, voice, video) the single configured channel has actually enabled (`ProviderReadinessHealthCheck.cs`, via the existing `IProviderReadinessService`). An entirely unconfigured provider (a fresh install) is healthy; only a provider the operator enabled but left broken is surfaced. Every check is bounded by its own short timeout so a hung dependency can never hang this endpoint. A database outage is the only condition that reports `Unhealthy` (HTTP 503): Service Bus and provider outages are external, expected-to-fail dependencies (AGENTS.md), so they report `Degraded` (HTTP 200) instead — real signals, without turning a noncritical outage into an orchestrator restart loop. Point Azure health monitoring at this endpoint (see "Azure hosting" above).

## Build and test

Run from the repository root:

```powershell
dotnet restore AutoCast\AutoCast.sln
dotnet build AutoCast\AutoCast.sln --configuration Release --no-restore
dotnet test AutoCast\AutoCast.sln --configuration Release --no-build
dotnet format AutoCast\AutoCast.sln --verify-no-changes --no-restore
dotnet list AutoCast\AutoCast.sln package --vulnerable --include-transitive
```

The unit tests need no provider credentials or database. PostgreSQL integration tests run against a disposable Testcontainers database; Docker must be available. Run only those tests with `dotnet test AutoCast\AutoCast.sln --filter "Category=Integration"`. A named test can be selected with `dotnet test AutoCast\AutoCast.sln --filter "FullyQualifiedName~TestName"`.

The CI workflow runs restore, Release build, tests, formatting verification, NuGet vulnerability reporting, and pull-request dependency review. Require the **Build and test** and **Dependency review** checks in branch protection for `main`; GitHub branch protection is configured in repository settings, not in this source tree. Each CI command is a required step, so a failing build, test, formatting check, or dependency review fails its check.

## Identity

Registration and sign-in are available at `/Identity/Account/Register` and `/Identity/Account/Login`. The application routes require an authenticated account; the navigation provides account management and an antiforgery-protected sign-out action. Account confirmation is disabled until an email delivery provider is configured. Password complexity and failed-attempt lockout are enabled in the web composition root.

## Browser smoke checks

Use the configured Playwright MCP browser after starting the web app:

1. Open the app in a private browser context and verify a private route redirects to the Identity login page.
2. Register a local test account, sign in, and verify the control deck loads. Sign out and verify the private route is protected again.
3. At desktop width and a mobile viewport, verify the primary navigation remains usable, the menu button has an accessible name, and no content is hidden behind the telemetry bar.
4. Use only the keyboard to reach the skip link, primary navigation, account controls, and page actions; confirm visible focus indicators and that the skip link moves focus to the main content.
5. Trigger a page or shell loading failure in a test environment and verify an actionable error state and retry control are presented.

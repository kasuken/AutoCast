# DISC-01: First LLM, research, voice, image, and thumbnail providers

Status: Decided (MVP). Resolves kasuken/autocast#22 so `TASK-CONTENT-01`, `TASK-MEDIA-01`,
and `TASK-META-01` are unblocked. One implementation per category, per the PRD's MVP scope;
every choice sits behind its existing provider-independent interface
(`ILLMProvider`, `IResearchProvider`, `IVoiceProvider`, `IImageProvider`, `IThumbnailProvider`)
and can be swapped later without touching callers.

## Selections

| Category | Provider | Rationale |
|---|---|---|
| LLM (`ILLMProvider`) | Azure OpenAI Service, chat completions with JSON-mode structured output | Already an Azure-hosted stack (App Service, Key Vault); JSON mode gives typed, schema-checked responses that feed straight into `ArtifactJsonSerializer`; enterprise data-handling terms; quotas are configurable per deployment. |
| Research (`IResearchProvider`) | LLM-backed: the same Azure OpenAI deployment, driven by a research-specific prompt that requires every claim to cite at least one source URL/fact it was given or asked to find | Keeps MVP to one external vendor; the PRD explicitly allows "research (or LLM-backed)". A dedicated search API is a future swap behind the same interface once cost/quality data justifies it. |
| Voice (`IVoiceProvider`) | Azure AI Speech (Cognitive Services Speech, neural voices, SSML) | Azure-native, supports SSML pacing/emphasis needed for narration, key/region config via Key Vault. |
| Image / Thumbnail (`IImageProvider`, `IThumbnailProvider`) | Azure OpenAI image generation (DALL-E 3 deployment) | Single additional vendor reused for both general images and thumbnail candidates; consistent auth/config story with the LLM provider. |
| Video (`IVideoGenerator`) | Wan 2.2 on RunPod (already decided in AGENTS.md) | Unaffected by this decision. |

## Configuration and secrets

All keys/endpoints are read from configuration and resolved through Azure Key Vault in non-local
environments (never hard-coded, never logged). Each provider adapter validates its own configuration
via the existing provider-readiness path (`TASK-PROV-07`/`TASK-PROV-08`) and fails closed with a
`ProviderFailureCategory.Configuration` outcome — never a fabricated success — when a required
setting is missing:

- `Providers:AzureOpenAI:Endpoint`, `Providers:AzureOpenAI:ApiKey` (or managed identity), `Providers:AzureOpenAI:ChatDeployment`, `Providers:AzureOpenAI:ImageDeployment`
- `Providers:AzureSpeech:Region`, `Providers:AzureSpeech:ApiKey`

## Testability

Every adapter is implemented against a typed HTTP contract behind an injected `HttpClient`, so contract
tests substitute a fake `HttpMessageHandler` returning canned JSON — no real credentials or network
access required, matching the acceptance criteria on `TASK-CONTENT-01`/`TASK-MEDIA-01`/`TASK-META-01`.

## Revisiting

This is an MVP-scoped decision, not a permanent architectural commitment. If the test channel (see
`DISC-09`) shows cost, quality, or reliability problems with a given provider, swap the adapter behind
its interface; no caller changes.

using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;
using AutoCast.Providers.Voice;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Media;

/// <summary>
/// The <see cref="IWorkflowStepHandler"/> for <see cref="MediaWorkflowStepKeys.GenerateAudio"/>
/// (TASK-MEDIA-01): synthesizes the production's canonical narration audio for its current ready
/// script version via the configured <see cref="IVoiceProvider"/>, uploads it to its canonical
/// per-version Blob Storage path, and records it as a <see cref="ProductionAssetKind.Narration"/>
/// <see cref="ProductionAsset"/> linked to that script version.
/// </summary>
/// <remarks>
/// <para>
/// <b>Narration text.</b> The full script - hook, intro, every section's narration in order,
/// conclusion, and call to action - is concatenated (each part separated by a blank line) into a
/// single synthesis call, rather than one call per section. This keeps prosody/pacing continuous
/// across the whole narration and keeps the produced asset a single canonical
/// <c>narration.mp3</c> per AGENTS.md's asset-storage convention, at the cost of not being able to
/// re-synthesize a single section in isolation - an acceptable MVP trade-off, since script sections
/// are not expected to change independently of a full script revision (a new script version already
/// produces a new narration version).
/// </para>
/// <para>
/// <b>Idempotency.</b> Before calling the voice provider at all, this handler checks whether a
/// <see cref="ProductionAssetKind.Narration"/> asset already exists for the current script's
/// <see cref="Script.VersionNumber"/>; if so, it returns success immediately without re-synthesizing
/// or re-uploading anything, satisfying "a retry with the same script version and no change reuses
/// the existing narration asset" without even incurring a provider call. A retry that somehow did
/// call the provider again would still be checksum-idempotent at the <see cref="IAssetStorage"/>
/// layer (TASK-STORAGE-03), but this short-circuit avoids the unnecessary cost of a second
/// synthesis call.
/// </para>
/// </remarks>
public sealed class GenerateAudioJob(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IChannelRepository channelRepository,
    IVoiceProvider voiceProvider,
    IAssetStorage assetStorage,
    MediaOptions options,
    TimeProvider timeProvider,
    ILogger<GenerateAudioJob> logger) : IWorkflowStepHandler
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(120);

    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    private readonly IVoiceProvider _voiceProvider = voiceProvider ?? throw new ArgumentNullException(nameof(voiceProvider));
    private readonly IAssetStorage _assetStorage = assetStorage ?? throw new ArgumentNullException(nameof(assetStorage));
    private readonly MediaOptions _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<GenerateAudioJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public string StepKey => MediaWorkflowStepKeys.GenerateAudio;

    /// <inheritdoc />
    public async Task<ProviderOutcome<WorkflowStageEffectResult>> RunAsync(
        WorkflowStepDispatchMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var production = await _workflowExecutionRepository
            .FindByWorkflowExecutionIdAsync(message.WorkflowExecutionId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new WorkflowStepDispatchException(
                $"Workflow execution '{message.WorkflowExecutionId}' does not exist.", isPermanent: true);

        var channel = await _channelRepository.FindAsync(production.ChannelId, cancellationToken).ConfigureAwait(false)
            ?? throw new WorkflowStepDispatchException(
                $"Channel '{production.ChannelId}' owning production '{production.Id}' does not exist.", isPermanent: true);

        var script = production.Scripts
            .Where(candidate => candidate.Status == ScriptStatus.Ready)
            .OrderByDescending(candidate => candidate.VersionNumber)
            .FirstOrDefault();
        if (script is null)
        {
            return Failed(message.WorkflowStepId, "No ready script exists for this production yet.");
        }

        var existing = production.Assets.SingleOrDefault(asset =>
            asset.Kind == ProductionAssetKind.Narration && asset.VersionNumber == script.VersionNumber);
        if (existing is not null)
        {
            _logger.LogInformation(
                "Narration for script version {VersionNumber} of production {ProductionId} already exists; skipping synthesis.",
                script.VersionNumber,
                production.Id);
            return ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(existing.Id));
        }

        var narrationText = BuildNarrationText(script);
        var voiceId = ResolveVoiceId(channel);

        var options = ProviderCallOptions.Create(CallTimeout, message.WorkflowStepId);
        var narrationOutcome = await _voiceProvider.GenerateNarrationAsync(
            new NarrationRequest { ScriptText = narrationText, VoiceId = voiceId },
            options,
            cancellationToken).ConfigureAwait(false);
        if (!narrationOutcome.IsSuccess)
        {
            return ProviderOutcome<WorkflowStageEffectResult>.Failed(narrationOutcome.Failure!);
        }

        var narration = narrationOutcome.Value!;
        var canonicalPath = ProductionAssetPathBuilder.Build(
            production.ChannelId, production.Id, ProductionAssetKind.Narration, script.VersionNumber);

        using var content = new MemoryStream(narration.AudioContent, writable: false);
        var uploadOutcome = await _assetStorage.UploadAsync(
            new AssetUploadRequest { CanonicalPath = canonicalPath, Content = content, MediaType = narration.ContentType },
            options,
            cancellationToken).ConfigureAwait(false);
        if (!uploadOutcome.IsSuccess)
        {
            return ProviderOutcome<WorkflowStageEffectResult>.Failed(uploadOutcome.Failure!);
        }

        var upload = uploadOutcome.Value!;
        var now = _timeProvider.GetUtcNow();
        ProductionAsset asset;
        try
        {
            asset = production.AddAsset(
                ProductionAssetKind.Narration,
                canonicalPath,
                narration.ContentType,
                upload.SizeBytes,
                upload.Sha256Checksum,
                message.WorkflowStepId,
                script.VersionNumber,
                replacesAssetId: null,
                sceneId: null,
                now,
                durationSeconds: (int)Math.Round(narration.Duration.TotalSeconds, MidpointRounding.AwayFromZero));
        }
        catch (DomainRuleViolationException ex)
        {
            return Failed(message.WorkflowStepId, $"The narration asset failed domain validation: {ex.Message}");
        }

        _logger.LogInformation(
            "Persisted narration asset for script version {VersionNumber} of production {ProductionId} ({SizeBytes} bytes, voice {VoiceId}).",
            script.VersionNumber,
            production.Id,
            upload.SizeBytes,
            voiceId);

        return ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(asset.Id));
    }

    private static string BuildNarrationText(Script script)
    {
        var parts = new List<string> { script.Hook, script.Intro };
        parts.AddRange(script.Sections.OrderBy(section => section.Order).Select(section => section.Narration));
        parts.Add(script.Conclusion);
        parts.Add(script.CallToAction);
        return string.Join("\n\n", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    private string ResolveVoiceId(Domain.Channels.Channel channel)
    {
        var configuration = channel.ProviderConfigurations
            .FirstOrDefault(candidate => candidate.Kind == ProviderKind.Voice && candidate.IsEnabled);
        var configuredVoiceId = configuration?.NonSecretSettings
            .FirstOrDefault(setting => string.Equals(setting.Key, "VoiceId", StringComparison.OrdinalIgnoreCase))
            ?.Value;
        return string.IsNullOrWhiteSpace(configuredVoiceId) ? _options.DefaultVoiceId : configuredVoiceId;
    }

    private static ProviderOutcome<WorkflowStageEffectResult> Failed(Guid correlationId, string message) =>
        ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
            ProviderFailureCategory.Validation,
            "GenerateAudioJob",
            message,
            correlationId,
            DateTimeOffset.UtcNow));
}

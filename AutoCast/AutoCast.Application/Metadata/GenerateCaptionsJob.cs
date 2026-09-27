using System.Text;
using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Metadata;

/// <summary>
/// The <see cref="IWorkflowStepHandler"/> for <see cref="MetadataWorkflowStepKeys.GenerateCaptions"/>
/// (TASK-META-06): derives timed SRT captions - one cue per script segment (hook, intro, each
/// section, conclusion, call-to-action) - scaled proportionally against the current ready script's
/// actual, already-synthesized narration audio duration (<see cref="ProductionAsset.DurationSeconds"/>
/// on the <see cref="ProductionAssetKind.Narration"/> asset, recorded by <c>GenerateAudioJob</c>,
/// TASK-MEDIA-01) - never the pre-render DISC-02 word-count estimate - and uploads the result to the
/// canonical <c>captions.srt</c> path.
/// </summary>
/// <remarks>
/// <para>
/// <b>Granularity (documented, per TASK-META-06's "your call").</b> One cue per script segment,
/// rather than per-sentence: simpler and still gives viewers useful, section-scoped captions; finer
/// sentence-level splitting is left as a future enhancement. This mirrors <c>GenerateChaptersJob</c>'s
/// word-count-proportional timing model and its constant-narration-pace justification (DISC-02).
/// </para>
/// <para>
/// <b>Non-overlapping, ordered, in-bounds cues.</b> Cue boundaries are contiguous (each cue's end is
/// the next cue's start) and strictly ascending from 0 to the narration's actual duration; a rounding
/// collision is resolved by bumping the later boundary forward by one second (mirroring
/// <c>GenerateChaptersJob</c>). A narration too short to fit one second per cue fails explicitly
/// rather than producing overlapping or out-of-order cues - "silence" (a segment whose word count
/// rounds to near-zero share of the duration) is handled by this same minimum-one-second floor, not
/// by a separate silence detector.
/// </para>
/// <para>
/// <b>Revision.</b> The captions asset is versioned by the owning script's <c>VersionNumber</c> (the
/// same convention <c>GenerateAudioJob</c> uses for narration), so a script or narration revision
/// naturally produces a new <c>captions.srt</c> at a new canonical path rather than corrupting the
/// previous one; idempotency mirrors <c>GenerateAudioJob</c> (an existing captions asset for the
/// current script version short-circuits without re-deriving or re-uploading).
/// </para>
/// <para>
/// <b>Downstream wiring (TASK-MEDIA-08).</b> <c>AssembleVideoJob</c> already looks up the most
/// recent <see cref="ProductionAssetKind.Captions"/> asset for the production and passes it through
/// as <c>VideoAssemblyRequest.CaptionsAssetUri</c> whenever one exists - no change to that job was
/// needed to wire this stage's output in.
/// </para>
/// </remarks>
public sealed class GenerateCaptionsJob(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IAssetStorage assetStorage,
    TimeProvider timeProvider,
    ILogger<GenerateCaptionsJob> logger) : IWorkflowStepHandler
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(30);
    private const string SrtMediaType = "application/x-subrip";

    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IAssetStorage _assetStorage = assetStorage ?? throw new ArgumentNullException(nameof(assetStorage));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<GenerateCaptionsJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public string StepKey => MetadataWorkflowStepKeys.GenerateCaptions;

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

        var script = production.Scripts
            .Where(candidate => candidate.Status == ScriptStatus.Ready)
            .OrderByDescending(candidate => candidate.VersionNumber)
            .FirstOrDefault();
        if (script is null)
        {
            return Failed(message.WorkflowStepId, "No ready script exists for this production yet.");
        }

        var existingCaptions = production.Assets.SingleOrDefault(
            asset => asset.Kind == ProductionAssetKind.Captions && asset.VersionNumber == script.VersionNumber);
        if (existingCaptions is not null)
        {
            _logger.LogInformation(
                "Captions for script version {VersionNumber} of production {ProductionId} already exist; skipping.",
                script.VersionNumber, production.Id);
            return ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(existingCaptions.Id));
        }

        var narrationAsset = production.Assets.SingleOrDefault(
            asset => asset.Kind == ProductionAssetKind.Narration && asset.VersionNumber == script.VersionNumber);
        if (narrationAsset is null || narrationAsset.DurationSeconds is not { } narrationDurationSeconds)
        {
            return Failed(message.WorkflowStepId, "No narration audio with a recorded duration exists for this script version yet.");
        }

        var segments = BuildSegments(script);
        var wordCounts = segments.Select(segment => CountWords(segment)).ToArray();
        if (wordCounts.Sum() <= 0)
        {
            return Failed(message.WorkflowStepId, "The script has no narration words to derive caption timing from.");
        }

        if (narrationDurationSeconds < segments.Count)
        {
            return Failed(
                message.WorkflowStepId,
                $"The narration duration ({narrationDurationSeconds}s) is too short to fit {segments.Count} caption cue(s).");
        }

        var boundaries = ComputeBoundaries(wordCounts, narrationDurationSeconds);
        if (boundaries is null)
        {
            return Failed(
                message.WorkflowStepId,
                $"Caption timing could not fit within the narration's {narrationDurationSeconds}s duration after rounding.");
        }

        var cues = new List<CaptionCue>(segments.Count);
        for (var index = 0; index < segments.Count; index++)
        {
            cues.Add(new CaptionCue(boundaries[index], boundaries[index + 1], segments[index]));
        }

        var srtContent = SrtCaptionFormatter.Format(cues);
        var canonicalPath = ProductionAssetPathBuilder.Build(
            production.ChannelId, production.Id, ProductionAssetKind.Captions, script.VersionNumber);

        using var content = new MemoryStream(Encoding.UTF8.GetBytes(srtContent));
        var options = ProviderCallOptions.Create(CallTimeout, message.WorkflowStepId);
        var uploadOutcome = await _assetStorage.UploadAsync(
            new AssetUploadRequest { CanonicalPath = canonicalPath, Content = content, MediaType = SrtMediaType },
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
                ProductionAssetKind.Captions,
                canonicalPath,
                SrtMediaType,
                upload.SizeBytes,
                upload.Sha256Checksum,
                message.WorkflowStepId,
                script.VersionNumber,
                replacesAssetId: null,
                sceneId: null,
                now,
                durationSeconds: narrationDurationSeconds);
        }
        catch (DomainRuleViolationException ex)
        {
            return Failed(message.WorkflowStepId, $"The captions asset failed domain validation: {ex.Message}");
        }

        _logger.LogInformation(
            "Persisted {CueCount} caption cue(s) for script version {VersionNumber} of production {ProductionId} spanning {NarrationDuration}s.",
            cues.Count, script.VersionNumber, production.Id, narrationDurationSeconds);

        return ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(asset.Id));
    }

    private static List<string> BuildSegments(Script script)
    {
        var segments = new List<string> { script.Hook, script.Intro };
        segments.AddRange(script.Sections.OrderBy(section => section.Order).Select(section => section.Narration));
        segments.Add(script.Conclusion);
        segments.Add(script.CallToAction);
        return segments;
    }

    /// <summary>
    /// Computes strictly ascending cue boundaries (length <c>wordCounts.Length + 1</c>, from 0 to
    /// <paramref name="totalDurationSeconds"/>) by scaling cumulative word counts proportionally,
    /// bumping an interior boundary forward by one second on a rounding collision. Returns
    /// <see langword="null"/> when even the fixed final boundary cannot be kept strictly after the
    /// last interior one - i.e. the duration is too short to fit every cue without overlap.
    /// </summary>
    private static int[]? ComputeBoundaries(IReadOnlyList<int> wordCounts, int totalDurationSeconds)
    {
        var totalWords = wordCounts.Sum();
        var scale = (double)totalDurationSeconds / totalWords;
        var boundaries = new int[wordCounts.Count + 1];
        var cumulativeWords = 0;
        for (var index = 0; index < wordCounts.Count; index++)
        {
            boundaries[index] = (int)Math.Round(cumulativeWords * scale, MidpointRounding.AwayFromZero);
            cumulativeWords += wordCounts[index];
        }

        boundaries[^1] = totalDurationSeconds;

        for (var index = 1; index < boundaries.Length - 1; index++)
        {
            if (boundaries[index] <= boundaries[index - 1])
            {
                boundaries[index] = boundaries[index - 1] + 1;
            }
        }

        if (boundaries.Length >= 2 && boundaries[^2] >= boundaries[^1])
        {
            return null;
        }

        return boundaries;
    }

    private static int CountWords(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;

    private static ProviderOutcome<WorkflowStageEffectResult> Failed(Guid correlationId, string message) =>
        ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
            ProviderFailureCategory.Validation,
            "GenerateCaptionsJob",
            message,
            correlationId,
            DateTimeOffset.UtcNow));
}

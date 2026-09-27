using AutoCast.Application.Abstractions;
using AutoCast.Application.Storage;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;
using Microsoft.Extensions.Logging;

namespace AutoCast.Application.Metadata;

/// <summary>
/// The <see cref="IWorkflowStepHandler"/> for <see cref="MetadataWorkflowStepKeys.GenerateChapters"/>
/// (TASK-META-05): derives one chapter per script section, timed proportionally against the
/// production's most recent <em>successfully validated</em> final-video duration
/// (<see cref="VideoRender.ActualDurationSeconds"/>, recorded by <c>ValidateVideoJob</c>, TASK-MEDIA-09)
/// - never the pre-render DISC-02 word-count estimate - and appends them to the production's current
/// <c>PublicationMetadata</c> version.
/// </summary>
/// <remarks>
/// <para>
/// <b>Timing model.</b> Each script segment's (hook, intro, every section, conclusion, call-to-action)
/// narration word count is used as a proxy for its share of spoken time, under the same
/// constant-narration-pace assumption DISC-02 makes for duration estimation - the specific words-per-
/// second value cancels out of the resulting proportions, but the constant-pace assumption is what
/// justifies word count as a timing proxy at all. Each section's cumulative preceding word count is
/// scaled by <c>actualDurationSeconds / totalWords</c> to produce its chapter start time, so the
/// result always sums to the video's actual measured duration rather than an estimate.
/// </para>
/// <para>
/// <b>Explicit failure on mismatch (TASK-MEDIA-09, DISC-02).</b> Chapters are only generated once a
/// render has been validated (<see cref="VideoRender.LastValidationPassed"/> is <see langword="true"/>)
/// and reports an actual duration; a video too short to fit one second per chapter, or a rounding
/// collision that would push a chapter past the video's end, fails explicitly rather than producing
/// chapters past the video's end.
/// </para>
/// <para>
/// <b>Idempotency and revision.</b> If the current metadata version already has chapters, this
/// handler is a no-op success (chapters, once added to a version, are never replaced in place - see
/// <c>PublicationMetadata.AddChapter</c>'s ordering/uniqueness enforcement). A changed video duration
/// between attempts is naturally reflected: TASK-META-03 always creates a new
/// <c>PublicationMetadata</c> version on each metadata (re)generation, so a later attempt against a
/// new version recomputes chapters from whatever the render's current actual duration is at that
/// time, without ever mutating an earlier version's chapters.
/// </para>
/// <para>
/// <b>Canonical JSON re-persistence.</b> <c>metadata.json</c> was already written (without chapters)
/// by <c>GenerateMetadataJob</c>; <see cref="IAssetStorage"/> never overwrites existing content at a
/// canonical path with different bytes (TASK-STORAGE-03), so the chapter-bearing artifact is instead
/// written to a new, additional canonical key via <see cref="ProductionAsset.ReplacesAssetId"/>
/// versioning (a distinct <em>asset</em> version number, independent of the unchanged
/// <c>PublicationMetadata.VersionNumber</c>) - mirroring how <c>GenerateThumbnailsJob</c> gives each
/// candidate within one generation its own asset version.
/// </para>
/// </remarks>
public sealed class GenerateChaptersJob(
    IWorkflowExecutionRepository workflowExecutionRepository,
    IArtifactStorage artifactStorage,
    TimeProvider timeProvider,
    ILogger<GenerateChaptersJob> logger) : IWorkflowStepHandler
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(30);

    private readonly IWorkflowExecutionRepository _workflowExecutionRepository =
        workflowExecutionRepository ?? throw new ArgumentNullException(nameof(workflowExecutionRepository));

    private readonly IArtifactStorage _artifactStorage = artifactStorage ?? throw new ArgumentNullException(nameof(artifactStorage));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly ILogger<GenerateChaptersJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public string StepKey => MetadataWorkflowStepKeys.GenerateChapters;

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

        var render = production.VideoRenders.OrderByDescending(candidate => candidate.VersionNumber).FirstOrDefault();
        if (render is null || render.LastValidationPassed != true || render.ActualDurationSeconds is not { } actualDuration)
        {
            return Failed(message.WorkflowStepId, "No successfully validated final-video render duration is available yet.");
        }

        var scene = render.Scenes.OrderBy(candidate => candidate.Order).FirstOrDefault();
        if (scene is null)
        {
            return Failed(message.WorkflowStepId, "The validated render has no scenes to derive chapter timing from.");
        }

        var script = production.GetScript(scene.ScriptId);
        var sections = script.Sections.OrderBy(candidate => candidate.Order).ToArray();
        if (sections.Length == 0)
        {
            return Failed(message.WorkflowStepId, "The script has no sections to derive chapters from.");
        }

        var metadata = production.PublicationMetadataVersions.OrderByDescending(candidate => candidate.VersionNumber).FirstOrDefault();
        if (metadata is null)
        {
            return Failed(message.WorkflowStepId, "No publication metadata version exists yet to attach chapters to.");
        }

        if (metadata.Chapters.Count > 0)
        {
            _logger.LogInformation(
                "Publication metadata version {VersionNumber} of production {ProductionId} already has chapters; skipping.",
                metadata.VersionNumber, production.Id);
            return ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(metadata.Id));
        }

        var preWords = CountWords(script.Hook) + CountWords(script.Intro);
        var sectionWords = sections.Select(section => CountWords(section.Narration)).ToArray();
        var postWords = CountWords(script.Conclusion) + CountWords(script.CallToAction);
        var totalWords = preWords + sectionWords.Sum() + postWords;
        if (totalWords <= 0)
        {
            return Failed(message.WorkflowStepId, "The script has no narration words to derive chapter timing from.");
        }

        if (actualDuration < sections.Length)
        {
            return Failed(
                message.WorkflowStepId,
                $"The validated video duration ({actualDuration}s) is too short to place {sections.Length} chapter(s).");
        }

        var scale = (double)actualDuration / totalWords;
        var starts = new int[sections.Length];
        var cumulativeWordsBefore = preWords;
        for (var index = 0; index < sections.Length; index++)
        {
            starts[index] = (int)Math.Round(cumulativeWordsBefore * scale, MidpointRounding.AwayFromZero);
            cumulativeWordsBefore += sectionWords[index];
        }

        for (var index = 1; index < starts.Length; index++)
        {
            if (starts[index] <= starts[index - 1])
            {
                starts[index] = starts[index - 1] + 1;
            }
        }

        if (starts[^1] >= actualDuration)
        {
            return Failed(
                message.WorkflowStepId,
                $"Chapter timing could not fit within the validated video's {actualDuration}s duration after rounding.");
        }

        var now = _timeProvider.GetUtcNow();
        try
        {
            for (var index = 0; index < sections.Length; index++)
            {
                production.AddMetadataChapter(metadata.Id, sections[index].Order, starts[index], sections[index].Title, now);
            }
        }
        catch (DomainRuleViolationException ex)
        {
            return Failed(message.WorkflowStepId, $"The generated chapters failed domain validation: {ex.Message}");
        }
        catch (ArgumentException ex)
        {
            return Failed(message.WorkflowStepId, $"The generated chapters failed domain validation: {ex.Message}");
        }

        var canonicalArtifact = metadata.ToArtifact();
        var previousAsset = production.Assets
            .Where(candidate => candidate.Kind == ProductionAssetKind.PublicationMetadata)
            .OrderByDescending(candidate => candidate.VersionNumber)
            .FirstOrDefault();
        var nextAssetVersion = (previousAsset?.VersionNumber ?? 0) + 1;
        var canonicalPath = ProductionAssetPathBuilder.Build(
            production.ChannelId, production.Id, ProductionAssetKind.PublicationMetadata, nextAssetVersion);

        var callOptions = ProviderCallOptions.Create(CallTimeout, message.WorkflowStepId);
        var persistOutcome = await _artifactStorage.PersistAsync(canonicalPath, canonicalArtifact, callOptions, cancellationToken)
            .ConfigureAwait(false);
        if (!persistOutcome.IsSuccess)
        {
            return ProviderOutcome<WorkflowStageEffectResult>.Failed(persistOutcome.Failure!);
        }

        var persisted = persistOutcome.Value!;
        ProductionAsset asset;
        try
        {
            asset = production.AddAsset(
                ProductionAssetKind.PublicationMetadata,
                canonicalPath,
                "application/json",
                persisted.SizeBytes,
                persisted.Sha256Checksum,
                message.WorkflowStepId,
                nextAssetVersion,
                replacesAssetId: previousAsset?.Id,
                sceneId: null,
                now);
        }
        catch (DomainRuleViolationException ex)
        {
            return Failed(message.WorkflowStepId, $"The re-persisted metadata asset failed domain validation: {ex.Message}");
        }

        _logger.LogInformation(
            "Added {ChapterCount} chapter(s) to publication metadata version {VersionNumber} for production {ProductionId} from validated render duration {ActualDuration}s.",
            sections.Length, metadata.VersionNumber, production.Id, actualDuration);

        return ProviderOutcome<WorkflowStageEffectResult>.Success(new WorkflowStageEffectResult(asset.Id));
    }

    private static int CountWords(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;

    private static ProviderOutcome<WorkflowStageEffectResult> Failed(Guid correlationId, string message) =>
        ProviderOutcome<WorkflowStageEffectResult>.Failed(ProviderFailure.Create(
            ProviderFailureCategory.Validation,
            "GenerateChaptersJob",
            message,
            correlationId,
            DateTimeOffset.UtcNow));
}

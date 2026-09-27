using AutoCast.Domain.Common;

namespace AutoCast.Domain.Productions;

/// <summary>
/// Classifies a single <see cref="VideoValidationFinding"/> (EPIC-MEDIA TASK-MEDIA-09, DISC-02).
/// </summary>
public enum VideoValidationFindingKind
{
    /// <summary>The assembled video's actual duration fell outside DISC-02's +/-10% tolerance of the expected duration.</summary>
    DurationOutOfTolerance = 1,

    /// <summary>The assembled video has no audio track.</summary>
    NoAudio,

    /// <summary>A finding reported directly by the <c>IVideoValidationProvider</c> that does not map to a more specific kind (e.g. a missing, zero-byte, or undecodable per-scene clip; an unsupported codec; corrupt/truncated content).</summary>
    Other
}

/// <summary>
/// A single, persisted final-video validation finding (TASK-MEDIA-09), retained on the owning
/// <see cref="VideoRender"/> so a failed validation is diagnosable without re-running the render
/// (DISC-02).
/// </summary>
public sealed class VideoValidationFinding
{
    private VideoValidationFinding()
    {
        Message = null!;
    }

    internal VideoValidationFinding(
        Guid videoRenderId, VideoValidationFindingKind kind, string message, Guid? sceneId, DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        VideoRenderId = videoRenderId;
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        Kind = kind;
        Message = DomainGuard.RequiredText(message, nameof(message), 2048);
        SceneId = sceneId;
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
    }

    public Guid Id { get; private set; }
    public Guid VideoRenderId { get; private set; }
    public VideoValidationFindingKind Kind { get; private set; }
    public string Message { get; private set; }
    public Guid? SceneId { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
}

/// <summary>An unpersisted, caller-supplied validation finding, passed to <see cref="VideoRender"/> (via <see cref="Production"/>) to record.</summary>
public sealed record VideoValidationFindingDraft(VideoValidationFindingKind Kind, string Message, Guid? SceneId);

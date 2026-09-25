using AutoCast.Providers.Common;

namespace AutoCast.Providers.Video;

/// <summary>
/// The lifecycle status of an asynchronous video scene rendering job.
/// </summary>
public enum VideoGenerationStatus
{
    /// <summary>The job has been accepted by the remote provider but has not started running.</summary>
    Queued = 1,

    /// <summary>The job is actively rendering.</summary>
    Running,

    /// <summary>The job finished successfully and its clip content is available.</summary>
    Completed,

    /// <summary>The job finished unsuccessfully.</summary>
    Failed
}

/// <summary>
/// The inputs required to submit an asynchronous scene render job.
/// </summary>
public sealed record VideoGenerationRequest
{
    /// <summary>The identifier of the scene being rendered.</summary>
    public required Guid SceneId { get; init; }

    /// <summary>The generation prompt describing the desired video clip.</summary>
    public required string Prompt { get; init; }

    /// <summary>The target clip duration, in seconds.</summary>
    public required int DurationSeconds { get; init; }
}

/// <summary>
/// The acknowledgement returned after submitting a scene render job.
/// </summary>
public sealed record VideoGenerationSubmission
{
    /// <summary>The remote provider's job identifier, used to poll for status.</summary>
    public required string RemoteJobId { get; init; }
}

/// <summary>
/// The current status of a previously submitted scene render job.
/// </summary>
public sealed record VideoGenerationStatusResult
{
    /// <summary>The current lifecycle status of the job.</summary>
    public required VideoGenerationStatus Status { get; init; }

    /// <summary>The raw encoded clip bytes; populated only when <see cref="Status"/> is <see cref="VideoGenerationStatus.Completed"/>.</summary>
    public byte[]? ClipContent { get; init; }

    /// <summary>The MIME content type of <see cref="ClipContent"/>, when present.</summary>
    public string? ContentType { get; init; }

    /// <summary>A human-readable, secret-free failure reason; populated only when <see cref="Status"/> is <see cref="VideoGenerationStatus.Failed"/>.</summary>
    public string? FailureReason { get; init; }
}

/// <summary>
/// A vendor-neutral contract for asynchronous (submit-then-poll) video scene generation, shaped
/// after job-queue style remote renderers (e.g. RunPod-hosted models) without coupling to any
/// specific vendor or model.
/// </summary>
public interface IVideoGenerator
{
    /// <summary>
    /// Submits a scene render job asynchronously (e.g. RunPod <c>/run</c>). The caller must persist
    /// the returned job ID before polling status, enabling idempotent resume without duplicate
    /// submissions.
    /// </summary>
    /// <param name="request">The scene, prompt, and target duration to render.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>An outcome containing the <see cref="VideoGenerationSubmission"/> acknowledgement, or a failure.</returns>
    Task<ProviderOutcome<VideoGenerationSubmission>> SubmitAsync(
        VideoGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken);

    /// <summary>
    /// Polls remote status asynchronously (e.g. RunPod <c>/status</c>). Must never block waiting for
    /// completion; a worker calls this once per job execution.
    /// </summary>
    /// <param name="remoteJobId">The job identifier returned by <see cref="SubmitAsync"/>.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>An outcome containing the current <see cref="VideoGenerationStatusResult"/>, or a failure.</returns>
    Task<ProviderOutcome<VideoGenerationStatusResult>> GetStatusAsync(
        string remoteJobId,
        ProviderCallOptions options,
        CancellationToken cancellationToken);
}

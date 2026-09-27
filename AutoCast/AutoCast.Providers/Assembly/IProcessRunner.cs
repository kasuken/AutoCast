namespace AutoCast.Providers.Assembly;

/// <summary>
/// The inputs required to run one external process to completion.
/// </summary>
public sealed record ProcessRunRequest
{
    /// <summary>The executable to run (e.g. <c>ffmpeg</c>), resolved via the process's <c>PATH</c> unless it is a full path.</summary>
    public required string FileName { get; init; }

    /// <summary>The command-line arguments, each already a single logical argument (no manual shell quoting/escaping needed).</summary>
    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>The working directory the process runs in.</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>The maximum time to let the process run before it is killed and treated as timed out.</summary>
    public required TimeSpan Timeout { get; init; }
}

/// <summary>
/// The result of running a process to completion, timeout, or cancellation.
/// </summary>
public sealed record ProcessRunResult
{
    /// <summary>The process's exit code; <see langword="null"/> when <see cref="TimedOut"/> is <see langword="true"/> (the process was killed before it could exit on its own).</summary>
    public int? ExitCode { get; init; }

    /// <summary>Whether the process was killed for exceeding its <see cref="ProcessRunRequest.Timeout"/>.</summary>
    public required bool TimedOut { get; init; }

    /// <summary>The captured standard error stream, for diagnostics (DISC-05: never contains secrets, since no ffmpeg argument ever carries one).</summary>
    public required string StandardError { get; init; }

    /// <summary>The captured standard output stream (e.g. <c>ffprobe</c>'s JSON report); empty for a caller that has no use for it.</summary>
    public string StandardOutput { get; init; } = string.Empty;
}

/// <summary>
/// An injectable seam over launching and awaiting an external process (DISC-05), so command
/// construction, exit-code handling, and timeout/error-mapping logic in an adapter that shells out
/// to a binary (e.g. <c>ffmpeg</c>) can be unit tested without that binary actually being installed.
/// </summary>
public interface IProcessRunner
{
    /// <summary>
    /// Runs the process described by <paramref name="request"/> to completion, or kills it if it
    /// exceeds <see cref="ProcessRunRequest.Timeout"/>.
    /// </summary>
    /// <param name="request">The executable, arguments, working directory, and timeout to run with.</param>
    /// <param name="cancellationToken">A token to cancel the operation; cancelling also kills an already-started process.</param>
    /// <returns>The process's exit code/timeout status and captured stderr.</returns>
    Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken);
}

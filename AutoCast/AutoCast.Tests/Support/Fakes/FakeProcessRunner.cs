using AutoCast.Providers.Assembly;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// A deterministic, network/process-free <see cref="IProcessRunner"/> test double: records every
/// <see cref="ProcessRunRequest"/> it receives and returns a scripted <see cref="Result"/>, so
/// ffmpeg command construction and error-path handling can be unit tested without a real binary
/// (DISC-05).
/// </summary>
public sealed class FakeProcessRunner : IProcessRunner
{
    /// <summary>Every request this runner has received, in call order.</summary>
    public List<ProcessRunRequest> Requests { get; } = [];

    /// <summary>The result to return from the next <see cref="RunAsync"/> call.</summary>
    public ProcessRunResult Result { get; set; } = new() { ExitCode = 0, TimedOut = false, StandardError = string.Empty };

    /// <summary>An optional side effect run synchronously before returning <see cref="Result"/> (e.g. writing the expected output file).</summary>
    public Action<ProcessRunRequest>? OnRun { get; set; }

    /// <inheritdoc />
    public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        cancellationToken.ThrowIfCancellationRequested();
        OnRun?.Invoke(request);
        return Task.FromResult(Result);
    }
}

namespace AutoCast.Providers.Common;

/// <summary>
/// Represents the outcome of a provider call: either a successful value with optional usage
/// telemetry, or a <see cref="ProviderFailure"/> describing why the call did not succeed.
/// </summary>
/// <typeparam name="TValue">The type of the value produced by a successful call.</typeparam>
public sealed record ProviderOutcome<TValue>
{
    private ProviderOutcome(bool isSuccess, TValue? value, ProviderFailure? failure, ProviderUsageMetadata? usage)
    {
        IsSuccess = isSuccess;
        Value = value;
        Failure = failure;
        Usage = usage;
    }

    /// <summary>Whether the call succeeded.</summary>
    public bool IsSuccess { get; }

    /// <summary>The produced value; <see langword="null"/> unless <see cref="IsSuccess"/> is <see langword="true"/>.</summary>
    public TValue? Value { get; }

    /// <summary>The failure describing why the call did not succeed; <see langword="null"/> unless <see cref="IsSuccess"/> is <see langword="false"/>.</summary>
    public ProviderFailure? Failure { get; }

    /// <summary>Optional usage telemetry for the call, when available.</summary>
    public ProviderUsageMetadata? Usage { get; }

    /// <summary>
    /// Creates a successful outcome.
    /// </summary>
    /// <param name="value">The produced value; must not be <see langword="null"/>.</param>
    /// <param name="usage">Optional usage telemetry for the call.</param>
    /// <returns>A successful <see cref="ProviderOutcome{TValue}"/>.</returns>
    public static ProviderOutcome<TValue> Success(TValue value, ProviderUsageMetadata? usage = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new ProviderOutcome<TValue>(true, value, null, usage);
    }

    /// <summary>
    /// Creates a failed outcome.
    /// </summary>
    /// <remarks>Named <c>Failed</c> rather than <c>Failure</c> to avoid colliding with the <see cref="Failure"/> property.</remarks>
    /// <param name="failure">The failure describing why the call did not succeed.</param>
    /// <returns>A failed <see cref="ProviderOutcome{TValue}"/>.</returns>
    public static ProviderOutcome<TValue> Failed(ProviderFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return new ProviderOutcome<TValue>(false, default, failure, null);
    }

    /// <summary>
    /// Reduces the outcome to a single result by invoking the matching callback.
    /// </summary>
    /// <typeparam name="TResult">The result type produced by either callback.</typeparam>
    /// <param name="onSuccess">Invoked with the value and usage telemetry when <see cref="IsSuccess"/> is <see langword="true"/>.</param>
    /// <param name="onFailure">Invoked with the failure when <see cref="IsSuccess"/> is <see langword="false"/>.</param>
    /// <returns>The result produced by whichever callback was invoked.</returns>
    public TResult Match<TResult>(Func<TValue, ProviderUsageMetadata?, TResult> onSuccess, Func<ProviderFailure, TResult> onFailure)
    {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);
        return IsSuccess ? onSuccess(Value!, Usage) : onFailure(Failure!);
    }
}

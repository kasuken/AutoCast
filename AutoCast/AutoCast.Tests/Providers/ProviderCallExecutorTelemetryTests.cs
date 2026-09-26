using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using AutoCast.Domain.Artifacts;
using AutoCast.Providers.Common;

namespace AutoCast.Tests.Providers;

/// <summary>
/// Unit tests proving that <see cref="ProviderCallExecutor.ExecuteAsync{TValue}"/> records outbound
/// provider-call latency on <see cref="ProviderTelemetry.CallDuration"/> (TASK-OBS-03, GitHub issue
/// #139) - the shared seam every concrete provider adapter calls through, so latency is captured for
/// whichever provider is plugged in later without further instrument registration - with
/// bounded-cardinality tags (a fixed provider name, a fixed outcome, and for a failure a fixed
/// <see cref="ProviderFailureCategory"/> name; never a raw identifier or payload).
/// </summary>
/// <remarks>
/// Each test uses its own unique provider name so its <see cref="MeterListener"/> - which observes
/// the whole process-wide <see cref="ProviderTelemetry.Meter"/> - cannot be confused by another
/// test's concurrently recorded measurement (this assembly runs test collections in parallel).
/// </remarks>
public sealed class ProviderCallExecutorTelemetryTests
{
    [Fact]
    public async Task ExecuteAsync_records_call_duration_tagged_succeeded_for_a_fast_completing_operation()
    {
        var providerName = UniqueProviderName();
        using var listener = ListenToProviderMeter();
        var measurements = new ConcurrentQueue<RecordedMeasurement>();
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            measurements.Enqueue(new RecordedMeasurement(instrument.Name, value, tags.ToArray())));
        listener.Start();

        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        var outcome = await ProviderCallExecutor.ExecuteAsync(
            providerName, options, _ => Task.FromResult("script-payload"), CancellationToken.None);
        listener.Dispose();

        Assert.True(outcome.IsSuccess);

        var measurement = Assert.Single(measurements, m => ForProvider(m, "autocast.provider.call.duration", providerName));
        Assert.True((double)measurement.Value >= 0);
        Assert.Equal(2, measurement.Tags.Length);
        Assert.All(measurement.Tags, tag => Assert.IsType<string>(tag.Value));
        Assert.Equal(
            providerName, Assert.Single(measurement.Tags, t => t.Key == ProviderTelemetry.Tags.ProviderName).Value);
        Assert.Equal(
            ProviderTelemetry.Outcomes.Succeeded,
            Assert.Single(measurement.Tags, t => t.Key == ProviderTelemetry.Tags.Outcome).Value);
    }

    [Fact]
    public async Task ExecuteAsync_records_call_duration_tagged_failed_with_the_transient_category_on_timeout()
    {
        var providerName = UniqueProviderName();
        using var listener = ListenToProviderMeter();
        var measurements = new ConcurrentQueue<RecordedMeasurement>();
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            measurements.Enqueue(new RecordedMeasurement(instrument.Name, value, tags.ToArray())));
        listener.Start();

        var options = ProviderCallOptions.Create(TimeSpan.FromMilliseconds(50));

        var outcome = await ProviderCallExecutor.ExecuteAsync<string>(
            providerName,
            options,
            async ct =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return "unreachable";
            },
            CancellationToken.None);
        listener.Dispose();

        Assert.False(outcome.IsSuccess);

        var measurement = Assert.Single(measurements, m => ForProvider(m, "autocast.provider.call.duration", providerName));
        Assert.Equal(3, measurement.Tags.Length);
        Assert.All(measurement.Tags, tag => Assert.IsType<string>(tag.Value));
        Assert.Equal(
            providerName, Assert.Single(measurement.Tags, t => t.Key == ProviderTelemetry.Tags.ProviderName).Value);
        Assert.Equal(
            ProviderTelemetry.Outcomes.Failed,
            Assert.Single(measurement.Tags, t => t.Key == ProviderTelemetry.Tags.Outcome).Value);
        Assert.Equal(
            nameof(ProviderFailureCategory.Transient),
            Assert.Single(measurement.Tags, t => t.Key == ProviderTelemetry.Tags.FailureCategory).Value);
    }

    [Fact]
    public async Task ExecuteAsync_records_call_duration_tagged_failed_with_the_validation_category_for_a_malformed_response()
    {
        var providerName = UniqueProviderName();
        using var listener = ListenToProviderMeter();
        var measurements = new ConcurrentQueue<RecordedMeasurement>();
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            measurements.Enqueue(new RecordedMeasurement(instrument.Name, value, tags.ToArray())));
        listener.Start();

        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        var outcome = await ProviderCallExecutor.ExecuteAsync<string>(
            providerName, options, _ => throw new ArtifactContractException(["topic is required."]), CancellationToken.None);
        listener.Dispose();

        Assert.False(outcome.IsSuccess);

        var measurement = Assert.Single(measurements, m => ForProvider(m, "autocast.provider.call.duration", providerName));
        Assert.Equal(
            ProviderTelemetry.Outcomes.Failed,
            Assert.Single(measurement.Tags, t => t.Key == ProviderTelemetry.Tags.Outcome).Value);
        Assert.Equal(
            nameof(ProviderFailureCategory.Validation),
            Assert.Single(measurement.Tags, t => t.Key == ProviderTelemetry.Tags.FailureCategory).Value);
    }

    /// <summary>
    /// Matches a measurement by instrument name and its <c>ProviderName</c> tag - not just
    /// instrument name - because this metric deliberately carries no per-call correlation id, so a
    /// listener observing the whole process-wide Meter must otherwise disambiguate this test's own
    /// measurement from another concurrently running test's.
    /// </summary>
    private static bool ForProvider(RecordedMeasurement measurement, string instrumentName, string providerName) =>
        measurement.InstrumentName == instrumentName &&
        measurement.Tags.Any(tag => tag.Key == ProviderTelemetry.Tags.ProviderName && Equals(tag.Value, providerName));

    private static string UniqueProviderName() => $"test-provider-{Guid.NewGuid():N}";

    private static MeterListener ListenToProviderMeter()
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, subscribedListener) =>
            {
                if (instrument.Meter.Name == ProviderTelemetry.MeterName)
                {
                    subscribedListener.EnableMeasurementEvents(instrument);
                }
            }
        };
        return listener;
    }

    private readonly record struct RecordedMeasurement(string InstrumentName, object Value, KeyValuePair<string, object?>[] Tags);
}

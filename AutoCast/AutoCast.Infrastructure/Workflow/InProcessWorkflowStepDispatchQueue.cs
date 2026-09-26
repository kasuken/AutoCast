using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using AutoCast.Application.Workflow;
using AutoCast.Application.Workflow.Diagnostics;

namespace AutoCast.Infrastructure.Workflow;

/// <summary>
/// A single in-flight delivery of a <see cref="WorkflowStepDispatchMessage"/> through
/// <see cref="InProcessWorkflowStepDispatchQueue"/>, tracking how many times it has been
/// delivered so the queue can dead-letter it once the bound is exceeded.
/// </summary>
/// <remarks>
/// <c>TraceParent</c> and <c>TraceState</c> (TASK-OBS-02) capture the W3C
/// trace context of whichever activity was current when the message was enqueued (the dispatcher's
/// own <c>Dispatch</c> activity), so <see cref="InProcessWorkflowStepDispatchProcessor"/> can resume
/// the same trace on the consuming side instead of starting an unrelated one. They carry only an
/// opaque trace/span identifier - never a secret or payload.
/// </remarks>
internal sealed record InProcessWorkflowStepDelivery(
    WorkflowStepDispatchMessage Message, int DeliveryCount, string? TraceParent = null, string? TraceState = null);

/// <summary>
/// An in-process, in-memory approximation of an Azure Service Bus queue, used as the safe local
/// fallback for workflow-step dispatch when no Service Bus is configured (see
/// <see cref="Configuration.ServiceBusOptions"/>). Models the transport behaviors the workflow
/// runtime depends on: message-identity based duplicate suppression at enqueue time, at-least-once
/// redelivery with a bounded delivery count on abandon, and dead-lettering once that bound is
/// exceeded.
/// </summary>
/// <remarks>
/// This store is process-lifetime and in-memory: it does not survive an app restart. It exists so
/// the workflow runtime functions end-to-end without live Azure Service Bus credentials (local
/// development, CI, and this repository's test suite) — not as a substitute for Service Bus's own
/// durability guarantees in hosted environments.
/// </remarks>
public sealed class InProcessWorkflowStepDispatchQueue
{
    private readonly Channel<InProcessWorkflowStepDelivery> _channel =
        Channel.CreateUnbounded<InProcessWorkflowStepDelivery>();

    private readonly ConcurrentDictionary<string, byte> _seenIdempotencyKeys = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<InProcessWorkflowStepDelivery> _deadLetters = new();
    private readonly int _maxDeliveryCount;

    /// <summary>
    /// Creates an <see cref="InProcessWorkflowStepDispatchQueue"/>.
    /// </summary>
    /// <param name="maxDeliveryCount">
    /// The maximum number of times a message may be delivered before it is moved to
    /// <see cref="DeadLetteredMessages"/>. Must be positive; defaults to 5.
    /// </param>
    public InProcessWorkflowStepDispatchQueue(int maxDeliveryCount = 5)
    {
        if (maxDeliveryCount <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxDeliveryCount), maxDeliveryCount, "The maximum delivery count must be greater than zero.");
        }

        _maxDeliveryCount = maxDeliveryCount;
    }

    /// <summary>
    /// Gets a snapshot of the messages that exceeded the maximum delivery count without
    /// completing successfully.
    /// </summary>
    public IReadOnlyCollection<WorkflowStepDispatchMessage> DeadLetteredMessages =>
        _deadLetters.Select(delivery => delivery.Message).ToArray();

    /// <summary>Gets the reader used by the matching processor to consume pending deliveries.</summary>
    internal ChannelReader<InProcessWorkflowStepDelivery> Reader => _channel.Reader;

    /// <summary>
    /// Enqueues a message for delivery, suppressing a duplicate enqueue of an already-seen
    /// idempotency key (modeling Service Bus's own duplicate-detection window) so that
    /// redispatching the same step attempt is never even delivered a second time.
    /// </summary>
    /// <param name="message">The message to enqueue.</param>
    /// <returns><see langword="true"/> if newly enqueued; <see langword="false"/> if a duplicate.</returns>
    public bool TryEnqueue(WorkflowStepDispatchMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (!_seenIdempotencyKeys.TryAdd(message.IdempotencyKey, 0))
        {
            return false;
        }

        var (traceParent, traceState) = WorkflowTraceContext.Capture(Activity.Current);
        return _channel.Writer.TryWrite(
            new InProcessWorkflowStepDelivery(message, DeliveryCount: 1, traceParent, traceState));
    }

    /// <summary>
    /// Re-delivers a delivery whose processing was abandoned, incrementing its delivery count, or
    /// moves it directly to <see cref="DeadLetteredMessages"/> once the maximum delivery count
    /// would be exceeded.
    /// </summary>
    internal void Abandon(InProcessWorkflowStepDelivery delivery)
    {
        if (delivery.DeliveryCount >= _maxDeliveryCount)
        {
            _deadLetters.Enqueue(delivery);
            return;
        }

        _channel.Writer.TryWrite(delivery with { DeliveryCount = delivery.DeliveryCount + 1 });
    }

    /// <summary>Moves a delivery directly to <see cref="DeadLetteredMessages"/> without further redelivery.</summary>
    internal void DeadLetter(InProcessWorkflowStepDelivery delivery) => _deadLetters.Enqueue(delivery);
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using AutoCast.Domain.Common;

namespace AutoCast.Application.Workflow;

/// <summary>
/// A durable, versioned message dispatched from Hangfire orchestration to the workflow-step
/// execution worker, decoupling scheduling from the possibly slow, external-API-bound work of
/// actually executing a stage (EPIC-WF, see docs/DEVELOPMENT.md "Workflow runtime" and GitHub
/// issue #28, DISC-08).
/// </summary>
/// <remarks>
/// Instances are produced by <see cref="Create"/>, which computes a deterministic
/// <see cref="IdempotencyKey"/> from the production, execution, step key, and attempt number (an
/// attempt is the step's "input version": every retry starts a new attempt). Redispatching the
/// same attempt therefore always produces the same key, so the transport's own duplicate-delivery
/// handling (Service Bus message-id de-duplication, or the in-process fallback's equivalent) and
/// the step-execution idempotency guard can both treat a redelivered message as a no-op rather
/// than a new unit of work. <see cref="SchemaVersion"/> allows the message shape to evolve without
/// breaking consumers processing messages published by an older producer.
/// </remarks>
public sealed record WorkflowStepDispatchMessage
{
    /// <summary>The current message schema version. Increment when making a forward-incompatible change.</summary>
    public const int CurrentSchemaVersion = 1;

    [JsonConstructor]
    private WorkflowStepDispatchMessage(
        Guid productionId,
        Guid workflowExecutionId,
        Guid workflowStepId,
        string stepKey,
        int attemptNumber,
        Guid? inputAssetId,
        string idempotencyKey,
        DateTimeOffset dispatchedAtUtc,
        int schemaVersion)
    {
        ProductionId = productionId;
        WorkflowExecutionId = workflowExecutionId;
        WorkflowStepId = workflowStepId;
        StepKey = stepKey;
        AttemptNumber = attemptNumber;
        InputAssetId = inputAssetId;
        IdempotencyKey = idempotencyKey;
        DispatchedAtUtc = dispatchedAtUtc;
        SchemaVersion = schemaVersion;
    }

    /// <summary>The identifier of the production that owns the workflow execution.</summary>
    public Guid ProductionId { get; }

    /// <summary>The identifier of the workflow execution the step belongs to.</summary>
    public Guid WorkflowExecutionId { get; }

    /// <summary>The identifier of the workflow-step attempt to execute.</summary>
    public Guid WorkflowStepId { get; }

    /// <summary>The stable key identifying which stage this step represents (e.g. "generate-script").</summary>
    public string StepKey { get; }

    /// <summary>The 1-based attempt number of the step being dispatched.</summary>
    public int AttemptNumber { get; }

    /// <summary>The optional production-owned asset consumed as input by this step.</summary>
    public Guid? InputAssetId { get; }

    /// <summary>
    /// A deterministic key identifying this exact step attempt, used as the transport message
    /// identity for duplicate-delivery suppression and as the idempotency check performed before
    /// executing the step.
    /// </summary>
    public string IdempotencyKey { get; }

    /// <summary>The UTC time at which this message was dispatched.</summary>
    public DateTimeOffset DispatchedAtUtc { get; }

    /// <summary>The schema version of this message, for forward-compatible evolution.</summary>
    public int SchemaVersion { get; }

    /// <summary>
    /// Creates a validated <see cref="WorkflowStepDispatchMessage"/> with a deterministic
    /// <see cref="IdempotencyKey"/> computed from its identifying fields.
    /// </summary>
    /// <param name="productionId">The owning production; must not be <see cref="Guid.Empty"/>.</param>
    /// <param name="workflowExecutionId">The workflow execution; must not be <see cref="Guid.Empty"/>.</param>
    /// <param name="workflowStepId">The workflow-step attempt to execute; must not be <see cref="Guid.Empty"/>.</param>
    /// <param name="stepKey">The stage key; required, non-blank, max 128 characters.</param>
    /// <param name="attemptNumber">The 1-based attempt number; must be positive.</param>
    /// <param name="inputAssetId">An optional production-owned input asset.</param>
    /// <param name="dispatchedAtUtc">The UTC dispatch timestamp; must use a zero UTC offset.</param>
    /// <param name="schemaVersion">The message schema version; defaults to <see cref="CurrentSchemaVersion"/>.</param>
    /// <returns>A new <see cref="WorkflowStepDispatchMessage"/>.</returns>
    public static WorkflowStepDispatchMessage Create(
        Guid productionId,
        Guid workflowExecutionId,
        Guid workflowStepId,
        string stepKey,
        int attemptNumber,
        Guid? inputAssetId,
        DateTimeOffset dispatchedAtUtc,
        int schemaVersion = CurrentSchemaVersion)
    {
        if (productionId == Guid.Empty)
        {
            throw new ArgumentException("The production identifier is required.", nameof(productionId));
        }

        if (workflowExecutionId == Guid.Empty)
        {
            throw new ArgumentException("The workflow execution identifier is required.", nameof(workflowExecutionId));
        }

        if (workflowStepId == Guid.Empty)
        {
            throw new ArgumentException("The workflow step identifier is required.", nameof(workflowStepId));
        }

        var key = DomainGuard.RequiredText(stepKey, nameof(stepKey), 128);
        var attempt = DomainGuard.Positive(attemptNumber, nameof(attemptNumber));
        var timestamp = DomainGuard.Utc(dispatchedAtUtc, nameof(dispatchedAtUtc));

        if (schemaVersion <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(schemaVersion), schemaVersion, "The schema version must be greater than zero.");
        }

        var idempotencyKey = ComputeIdempotencyKey(productionId, workflowExecutionId, key, attempt);

        return new WorkflowStepDispatchMessage(
            productionId,
            workflowExecutionId,
            workflowStepId,
            key,
            attempt,
            inputAssetId,
            idempotencyKey,
            timestamp,
            schemaVersion);
    }

    /// <summary>
    /// Computes the deterministic idempotency key for a given production, execution, step key, and
    /// attempt number, without constructing a full message. Used by consumers to verify that a
    /// received message's <see cref="IdempotencyKey"/> still matches the step's current attempt.
    /// </summary>
    /// <param name="productionId">The owning production.</param>
    /// <param name="workflowExecutionId">The workflow execution.</param>
    /// <param name="stepKey">The stage key.</param>
    /// <param name="attemptNumber">The 1-based attempt number.</param>
    /// <returns>A deterministic, opaque idempotency key.</returns>
    public static string ComputeIdempotencyKey(
        Guid productionId,
        Guid workflowExecutionId,
        string stepKey,
        int attemptNumber)
    {
        var normalizedKey = DomainGuard.RequiredText(stepKey, nameof(stepKey), 128);
        var input = $"{productionId:N}:{workflowExecutionId:N}:{normalizedKey}:{attemptNumber}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hash);
    }
}

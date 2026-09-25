using AutoCast.Application.Workflow;

namespace AutoCast.Tests.Application;

public sealed class WorkflowStepDispatchMessageTests
{
    private static readonly Guid ProductionId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid WorkflowExecutionId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid WorkflowStepId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly DateTimeOffset DispatchedAtUtc = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_with_valid_arguments_populates_every_field()
    {
        var message = WorkflowStepDispatchMessage.Create(
            ProductionId, WorkflowExecutionId, WorkflowStepId, "generate-script", attemptNumber: 1,
            inputAssetId: null, DispatchedAtUtc);

        Assert.Equal(ProductionId, message.ProductionId);
        Assert.Equal(WorkflowExecutionId, message.WorkflowExecutionId);
        Assert.Equal(WorkflowStepId, message.WorkflowStepId);
        Assert.Equal("generate-script", message.StepKey);
        Assert.Equal(1, message.AttemptNumber);
        Assert.Null(message.InputAssetId);
        Assert.Equal(DispatchedAtUtc, message.DispatchedAtUtc);
        Assert.Equal(WorkflowStepDispatchMessage.CurrentSchemaVersion, message.SchemaVersion);
        Assert.False(string.IsNullOrWhiteSpace(message.IdempotencyKey));
    }

    [Fact]
    public void Create_trims_the_step_key()
    {
        var message = WorkflowStepDispatchMessage.Create(
            ProductionId, WorkflowExecutionId, WorkflowStepId, "  generate-script  ", attemptNumber: 1,
            inputAssetId: null, DispatchedAtUtc);

        Assert.Equal("generate-script", message.StepKey);
    }

    [Fact]
    public void Identical_identifying_fields_produce_the_same_idempotency_key()
    {
        var first = WorkflowStepDispatchMessage.Create(
            ProductionId, WorkflowExecutionId, WorkflowStepId, "generate-script", attemptNumber: 2,
            inputAssetId: null, DispatchedAtUtc);
        var second = WorkflowStepDispatchMessage.Create(
            ProductionId, WorkflowExecutionId, Guid.NewGuid(), "generate-script", attemptNumber: 2,
            inputAssetId: Guid.NewGuid(), DispatchedAtUtc.AddMinutes(5));

        Assert.Equal(first.IdempotencyKey, second.IdempotencyKey);
    }

    [Fact]
    public void ComputeIdempotencyKey_matches_the_key_produced_by_create()
    {
        var message = WorkflowStepDispatchMessage.Create(
            ProductionId, WorkflowExecutionId, WorkflowStepId, "generate-script", attemptNumber: 3,
            inputAssetId: null, DispatchedAtUtc);

        var recomputed = WorkflowStepDispatchMessage.ComputeIdempotencyKey(
            ProductionId, WorkflowExecutionId, "generate-script", attemptNumber: 3);

        Assert.Equal(message.IdempotencyKey, recomputed);
    }

    [Fact]
    public void A_different_attempt_number_produces_a_different_idempotency_key()
    {
        var first = WorkflowStepDispatchMessage.ComputeIdempotencyKey(
            ProductionId, WorkflowExecutionId, "generate-script", attemptNumber: 1);
        var second = WorkflowStepDispatchMessage.ComputeIdempotencyKey(
            ProductionId, WorkflowExecutionId, "generate-script", attemptNumber: 2);

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void A_different_step_key_produces_a_different_idempotency_key()
    {
        var first = WorkflowStepDispatchMessage.ComputeIdempotencyKey(
            ProductionId, WorkflowExecutionId, "generate-script", attemptNumber: 1);
        var second = WorkflowStepDispatchMessage.ComputeIdempotencyKey(
            ProductionId, WorkflowExecutionId, "generate-voiceover", attemptNumber: 1);

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void An_empty_production_id_throws()
    {
        Assert.Throws<ArgumentException>(() => WorkflowStepDispatchMessage.Create(
            Guid.Empty, WorkflowExecutionId, WorkflowStepId, "generate-script", attemptNumber: 1,
            inputAssetId: null, DispatchedAtUtc));
    }

    [Fact]
    public void An_empty_workflow_execution_id_throws()
    {
        Assert.Throws<ArgumentException>(() => WorkflowStepDispatchMessage.Create(
            ProductionId, Guid.Empty, WorkflowStepId, "generate-script", attemptNumber: 1,
            inputAssetId: null, DispatchedAtUtc));
    }

    [Fact]
    public void An_empty_workflow_step_id_throws()
    {
        Assert.Throws<ArgumentException>(() => WorkflowStepDispatchMessage.Create(
            ProductionId, WorkflowExecutionId, Guid.Empty, "generate-script", attemptNumber: 1,
            inputAssetId: null, DispatchedAtUtc));
    }

    [Fact]
    public void A_blank_step_key_throws()
    {
        Assert.Throws<ArgumentException>(() => WorkflowStepDispatchMessage.Create(
            ProductionId, WorkflowExecutionId, WorkflowStepId, "   ", attemptNumber: 1,
            inputAssetId: null, DispatchedAtUtc));
    }

    [Fact]
    public void A_non_positive_attempt_number_throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WorkflowStepDispatchMessage.Create(
            ProductionId, WorkflowExecutionId, WorkflowStepId, "generate-script", attemptNumber: 0,
            inputAssetId: null, DispatchedAtUtc));
    }

    [Fact]
    public void A_non_utc_dispatch_timestamp_throws()
    {
        var nonUtc = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.FromHours(2));

        Assert.Throws<ArgumentException>(() => WorkflowStepDispatchMessage.Create(
            ProductionId, WorkflowExecutionId, WorkflowStepId, "generate-script", attemptNumber: 1,
            inputAssetId: null, nonUtc));
    }

    [Fact]
    public void A_non_positive_schema_version_throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WorkflowStepDispatchMessage.Create(
            ProductionId, WorkflowExecutionId, WorkflowStepId, "generate-script", attemptNumber: 1,
            inputAssetId: null, DispatchedAtUtc, schemaVersion: 0));
    }
}

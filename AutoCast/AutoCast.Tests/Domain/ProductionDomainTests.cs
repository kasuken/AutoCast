using AutoCast.Domain.Channels;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;

namespace AutoCast.Tests.Domain;

public sealed class ProductionDomainTests
{
    [Fact]
    public void Research_document_rejects_missing_claim_sources_and_empty_source_evidence()
    {
        var production = CreateProduction();
        var research = production.AddResearchDocument("Research summary", DomainTestData.At(3));
        var emptySource = production.AddResearchSource(
            research.Id,
            "https://example.org/empty",
            "Empty source",
            "Example",
            null,
            null,
            [],
            [],
            [],
            DomainTestData.At(4));

        Assert.Throws<DomainRuleViolationException>(() => production.AddResearchClaim(
            research.Id,
            "Unsupported claim",
            [Guid.NewGuid()],
            DomainTestData.At(5)));
        Assert.Empty(research.Claims);

        var sourced = production.AddResearchSource(
            research.Id,
            "https://example.org/facts",
            "Useful source",
            "Example",
            null,
            null,
            ["A documented fact"],
            [],
            [],
            DomainTestData.At(6));
        production.AddResearchClaim(research.Id, "Sourced claim", [sourced.Id], DomainTestData.At(7));
        production.AddResearchCounterargument(research.Id, "Alternative explanation", DomainTestData.At(8));

        Assert.Throws<DomainRuleViolationException>(() => production.MarkResearchReady(research.Id, DomainTestData.At(9)));
        Assert.Equal(ResearchDocumentStatus.Draft, research.Status);
        Assert.NotEqual(emptySource.Id, sourced.Id);
    }

    [Fact]
    public void Script_requires_ordered_sections_and_a_current_passing_review()
    {
        var production = CreateProduction();
        Assert.Throws<ArgumentException>(() => production.AddScript(
            "Hook",
            "Intro",
            [new ScriptSectionDraft(2, "Section", "Narration", "Visuals")],
            "Conclusion",
            "Call to action",
            DomainTestData.At(3)));
        Assert.Empty(production.Scripts);

        var script = production.AddScript(
            "Hook",
            "Intro",
            [new ScriptSectionDraft(1, "Section", "Narration", "Visuals")],
            "Conclusion",
            "Call to action",
            DomainTestData.At(3));
        var section = Assert.Single(script.Sections);

        Assert.Throws<DomainRuleViolationException>(() => production.RecordScriptReview(
            script.Id,
            ReviewDisposition.Pass,
            "reviewer",
            [new ReviewFindingDraft(
                section.Id,
                ReviewFindingSeverity.High,
                ReviewFindingDisposition.Open,
                "Unsupported claim",
                "Add a citation")],
            DomainTestData.At(4)));
        Assert.Empty(script.Reviews);

        production.RecordScriptReview(
            script.Id,
            ReviewDisposition.Pass,
            "reviewer",
            [new ReviewFindingDraft(
                section.Id,
                ReviewFindingSeverity.Medium,
                ReviewFindingDisposition.Addressed,
                "Clarified wording",
                null)],
            DomainTestData.At(4));
        production.MarkScriptReady(script.Id, DomainTestData.At(5));

        Assert.Equal(ScriptStatus.Ready, script.Status);
    }

    [Fact]
    public void Scene_clip_assets_require_a_scene_link()
    {
        var production = CreateProduction();

        Assert.Throws<DomainRuleViolationException>(() => production.AddAsset(
            ProductionAssetKind.SceneClip,
            "https://storage.example/clip.mp4",
            "video/mp4",
            1024,
            new string('a', 64),
            null,
            1,
            null,
            null,
            DomainTestData.At(3)));

        Assert.Empty(production.Assets);
    }

    [Fact]
    public void Render_failure_is_recorded_without_losing_the_remote_job_id()
    {
        var production = CreateProduction();
        var render = production.AddVideoRender("RunPodWan", DomainTestData.At(3));
        production.SubmitVideoRender(render.Id, "remote-job-123", DomainTestData.At(4));
        production.FailVideoRender(render.Id, "Temporary provider failure", DomainTestData.At(5));

        Assert.Equal(VideoRenderStatus.Failed, render.Status);
        Assert.Equal("remote-job-123", render.RemoteJobId);
        Assert.Equal("Temporary provider failure", render.FailureReason);
        Assert.Equal(DomainTestData.At(5), render.FailedAtUtc);
    }

    [Fact]
    public void Workflow_retries_create_distinct_attempts_and_pending_approval_is_unique()
    {
        var production = CreateProduction();
        var execution = production.StartWorkflow(DomainTestData.At(3));
        var firstAttempt = production.StartWorkflowStep(execution.Id, "research", DomainTestData.At(4), null);
        production.FailWorkflowStep(execution.Id, firstAttempt.Id, "Transient failure", true, DomainTestData.At(5));
        var retry = production.RetryFailedWorkflowStep(execution.Id, "research", DomainTestData.At(6), null);

        Assert.Equal(2, retry.AttemptNumber);
        Assert.Equal(WorkflowStepStatus.Running, retry.Status);
        Assert.Equal(ProductionState.Idea, production.State);
        Assert.Equal(ProductionState.Idea, production.LastSuccessfulState);
        Assert.Equal(ProductionStateTransitionKind.Retried, production.StateTransitions.Last().Kind);

        var approval = production.RequestApproval(
            ApprovalGate.Topic,
            1,
            "user-1",
            DomainTestData.At(7));
        Assert.Throws<DomainRuleViolationException>(() => production.RequestApproval(
            ApprovalGate.Topic,
            1,
            "user-2",
            DomainTestData.At(8)));

        production.DecideApproval(
            approval.Id,
            ApprovalDecision.Approved,
            "user-1",
            null,
            DomainTestData.At(9));
        Assert.Equal(ApprovalDecision.Approved, approval.Decision);
    }

    [Fact]
    public void Production_advances_through_each_lifecycle_stage_with_step_provenance()
    {
        var production = CreateProduction();
        var expectedStates = new[]
        {
            ProductionState.Researching,
            ProductionState.ScriptDraft,
            ProductionState.ScriptReview,
            ProductionState.ScriptReady,
            ProductionState.Rendering,
            ProductionState.VideoReady,
            ProductionState.MetadataReady,
            ProductionState.Uploading
        };
        var minute = 3;

        foreach (var expectedState in expectedStates)
        {
            var step = CompleteWorkflowStep(production, $"complete-{production.State}", minute);
            minute += 4;
            var transition = production.AdvanceState(step.Id, DomainTestData.At(minute - 1));

            Assert.Equal(expectedState, production.State);
            Assert.Equal(step.Id, transition.OriginatingWorkflowStepId);
            Assert.Equal(ProductionStateTransitionKind.Advanced, transition.Kind);
        }

        var publication = production.CreatePublication(PublicationPrivacy.Unlisted, DomainTestData.At(minute));
        production.RecordPublicationUploadIdentifiers("youtube-video-123", "upload-session-123", DomainTestData.At(minute + 1));
        var uploadStep = CompleteWorkflowStep(production, "schedule-publication", minute + 2);
        production.SchedulePublication(uploadStep.Id, DomainTestData.At(minute + 100), DomainTestData.At(minute + 5));
        Assert.Equal(ProductionState.Scheduled, production.State);
        Assert.Equal(PublicationStatus.Scheduled, publication.Status);

        var publishStep = CompleteWorkflowStep(production, "confirm-publication", minute + 6);
        production.MarkPublished(publishStep.Id, DomainTestData.At(minute + 101));

        Assert.Equal(ProductionState.Published, production.State);
        Assert.Equal(ProductionState.Published, production.LastSuccessfulState);
        Assert.Equal(ProductionStateTransitionKind.Advanced, production.StateTransitions.Last().Kind);
        Assert.Equal(ProductionState.Scheduled, production.StateTransitions.Last().FromState);
        Assert.Equal(ProductionState.Published, production.StateTransitions.Last().ToState);
        Assert.Equal(ProductionState.Published, production.StateTransitions.Last().LastSuccessfulState);
        Assert.Equal(PublicationStatus.Published, publication.Status);
    }

    [Theory]
    [InlineData(ProductionState.Idea)]
    [InlineData(ProductionState.Researching)]
    [InlineData(ProductionState.ScriptDraft)]
    [InlineData(ProductionState.ScriptReview)]
    [InlineData(ProductionState.ScriptReady)]
    [InlineData(ProductionState.Rendering)]
    [InlineData(ProductionState.VideoReady)]
    [InlineData(ProductionState.MetadataReady)]
    [InlineData(ProductionState.Uploading)]
    [InlineData(ProductionState.Scheduled)]
    public void Failure_from_any_active_stage_retains_last_successful_state_and_audits_context(
        ProductionState failedStage)
    {
        var production = CreateProduction();
        var minute = 3;
        AdvanceToState(production, failedStage, ref minute);
        var lastSuccessfulState = production.LastSuccessfulState;
        var execution = production.StartWorkflow(DomainTestData.At(minute));
        var step = production.StartWorkflowStep(execution.Id, $"fail-{failedStage}", DomainTestData.At(minute + 1), null);

        production.FailWorkflowStep(
            execution.Id,
            step.Id,
            "Provider request timed out.",
            true,
            DomainTestData.At(minute + 2));

        Assert.Equal(ProductionState.Failed, production.State);
        Assert.Equal(lastSuccessfulState, production.LastSuccessfulState);
        Assert.Equal(failedStage, production.FailedStage);
        Assert.Equal(step.Id, production.FailedWorkflowStepId);
        Assert.Equal("Provider request timed out.", production.FailureReason);
        Assert.True(production.Retryable);
        Assert.Equal(DomainTestData.At(minute + 2), production.FailedAtUtc);

        var transition = production.StateTransitions.Last();
        Assert.Equal(failedStage, transition.FromState);
        Assert.Equal(ProductionState.Failed, transition.ToState);
        Assert.Equal(step.Id, transition.OriginatingWorkflowStepId);
        Assert.Equal("Provider request timed out.", transition.Reason);
        Assert.True(transition.Retryable);
    }

    [Fact]
    public void Retry_restarts_only_the_failed_attempt_and_preserves_prior_success()
    {
        var production = CreateProduction();
        var minute = 3;
        AdvanceToState(production, ProductionState.Researching, ref minute);
        var execution = production.StartWorkflow(DomainTestData.At(minute));
        var firstAttempt = production.StartWorkflowStep(
            execution.Id,
            "research-topic",
            DomainTestData.At(minute + 1),
            null);
        production.FailWorkflowStep(
            execution.Id,
            firstAttempt.Id,
            "Temporary upstream timeout.",
            true,
            DomainTestData.At(minute + 2));

        var retry = production.RetryFailedWorkflowStep(
            execution.Id,
            "research-topic",
            DomainTestData.At(minute + 3),
            null);

        Assert.Equal(2, retry.AttemptNumber);
        Assert.Equal(WorkflowStepStatus.Running, retry.Status);
        Assert.Equal(ProductionState.Researching, production.State);
        Assert.Equal(ProductionState.Idea, production.LastSuccessfulState);
        Assert.Null(production.FailedStage);
        Assert.Null(production.FailedWorkflowStepId);
        Assert.Null(production.FailureReason);
        Assert.False(production.Retryable);
        Assert.Equal(firstAttempt.Id, production.StateTransitions.Last().RelatedWorkflowStepId);

        production.CompleteWorkflowStep(execution.Id, retry.Id, null, DomainTestData.At(minute + 4));
        Assert.Equal(WorkflowExecutionStatus.Completed, execution.Status);
        var nextStageStep = CompleteWorkflowStep(production, "complete-research", minute + 5);
        production.AdvanceState(nextStageStep.Id, DomainTestData.At(minute + 8));
        Assert.Equal(ProductionState.ScriptDraft, production.State);
    }

    [Fact]
    public void Non_retryable_failure_cannot_be_restarted()
    {
        var production = CreateProduction();
        var execution = production.StartWorkflow(DomainTestData.At(3));
        var step = production.StartWorkflowStep(execution.Id, "research-topic", DomainTestData.At(4), null);
        production.FailWorkflowStep(execution.Id, step.Id, "Invalid source response.", false, DomainTestData.At(5));
        var version = production.Version;

        Assert.Throws<DomainRuleViolationException>(() => production.RetryFailedWorkflowStep(
            execution.Id,
            "research-topic",
            DomainTestData.At(6),
            null));

        Assert.Equal(ProductionState.Failed, production.State);
        Assert.False(production.Retryable);
        Assert.Equal(version, production.Version);
        Assert.Single(production.StateTransitions);
    }

    [Fact]
    public void Approval_wait_resumes_only_after_approval_without_marking_failure()
    {
        var production = CreateProduction();
        var execution = production.StartWorkflow(DomainTestData.At(3));
        var step = production.StartWorkflowStep(execution.Id, "review-topic", DomainTestData.At(4), null);
        var approval = production.RequestApproval(ApprovalGate.Topic, 1, "reviewer", DomainTestData.At(5));

        var pause = production.WaitWorkflowStepForApproval(execution.Id, step.Id, approval.Id, DomainTestData.At(6));

        Assert.Equal(ProductionState.WaitingForApproval, production.State);
        Assert.Equal(ProductionState.Idea, production.ApprovalWaitResumeState);
        Assert.Equal(approval.Id, production.PendingApprovalId);
        Assert.Equal(ProductionStateTransitionKind.ApprovalPaused, pause.Kind);
        Assert.Equal(WorkflowExecutionStatus.WaitingForApproval, execution.Status);
        Assert.Equal(WorkflowStepStatus.WaitingForApproval, step.Status);

        production.DecideApproval(approval.Id, ApprovalDecision.Approved, "reviewer", "Approved.", DomainTestData.At(7));

        Assert.Equal(ProductionState.Idea, production.State);
        Assert.Null(production.ApprovalWaitResumeState);
        Assert.Null(production.PendingApprovalId);
        Assert.Null(production.FailedStage);
        Assert.Equal(ProductionStateTransitionKind.ApprovalResumed, production.StateTransitions.Last().Kind);
        Assert.Equal(WorkflowExecutionStatus.Running, execution.Status);
        Assert.Equal(WorkflowStepStatus.Running, step.Status);

        production.CompleteWorkflowStep(execution.Id, step.Id, null, DomainTestData.At(8));
        production.AdvanceState(step.Id, DomainTestData.At(9));

        Assert.Equal(WorkflowExecutionStatus.Completed, execution.Status);
        Assert.Equal(ProductionState.Researching, production.State);
    }

    [Fact]
    public void Approval_for_an_outdated_artifact_version_cannot_pause_or_resume_production()
    {
        var production = CreateProduction();
        var script = production.AddScript(
            "Hook",
            "Intro",
            [new ScriptSectionDraft(1, "Section", "Narration", "Visuals")],
            "Conclusion",
            "Call to action",
            DomainTestData.At(3));
        var execution = production.StartWorkflow(DomainTestData.At(4));
        var step = production.StartWorkflowStep(execution.Id, "review-script", DomainTestData.At(5), null);
        var approval = production.RequestApproval(
            ApprovalGate.Script,
            script.VersionNumber,
            "reviewer",
            DomainTestData.At(6));
        production.AddScript(
            "Updated hook",
            "Updated intro",
            [new ScriptSectionDraft(1, "Section", "Updated narration", "Updated visuals")],
            "Updated conclusion",
            "Updated call to action",
            DomainTestData.At(7));
        var version = production.Version;

        Assert.Throws<DomainRuleViolationException>(() => production.WaitWorkflowStepForApproval(
            execution.Id,
            step.Id,
            approval.Id,
            DomainTestData.At(8)));

        Assert.Equal(ApprovalDecision.Pending, approval.Decision);
        Assert.Equal(WorkflowStepStatus.Running, step.Status);
        Assert.Equal(ProductionState.Idea, production.State);
        Assert.Equal(version, production.Version);
        Assert.Empty(production.StateTransitions);
    }

    [Fact]
    public void Rejected_approval_fails_its_waiting_workflow_step_as_non_retryable()
    {
        var production = CreateProduction();
        var execution = production.StartWorkflow(DomainTestData.At(3));
        var step = production.StartWorkflowStep(execution.Id, "review-topic", DomainTestData.At(4), null);
        var approval = production.RequestApproval(ApprovalGate.Topic, 1, "reviewer", DomainTestData.At(5));
        production.WaitWorkflowStepForApproval(execution.Id, step.Id, approval.Id, DomainTestData.At(6));
        production.DecideApproval(approval.Id, ApprovalDecision.Rejected, "reviewer", "Revise the idea.", DomainTestData.At(7));

        var transition = production.FailWorkflowStepAfterApprovalRejection(
            execution.Id,
            step.Id,
            approval.Id,
            "Revise the idea.",
            DomainTestData.At(8));

        Assert.Equal(ProductionState.Failed, production.State);
        Assert.Equal(ProductionState.Idea, production.FailedStage);
        Assert.Equal(step.Id, production.FailedWorkflowStepId);
        Assert.False(production.Retryable);
        Assert.Equal("Revise the idea.", production.FailureReason);
        Assert.Null(production.PendingApprovalId);
        Assert.Null(production.ApprovalWaitResumeState);
        Assert.Equal(ProductionStateTransitionKind.ApprovalRejected, transition.Kind);
        Assert.Equal(WorkflowExecutionStatus.Failed, execution.Status);
        Assert.Equal(WorkflowStepStatus.Failed, step.Status);
        Assert.False(step.Retryable);
        Assert.Throws<DomainRuleViolationException>(() => production.RetryFailedWorkflowStep(
            execution.Id,
            step.Key,
            DomainTestData.At(9),
            null));
    }

    [Fact]
    public void Failing_a_step_for_an_approval_that_was_not_rejected_is_rejected()
    {
        var production = CreateProduction();
        var execution = production.StartWorkflow(DomainTestData.At(3));
        var step = production.StartWorkflowStep(execution.Id, "review-topic", DomainTestData.At(4), null);
        var approval = production.RequestApproval(ApprovalGate.Topic, 1, "reviewer", DomainTestData.At(5));
        production.WaitWorkflowStepForApproval(execution.Id, step.Id, approval.Id, DomainTestData.At(6));

        Assert.Throws<DomainRuleViolationException>(() => production.FailWorkflowStepAfterApprovalRejection(
            execution.Id,
            step.Id,
            approval.Id,
            "Revise the idea.",
            DomainTestData.At(7)));

        Assert.Equal(ProductionState.WaitingForApproval, production.State);
        Assert.Equal(WorkflowStepStatus.WaitingForApproval, step.Status);
    }

    [Fact]
    public void Cancellation_wins_a_race_with_a_late_arriving_approval_rejection()
    {
        var production = CreateProduction();
        var execution = production.StartWorkflow(DomainTestData.At(3));
        var step = production.StartWorkflowStep(execution.Id, "review-topic", DomainTestData.At(4), null);
        var approval = production.RequestApproval(ApprovalGate.Topic, 1, "reviewer", DomainTestData.At(5));
        production.WaitWorkflowStepForApproval(execution.Id, step.Id, approval.Id, DomainTestData.At(6));
        production.DecideApproval(approval.Id, ApprovalDecision.Rejected, "reviewer", "Revise the idea.", DomainTestData.At(7));
        production.CancelProduction(step.Id, "Production cancelled by the editor.", DomainTestData.At(8));

        Assert.Throws<DomainRuleViolationException>(() => production.FailWorkflowStepAfterApprovalRejection(
            execution.Id,
            step.Id,
            approval.Id,
            "Revise the idea.",
            DomainTestData.At(9)));

        Assert.Equal(ProductionState.Cancelled, production.State);
        Assert.Equal(WorkflowStepStatus.Cancelled, step.Status);
    }

    [Fact]
    public void Cancelled_production_cancels_waiting_work_and_rejects_future_progress()
    {
        var production = CreateProduction();
        var execution = production.StartWorkflow(DomainTestData.At(3));
        var step = production.StartWorkflowStep(execution.Id, "review-topic", DomainTestData.At(4), null);
        var approval = production.RequestApproval(ApprovalGate.Topic, 1, "reviewer", DomainTestData.At(5));
        production.WaitWorkflowStepForApproval(execution.Id, step.Id, approval.Id, DomainTestData.At(6));
        production.DecideApproval(approval.Id, ApprovalDecision.Rejected, "reviewer", "Revise the idea.", DomainTestData.At(7));

        var transition = production.CancelProduction(step.Id, "Production cancelled by the editor.", DomainTestData.At(8));
        var version = production.Version;
        var transitionCount = production.StateTransitions.Count;

        Assert.Equal(ProductionState.Cancelled, production.State);
        Assert.Equal(ProductionState.WaitingForApproval, production.CancelledFromState);
        Assert.Equal(WorkflowExecutionStatus.Cancelled, execution.Status);
        Assert.Equal(WorkflowStepStatus.Cancelled, step.Status);
        Assert.Equal(ProductionStateTransitionKind.Cancelled, transition.Kind);
        Assert.Equal("Production cancelled by the editor.", production.CancellationReason);
        Assert.Null(production.PendingApprovalId);
        Assert.Throws<DomainRuleViolationException>(() => production.StartWorkflow(DomainTestData.At(9)));
        Assert.Throws<DomainRuleViolationException>(() => production.AdvanceState(step.Id, DomainTestData.At(9)));
        Assert.Equal(version, production.Version);
        Assert.Equal(transitionCount, production.StateTransitions.Count);
    }

    [Fact]
    public void Advancing_with_an_incomplete_step_fails_without_mutating_production()
    {
        var production = CreateProduction();
        var execution = production.StartWorkflow(DomainTestData.At(3));
        var step = production.StartWorkflowStep(execution.Id, "research-topic", DomainTestData.At(4), null);
        var version = production.Version;

        Assert.Throws<DomainRuleViolationException>(() => production.AdvanceState(step.Id, DomainTestData.At(5)));

        Assert.Equal(ProductionState.Idea, production.State);
        Assert.Equal(version, production.Version);
        Assert.Empty(production.StateTransitions);
    }

    private static Production CreateProduction()
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows",
            "Explain refraction",
            "A familiar optical effect",
            "General audience",
            600,
            ContentIdeaProvenance.Manual("editor"),
            DomainTestData.At(1));
        return channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));
    }

    private static WorkflowStep CompleteWorkflowStep(Production production, string key, int minute)
    {
        var execution = production.StartWorkflow(DomainTestData.At(minute));
        var step = production.StartWorkflowStep(execution.Id, key, DomainTestData.At(minute + 1), null);
        production.CompleteWorkflowStep(execution.Id, step.Id, null, DomainTestData.At(minute + 2));
        return step;
    }

    private static void AdvanceToState(Production production, ProductionState targetState, ref int minute)
    {
        while (production.State != targetState)
        {
            var step = CompleteWorkflowStep(production, $"complete-{production.State}", minute);
            production.AdvanceState(step.Id, DomainTestData.At(minute + 3));
            minute += 4;
        }
    }
}

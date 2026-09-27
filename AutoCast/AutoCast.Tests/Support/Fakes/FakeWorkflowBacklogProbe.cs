using AutoCast.Application.Workflow.Diagnostics;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>A configurable <see cref="IWorkflowBacklogProbe"/> test double.</summary>
public sealed class FakeWorkflowBacklogProbe(int pendingCount = 0) : IWorkflowBacklogProbe
{
    public int PendingCount { get; set; } = pendingCount;

    public int GetPendingWorkflowStepCount() => PendingCount;
}

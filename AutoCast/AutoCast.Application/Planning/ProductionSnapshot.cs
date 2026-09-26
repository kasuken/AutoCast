using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;

namespace AutoCast.Application.Planning;

/// <summary>
/// A read-only, serialization-safe projection of a <see cref="Production"/>, as needed by the
/// planning/scheduling flows (TASK-PLAN-05).
/// </summary>
public sealed record ProductionSnapshot
{
    public required Guid Id { get; init; }
    public required Guid ChannelId { get; init; }
    public required Guid ContentIdeaId { get; init; }
    public required ProductionState State { get; init; }
    public required DateTimeOffset CreatedAtUtc { get; init; }
    public required DateTimeOffset UpdatedAtUtc { get; init; }

    internal static ProductionSnapshot FromProduction(Production production) => new()
    {
        Id = production.Id,
        ChannelId = production.ChannelId,
        ContentIdeaId = production.ContentIdeaId,
        State = production.State,
        CreatedAtUtc = production.CreatedAtUtc,
        UpdatedAtUtc = production.UpdatedAtUtc
    };
}

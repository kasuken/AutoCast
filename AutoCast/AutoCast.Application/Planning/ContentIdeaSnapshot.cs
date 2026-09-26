using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;

namespace AutoCast.Application.Planning;

/// <summary>
/// A read-only, serialization-safe projection of a <see cref="ContentIdea"/>.
/// </summary>
public sealed record ContentIdeaSnapshot
{
    public required Guid Id { get; init; }
    public required string Topic { get; init; }
    public required string Angle { get; init; }
    public required string Rationale { get; init; }
    public required string TargetAudience { get; init; }
    public required int ExpectedDurationSeconds { get; init; }
    public required ContentIdeaStatus Status { get; init; }
    public required ContentIdeaProvenanceKind ProvenanceKind { get; init; }
    public string? ProvenanceSource { get; init; }
    public string? ProvenanceProviderName { get; init; }
    public required DateTimeOffset CreatedAtUtc { get; init; }
    public required DateTimeOffset UpdatedAtUtc { get; init; }

    internal static ContentIdeaSnapshot FromIdea(ContentIdea idea) => new()
    {
        Id = idea.Id,
        Topic = idea.Topic,
        Angle = idea.Angle,
        Rationale = idea.Rationale,
        TargetAudience = idea.TargetAudience,
        ExpectedDurationSeconds = idea.ExpectedDurationSeconds,
        Status = idea.Status,
        ProvenanceKind = idea.Provenance.Kind,
        ProvenanceSource = idea.Provenance.Source,
        ProvenanceProviderName = idea.Provenance.ProviderName,
        CreatedAtUtc = idea.CreatedAtUtc,
        UpdatedAtUtc = idea.UpdatedAtUtc
    };
}

using AutoCast.Domain.Artifacts;
using AutoCast.Providers.Common;
using AutoCast.Providers.Llm;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// A deterministic, network-free <see cref="IResearchProvider"/> test double whose behavior is
/// configured via <see cref="Behavior"/>.
/// </summary>
public sealed class FakeResearchProvider : IResearchProvider
{
    private const string ProviderName = "FakeResearchProvider";

    /// <summary>The behavior applied by <see cref="ResearchTopicAsync"/>.</summary>
    public FakeProviderBehavior Behavior { get; } = new();

    /// <inheritdoc />
    public Task<ProviderOutcome<ResearchArtifact>> ResearchTopicAsync(
        ResearchRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FakeProviderExecutor.ExecuteAsync(
            Behavior,
            ProviderName,
            options,
            _ =>
            {
                var sourceId = Guid.NewGuid();
                return Task.FromResult(ResearchArtifact.Create(
                    versionNumber: request.VersionNumber,
                    summary: "A fake research summary.",
                    generatedAtUtc: DateTimeOffset.UtcNow,
                    sources:
                    [
                        new ResearchSourceArtifact
                        {
                            Id = sourceId,
                            Url = "https://example.test/fake-source",
                            Title = "Fake source",
                            Publisher = "Fake publisher",
                            RetrievedAtUtc = DateTimeOffset.UtcNow,
                            Facts = ["A fake fact."],
                            Statistics = [],
                            Quotes = []
                        }
                    ],
                    claims:
                    [
                        new ResearchClaimArtifact
                        {
                            Id = Guid.NewGuid(),
                            Text = "A fake claim.",
                            SourceIds = [sourceId]
                        }
                    ],
                    counterarguments: ["A fake counterargument."]));
            },
            cancellationToken);
    }
}

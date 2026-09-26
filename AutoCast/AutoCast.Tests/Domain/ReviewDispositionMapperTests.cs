using AutoCast.Domain.Artifacts;
using AutoCast.Domain.Enums;

namespace AutoCast.Tests.Domain;

public sealed class ReviewDispositionMapperTests
{
    [Fact]
    public void Compute_WhenNoFindings_ReturnsPass()
    {
        Assert.Equal(ReviewDisposition.Pass, ReviewDispositionMapper.Compute([]));
    }

    [Fact]
    public void Compute_WhenAnyCritical_ReturnsRejectRegardlessOfOtherFindings()
    {
        var severities = new[] { ReviewFindingSeverity.Low, ReviewFindingSeverity.Critical, ReviewFindingSeverity.High };
        Assert.Equal(ReviewDisposition.Reject, ReviewDispositionMapper.Compute(severities));
    }

    [Fact]
    public void Compute_WhenAnyHighAndNoCritical_ReturnsNeedsRevision()
    {
        Assert.Equal(
            ReviewDisposition.NeedsRevision,
            ReviewDispositionMapper.Compute([ReviewFindingSeverity.Low, ReviewFindingSeverity.High]));
    }

    [Fact]
    public void Compute_WhenExactlyThreeMedium_ReturnsPass()
    {
        var severities = Enumerable.Repeat(ReviewFindingSeverity.Medium, 3);
        Assert.Equal(ReviewDisposition.Pass, ReviewDispositionMapper.Compute(severities));
    }

    [Fact]
    public void Compute_WhenMoreThanThreeMedium_ReturnsNeedsRevision()
    {
        var severities = Enumerable.Repeat(ReviewFindingSeverity.Medium, 4);
        Assert.Equal(ReviewDisposition.NeedsRevision, ReviewDispositionMapper.Compute(severities));
    }

    [Fact]
    public void Compute_WhenOnlyLowFindings_ReturnsPass()
    {
        var severities = Enumerable.Repeat(ReviewFindingSeverity.Low, 10);
        Assert.Equal(ReviewDisposition.Pass, ReviewDispositionMapper.Compute(severities));
    }

    [Fact]
    public void Compute_RespectsACustomMaxMediumThreshold()
    {
        var severities = Enumerable.Repeat(ReviewFindingSeverity.Medium, 2);
        Assert.Equal(ReviewDisposition.NeedsRevision, ReviewDispositionMapper.Compute(severities, maxMediumFindings: 1));
    }
}

using AutoCast.Providers.Common;

namespace AutoCast.Tests.Providers;

public sealed class ProviderFailureTests
{
    [Fact]
    public void Create_sets_all_properties()
    {
        var correlationId = Guid.NewGuid();
        var occurredAtUtc = DateTimeOffset.UtcNow;

        var failure = ProviderFailure.Create(
            ProviderFailureCategory.RateLimited,
            "acme-llm",
            "The provider rejected the request.",
            correlationId,
            occurredAtUtc,
            retryAfter: TimeSpan.FromSeconds(5));

        Assert.Equal(ProviderFailureCategory.RateLimited, failure.Category);
        Assert.Equal("acme-llm", failure.ProviderName);
        Assert.Equal("The provider rejected the request.", failure.Message);
        Assert.Equal(correlationId, failure.CorrelationId);
        Assert.Equal(occurredAtUtc, failure.OccurredAtUtc);
        Assert.Equal(TimeSpan.FromSeconds(5), failure.RetryAfter);
    }

    [Theory]
    [InlineData(ProviderFailureCategory.Transient, true)]
    [InlineData(ProviderFailureCategory.RateLimited, true)]
    [InlineData(ProviderFailureCategory.Validation, false)]
    [InlineData(ProviderFailureCategory.Configuration, false)]
    [InlineData(ProviderFailureCategory.Permanent, false)]
    public void IsRetryable_is_computed_from_category(ProviderFailureCategory category, bool expectedIsRetryable)
    {
        var failure = ProviderFailure.Create(
            category,
            "acme-llm",
            "message",
            Guid.NewGuid(),
            DateTimeOffset.UtcNow);

        Assert.Equal(expectedIsRetryable, failure.IsRetryable);
    }

    [Fact]
    public void Create_throws_for_undefined_category()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ProviderFailure.Create(
            (ProviderFailureCategory)999,
            "acme-llm",
            "message",
            Guid.NewGuid(),
            DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Create_throws_for_blank_providerName()
    {
        Assert.Throws<ArgumentException>(() => ProviderFailure.Create(
            ProviderFailureCategory.Transient,
            "  ",
            "message",
            Guid.NewGuid(),
            DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Create_throws_for_blank_message()
    {
        Assert.Throws<ArgumentException>(() => ProviderFailure.Create(
            ProviderFailureCategory.Transient,
            "acme-llm",
            "  ",
            Guid.NewGuid(),
            DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Create_throws_for_non_utc_occurredAtUtc()
    {
        var withOffset = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.FromHours(2));

        Assert.Throws<ArgumentException>(() => ProviderFailure.Create(
            ProviderFailureCategory.Transient,
            "acme-llm",
            "message",
            Guid.NewGuid(),
            withOffset));
    }

    [Fact]
    public void Create_throws_for_negative_retryAfter()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ProviderFailure.Create(
            ProviderFailureCategory.Transient,
            "acme-llm",
            "message",
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            retryAfter: TimeSpan.FromSeconds(-1)));
    }
}

using AutoCast.Providers.Common;

namespace AutoCast.Tests.Providers;

public sealed class ProviderCallOptionsTests
{
    [Fact]
    public void Create_with_positive_timeout_sets_timeout()
    {
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(30));

        Assert.Equal(TimeSpan.FromSeconds(30), options.Timeout);
    }

    [Fact]
    public void Create_without_correlationId_generates_a_new_one()
    {
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(1));

        Assert.NotEqual(Guid.Empty, options.CorrelationId);
    }

    [Fact]
    public void Create_with_explicit_correlationId_uses_it()
    {
        var correlationId = Guid.NewGuid();

        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(1), correlationId);

        Assert.Equal(correlationId, options.CorrelationId);
    }

    [Fact]
    public void Create_with_zero_timeout_throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ProviderCallOptions.Create(TimeSpan.Zero));
    }

    [Fact]
    public void Create_with_negative_timeout_throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ProviderCallOptions.Create(TimeSpan.FromSeconds(-1)));
    }
}

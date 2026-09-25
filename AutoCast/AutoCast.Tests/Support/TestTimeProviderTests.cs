using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Support;

public sealed class TestTimeProviderTests
{
    [Fact]
    public void Fake_time_provider_advances_without_waiting()
    {
        var start = new DateTimeOffset(2026, 9, 25, 10, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(start);

        clock.Advance(TimeSpan.FromMinutes(15));

        Assert.Equal(start.AddMinutes(15), clock.GetUtcNow());
    }
}

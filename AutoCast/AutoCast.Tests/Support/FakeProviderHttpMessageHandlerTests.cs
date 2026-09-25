using System.Net;

namespace AutoCast.Tests.Support;

public sealed class FakeProviderHttpMessageHandlerTests
{
    [Fact]
    public async Task Returns_a_configured_provider_response_without_network_access()
    {
        var handler = new FakeProviderHttpMessageHandler((request, _) =>
        {
            Assert.Equal("/status", request.RequestUri?.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        });
        using var client = new HttpClient(handler);

        using var response = await client.GetAsync("https://provider.invalid/status");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(1, handler.RequestCount);
    }
}

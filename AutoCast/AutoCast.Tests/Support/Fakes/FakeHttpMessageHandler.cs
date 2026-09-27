namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// A network-free <see cref="HttpMessageHandler"/> test double that returns a scripted response
/// (or throws) for every request, used to contract-test HTTP-based provider adapters (DISC-01)
/// without live credentials or network access.
/// </summary>
public sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    /// <summary>Every request this handler has seen, in call order.</summary>
    public List<HttpRequestMessage> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(respond(request));
    }
}

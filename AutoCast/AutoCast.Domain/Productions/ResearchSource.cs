using AutoCast.Domain.Common;

namespace AutoCast.Domain.Productions;

public sealed class ResearchSource
{
    private ResearchSource()
    {
        Url = null!;
        Title = null!;
        Publisher = null!;
    }

    internal ResearchSource(
        Guid researchDocumentId,
        string url,
        string title,
        string publisher,
        DateOnly? publishedOn,
        string? author,
        IEnumerable<string> facts,
        IEnumerable<string> statistics,
        IEnumerable<string> quotes,
        DateTimeOffset retrievedAtUtc)
    {
        Id = Guid.NewGuid();
        ResearchDocumentId = researchDocumentId;
        Url = ValidateUrl(url);
        Title = DomainGuard.RequiredText(title, nameof(title), 512);
        Publisher = DomainGuard.RequiredText(publisher, nameof(publisher), 256);
        PublishedOn = publishedOn;
        Author = DomainGuard.OptionalText(author, nameof(author), 256);
        Facts = DomainGuard.RequiredTexts(facts, nameof(facts), 4096).ToList();
        Statistics = DomainGuard.RequiredTexts(statistics, nameof(statistics), 4096).ToList();
        Quotes = DomainGuard.RequiredTexts(quotes, nameof(quotes), 4096).ToList();
        RetrievedAtUtc = DomainGuard.Utc(retrievedAtUtc, nameof(retrievedAtUtc));
    }

    public Guid Id { get; private set; }
    public Guid ResearchDocumentId { get; private set; }
    public string Url { get; private set; }
    public string Title { get; private set; }
    public string Publisher { get; private set; }
    public DateOnly? PublishedOn { get; private set; }
    public string? Author { get; private set; }
    public DateTimeOffset RetrievedAtUtc { get; private set; }

    private List<string> Facts { get; set; } = [];
    private List<string> Statistics { get; set; } = [];
    private List<string> Quotes { get; set; } = [];

    public IReadOnlyCollection<string> FactTexts => Facts.AsReadOnly();
    public IReadOnlyCollection<string> StatisticalClaims => Statistics.AsReadOnly();
    public IReadOnlyCollection<string> QuoteTexts => Quotes.AsReadOnly();

    private static string ValidateUrl(string url)
    {
        var value = DomainGuard.RequiredText(url, nameof(url), 2048);
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("A research source must use an absolute HTTP or HTTPS URL.", nameof(url));
        }

        return uri.AbsoluteUri;
    }
}

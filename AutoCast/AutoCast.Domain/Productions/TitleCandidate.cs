using AutoCast.Domain.Common;

namespace AutoCast.Domain.Productions;

public sealed class TitleCandidate
{
    private TitleCandidate()
    {
        Title = null!;
        Style = null!;
    }

    internal TitleCandidate(Guid metadataId, string title, string style, DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        PublicationMetadataId = metadataId;
        Title = DomainGuard.RequiredText(title, nameof(title), 100);
        Style = DomainGuard.RequiredText(style, nameof(style), 128);
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
    }

    public Guid Id { get; private set; }
    public Guid PublicationMetadataId { get; private set; }
    public string Title { get; private set; }
    public string Style { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
}

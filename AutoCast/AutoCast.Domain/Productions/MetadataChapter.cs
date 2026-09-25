using AutoCast.Domain.Common;

namespace AutoCast.Domain.Productions;

public sealed class MetadataChapter
{
    private MetadataChapter()
    {
        Title = null!;
    }

    internal MetadataChapter(Guid metadataId, int order, int startSeconds, string title)
    {
        Id = Guid.NewGuid();
        PublicationMetadataId = metadataId;
        Order = DomainGuard.Positive(order, nameof(order));
        StartSeconds = DomainGuard.NonNegative(startSeconds, nameof(startSeconds));
        Title = DomainGuard.RequiredText(title, nameof(title), 256);
    }

    public Guid Id { get; private set; }
    public Guid PublicationMetadataId { get; private set; }
    public int Order { get; private set; }
    public int StartSeconds { get; private set; }
    public string Title { get; private set; }
}

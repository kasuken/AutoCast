using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Channels;

public sealed class ChannelMemory
{
    private ChannelMemory()
    {
        Content = null!;
    }

    internal ChannelMemory(
        Guid channelId,
        ChannelMemoryKind kind,
        string content,
        string? sourceReference,
        DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        ChannelId = channelId;
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        Kind = kind;
        Content = DomainGuard.RequiredText(content, nameof(content), 4096);
        SourceReference = DomainGuard.OptionalText(sourceReference, nameof(sourceReference), 512);
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
    }

    public Guid Id { get; private set; }
    public Guid ChannelId { get; private set; }
    public ChannelMemoryKind Kind { get; private set; }
    public string Content { get; private set; }
    public string? SourceReference { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
}

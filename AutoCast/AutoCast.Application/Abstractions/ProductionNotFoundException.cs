namespace AutoCast.Application.Abstractions;

/// <summary>
/// Thrown when a production-scoped operation cannot proceed because no production matching the
/// given identifier is visible to the acting user. This covers both cases identically - no
/// production with that identifier exists at all, and a production with that identifier exists but
/// is owned by a channel belonging to a different user - and always carries the same generic
/// message, mirroring <see cref="ChannelNotFoundException"/>'s "indistinguishable" pattern
/// (FR-AUTH-02, FR-AUTH-03, TASK-CHANNEL-05; TASK-STORAGE-05). A caller must never be able to tell
/// these two cases apart, since doing so would reveal that a given production ID exists and belongs
/// to someone else.
/// </summary>
public sealed class ProductionNotFoundException : Exception
{
    /// <summary>Creates a <see cref="ProductionNotFoundException"/> with the standard, generic message.</summary>
    public ProductionNotFoundException()
        : base("The production was not found.")
    {
    }
}

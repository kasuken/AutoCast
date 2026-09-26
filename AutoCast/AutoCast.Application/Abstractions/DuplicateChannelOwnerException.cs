namespace AutoCast.Application.Abstractions;

/// <summary>
/// Thrown when an attempt to create a <c>Channel</c> would violate the single-channel-per-user
/// MVP limit (FR-CHANNEL-04), including when two concurrent creation requests for the same owner
/// race past an in-memory pre-check and one loses the database's unique-owner constraint.
/// </summary>
public sealed class DuplicateChannelOwnerException : Exception
{
    /// <summary>
    /// Creates a <see cref="DuplicateChannelOwnerException"/>.
    /// </summary>
    /// <param name="message">A description of the conflict.</param>
    /// <param name="innerException">The underlying persistence-technology exception, if any.</param>
    public DuplicateChannelOwnerException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

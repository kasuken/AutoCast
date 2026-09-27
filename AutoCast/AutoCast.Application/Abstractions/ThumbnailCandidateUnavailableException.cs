namespace AutoCast.Application.Abstractions;

/// <summary>
/// Thrown when a thumbnail candidate cannot be selected because its already-uploaded image asset is
/// missing from Blob Storage or its stored checksum no longer matches the checksum recorded on the
/// owning <c>ProductionAsset</c> (TASK-META-02) - surfaced explicitly rather than silently selecting
/// a candidate whose backing image cannot be trusted.
/// </summary>
public sealed class ThumbnailCandidateUnavailableException : Exception
{
    /// <summary>Creates a <see cref="ThumbnailCandidateUnavailableException"/> with a diagnosable, secret-free message.</summary>
    /// <param name="message">A description of why the candidate's asset could not be verified.</param>
    public ThumbnailCandidateUnavailableException(string message)
        : base(message)
    {
    }
}

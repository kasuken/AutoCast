namespace AutoCast.Application.Abstractions;

/// <summary>
/// Thrown by <see cref="IWorkflowExecutionRepository.SaveChangesAsync"/> (and any other repository
/// implementation that persists an optimistic-concurrency-tokened aggregate) when a concurrent
/// writer already committed conflicting changes to the same aggregate since it was loaded.
/// </summary>
/// <remarks>
/// This surfaces a persistence-technology-agnostic view of what an Entity Framework Core
/// implementation observes as a <c>DbUpdateConcurrencyException</c>, so callers in the Application
/// layer can react to "someone else already progressed this aggregate" without depending on EF
/// Core types.
/// </remarks>
public sealed class ConcurrencyConflictException : Exception
{
    /// <summary>
    /// Creates a <see cref="ConcurrencyConflictException"/>.
    /// </summary>
    /// <param name="message">A description of the conflicting write.</param>
    /// <param name="innerException">The underlying persistence-technology exception, if any.</param>
    public ConcurrencyConflictException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

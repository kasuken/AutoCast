using Microsoft.AspNetCore.Components.Web;

namespace AutoCast.Web.Components.Layout;

/// <summary>
/// Logs component failures without exposing exception details in the rendered UI.
/// </summary>
public sealed class LoggingErrorBoundary(ILogger<LoggingErrorBoundary> logger) : ErrorBoundary
{
    /// <inheritdoc />
    protected override Task OnErrorAsync(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        logger.LogError(
            "An unhandled component error occurred. Exception type: {ExceptionType}",
            exception.GetType().Name);
        return Task.CompletedTask;
    }
}

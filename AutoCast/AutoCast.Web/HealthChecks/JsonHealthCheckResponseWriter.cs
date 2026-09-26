using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AutoCast.Web.HealthChecks;

/// <summary>
/// Writes the <c>/health/live</c> and <c>/health/ready</c> response bodies (TASK-OBS-04) as a
/// minimal JSON payload: an overall status plus, per dependency, only its name and status string.
/// </summary>
/// <remarks>
/// Deliberately never serializes <see cref="HealthReportEntry.Exception"/> or
/// <see cref="HealthReportEntry.Data"/>: even though every check registered in this solution
/// already returns a secret-free <see cref="HealthReportEntry.Description"/> (see
/// <c>AutoCast.Infrastructure.HealthChecks</c>), omitting exception detail and arbitrary data here
/// too is a defense-in-depth guarantee that a future health check can never accidentally leak a
/// connection string, API key, or stack trace through this endpoint.
/// </remarks>
public static class JsonHealthCheckResponseWriter
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Writes <paramref name="report"/> as a JSON response body.</summary>
    /// <param name="context">The current HTTP context.</param>
    /// <param name="report">The health report produced by the matched checks.</param>
    public static Task WriteAsync(HttpContext context, HealthReport report)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(report);

        context.Response.ContentType = "application/json; charset=utf-8";

        var payload = new HealthReportPayload(
            report.Status.ToString(),
            report.Entries
                .Select(entry => new HealthCheckEntryPayload(
                    entry.Key,
                    entry.Value.Status.ToString(),
                    entry.Value.Description))
                .ToArray());

        return context.Response.WriteAsync(JsonSerializer.Serialize(payload, SerializerOptions));
    }

    private sealed record HealthReportPayload(string Status, IReadOnlyList<HealthCheckEntryPayload> Checks);

    private sealed record HealthCheckEntryPayload(string Name, string Status, string? Description);
}

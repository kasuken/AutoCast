using System.Security.Claims;
using AutoCast.Application.Abstractions;
using AutoCast.Application.Storage;
using AutoCast.Providers.Common;

namespace AutoCast.Web.Endpoints;

/// <summary>
/// Maps the authorized Production-asset download endpoint (TASK-STORAGE-05), the one piece of the
/// asset browser that a Blazor Server component cannot serve directly (it needs to hand the browser
/// an HTTP response carrying file bytes, not just a C# return value).
/// </summary>
public static class AssetDownloadEndpoints
{
    /// <summary>Maps <c>GET /api/assets/{productionId}/{assetId}/download</c>.</summary>
    public static IEndpointRouteBuilder MapAssetDownloadEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/assets/{productionId:guid}/{assetId:guid}/download", HandleDownloadAsync)
            .RequireAuthorization();

        return app;
    }

    private static async Task<IResult> HandleDownloadAsync(
        Guid productionId,
        Guid assetId,
        HttpContext httpContext,
        IProductionAssetBrowserService browserService,
        CancellationToken cancellationToken)
    {
        var actorUserId = httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrWhiteSpace(actorUserId))
        {
            return Results.Unauthorized();
        }

        // A generous timeout: a large video download from Blob Storage can legitimately take a
        // while, and this call is bounded like every other provider/storage call regardless.
        var options = ProviderCallOptions.Create(TimeSpan.FromMinutes(5));

        ProductionAssetDownload download;
        try
        {
            download = await browserService
                .DownloadAsync(productionId, assetId, actorUserId, options, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ProductionNotFoundException)
        {
            // Indistinguishable from an unknown asset ID: never reveal that a production exists
            // but belongs to someone else.
            return Results.NotFound();
        }

        return download.Status switch
        {
            ProductionAssetDownloadStatus.Success => Results.File(
                download.Content!, download.MediaType!, download.FileName),
            ProductionAssetDownloadStatus.Missing => Results.Problem(
                title: "Asset content is missing.", detail: download.Detail, statusCode: StatusCodes.Status404NotFound),
            ProductionAssetDownloadStatus.Corrupt => Results.Problem(
                title: "Asset content failed integrity verification.", detail: download.Detail, statusCode: StatusCodes.Status409Conflict),
            _ => Results.Problem(
                title: "Asset storage is temporarily unavailable.", detail: download.Detail, statusCode: StatusCodes.Status503ServiceUnavailable)
        };
    }
}

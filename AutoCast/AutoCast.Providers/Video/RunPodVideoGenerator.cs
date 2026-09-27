using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AutoCast.Providers.Common;

namespace AutoCast.Providers.Video;

/// <summary>
/// The first <see cref="IVideoGenerator"/> implementation (TASK-MEDIA-03): Wan 2.2 hosted on a
/// RunPod Serverless endpoint, called against the exact request/response contract decided in
/// <c>docs/decisions/DISC-07-runpod-wan22-contract.md</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Endpoints.</b> <c>POST /v2/{endpointId}/run</c> submits a job and <c>GET
/// /v2/{endpointId}/status/{jobId}</c> polls it, both authorized with
/// <c>Authorization: Bearer {apiKey}</c> - never logged, and never included in any
/// <see cref="ProviderFailure.Message"/>.
/// </para>
/// <para>
/// <b>Clip bytes.</b> A <c>COMPLETED</c> status response carries only <c>output.videoUrl</c>, not
/// the clip bytes themselves; <see cref="IVideoGenerator.GetStatusAsync"/>'s contract requires
/// <see cref="VideoGenerationStatusResult.ClipContent"/> to be populated on completion, so this
/// adapter performs one further <c>GET</c> of <c>videoUrl</c> (an absolute URI, so it is requested
/// independently of this client's own base address) to fetch the encoded clip before returning.
/// </para>
/// <para>
/// <b>Seed.</b> DISC-07's example submit payload shows a literal <c>seed</c> value; the field has no
/// counterpart on <see cref="VideoGenerationRequest"/>; since always submitting the same literal
/// would make every scene's render deterministically identical, this adapter generates a new random
/// seed per submission instead - a narrowly-scoped assumption, not specified by DISC-07.
/// </para>
/// </remarks>
public sealed class RunPodVideoGenerator : IVideoGenerator
{
    /// <summary>The provider name recorded on every <see cref="ProviderFailure"/> and used for telemetry.</summary>
    public const string ProviderName = "RunPodVideoGenerator";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;
    private readonly RunPodProviderSettings _settings;

    /// <summary>Creates a <see cref="RunPodVideoGenerator"/>.</summary>
    /// <param name="httpClient">The HTTP client used to call RunPod, with its base address already set to <c>https://api.runpod.ai/v2/{endpointId}/</c>.</param>
    /// <param name="settings">The resolved RunPod endpoint/API key configuration.</param>
    public RunPodVideoGenerator(HttpClient httpClient, RunPodProviderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(settings);
        _httpClient = httpClient;
        _settings = settings;
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<VideoGenerationSubmission>> SubmitAsync(
        VideoGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        return ExecuteAsync(options, token => SubmitCoreAsync(request, token), cancellationToken);
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<VideoGenerationStatusResult>> GetStatusAsync(
        string remoteJobId,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remoteJobId);
        ArgumentNullException.ThrowIfNull(options);

        return ExecuteAsync(options, token => GetStatusCoreAsync(remoteJobId, token), cancellationToken);
    }

    private async Task<ProviderOutcome<TValue>> ExecuteAsync<TValue>(
        ProviderCallOptions options,
        Func<CancellationToken, Task<TValue>> operation,
        CancellationToken cancellationToken)
    {
        if (!_settings.IsConfigured)
        {
            return ProviderOutcome<TValue>.Failed(ProviderFailure.Create(
                ProviderFailureCategory.Configuration,
                ProviderName,
                "RunPod is not configured (Providers:RunPod:EndpointId/ApiKey). See DISC-07.",
                options.CorrelationId,
                DateTimeOffset.UtcNow));
        }

        try
        {
            return await ProviderCallExecutor.ExecuteAsync(ProviderName, options, operation, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (RunPodHttpException exception)
        {
            return ProviderOutcome<TValue>.Failed(ProviderFailure.Create(
                exception.Category,
                ProviderName,
                exception.Message,
                options.CorrelationId,
                DateTimeOffset.UtcNow,
                exception.RetryAfter));
        }
    }

    private async Task<VideoGenerationSubmission> SubmitCoreAsync(VideoGenerationRequest request, CancellationToken cancellationToken)
    {
        var seed = Random.Shared.Next();
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "run");
        AddAuthorization(httpRequest);
        httpRequest.Content = JsonContent.Create(
            new RunPodSubmitRequestDto(new RunPodSubmitInputDto(request.Prompt, request.DurationSeconds, seed)),
            options: JsonOptions);

        using var response = await _httpClient.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await BuildHttpExceptionAsync(response, _settings.ApiKey, cancellationToken).ConfigureAwait(false);
        }

        var dto = await ReadJsonAsync<RunPodSubmitResponseDto>(response, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(dto.Id))
        {
            throw new RunPodHttpException(ProviderFailureCategory.Validation, "RunPod's submit response carried no job id.", null);
        }

        return new VideoGenerationSubmission { RemoteJobId = dto.Id };
    }

    private async Task<VideoGenerationStatusResult> GetStatusCoreAsync(string remoteJobId, CancellationToken cancellationToken)
    {
        using var httpRequest = new HttpRequestMessage(HttpMethod.Get, $"status/{Uri.EscapeDataString(remoteJobId)}");
        AddAuthorization(httpRequest);

        using var response = await _httpClient.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await BuildHttpExceptionAsync(response, _settings.ApiKey, cancellationToken).ConfigureAwait(false);
        }

        var dto = await ReadJsonAsync<RunPodStatusResponseDto>(response, cancellationToken).ConfigureAwait(false);
        return await MapStatusAsync(dto, cancellationToken).ConfigureAwait(false);
    }

    private async Task<VideoGenerationStatusResult> MapStatusAsync(RunPodStatusResponseDto dto, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(dto.Status))
        {
            throw new RunPodHttpException(ProviderFailureCategory.Validation, "RunPod's status response carried no status.", null);
        }

        switch (dto.Status.Trim().ToUpperInvariant())
        {
            case "IN_QUEUE":
                return new VideoGenerationStatusResult { Status = VideoGenerationStatus.Queued };
            case "IN_PROGRESS":
                return new VideoGenerationStatusResult { Status = VideoGenerationStatus.Running };
            case "COMPLETED":
                if (string.IsNullOrWhiteSpace(dto.Output?.VideoUrl))
                {
                    throw new RunPodHttpException(
                        ProviderFailureCategory.Validation, "RunPod reported COMPLETED with no output video URL.", null);
                }

                var (clipContent, contentType) = await DownloadClipAsync(dto.Output.VideoUrl, cancellationToken).ConfigureAwait(false);
                return new VideoGenerationStatusResult
                {
                    Status = VideoGenerationStatus.Completed,
                    ClipContent = clipContent,
                    ContentType = contentType
                };
            case "FAILED":
                return new VideoGenerationStatusResult
                {
                    Status = VideoGenerationStatus.Failed,
                    // dto.Error is provider-echoed content this adapter does not fully control, so it
                    // is redacted (known API key plus generic patterns) before it reaches
                    // VideoRender.FailureReason and, from there, logs (TASK-OBS-06).
                    FailureReason = string.IsNullOrWhiteSpace(dto.Error)
                        ? "RunPod reported a failed render."
                        : SecretRedactor.RedactKnownSecrets(dto.Error, _settings.ApiKey)
                };
            case "CANCELLED":
                return new VideoGenerationStatusResult
                {
                    Status = VideoGenerationStatus.Failed,
                    FailureReason = "RunPod reported the render as cancelled."
                };
            default:
                throw new RunPodHttpException(
                    ProviderFailureCategory.Validation, $"RunPod reported an unrecognized status '{dto.Status}'.", null);
        }
    }

    private async Task<(byte[] Content, string ContentType)> DownloadClipAsync(string videoUrl, CancellationToken cancellationToken)
    {
        using var httpRequest = new HttpRequestMessage(HttpMethod.Get, new Uri(videoUrl, UriKind.Absolute));
        using var response = await _httpClient.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await BuildHttpExceptionAsync(response, _settings.ApiKey, cancellationToken).ConfigureAwait(false);
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (bytes.Length == 0)
        {
            throw new RunPodHttpException(ProviderFailureCategory.Validation, "RunPod's clip download returned an empty payload.", null);
        }

        var contentType = response.Content.Headers.ContentType?.MediaType;
        return (bytes, string.IsNullOrWhiteSpace(contentType) ? "video/mp4" : contentType);
    }

    private void AddAuthorization(HttpRequestMessage request) =>
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ApiKey);

    private static async Task<TDto> ReadJsonAsync<TDto>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var dto = await response.Content.ReadFromJsonAsync<TDto>(JsonOptions, cancellationToken).ConfigureAwait(false);
            return dto ?? throw new RunPodHttpException(
                ProviderFailureCategory.Validation, "RunPod returned an empty JSON payload.", null);
        }
        catch (JsonException exception)
        {
            throw new RunPodHttpException(
                ProviderFailureCategory.Validation, $"RunPod returned malformed JSON: {exception.Message}", null);
        }
    }

    private static async Task<RunPodHttpException> BuildHttpExceptionAsync(
        HttpResponseMessage response, string? apiKey, CancellationToken cancellationToken)
    {
        var statusCode = (int)response.StatusCode;

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return new RunPodHttpException(
                ProviderFailureCategory.RateLimited,
                $"RunPod rejected the call with HTTP {statusCode} (rate limited).",
                response.Headers.RetryAfter is { } retryAfter ? ResolveRetryAfter(retryAfter) : null);
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new RunPodHttpException(
                ProviderFailureCategory.Permanent,
                $"RunPod rejected the call with HTTP {statusCode} (authorization failed).",
                null);
        }

        if (statusCode >= 500)
        {
            return new RunPodHttpException(
                ProviderFailureCategory.Transient,
                $"RunPod returned a transient HTTP {statusCode} error.",
                null);
        }

        // A size-bounded excerpt only; the configured API key is redacted from it on top of the
        // generic SecretRedactor patterns ProviderFailure.Create itself applies (TASK-OBS-06).
        var body = await SafeReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
        var excerpt = body.Length > 256 ? body[..256] : body;
        var redactedExcerpt = SecretRedactor.RedactKnownSecrets(excerpt, apiKey);
        return new RunPodHttpException(
            ProviderFailureCategory.Validation,
            $"RunPod rejected the call with HTTP {statusCode}: {redactedExcerpt}",
            null);
    }

    private static async Task<string> SafeReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static TimeSpan? ResolveRetryAfter(RetryConditionHeaderValue retryAfter) =>
        retryAfter.Delta ?? (retryAfter.Date is { } date ? date - DateTimeOffset.UtcNow : null);

    private sealed record RunPodSubmitInputDto(
        [property: JsonPropertyName("prompt")] string Prompt,
        [property: JsonPropertyName("durationSeconds")] int DurationSeconds,
        [property: JsonPropertyName("seed")] int Seed);

    private sealed record RunPodSubmitRequestDto(
        [property: JsonPropertyName("input")] RunPodSubmitInputDto Input);

    private sealed record RunPodSubmitResponseDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("status")] string? Status);

    private sealed record RunPodStatusOutputDto(
        [property: JsonPropertyName("videoUrl")] string? VideoUrl);

    private sealed record RunPodStatusResponseDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("output")] RunPodStatusOutputDto? Output,
        [property: JsonPropertyName("error")] string? Error);
}

/// <summary>An HTTP-level failure calling RunPod, categorized for <see cref="ProviderFailure"/>.</summary>
internal sealed class RunPodHttpException(ProviderFailureCategory category, string message, TimeSpan? retryAfter)
    : Exception(message)
{
    public ProviderFailureCategory Category { get; } = category;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

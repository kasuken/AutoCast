using AutoCast.Application.Abstractions;
using AutoCast.Application.Channels;
using AutoCast.Application.Planning;
using AutoCast.Application.Providers;
using AutoCast.Application.Workflow.Diagnostics;
using AutoCast.Infrastructure.Configuration;
using AutoCast.Infrastructure.HealthChecks;
using AutoCast.Infrastructure.Persistence;
using AutoCast.Infrastructure.Providers;
using AutoCast.Providers.Assembly;
using AutoCast.Providers.Common;
using AutoCast.Providers.Image;
using AutoCast.Providers.Llm;
using AutoCast.Providers.Video;
using AutoCast.Providers.Voice;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AutoCast.Infrastructure.DependencyInjection;

/// <summary>
/// Registers infrastructure services used by application composition roots.
/// </summary>
public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>
    /// Adds the PostgreSQL persistence and readiness-check services.
    /// </summary>
    /// <param name="services">The service collection to extend.</param>
    /// <param name="configuration">Application configuration containing the database connection string.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddAutoCastInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton<IValidateOptions<DatabaseOptions>>(new DatabaseOptionsValidator());
        services.AddOptions<DatabaseOptions>()
            .Configure(options =>
                options.ConnectionString = configuration.GetConnectionString(DatabaseOptions.ConnectionStringName))
            .ValidateOnStart();

        services.AddDbContext<AutoCastDbContext>((serviceProvider, options) =>
        {
            var databaseOptions = serviceProvider.GetRequiredService<IOptions<DatabaseOptions>>().Value;
            options.UseNpgsql(
                databaseOptions.ConnectionString,
                postgres => postgres.MigrationsAssembly(typeof(AutoCastDbContext).Assembly.GetName().Name));
        });

        // Bounded by DatabaseHealthCheck.Timeout (TASK-OBS-04) rather than the built-in
        // AddDbContextCheck, so a hung database can never hang /health/ready, and its result never
        // surfaces the connection string or a raw exception message.
        services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>("postgres", tags: ["ready"]);

        services.AddScoped<IChannelRepository, EfChannelRepository>();
        services.AddScoped<IWorkflowExecutionRepository, EfWorkflowExecutionRepository>();
        services.AddScoped<IChannelService, ChannelService>();
        services.AddScoped<IChannelReadinessService, ChannelReadinessService>();
        services.AddScoped<IYouTubeConnectionStatusProvider, NotYetConnectedYouTubeConnectionStatusProvider>();
        services.AddScoped<IContentCalendarService, ContentCalendarService>();
        services.AddScoped<ITopicGenerationService, TopicGenerationService>();
        services.AddScoped<IContentIdeaService, ContentIdeaService>();
        services.AddScoped<IProductionSchedulingService, ProductionSchedulingService>();
        services.AddOptions<AzureOpenAiOptions>()
            .Configure(options => configuration.GetSection(AzureOpenAiOptions.SectionName).Bind(options))
            .ValidateOnStart();

        // AzureOpenAiLlmProvider (TASK-CONTENT-01) replaces UnconfiguredLlmProvider as the
        // registered ILLMProvider: it resolves its own settings from AzureOpenAiOptions and fails
        // closed with a Configuration outcome per call when they are missing (DISC-01), so no
        // environment (including one with no Azure OpenAI resource configured, such as local
        // development or CI) needs a different registration - UnconfiguredLlmProvider itself is
        // kept only as a direct test double, not wired here anymore.
        services.TryAddSingleton(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<AzureOpenAiOptions>>().Value;
            return new AzureOpenAiProviderSettings(
                options.Endpoint,
                options.ApiKey,
                options.ChatDeployment,
                string.IsNullOrWhiteSpace(options.ApiVersion) ? AzureOpenAiProviderSettings.DefaultApiVersion : options.ApiVersion,
                options.ImageDeployment);
        });
        services.AddHttpClient<ILLMProvider, AzureOpenAiLlmProvider>(ConfigureAzureOpenAiHttpClient);

        // AzureOpenAiResearchProvider (TASK-CONTENT-02, DISC-01: "the same Azure OpenAI deployment"
        // for research) shares AzureOpenAiProviderSettings with the LLM provider above but gets its
        // own named HttpClient, matching the one-typed-client-per-adapter convention used everywhere
        // else in this method.
        services.AddHttpClient<IResearchProvider, AzureOpenAiResearchProvider>(ConfigureAzureOpenAiHttpClient);

        // AzureOpenAiThumbnailProvider (TASK-META-01, DISC-01) shares the same Azure OpenAI resource
        // settings but calls the DALL-E 3 image-generation deployment rather than chat completions;
        // it fails closed with a Configuration outcome when Endpoint/ApiKey/ImageDeployment are missing.
        services.AddHttpClient<IThumbnailProvider, AzureOpenAiThumbnailProvider>(ConfigureAzureOpenAiHttpClient);

        services.AddOptions<AzureSpeechOptions>()
            .Configure(options => configuration.GetSection(AzureSpeechOptions.SectionName).Bind(options))
            .ValidateOnStart();

        // AzureSpeechVoiceProvider (TASK-MEDIA-01, DISC-01) fails closed per call with a
        // Configuration outcome when Region/ApiKey are missing, so no environment needs a
        // different registration.
        services.TryAddSingleton(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<AzureSpeechOptions>>().Value;
            return new AzureSpeechProviderSettings(options.Region, options.ApiKey);
        });
        services.AddHttpClient<IVoiceProvider, AzureSpeechVoiceProvider>(ConfigureAzureSpeechHttpClient);

        services.AddOptions<RunPodOptions>()
            .Configure(options => configuration.GetSection(RunPodOptions.SectionName).Bind(options))
            .ValidateOnStart();

        // RunPodVideoGenerator (TASK-MEDIA-03, DISC-07) fails closed per call with a Configuration
        // outcome when EndpointId/ApiKey are missing, so no environment needs a different registration.
        services.TryAddSingleton(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<RunPodOptions>>().Value;
            return new RunPodProviderSettings(options.EndpointId, options.ApiKey);
        });
        services.AddHttpClient<IVideoGenerator, RunPodVideoGenerator>(ConfigureRunPodHttpClient);

        services.AddOptions<FfmpegOptions>()
            .Configure(options => configuration.GetSection(FfmpegOptions.SectionName).Bind(options))
            .ValidateOnStart();

        // FfmpegVideoAssemblyProvider (TASK-MEDIA-07, DISC-05) shells out to a locally-available
        // ffmpeg binary from within the Worker's own process; SystemProcessRunner is the real
        // IProcessRunner seam it is invoked through.
        services.TryAddSingleton(serviceProvider =>
        {
            var ffmpegOptions = serviceProvider.GetRequiredService<IOptions<FfmpegOptions>>().Value;
            return new FfmpegProviderSettings(
                ffmpegOptions.ExecutablePath, ffmpegOptions.TempRootPath, TimeSpan.FromSeconds(ffmpegOptions.ProcessTimeoutSeconds));
        });
        services.TryAddSingleton<IProcessRunner, SystemProcessRunner>();
        services.TryAddSingleton<IVideoAssemblyProvider, FfmpegVideoAssemblyProvider>();

        // FfprobeVideoValidationProvider (TASK-MEDIA-09) reuses the same ffmpeg-toolchain temp root
        // and IProcessRunner seam as assembly, with its own ffprobe executable path/timeout.
        services.TryAddSingleton(serviceProvider =>
        {
            var ffmpegOptions = serviceProvider.GetRequiredService<IOptions<FfmpegOptions>>().Value;
            return new FfprobeProviderSettings(
                "ffprobe", ffmpegOptions.TempRootPath, TimeSpan.FromSeconds(ffmpegOptions.ProcessTimeoutSeconds));
        });
        services.TryAddSingleton<IVideoValidationProvider, FfprobeVideoValidationProvider>();

        services.AddScoped<IProviderConfigurationService, ProviderConfigurationService>();
        services.AddScoped<IProviderReadinessService, ProviderReadinessService>();

        // Forward-looking groundwork (TASK-OBS-02): registered so a future named/typed HttpClient
        // for RunPod/YouTube/Blob Storage (added by later content/media epics) can opt in with
        // .AddHttpMessageHandler<WorkflowCorrelationHttpMessageHandler>() and inherit correlation
        // propagation without any further wiring. No such client exists yet, so nothing consumes it
        // in this codebase beyond its own unit tests.
        services.TryAddTransient<WorkflowCorrelationHttpMessageHandler>();

        services.AddSingleton<IValidateOptions<KeyVaultOptions>>(new KeyVaultOptionsValidator());
        services.AddOptions<KeyVaultOptions>()
            .Configure(options => options.VaultUri = configuration[KeyVaultOptions.VaultUriConfigurationKey])
            .ValidateOnStart();

        services.AddSingleton<ISecretResolver>(serviceProvider =>
        {
            var keyVaultOptions = serviceProvider.GetRequiredService<IOptions<KeyVaultOptions>>().Value;
            return string.IsNullOrWhiteSpace(keyVaultOptions.VaultUri)
                ? new NullSecretResolver()
                : new KeyVaultSecretResolver(Options.Create(keyVaultOptions));
        });

        return services;
    }

    private static void ConfigureAzureOpenAiHttpClient(IServiceProvider serviceProvider, HttpClient httpClient)
    {
        var settings = serviceProvider.GetRequiredService<AzureOpenAiProviderSettings>();
        if (!string.IsNullOrWhiteSpace(settings.Endpoint) && Uri.TryCreate(settings.Endpoint, UriKind.Absolute, out var baseUri))
        {
            httpClient.BaseAddress = baseUri;
        }
    }

    private static void ConfigureAzureSpeechHttpClient(IServiceProvider serviceProvider, HttpClient httpClient)
    {
        var settings = serviceProvider.GetRequiredService<AzureSpeechProviderSettings>();
        if (!string.IsNullOrWhiteSpace(settings.Region) &&
            Uri.TryCreate($"https://{settings.Region}.tts.speech.microsoft.com/", UriKind.Absolute, out var baseUri))
        {
            httpClient.BaseAddress = baseUri;
        }
    }

    private static void ConfigureRunPodHttpClient(IServiceProvider serviceProvider, HttpClient httpClient)
    {
        var settings = serviceProvider.GetRequiredService<RunPodProviderSettings>();
        if (!string.IsNullOrWhiteSpace(settings.EndpointId) &&
            Uri.TryCreate($"https://api.runpod.ai/v2/{settings.EndpointId}/", UriKind.Absolute, out var baseUri))
        {
            httpClient.BaseAddress = baseUri;
        }
    }
}

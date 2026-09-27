using AutoCast.Application.Media;
using AutoCast.Application.Workflow;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AutoCast.Infrastructure.DependencyInjection;

/// <summary>
/// Registers the EPIC-MEDIA pipeline stage jobs as <see cref="IWorkflowStepHandler"/>
/// implementations, routed to by the <see cref="WorkflowStepHandlerDispatchEffect"/> registered in
/// <see cref="ServiceBusServiceCollectionExtensions.AddAutoCastWorkflowDispatch"/>. Call this
/// alongside <c>AddAutoCastWorkflowDispatch</c>; order between the two does not matter.
/// </summary>
public static class MediaServiceCollectionExtensions
{
    /// <summary>Adds the media-pipeline thresholds/guardrails and workflow-step job handlers.</summary>
    /// <param name="services">The service collection to extend.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddAutoCastMediaJobs(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(new MediaOptions());
        services.AddScoped<IWorkflowStepHandler, GenerateAudioJob>();
        services.AddScoped<IWorkflowStepHandler, GenerateSceneBriefsJob>();
        services.AddScoped<IWorkflowStepHandler, SubmitSceneRendersJob>();
        services.AddScoped<IWorkflowStepHandler, PollVideoStatusJob>();
        services.AddScoped<IWorkflowStepHandler, AssembleVideoJob>();
        services.AddScoped<IWorkflowStepHandler, ValidateVideoJob>();
        services.AddScoped<IProductionRenderStatusService, ProductionRenderStatusService>();

        return services;
    }
}

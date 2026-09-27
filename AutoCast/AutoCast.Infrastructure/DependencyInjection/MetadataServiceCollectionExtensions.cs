using AutoCast.Application.Metadata;
using AutoCast.Application.Workflow;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AutoCast.Infrastructure.DependencyInjection;

/// <summary>
/// Registers the EPIC-META pipeline stage jobs as <see cref="IWorkflowStepHandler"/>
/// implementations, routed to by the <see cref="WorkflowStepHandlerDispatchEffect"/> registered in
/// <see cref="ServiceBusServiceCollectionExtensions.AddAutoCastWorkflowDispatch"/>, plus the
/// authorized read/command services the Production detail page uses. Call this alongside
/// <c>AddAutoCastWorkflowDispatch</c>; order between the two does not matter.
/// </summary>
public static class MetadataServiceCollectionExtensions
{
    /// <summary>Adds the publication-metadata thresholds/guardrails, workflow-step job handlers, and application services.</summary>
    /// <param name="services">The service collection to extend.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddAutoCastMetadataJobs(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(new MetadataOptions());
        services.AddScoped<IWorkflowStepHandler, GenerateThumbnailsJob>();
        services.AddScoped<IWorkflowStepHandler, GenerateMetadataJob>();
        services.AddScoped<IWorkflowStepHandler, GenerateChaptersJob>();
        services.AddScoped<IWorkflowStepHandler, GenerateCaptionsJob>();
        services.AddScoped<IThumbnailSelectionService, ThumbnailSelectionService>();
        services.AddScoped<ITitleHistoryService, TitleHistoryService>();
        services.AddScoped<IMetadataReviewService, MetadataReviewService>();

        return services;
    }
}

using AutoCast.Application.Content;
using AutoCast.Application.Workflow;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AutoCast.Infrastructure.DependencyInjection;

/// <summary>
/// Registers the EPIC-CONTENT pipeline stage jobs as <see cref="IWorkflowStepHandler"/>
/// implementations, routed to by the <see cref="WorkflowStepHandlerDispatchEffect"/> registered in
/// <see cref="ServiceBusServiceCollectionExtensions.AddAutoCastWorkflowDispatch"/>. Call this
/// alongside <c>AddAutoCastWorkflowDispatch</c>; order between the two does not matter.
/// </summary>
public static class ContentServiceCollectionExtensions
{
    /// <summary>Adds the content-generation quality thresholds and workflow-step job handlers.</summary>
    /// <param name="services">The service collection to extend.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddAutoCastContentJobs(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(new ContentQualityOptions());
        services.AddScoped<IWorkflowStepHandler, ResearchTopicJob>();
        services.AddScoped<IWorkflowStepHandler, GenerateScriptJob>();
        services.AddScoped<IWorkflowStepHandler, ReviewScriptJob>();

        return services;
    }
}

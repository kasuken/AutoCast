using Hangfire.Dashboard;

namespace AutoCast.Web.Hangfire;

/// <summary>
/// Restricts access to the Hangfire dashboard (mapped at <c>/hangfire</c>) to authenticated
/// AutoCast users.
/// </summary>
/// <remarks>
/// The Hangfire dashboard is served by its own middleware pipeline and is not covered by
/// ASP.NET Core's endpoint authorization policies, so it requires this dedicated
/// <see cref="IDashboardAuthorizationFilter"/>. For the current MVP single-operator scope, any
/// authenticated Identity user is authorized; when multi-operator or role-based access is
/// introduced, tighten <see cref="Authorize"/> to also require a specific role (e.g. "Operator"
/// or "Admin") rather than introducing a new authorization mechanism.
/// </remarks>
public sealed class HangfireAuthorizationFilter : IDashboardAuthorizationFilter
{
    /// <inheritdoc />
    public bool Authorize(DashboardContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var httpContext = context.GetHttpContext();
        return httpContext.User.Identity?.IsAuthenticated == true;
    }
}

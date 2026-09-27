using AutoCast.Infrastructure.DependencyInjection;
using AutoCast.Infrastructure.Identity;
using AutoCast.Infrastructure.Persistence;
using AutoCast.Web.Components;
using AutoCast.Web.Endpoints;
using AutoCast.Web.Hangfire;
using AutoCast.Web.HealthChecks;
using AutoCast.Web.Services;
using Hangfire;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Identity;
using MudBlazor.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddMudServices();
builder.Services.AddScoped<IProductionService, ProductionService>();
builder.Services.AddAutoCastObservability(builder.Configuration, "AutoCast.Web");
builder.Services.AddAutoCastInfrastructure(builder.Configuration);
builder.Services.AddAutoCastAssetStorage(builder.Configuration);
builder.Services.AddAutoCastHangfire();
builder.Services.AddAutoCastProductionHealthMonitoring(builder.Configuration);
builder.Services.AddAutoCastWorkflowDispatch(builder.Configuration);
builder.Services.AddAutoCastContentJobs();
builder.Services.AddAutoCastMediaJobs();
builder.Services.AddAutoCastMetadataJobs();
builder.Services.AddAutoCastHealthChecks();
builder.Services.AddDefaultIdentity<ApplicationUser>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.SignIn.RequireConfirmedAccount = false;
        options.Password.RequiredLength = 12;
        options.Password.RequiredUniqueChars = 4;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<AutoCastDbContext>();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "__Host-AutoCast.Auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.LoginPath = "/Identity/Account/Login";
    options.AccessDeniedPath = "/Identity/Account/AccessDenied";
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
});
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddRazorPages();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.UseAntiforgery();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = healthCheck => healthCheck.Tags.Contains(HealthChecksServiceCollectionExtensions.LiveTag),
    ResponseWriter = JsonHealthCheckResponseWriter.WriteAsync
}).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = healthCheck => healthCheck.Tags.Contains(HealthChecksServiceCollectionExtensions.ReadyTag),
    ResponseWriter = JsonHealthCheckResponseWriter.WriteAsync
}).AllowAnonymous();
app.MapHangfireDashboard("/hangfire", new DashboardOptions
{
    Authorization = [new HangfireAuthorizationFilter()]
});
app.MapStaticAssets().AllowAnonymous();
app.MapRazorPages();
app.MapAssetDownloadEndpoints();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .RequireAuthorization();

app.Run();

public partial class Program
{
}
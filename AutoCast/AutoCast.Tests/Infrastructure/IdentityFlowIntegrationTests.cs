using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using AutoCast.Infrastructure.Persistence;
using AutoCast.Tests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AutoCast.Tests.Infrastructure;

[Collection(PostgreSqlCollection.Name)]
public sealed class IdentityFlowIntegrationTests(PostgreSqlFixture postgres)
{
    private const string ValidPassword = "AutoCast!Test927";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task User_can_register_sign_in_and_sign_out_while_private_routes_require_authentication()
    {
        await using var database = await postgres.CreateIsolatedDatabaseAsync();
        using var factory = await CreateFactoryAsync(database.ConnectionString);
        using var client = CreateClient(factory);

        var anonymousResponse = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, anonymousResponse.StatusCode);
        Assert.Equal("/Identity/Account/Login", anonymousResponse.Headers.Location?.AbsolutePath);

        var email = new TestIdentityUserBuilder().Build().Email!;
        var registerPage = await client.GetAsync("/Identity/Account/Register");
        Assert.Equal(HttpStatusCode.OK, registerPage.StatusCode);
        var registerToken = GetAntiforgeryToken(await registerPage.Content.ReadAsStringAsync());
        var registration = await client.PostAsync(
            "/Identity/Account/Register",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = registerToken,
                ["Input.Email"] = email,
                ["Input.Password"] = ValidPassword,
                ["Input.ConfirmPassword"] = ValidPassword
            }));

        Assert.Equal(HttpStatusCode.Redirect, registration.StatusCode);
        Assert.Equal("/", registration.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);

        var logoutPage = await client.GetAsync("/Identity/Account/Logout?returnUrl=%2F");
        Assert.Equal(HttpStatusCode.OK, logoutPage.StatusCode);
        var logoutToken = GetAntiforgeryToken(await logoutPage.Content.ReadAsStringAsync());
        var logout = await client.PostAsync(
            "/Identity/Account/Logout?returnUrl=%2F",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = logoutToken,
                ["returnUrl"] = "/"
            }));

        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/")).StatusCode);

        var loginPage = await client.GetAsync("/Identity/Account/Login");
        Assert.Equal(HttpStatusCode.OK, loginPage.StatusCode);
        var loginToken = GetAntiforgeryToken(await loginPage.Content.ReadAsStringAsync());
        var failedLogin = await client.PostAsync(
            "/Identity/Account/Login",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = loginToken,
                ["Input.Email"] = email,
                ["Input.Password"] = "Wrong-password-927!",
                ["Input.RememberMe"] = "false"
            }));

        Assert.Equal(HttpStatusCode.OK, failedLogin.StatusCode);

        loginPage = await client.GetAsync("/Identity/Account/Login");
        loginToken = GetAntiforgeryToken(await loginPage.Content.ReadAsStringAsync());
        var successfulLogin = await client.PostAsync(
            "/Identity/Account/Login",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = loginToken,
                ["Input.Email"] = email,
                ["Input.Password"] = ValidPassword,
                ["Input.RememberMe"] = "false"
            }));

        Assert.Equal(HttpStatusCode.Redirect, successfulLogin.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Registration_rejects_a_password_that_does_not_meet_identity_policy()
    {
        await using var database = await postgres.CreateIsolatedDatabaseAsync();
        using var factory = await CreateFactoryAsync(database.ConnectionString);
        using var client = CreateClient(factory);

        var registerPage = await client.GetAsync("/Identity/Account/Register");
        var token = GetAntiforgeryToken(await registerPage.Content.ReadAsStringAsync());
        var response = await client.PostAsync(
            "/Identity/Account/Register",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["Input.Email"] = new TestIdentityUserBuilder().Build().Email!,
                ["Input.Password"] = "weak",
                ["Input.ConfirmPassword"] = "weak"
            }));
        var content = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Password", content, StringComparison.OrdinalIgnoreCase);
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });

    private static async Task<AutoCastWebApplicationFactory> CreateFactoryAsync(string connectionString)
    {
        var factory = new AutoCastWebApplicationFactory(connectionString);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
        await context.Database.MigrateAsync();
        return factory;
    }

    private static string GetAntiforgeryToken(string html)
    {
        var match = Regex.Match(
            html,
            @"<input\b(?=[^>]*\bname=""__RequestVerificationToken"")(?=[^>]*\bvalue=""([^""]+)"")[^>]*>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        Assert.True(match.Success, "The Identity form should contain an antiforgery token.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }
}

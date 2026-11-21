using System.Net;
using System.Text.Json;
using ChattyDuck.Core.SSO.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ChattyDuck.Core.SSO.Tests;

/// <summary>Self-registration and login, as decided in ADR 0006.</summary>
[Collection(SsoCollection.Name)]
public sealed class RegistrationTests(SsoFactory sso)
{
    // Meets ASP.NET Identity's default rules: length, upper and lower case, digit, non-alphanumeric.
    private const string Password = "Duck#Test2026";

    [Fact]
    public async Task DiscoveryAdvertisesPromptCreate()
    {
        using var browser = sso.CreateBrowser();
        using var response = await browser.GetAsync("/.well-known/openid-configuration");
        var discovery = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var prompts = discovery.GetProperty("prompt_values_supported").EnumerateArray().Select(value => value.GetString());
        Assert.Contains("create", prompts, StringComparer.Ordinal);
    }

    [Fact]
    public async Task PromptCreateOpensTheRegistrationPage()
    {
        using var browser = sso.CreateBrowser();

        var start = await browser.StartAuthorizationAsync(prompt: "create");

        Assert.StartsWith("/account/register?", start.Location, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RegistrationContinuesTheAuthorizationRequestWithoutASecondLogin()
    {
        using var browser = sso.CreateBrowser();
        var email = NewEmail();
        var start = await browser.StartAuthorizationAsync(prompt: "create");

        using var registered = await browser.RegisterAsync(start.Location, email, Password);

        Assert.Equal(HttpStatusCode.Found, registered.StatusCode);
        var next = TestBrowser.Location(registered);
        Assert.StartsWith("/connect/authorize/callback?", next, StringComparison.Ordinal);

        // The client gets a code straight away; the login page is never shown.
        var tokens = await browser.CompleteAuthorizationAsync(next, start.Verifier);
        var accessToken = TestBrowser.Claims(tokens.AccessToken);
        var userInfo = await browser.GetUserInfoAsync(tokens.AccessToken);

        Assert.Equal("Jan Kowalski", userInfo.GetProperty("name").GetString());
        Assert.Equal("Jan", userInfo.GetProperty("given_name").GetString());
        Assert.Equal("Kowalski", userInfo.GetProperty("family_name").GetString());
        Assert.Equal(email, userInfo.GetProperty("preferred_username").GetString());
        Assert.Equal(email, userInfo.GetProperty("email").GetString());
        Assert.False(userInfo.GetProperty("email_verified").GetBoolean());

        // Signed in like a password login, with the configured public issuer.
        Assert.Equal(["pwd"], accessToken.GetProperty("amr").EnumerateArray().Select(value => value.GetString()), StringComparer.Ordinal);
        Assert.Equal(ConfiguredIssuer(), accessToken.GetProperty("iss").GetString());

        // The access token carries the display name for Messenger, but no email and no role.
        Assert.Equal("Jan Kowalski", accessToken.GetProperty("name").GetString());
        Assert.False(accessToken.TryGetProperty("email", out _));
        Assert.False(accessToken.TryGetProperty("preferred_username", out _));
        Assert.False(accessToken.TryGetProperty("role", out _));
    }

    [Fact]
    public async Task LoginPageLinksToRegistrationAndKeepsTheReturnUrl()
    {
        using var browser = sso.CreateBrowser();
        var start = await browser.StartAuthorizationAsync();
        Assert.StartsWith("/account/login?", start.Location, StringComparison.Ordinal);

        var loginPage = await browser.GetFormAsync(start.Location);
        var registerUrl = $"/account/register?returnUrl={Uri.EscapeDataString(loginPage.ReturnUrl!)}";
        Assert.Contains(WebUtility.HtmlEncode(registerUrl), loginPage.Html, StringComparison.Ordinal);

        using var registered = await browser.RegisterAsync(registerUrl, NewEmail(), Password);
        var tokens = await browser.CompleteAuthorizationAsync(TestBrowser.Location(registered), start.Verifier);

        Assert.False(string.IsNullOrEmpty(tokens.AccessToken));
    }

    [Fact]
    public async Task TheSameNameMayBeUsedTwiceButTheSameEmailMayNot()
    {
        var email = NewEmail();
        using (var first = sso.CreateBrowser())
        {
            using var response = await first.RegisterAsync("/account/register", email, Password);
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        }

        // Another "Jan Kowalski" with another email: accepted, display names are not unique.
        using (var sameName = sso.CreateBrowser())
        {
            using var response = await sameName.RegisterAsync("/account/register", NewEmail(), Password);
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        }

        // The same email, in other casing: rejected with one readable message, and the passwords are not echoed back.
        using var sameEmail = sso.CreateBrowser();
        using var rejected = await sameEmail.RegisterAsync("/account/register", email.ToUpperInvariant(), Password, firstName: "Anna");
        var html = await rejected.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        Assert.Single(AllIndexesOf(html, "An account with this email already exists."));
        Assert.DoesNotContain("User name", html, StringComparison.Ordinal);
        Assert.DoesNotContain(Password, html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("short", "short", "Passwords must")]
    [InlineData(Password, Password + "!", "The passwords do not match.")]
    public async Task InvalidPasswordsAreRejected(string password, string confirmation, string expectedMessage)
    {
        using var browser = sso.CreateBrowser();
        var email = NewEmail();

        using var response = await browser.RegisterAsync("/account/register", email, password, confirmPassword: confirmation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(expectedMessage, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Null(await FindUserAsync(email));
    }

    [Fact]
    public async Task AReturnUrlToAnotherSiteIsDropped()
    {
        using var browser = sso.CreateBrowser();
        var registerUrl = "/account/register?returnUrl=" + Uri.EscapeDataString("https://evil.example/steal");

        var form = await browser.GetFormAsync(registerUrl);
        Assert.True(string.IsNullOrEmpty(form.ReturnUrl));

        // Without a client, the new user is signed in to the SSO only and lands on its home page.
        using var response = await browser.RegisterAsync(registerUrl, NewEmail(), Password);
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal("/", TestBrowser.Location(response));
    }

    [Fact]
    public async Task APostedRoleIsIgnored()
    {
        using var browser = sso.CreateBrowser();
        var email = NewEmail();

        using var response = await browser.RegisterAsync("/account/register", email, Password, extraFields: new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Input.Role"] = "Administrator",
            ["Input.Roles"] = "Administrator",
            ["Role"] = "Administrator",
        });

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        await using var scope = sso.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        Assert.NotNull(user);
        Assert.Empty(await users.GetRolesAsync(user));
    }

    [Fact]
    public async Task ARegisteredUserLogsInWithTheirEmail()
    {
        var email = NewEmail();
        using (var registration = sso.CreateBrowser())
        {
            using var response = await registration.RegisterAsync("/account/register", email, Password);
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        }

        using var browser = sso.CreateBrowser();
        var start = await browser.StartAuthorizationAsync();
        using var login = await browser.LoginAsync(start.Location, email, Password);
        var tokens = await browser.CompleteAuthorizationAsync(TestBrowser.Location(login), start.Verifier);

        Assert.Equal(email, (await browser.GetUserInfoAsync(tokens.AccessToken)).GetProperty("preferred_username").GetString());
    }

    [Fact]
    public async Task ASignedInUserIsSentOnInsteadOfSeeingTheForm()
    {
        using var browser = sso.CreateBrowser();
        using (var registered = await browser.RegisterAsync("/account/register", NewEmail(), Password))
        {
            Assert.Equal(HttpStatusCode.Found, registered.StatusCode);
        }

        using var response = await browser.GetAsync("/account/register?returnUrl=%2Fgrants");

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal("/grants", TestBrowser.Location(response));
    }

    [Fact]
    public async Task TheSeededAdministratorLogsInWithEmailAndIsTheOnlyAdministrator()
    {
        var configuration = sso.Services.GetRequiredService<IConfiguration>();
        var email = configuration["IdentityServer:Administrators:0:Email"]!;
        var password = configuration["IdentityServer:Administrators:0:Password"]!;

        using var browser = sso.CreateBrowser();
        var start = await browser.StartAuthorizationAsync();
        using var login = await browser.LoginAsync(start.Location, email, password);
        Assert.StartsWith("/connect/authorize/callback?", TestBrowser.Location(login), StringComparison.Ordinal);

        await using var scope = sso.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var administrators = await users.GetUsersInRoleAsync("Administrator");
        var administrator = Assert.Single(administrators);
        Assert.Equal(email, administrator.Email);
        Assert.Equal(email, administrator.UserName);
    }

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.test";

    private string ConfiguredIssuer() => sso.Services.GetRequiredService<IConfiguration>()["Sso:IssuerUri"]!;

    private async Task<ApplicationUser?> FindUserAsync(string email)
    {
        await using var scope = sso.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email);
    }

    private static List<int> AllIndexesOf(string text, string value)
    {
        var indexes = new List<int>();
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + 1, StringComparison.Ordinal))
        {
            indexes.Add(index);
        }

        return indexes;
    }
}

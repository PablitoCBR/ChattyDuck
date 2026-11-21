using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ChattyDuck.Core.SSO.Tests;

/// <summary>
/// Plays the part of a browser plus an OIDC client (the BFF): starts authorization requests with PKCE, fills in the
/// SSO's forms, and redeems codes. It talks to the in-memory SSO only, over HTTP, exactly as a real client would.
/// </summary>
public sealed partial class TestBrowser : IDisposable
{
    private const string ClientId = "chatty-web-client";

    private readonly HttpClient _http;
    private readonly string _clientSecret;
    private readonly string _redirectUri;

    public TestBrowser(HttpClient http, IServiceProvider services)
    {
        _http = http;

        // The client as seeded from the SSO's appsettings.Development.json, so the tests use no secrets of their own.
        var configuration = services.GetRequiredService<IConfiguration>();
        var client = configuration.GetSection("IdentityServer:Clients").GetChildren()
            .Single(section => string.Equals(section["ClientId"], ClientId, StringComparison.Ordinal));
        _clientSecret = client["ClientSecrets:0:Value"]!;
        _redirectUri = client["RedirectUris:0"]!;
    }

    public void Dispose() => _http.Dispose();

    /// <summary>Cancelled when xunit cancels the running test, so a hanging request does not block the whole run.</summary>
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public Task<HttpResponseMessage> GetAsync(string pathAndQuery) => _http.GetAsync(new Uri(pathAndQuery, UriKind.Relative), Cancellation);

    /// <summary>
    /// Sends <c>/connect/authorize</c> like the BFF's <c>/bff/login</c> (or <c>/bff/register</c> with
    /// <c>prompt=create</c>) and returns where the SSO sends the browser, plus the PKCE verifier for the code exchange.
    /// </summary>
    public async Task<AuthorizationStart> StartAuthorizationAsync(string? prompt = null, string scope = "openid profile email chatty:read")
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var parameters = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["client_id"] = ClientId,
            ["response_type"] = "code",
            ["scope"] = scope,
            ["redirect_uri"] = _redirectUri,
            ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["code_challenge_method"] = "S256",
            ["state"] = "state",
            ["nonce"] = "nonce",
        };
        if (prompt is not null)
        {
            parameters["prompt"] = prompt;
        }

        using var response = await GetAsync(QueryHelpers.AddQueryString("/connect/authorize", parameters));
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        return new AuthorizationStart(Location(response), verifier);
    }

    /// <summary>Loads a page with a form and reads its anti-forgery token and hidden return URL.</summary>
    public async Task<HtmlForm> GetFormAsync(string pathAndQuery)
    {
        using var response = await GetAsync(pathAndQuery);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync(Cancellation);

        var token = AntiforgeryTokenPattern().Match(html);
        Assert.True(token.Success, $"No anti-forgery token on {pathAndQuery}.");
        var returnUrl = ReturnUrlPattern().Match(html);

        return new HtmlForm(html, WebUtility.HtmlDecode(token.Groups["value"].Value),
            returnUrl.Success ? WebUtility.HtmlDecode(returnUrl.Groups["value"].Value) : null);
    }

    /// <summary>Opens the registration page at <paramref name="registerUrl"/> and submits it.</summary>
    public async Task<HttpResponseMessage> RegisterAsync(
        string registerUrl,
        string email,
        string password,
        string firstName = "Jan",
        string lastName = "Kowalski",
        string? confirmPassword = null,
        IReadOnlyDictionary<string, string>? extraFields = null)
    {
        var form = await GetFormAsync(registerUrl);
        var fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Input.Email"] = email,
            ["Input.FirstName"] = firstName,
            ["Input.LastName"] = lastName,
            ["Input.Password"] = password,
            ["Input.ConfirmPassword"] = confirmPassword ?? password,
            ["Input.ReturnUrl"] = form.ReturnUrl ?? string.Empty,
            ["Input.Button"] = "register",
            ["__RequestVerificationToken"] = form.AntiforgeryToken,
        };
        foreach (var (name, value) in extraFields ?? new Dictionary<string, string>(StringComparer.Ordinal))
        {
            fields[name] = value;
        }

        return await PostFormAsync("/account/register", fields);
    }

    /// <summary>Opens the login page at <paramref name="loginUrl"/> and submits it.</summary>
    public async Task<HttpResponseMessage> LoginAsync(string loginUrl, string email, string password)
    {
        var form = await GetFormAsync(loginUrl);
        return await PostFormAsync("/account/login", new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Input.Username"] = email,
            ["Input.Password"] = password,
            ["Input.ReturnUrl"] = form.ReturnUrl ?? string.Empty,
            ["Input.Button"] = "login",
            ["__RequestVerificationToken"] = form.AntiforgeryToken,
        });
    }

    /// <summary>
    /// Follows the redirect back into the authorization request, takes the code IdentityServer sends to the client's
    /// redirect URI, and redeems it at the token endpoint with the PKCE verifier and the client secret, as the BFF does.
    /// </summary>
    public async Task<TokenSet> CompleteAuthorizationAsync(string authorizeCallbackUrl, string verifier)
    {
        using var callback = await GetAsync(authorizeCallbackUrl);
        Assert.Equal(HttpStatusCode.Found, callback.StatusCode);
        var redirect = callback.Headers.Location!;
        Assert.StartsWith(_redirectUri, redirect.ToString(), StringComparison.Ordinal);
        var code = QueryHelpers.ParseQuery(redirect.Query)["code"].ToString();
        Assert.False(string.IsNullOrEmpty(code), "IdentityServer did not issue an authorization code.");

        using var tokenRequest = new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = _redirectUri,
            ["code_verifier"] = verifier,
            ["client_id"] = ClientId,
            ["client_secret"] = _clientSecret,
        });
        using var response = await _http.PostAsync(new Uri("/connect/token", UriKind.Relative), tokenRequest, Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tokens = await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
        return new TokenSet(tokens.GetProperty("id_token").GetString()!, tokens.GetProperty("access_token").GetString()!);
    }

    public async Task<JsonElement> GetUserInfoAsync(string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/connect/userinfo", UriKind.Relative));
        request.Headers.Authorization = new("Bearer", accessToken);
        using var response = await _http.SendAsync(request, Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
    }

    /// <summary>The path and query of a redirect, whether the server sent it absolute or relative.</summary>
    public static string Location(HttpResponseMessage response)
    {
        var location = response.Headers.Location ?? throw new InvalidOperationException($"No Location header ({response.StatusCode}).");
        return location.IsAbsoluteUri ? location.PathAndQuery : location.OriginalString;
    }

    /// <summary>The payload of a JWT. The tests only read claims; signatures are the job of IdentityServer's own tests.</summary>
    public static JsonElement Claims(string jwt)
    {
        var payload = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        return JsonSerializer.Deserialize<JsonElement>(Convert.FromBase64String(payload));
    }

    private async Task<HttpResponseMessage> PostFormAsync(string path, Dictionary<string, string> fields)
    {
        using var content = new FormUrlEncodedContent(fields);
        return await _http.PostAsync(new Uri(path, UriKind.Relative), content, Cancellation);
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [GeneratedRegex(@"name=""__RequestVerificationToken"" type=""hidden"" value=""(?<value>[^""]+)""", RegexOptions.ExplicitCapture, 1000)]
    private static partial Regex AntiforgeryTokenPattern();

    [GeneratedRegex(@"name=""Input.ReturnUrl"" value=""(?<value>[^""]*)""", RegexOptions.ExplicitCapture, 1000)]
    private static partial Regex ReturnUrlPattern();
}

public sealed record AuthorizationStart(string Location, string Verifier);

public sealed record HtmlForm(string Html, string AntiforgeryToken, string? ReturnUrl);

public sealed record TokenSet(string IdToken, string AccessToken);

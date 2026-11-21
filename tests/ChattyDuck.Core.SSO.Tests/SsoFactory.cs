using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace ChattyDuck.Core.SSO.Tests;

/// <summary>
/// Hosts the real SSO in memory (WebApplicationFactory) against a throw-away PostgreSQL container (Testcontainers).
/// </summary>
/// <remarks>
/// <para>
/// PostgreSQL rather than an in-memory provider, because the SSO is wired to Npgsql and runs its EF Core migrations
/// on startup; the tests then exercise the same migrations, Identity schema and unique indexes as production.
/// </para>
/// <para>
/// The SSO starts in the Development environment, so it seeds the configuration from its own
/// <c>appsettings.Development.json</c>: the <c>chatty-web-client</c> client, the scopes and the administrator. Only the
/// connection string is replaced. One instance is shared by all tests (<see cref="SsoCollection"/>): starting the
/// SSO is slow, and its Serilog bootstrap logger can be frozen only once per process.
/// </para>
/// </remarks>
public sealed class SsoFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // Same image as the Aspire AppHost (deploy/aspire/ChattyDuck.AppHost).
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18.7")
        .WithDatabase("ChattyDuck_Identity")
        .Build();

    public async ValueTask InitializeAsync() => await _postgres.StartAsync();

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        // UseSetting, not ConfigureAppConfiguration: the SSO reads the connection string while it registers services,
        // before the application configuration callbacks would run.
        builder.UseSetting("ConnectionStrings:Identity", _postgres.GetConnectionString());
    }

    /// <summary>A new browser: its own cookie jar, no automatic redirects, HTTPS like the real deployment.</summary>
    public TestBrowser CreateBrowser() => new(CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = true,
    }), Services);
}

[CollectionDefinition(Name)]
public sealed class SsoCollection : ICollectionFixture<SsoFactory>
{
    public const string Name = "SSO";
}

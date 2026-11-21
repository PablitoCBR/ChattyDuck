# About

The `ChattyDuck.Core.SSO` project represents the Identity Provider services serving the SSO functionality for the Chatty Duck system.

# Setting-up from scratch
1. Ensure dotnet ef tools are installed `dotnet tool install --global dotnet-ef`.
2. Run ApplicationDbContext migration `dotnet ef migrations add InitialApplicationDbContext -c ApplicationDbContext -o Data/Migrations/ApplicationDbContext`
3. Run migration for persisted grants (operational data) `dotnet ef migrations add InitialPersistedGrantDbMigration -c PersistedGrantDbContext -o Data/Migrations/Operational`.
4. Run migration for configurational data `dotnet ef migrations add InitialIdentityServerConfigurationDbMigration -c ConfigurationDbContext -o Data/Migrations/Configuration`.
5. Run `dotnet ef database update -c <context>` for `ApplicationDbContext`, `PersistedGrantDbContext` and `ConfigurationDbContext`

# Accounts and sign-in

Decided in [ADR 0006](../../../docs/adr/0006-user-registration-and-login-flow.md); the issuer in [ADR 0007](../../../docs/adr/0007-bff-downstream-communication.md).

- **Registration** at `/account/register`: email, first name, last name and password. The new user is signed in at once and sent back into the authorization request, so the client gets a code without a second login. A client can open it directly with `/connect/authorize?prompt=create`; the login page also links to it.
- **Login** at `/account/login` with email and password. The ASP.NET Identity user name *is* the email, so the standard password sign-in is used unchanged.
- **One way to create users:** `Accounts/UserAccountService` is used by the registration page and by the administrator seeding. It cannot assign roles; only the seeding adds `Administrator`, from `IdentityServer:Administrators` in configuration.
- **Claims:** `name` ("First Last", not unique), `given_name`, `family_name`, `preferred_username` (the email), `email` and `email_verified` (always `false`, there is no email confirmation yet). Access tokens carry `name`, never the email. Services must identify users by `sub`.
- **Lowercase URLs:** every page, interaction URL and cookie redirect is lowercase (`/account/login`), because Envoy matches route prefixes case-sensitively.

# Configuration

The keys this service reads (to be collected in `docs/configuration.md`, ADR 0004):

| Key | Purpose | Development value |
|---|---|---|
| `ConnectionStrings__Identity` | PostgreSQL database for Identity, IdentityServer stores and Data Protection keys | `appsettings.Development.json`; set by the AppHost in Aspire run mode |
| `Sso__IssuerUri` | Public issuer (`iss`). Required outside Development; the SSO refuses to start without it | `https://localhost:5001`; set by the AppHost from the SSO's HTTPS endpoint until Envoy exists |
| `IdentityServer__*` | Seed data: clients, scopes, resources, administrators | `appsettings.Development.json` |
| `ForwardedHeaders__*` | Trusted proxies (see `Configurations/ForwardedHeadersSettings.cs`) | off |

# Tests

Integration tests live in `tests/ChattyDuck.Core.SSO.Tests`. They host this service in memory (`WebApplicationFactory`) against a PostgreSQL container (Testcontainers), so **Docker must be running**. From the repository root:

```
dotnet test
```

# Open points

Gaps found in the best-practice review that are not addressed yet. Each one also has a `TODO` next to the code it concerns.

- [ ] **Decide where migrations and seeding run.** Today they run on every startup in every environment (`Configurations/Bootstrap.cs`).
- [ ] **Seeding never removes anything**, API scopes are always enabled, and identity resource claim casing is inconsistent (`Configurations/Bootstrap.cs`).
- [ ] **Read the Duende license key from configuration** and confirm the edition (`HostingExtensions.cs`).
- [ ] **Encrypt Data Protection keys at rest** outside local development (`HostingExtensions.cs`).
- [ ] **Health check endpoint**, then add it to the Dockerfile and compose (ADR 0002).
- [ ] **Run the container outside `Development`**: split the seed data out of `appsettings.Development.json` (`deploy/local/compose.yaml`).
- [ ] **Envoy in front of the SSO**: trust only Envoy, stop publishing the SSO ports, and configure Envoy as the edge for `X-Forwarded-*` (`deploy/local/compose.yaml`, ADR 0003).
- [ ] **Upgrade to Duende IdentityServer v8** (`Directory.Packages.props`).
- [ ] **Bump EF Core Tools** to get rid of the vulnerable `System.Security.Cryptography.Pkcs` 9.0.0 (design-time only) (`Directory.Packages.props`).
- [x] **Integration tests** for registration and login (`tests/ChattyDuck.Core.SSO.Tests`).
- [ ] **More integration tests**: client-credentials round trip, token refresh, logout.
- [ ] **Rate limiting on `POST /account/register` and `POST /account/login`.** Planned in Envoy (ADR 0006, Decision 7). Until Envoy exists, only Identity's lockout (5 failed logins, 5 minutes) protects login, and nothing limits registration.
- [ ] **External login and unique email.** `Pages/ExternalLogin/Callback` (from the Duende template) creates users without an email, which `RequireUniqueEmail` now rejects. No external provider is configured today; fix it before adding one.
- [ ] **Broken error redirects in template pages.** `Pages/Consent/Index` and `Pages/Redirect/Index` redirect to `/Home/Error/Index`, a page that does not exist (the error page is `/error`).
- [ ] **Vulnerable package versions** reported by the build: `Microsoft.AspNetCore.DataProtection` 10.0.1 (critical) and `System.Security.Cryptography.Xml` / `Pkcs` 10.0.1 (high). Raise the ASP.NET Core and EF Core package versions in `Directory.Packages.props`.
- [ ] **Fix this README:** step 2 of "Setting-up from scratch" says `Data/Migrations/ApplicationDbContext`, but the migrations live in `Data/Migrations/Identity`.

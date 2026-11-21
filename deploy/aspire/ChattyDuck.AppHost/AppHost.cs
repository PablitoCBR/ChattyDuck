// ChattyDuck AppHost (ADR 0004): one model for `aspire run` and the generated compose/Helm output.
// - Resource names: chattyduck-<layer>-<service> (hyphens only; they become DNS host names).
// - Services read only their own config keys, so connection names are set explicitly below.
// - Secrets are Aspire parameters, stored outside the repo in ~/.aspire/secrets/<UserSecretsId>/.

var builder = DistributedApplication.CreateBuilder(args);

const string RepoRoot = "../../.."; // relative to this project folder

// ---- Storage ------------------------------------------------------------------------------------------------------

// Exact tag, set before WithDataVolume (the mount path depends on it due to difference between pg 17 and 18).
// The volume name carries the major version: a new major version needs a new volume or a data migration.
var postgres = builder.AddPostgres("chattyduck-storage-postgres")
    .WithImageTag("18.7")
    .WithDataVolume("chatty-duck-aspire-postgres-18")
    .WithLifetime(ContainerLifetime.Persistent);

// Created by Aspire if missing; the SSO applies its EF Core migrations on startup.
var identityDb = postgres.AddDatabase("chattyduck-storage-identity-db", databaseName: "ChattyDuck_Identity");

// ---- Core ---------------------------------------------------------------------------------------------------------

// Run mode: host process on https://localhost:5001 (from its launchSettings.json).
// Publish mode: image from the SSO's Dockerfile, built from the repository root.
var sso = builder.AddDotnetProject("chattyduck-core-sso", $"{RepoRoot}/src/core/ChattyDuck.Core.SSO/ChattyDuck.Core.SSO.csproj")
    .WithReference(identityDb, connectionName: "Identity") // the SSO reads ConnectionStrings:Identity
    .WaitFor(identityDb)
    .PublishAsDockerFile(container => container.WithDockerfile(
        contextPath: RepoRoot,
        dockerfilePath: "src/core/ChattyDuck.Core.SSO/Dockerfile"));

// The public issuer (ADR 0007). Until Envoy exists the browser reaches the SSO on its own HTTPS endpoint, so that
// endpoint is the issuer. Set after the declaration because it refers to the SSO's own endpoint.
// TODO: When Envoy lands, set this to Envoy's public origin (https://localhost:8443) in every mode. In publish mode this
// endpoint reference resolves to the container's internal address, which is not a usable public issuer.
sso.WithEnvironment("Sso__IssuerUri", sso.GetEndpoint("https"));

// TODO: .WithHttpHealthCheck("/health/ready") once the SSO has health endpoints (ADR 0002, 0004).
// TODO: Move the SSO behind Envoy on fixed HTTP port 5101 (ADR 0003, 0005).

// ---- Client -------------------------------------------------------------------------------------------------------

// Run mode: `npm run dev` (Vite) on the fixed port 5173 from ADR 0004, so Envoy can route to it later.
// AddViteApp already defines the "http" endpoint; only its port is pinned here.
builder.AddViteApp("chattyduck-client-web", $"{RepoRoot}/src/clients/web/chatty-duck-web")
    .WithEndpoint("http", endpoint => endpoint.Port = 5173);

// TODO: Publish mode: the BFF serves the built assets (ADR 0003, 0004); until the BFF exists the web client has no
// production host.

builder.Build().Run();

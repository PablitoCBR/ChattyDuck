# 0007. BFF downstream communication: what the BFF calls, and how

- **Status:** Accepted
- **Date:** 2026-11-21
- **Related:** [0003](0003-web-client-authentication-via-bff.md) (the BFF pattern), [0004](0004-local-development-environment.md) (configuration contract, ports), [0005](0005-envoy-as-edge-proxy-and-api-gateway.md) (Envoy's public and internal listeners), [0006](0006-user-registration-and-login-flow.md) (login, registration, deny-by-default)

## Context

ADRs 0003, 0005 and 0006 each describe part of what the BFF does, but no single place says **which components the BFF talks to, over which path, and with what credentials**. Two points in particular are easy to get wrong:

1. **Proxying is not redirecting.** When the SPA calls `/bff/api/history`, the BFF does not send the browser anywhere. It makes a new server-side request to Envoy's internal listener with a bearer token, and returns the answer. The browser can neither reach the internal listener (port `10000`, not published) nor see the token.
2. **The back channel to the SSO is not decided.** The BFF has to call the SSO's discovery, token, user-info and revocation endpoints itself (to exchange the code, refresh tokens, and revoke them at logout). It could reach the SSO directly at its internal address, through Envoy's internal listener, or through Envoy's public listener. Each choice affects issuer validation, Envoy's deny-by-default rules (ADR 0006) and local networking.

Relevant constraints:

- **Layering.** The BFF is in the Edge layer. It may call Core (SSO, Redis) and other Edge components (Envoy). It must not reach Storage.
- **ADR 0005 rejected the BFF calling Core services directly**, so that web and mobile traffic pass the same Envoy token and scope checks.
- **The SSO's issuer is the public origin** (ADR 0004, Decision 3). Tokens carry `iss = https://<public origin>` and Envoy's `jwt_authn` checks exactly that.
- **Duende derives its issuer and endpoint URLs from the incoming request** unless `IdentityServerOptions.IssuerUri` is set. A request to the SSO's internal address (`http://chattyduck-core-sso:8080`) therefore gets a discovery document with an internal issuer and internal endpoint URLs, which do not match the tokens and which a browser cannot open.
- **`openid-client` v6 (the BFF's OIDC library, ADR 0003) validates the issuer** of the discovery document and of every ID token. It can also be configured with explicit server metadata instead of discovery.

## Decision

### 1. The BFF talks to exactly three things

| Callee | Path | Purpose | BFF authenticates with |
|---|---|---|---|
| **Envoy, internal listener** | `http://chattyduck-edge-envoy:10000` | Every `/api/*` and `/hubs/*` call on behalf of the user | The user's access token (`Authorization: Bearer`) |
| **SSO, internal address** (back channel) | `http://chattyduck-core-sso:8080` | Token exchange, refresh, user info, revocation, JWKS | Client secret (`chatty-web-client`) at the token and revocation endpoints |
| **Redis** (once there is more than one BFF instance) | `chattyduck-core-redis:6379` | Server-side session store and per-session refresh lock (ADR 0003) | Redis credentials from configuration |

The BFF never calls Core business services (Historical API, Hot Storage, Messenger) directly, and never reaches Storage.

```mermaid
flowchart LR
    B["Browser (SPA)"] -- "cookie + X-CSRF<br/>https :8443" --> Pub
    subgraph Envoy["Envoy (Edge)"]
        Pub["public listener :8443"]
        Int["internal listener :10000<br/>jwt_authn + rbac"]
    end
    Pub -- "/bff/*, /signin-oidc, SPA" --> BFF["BFF (Edge)"]
    Pub -- "/connect/*, /account/* (front channel)" --> SSO["SSO (Core)"]
    BFF -- "Bearer access_token<br/>/api/*, /hubs/*" --> Int
    BFF -- "back channel: /connect/token,<br/>userinfo, revocation, jwks" --> SSO
    BFF -. "sessions (later)" .-> Redis[("Redis (Core)")]
    Int -- "/api/history" --> Hist["Historical API (Core)"]
    Int -- "/hubs/chat" --> Msg["Messenger (Edge)"]
```

### 2. Front channel and back channel are separate

- **Front channel (through the browser).** Redirects to `/connect/authorize`, the SSO's login and registration pages and `/connect/endsession` always go through the browser and therefore through Envoy's **public** listener, using **public** URLs. The BFF only produces `302` responses that point there.
- **Back channel (server to server).** Calls the BFF makes itself go to **internal** addresses: the SSO directly, and Envoy's internal listener for APIs. They never leave the Docker network or the cluster.

### 3. The BFF reaches the SSO directly, with explicitly configured metadata

The BFF does **not** use OIDC discovery against the internal address, because the document it would get back names the internal issuer and internal URLs. Instead the BFF builds its `openid-client` configuration from two configuration keys:

| Key | Example (compose) | Used for |
|---|---|---|
| `Sso__Authority` | `https://localhost:8443` | `issuer` (checked against `iss`), and the front-channel endpoints `authorization_endpoint` and `end_session_endpoint` |
| `Sso__BackChannelUrl` | `http://chattyduck-core-sso:8080` | Back-channel endpoints: `token_endpoint`, `userinfo_endpoint`, `revocation_endpoint`, `jwks_uri` |

The endpoint paths are IdentityServer's standard ones (`/connect/token`, `/connect/userinfo`, `/connect/revocation`, `/.well-known/openid-configuration/jwks`) and are written once in the BFF's configuration code. A startup check fetches the discovery document through `Sso__BackChannelUrl` and logs a warning if its paths differ, so a change in the SSO is noticed.

On the SSO side, **`IdentityServerOptions.IssuerUri` is set from configuration** (`Sso__IssuerUri`, the same value as the BFF's `Sso__Authority`). That makes `iss` independent of which address a request used, so tokens issued through the public listener and calls arriving on the internal address agree. Envoy's `jwt_authn` issuer comes from the same value.

### 4. What the BFF does to a proxied request

For `/bff/api/*` and `/bff/hubs/*` the BFF:

1. requires a valid session and the `X-CSRF: 1` header, otherwise returns `401` (no session) or `400` (no header);
2. refreshes the access token if it expires within a short margin (serialised per session, ADR 0003);
3. rewrites the path: `/bff/api/history` becomes `/api/history` and `/bff/hubs/chat` becomes `/hubs/chat`;
4. **removes** the browser's `Cookie` header, the `X-CSRF` header and hop-by-hop headers, so the session cookie never reaches Envoy or the services;
5. **adds** `Authorization: Bearer <access_token>`;
6. sends the request to Envoy's internal listener and streams the response back unchanged, except for removing any `Set-Cookie` from upstream.

For SignalR, the same applies to the negotiate request (`POST /bff/hubs/chat/negotiate`) and to the WebSocket upgrade. After the upgrade the BFF relays frames in both directions. The token is sent as a header on the upgrade, not in the query string, because the BFF (unlike a browser) can set headers on a WebSocket handshake.

If Envoy answers `401` (for example a token revoked at the SSO), the BFF returns `401` to the SPA, which sends the user to `/bff/login`.

### The flow end to end

```mermaid
sequenceDiagram
    autonumber
    participant B as Browser (SPA)
    participant EP as Envoy public :8443
    participant BFF as BFF
    participant SSO as SSO (internal :8080)
    participant EI as Envoy internal :10000
    participant API as Historical API

    Note over B,SSO: Login (once) — front channel through the browser, ADR 0006
    B->>EP: GET /signin-oidc?code=…&state=…
    EP->>BFF: (passed through)
    BFF->>SSO: POST /connect/token (code, code_verifier, client secret)
    Note right of BFF: back channel, direct, never through Envoy
    SSO-->>BFF: id_token, access_token, refresh_token (iss = public origin)
    BFF-->>B: Set-Cookie __Host-session, 302 /app/

    Note over B,API: Every API call
    B->>EP: GET /bff/api/history (cookie, X-CSRF: 1)
    EP->>BFF: (anonymous route, passed through)
    Note over BFF: check session + CSRF, refresh if needed,<br/>drop Cookie, add Bearer
    BFF->>EI: GET /api/history (Authorization: Bearer …)
    Note over EI: jwt_authn (iss, aud, signature)<br/>rbac (scope chatty:read)
    EI->>API: GET /api/history (Bearer forwarded)
    Note over API: validates the token again (ADR 0005, Decision 5)
    API-->>EI: 200
    EI-->>BFF: 200
    BFF-->>EP: 200
    EP-->>B: 200
```

### 5. Per-target values

The keys are the same everywhere (ADR 0004); only the values differ:

| Key | Aspire run mode | Compose / Kubernetes |
|---|---|---|
| `Sso__Authority` (BFF), `Sso__IssuerUri` (SSO) | `https://localhost:8443` | the public origin (`https://localhost:8443` locally) |
| `Sso__BackChannelUrl` (BFF) | `http://localhost:5101` | `http://chattyduck-core-sso:8080` |
| `Gateway__InternalUrl` (BFF) | `http://localhost:10000` | `http://chattyduck-edge-envoy:10000` |

The names are added to `docs/configuration.md` when it is written (ADR 0004 follow-up).

## Alternatives considered

- **Back channel through Envoy's internal listener.** One path for everything the BFF calls, and Envoy access logs for token requests. Rejected: `/connect/token` carries no bearer token, so the internal listener would need an anonymous route list of its own, weakening ADR 0006's deny-by-default exactly where it is meant to be strict. Envoy would also have to rewrite `Host` so that Duende builds the right URLs, which `IssuerUri` solves more simply. It adds a hop to every refresh.
- **Back channel through Envoy's public listener ("hairpin").** The BFF uses the public origin for everything, so discovery just works. Rejected: inside a container `localhost:8443` is the container itself, so it needs extra DNS or `extra_hosts` tricks in every target; the BFF's own token calls would hit the public rate limits meant for browsers; and in the cloud it sends internal traffic out to the load balancer and back.
- **Standard discovery against the internal address, without `IssuerUri`.** No custom metadata in the BFF. Rejected: the discovery document would name the internal issuer, `openid-client` would reject ID tokens whose `iss` is the public origin, and the authorize URL it gives would be one the browser cannot open.
- **The BFF calls Core services directly.** One hop less. Rejected in ADR 0005, so that web and mobile traffic pass the same Envoy checks.
- **Pass the access token to the browser and let the SPA call Envoy.** Removes the proxying code. Rejected in ADR 0003 (tokens reachable from JavaScript).

## Consequences

- **The BFF's configuration names two SSO URLs** (public authority, internal back channel), and the endpoint paths are fixed in code with a startup check. This is more explicit than discovery, and is the price of keeping back-channel traffic internal.
- **The SSO sets `IssuerUri` from configuration.** Duende's default (deriving the issuer per request) no longer applies. Every target must supply `Sso__IssuerUri`, and a wrong value breaks every token check, so the SSO fails at startup if it is missing outside Development.
- **Tokens travel over plain HTTP inside the network** (BFF to Envoy internal, Envoy to services, BFF to SSO). Accepted for local targets. Encrypting internal traffic (mTLS through a service mesh, or TLS on the internal listener) is a decision for the cloud deployment ADR.
- **Back-channel traffic does not appear in Envoy's logs.** BFF-to-SSO calls are traced through OpenTelemetry instead (ADR 0004, Decision 4).
- **The BFF is the only component that strips cookies.** If a future component forwards browser requests, it must do the same; services must never receive `__Host-session`.

### Follow-up work

- [ ] SSO: read `Sso__IssuerUri` into `IdentityServerOptions.IssuerUri`; fail at startup if missing outside Development.
- [ ] Envoy: take the `jwt_authn` issuer from the same value (ADR 0005 follow-up).
- [ ] BFF (when built): `openid-client` configuration from explicit metadata, startup discovery check, request rewriting as in Decision 4.
- [ ] Integration test: the cookie and `X-CSRF` headers do not reach Envoy's internal listener; a `401` from Envoy becomes `401` from the BFF.
- [ ] Add the keys in Decision 5 to `docs/configuration.md`.

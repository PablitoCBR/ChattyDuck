# 0006. User self-registration and login flow in the SSO

- **Status:** Accepted
- **Date:** 2026-11-21
- **Amended:** 2026-11-21, before implementation. There is no user name field: the user name is the email, so it stays unique and the standard ASP.NET Identity login works unchanged (Decisions 3, 4 and 5).
- **Related:** [0003](0003-web-client-authentication-via-bff.md) (the BFF is the web client's OIDC client), [0005](0005-envoy-as-edge-proxy-and-api-gateway.md) (Envoy routes and checks tokens; this ADR makes its token check deny-by-default and replaces the SPA catch-all route with an explicit list)

## Context

The SSO (`src/core/ChattyDuck.Core.SSO`) runs Duende IdentityServer 7.4 with ASP.NET Identity on PostgreSQL. Today it can only sign in users that already exist, and the only users that exist are the administrators seeded from configuration (`IdentityServer:Administrators`, `Bootstrap.Users`). There is no way for a person to create their own account, so nobody except the seeded administrator can use the chat.

We want people to register themselves and start using the chat straight away. For this first step:

- registration creates an ordinary user, never an administrator;
- registration ends with the user signed in and the client holding tokens, with no second login;
- there is no email confirmation, no 2FA and no external identity providers;
- users get a small set of basic claims, and the single existing scope (`chatty:read`) is enough to make the chat work.

Some facts about the current code and earlier decisions shape the design:

- **The login page already exists.** `Pages/Account/Login` is the Duende template page. It is `[AllowAnonymous]`, reads the OIDC `returnUrl` through `IIdentityServerInteractionService`, and signs in with `SignInManager.PasswordSignInAsync` (lockout on failure enabled).
- **Every other Razor page requires a signed-in user.** `HostingExtensions.ConfigurePipeline` calls `MapRazorPages().RequireAuthorization()`, so a new registration page must opt out explicitly.
- **The administrator seeding already shows which claims a user carries:** `name`, `given_name` and `family_name` as ASP.NET Identity user claims, plus user name and email on the user row. `AddAspNetIdentity<ApplicationUser>()` registers Duende's profile service, which issues those claims when a requested scope asks for them (`profile`, `email`).
- **All traffic goes through Envoy (ADR 0005).** Envoy validates JWTs and scopes and never runs login flows. Mobile and other native clients will call Envoy directly with bearer tokens, without a BFF.
- **The web client signs in through the BFF (ADR 0003).** The BFF is the confidential OIDC client `chatty-web-client` (authorization code + PKCE + client secret). It owns the browser session and therefore decides when a browser has to be sent to log in.
- **IdentityServer supports `prompt=create`** (OpenID Connect *Initiating User Registration*, supported since Duende IdentityServer 7.0). A client can ask the authorize endpoint to open the registration page instead of the login page. IdentityServer then redirects to `UserInteraction.CreateAccountUrl`, carrying the authorization request in `returnUrl` exactly as it does for login.

## Decision

### 1. Envoy rejects everything without a valid token, except an explicit anonymous list

Envoy's token check becomes **deny-by-default**:

- `jwt_authn` has one catch-all rule, prefix `/`, that requires the `sso` provider. Rules for the anonymous paths below come before it and require nothing. A request on any other path without a valid `Authorization: Bearer` token gets **401** from Envoy, before routing. That includes paths that have no route at all (with a valid token they get 404), so a new route is protected unless someone deliberately adds it to the anonymous list.
- Scope checks (`rbac`) stay per route, as in ADR 0005: a valid token without the route's scope gets **403**.
- Envoy never issues redirects to a login page. Redirecting is the job of the BFF (Decision 2), which owns the web session. A bearer client (the mobile app) gets 401 and starts its own authorization request.

The anonymous list is the whole public surface that works without a token:

| Path | Upstream | Why it is anonymous | What protects it instead |
|---|---|---|---|
| `/` (exact), `/assets/*`, `/favicon.ico`, `/app/*` | BFF (SPA) | The SPA's static files must load before anyone is signed in | Public files only; no user data |
| `/bff/*`, `/signin-oidc`, `/signout-callback-oidc` | BFF | Browser calls carry a cookie, not a bearer token | BFF session cookie, CSRF header, OIDC `state` and PKCE (Decision 2) |
| `/connect/*`, `/.well-known/*` | SSO | Protocol endpoints; the token endpoint authenticates clients itself | IdentityServer's protocol validation |
| `/account/*`, `/css/*`, `/js/*`, `/lib/*` and the SSO's other static files | SSO | Login and registration pages must work without a token | Anti-forgery tokens, lockout, rate limits (Decision 6) |

- **The SPA no longer has a catch-all route.** ADR 0005 routed "`/` and SPA assets" to the BFF, which in practice means every unknown path. A catch-all to an anonymous upstream would undo deny-by-default, so the SPA is served from the explicit prefixes above, and its client-side routes live under `/app/*` (for example `/app/chat/42`). `/` serves the SPA's entry page.
- **`/api/*` and `/hubs/*` are not on the list.** They require a token from every caller. The BFF reaches them through Envoy's internal listener with the user's access token (ADR 0005), so web traffic passes the same check as mobile traffic.
- **The internal listener** uses the same deny-by-default rules. The BFF only calls `/api/*` and `/hubs/*` on it, always with a token.
- ADR 0005's open point 7 (path base or separate host for the SSO) still applies. Moving the SSO under `/sso/*` would replace the SSO rows above with one prefix, which makes the list shorter and easier to review.

### 2. The BFF sends browsers to login and registration

The BFF decides, per request, whether a browser has a session:

| Request | No session | With session |
|---|---|---|
| SPA files (`/`, `/assets/*`, `/app/*`) | Served. The SPA then calls `/bff/user` | Served |
| `GET /bff/user` | `401`. The SPA navigates to `/bff/login` | User's claims (no tokens) |
| `GET /bff/login?returnUrl=/app/…` | `302` to `/connect/authorize` (code + PKCE) | `302` to `returnUrl` |
| `GET /bff/register?returnUrl=/app/…` | `302` to `/connect/authorize` with `prompt=create` | `302` to `returnUrl` |
| `GET /signin-oidc?code=…&state=…` | Redeems the code, creates the session | Same |
| `/bff/api/*`, `/bff/hubs/*` | `401` | Forwarded to Envoy's internal listener with the access token |

How the BFF forwards `/bff/api/*` and `/bff/hubs/*` (it proxies to Envoy's internal listener, it does not redirect) and how it reaches the SSO's token endpoint is decided in [ADR 0007](0007-bff-downstream-communication.md).

The BFF's own routing is deny-by-default too: only the anonymous endpoints in the first column are reachable without a session, and every other `/bff/*` path requires one.

#### Is it a security concern that the BFF accepts anonymous calls?

No, provided the anonymous endpoints follow the rules below. Every OIDC client must accept anonymous requests to start a login and to receive the callback, because the user cannot be authenticated before they have logged in. What matters is that these endpoints **give away nothing and change nothing** for someone without a session. These are the risks and how each is handled:

| Risk | Endpoint | Mitigation |
|---|---|---|
| **Data exposure** | `/bff/user`, `/bff/api/*` | Without a session they return `401` and no body. They never return tokens, only claims (`/bff/user`) or the proxied API response. |
| **Open redirect** (an attacker crafts `/bff/login?returnUrl=https://evil.example`) | `/bff/login`, `/bff/register`, `/signin-oidc` | `returnUrl` must be a local path (starts with `/`, not `//` or `/\`). Anything else is replaced with `/app/`. The SSO separately accepts only the client's registered `redirect_uri`. |
| **Login CSRF / session fixation** (an attacker makes the victim's browser finish a login into the attacker's account) | `/signin-oidc` | Before redirecting, the BFF stores `state`, `nonce` and the PKCE `code_verifier` in a short-lived, `HttpOnly`, `__Host-` cookie bound to that browser. `/signin-oidc` rejects a callback whose `state` does not match that cookie, so an attacker's code cannot be injected into the victim's browser. On success the BFF creates a **new** session id. |
| **Stolen authorization code** | `/signin-oidc` | The code is useless without the `code_verifier` (PKCE), which never leaves the BFF and the pre-login cookie, and without the client secret. |
| **Resource exhaustion** (a bot calls `/bff/login` in a loop) | `/bff/login`, `/bff/register` | The pre-login state lives in the browser cookie, not in the server-side session store, so anonymous calls create no server state. Envoy rate-limits `/bff/login` and `/bff/register` per client IP. |
| **CSRF on API calls** | `/bff/api/*`, `/bff/hubs/*` | They require a session *and* the `X-CSRF: 1` header (ADR 0003). Anonymous access to `/bff/login` does not weaken this. |
| **Cache poisoning** | all `/bff/*` | Responses carry `Cache-Control: no-store`. |

These are the same protections Duende.BFF applies to its `/bff/login` and `/signin-oidc` endpoints. ADR 0003 already requires our Node BFF to copy them deliberately and to use `openid-client` for every protocol step; this ADR lists them for the anonymous endpoints specifically.

### 3. The login page offers registration

The existing login page (`/account/login`) gets a "Create an account" link to `/account/register`. The link carries the same `returnUrl` the login page received, so the authorization request survives the detour. The SPA can also send users straight to registration through `/bff/register` (`prompt=create`), skipping the login page.

**Users sign in with their email address.** Because the user name *is* the email (Decision 4), the login page's sign-in code (`SignInManager.PasswordSignInAsync(username, …)`, lockout on failure) stays exactly as it is. Only the form changes: the field is labelled "Email" and uses `type="email"`, and the error message reads "Invalid email or password". This also applies to the seeded administrators, whose user name becomes their configured email.

### 4. The registration page lives in the SSO and finishes the authorization request

A new Razor page `Pages/Account/Register` in the SSO, at `/account/register`, configured as `IdentityServerOptions.UserInteraction.CreateAccountUrl` so that `prompt=create` lands on it:

- **Anonymous.** It is marked `[AllowAnonymous]`, like the login page. If the user is already signed in, it redirects to the `returnUrl` (or the SSO home page) instead of showing the form.
- **Fields:** email, first name, last name, password and password confirmation. There is no user name field.
- **The user name is the email.** The page sets `UserName = Email`. This keeps ASP.NET Identity's defaults intact:
  - `UserName` must be unique (a unique index on `NormalizedUserName` and a check in `UserValidator`), and so must the email, so one value satisfies both;
  - the email's characters are within Identity's default `AllowedUserNameCharacters` (ASCII letters, digits and `-._@+`);
  - the standard password sign-in by user name works without changes (Decision 3);
  - no custom validator, profile service or migration is needed.

  The person's display name is "First Last", stored as the `name` claim. Display names are not unique; two people may both be "Jan Kowalski".
- **Validation:**
  - ASP.NET Identity's default password rules (at least 6 characters, upper case, lower case, digit and non-alphanumeric), and `IdentityOptions.User.RequireUniqueEmail = true`;
  - field lengths the same as `ConfigurationUser` (the administrator model), so seeded and self-registered users obey the same limits;
  - Razor Pages' built-in anti-forgery token on the form post;
  - `returnUrl` is accepted only if `IIdentityServerInteractionService.IsValidReturnUrl` accepts it or it is a local URL. Anything else is dropped, so the page cannot be used as an open redirect.
- **Creating the user** uses `UserManager<ApplicationUser>.CreateAsync(user, password)` and then `AddClaimsAsync`, the same calls `Bootstrap.Users` uses. The shared part (build the user, add the profile claims) is extracted so that seeding and registration cannot drift apart.
- **No roles.** Registration never adds a role. The form has no role field and the page model does not bind one, so a crafted post cannot ask for one. A user is "not an administrator" because they are not in the `Administrator` role, which only `Bootstrap.Users` assigns from configuration.
- **Signing in.** On success the page signs the new user in with `SignInManager.SignInAsync` (the same SSO session cookie the login page issues, authentication method `pwd`), raises IdentityServer's `UserLoginSuccessEvent`, and redirects to `returnUrl`.
  - If `returnUrl` is an authorization request (the normal case), IdentityServer continues it: it sees a signed-in user, issues an authorization code and redirects to the client's `redirect_uri`. The BFF redeems the code with its PKCE `code_verifier` and client secret and creates its session. **No second login is needed**, and the user is in the chat right after submitting the form.
  - If there is no authorization context (someone opened `/account/register` directly), the user is signed in to the SSO and lands on the SSO home page.
- **Errors** from `IdentityResult` (email already registered, weak password) are shown on the form, which is re-rendered with the entered values except the passwords.

#### Why the registration page does not return tokens itself

The page signs the user in and hands control back to the authorization request; it never issues tokens. Tokens still come only from `/connect/token`, in exchange for a code that is bound to the client (`redirect_uri`, client secret) and to the browser that started the flow (PKCE). That keeps three properties:

- one place issues tokens, with all of IdentityServer's checks (client, scopes, consent, lifetimes);
- the registration page does not need to know which client the user came from, beyond what the authorization context tells it;
- **it works for every client the same way.** The BFF and a future mobile app (a public client using the system browser with PKCE, RFC 8252) both start an authorization request with `prompt=create`, the user registers, and each client receives a code and redeems it as usual. Nothing in this design is BFF-specific.

### 5. Claims and scopes for a registered user

| Where | Value | Source |
|---|---|---|
| `sub` | ASP.NET Identity user id (GUID) | `openid` identity resource |
| `name` | "First Last" (display name; not unique) | user claim, `profile` identity resource |
| `preferred_username` | email (the Identity user name) | user row, `profile` identity resource; Duende's default |
| `given_name`, `family_name` | first and last name | user claims, `profile` identity resource |
| `email` | email address | user row, `email` identity resource |
| `email_verified` | `false` | user row (`EmailConfirmed = false`), `email` identity resource |
| `amr` | `pwd` | set at sign-in |
| `role` | *(none)* | not issued |

- **Scopes are per client, not per user.** Every registered user who signs in through `chatty-web-client` gets the scopes that client allows and requests: `openid`, `profile` and `chatty:read`. Nothing has to be assigned to the user, which is why one scope is enough for now.
- **`email` is added to `chatty-web-client`'s `AllowedScopes`**, so the BFF can show the address and later flows (email confirmation) have it.
- **`preferred_username` is the email, as Duende issues it by default** from the Identity `UserName`. It is unique, but it is personal data, so it stays in the ID token and the user-info endpoint and is **not** added to access tokens. The implementation checks that `name` is issued once, as "First Last", and is not replaced by the user name.
- **Services identify users by `sub`, never by name or email.** `name` is for display only and not unique; the email may change once email management exists.
- **The access token carries `name`.** It is added to the `chatty-api` API resource's `UserClaims`, so Messenger can show who sent a message without calling the SSO. All other profile data stays in the ID token and the user-info endpoint, out of access tokens.
- When per-user permissions are needed (moderators, administrators acting through the API), they become roles or claims added by a later ADR, together with the scopes and Envoy rules that check them.

### 6. Email confirmation and 2FA are left out on purpose

- `SignInOptions.RequireConfirmedAccount` and `RequireConfirmedEmail` stay `false` (the default), and new users are created with `EmailConfirmed = false`. `email_verified: false` tells every client not to trust the address yet.
- Because registration signs the user in, **adding email confirmation later changes the registration page's exit**: instead of `SignInAsync` and the redirect to `returnUrl`, it shows a "check your inbox" page, and the sign-in happens after confirmation. That change is part of the email confirmation ADR.
- 2FA (TOTP), passkeys, external providers and Duende User Management are out of scope and need their own ADR. When 2FA arrives, registration must either enrol the second factor before signing in or sign in with a single factor and require enrolment on first use; that is also for that ADR.

### 7. Abuse protection for anonymous endpoints

Registration is an anonymous form that writes to the database and now also signs the user in, so it needs basic protection even in a learning project:

- **Rate limits in Envoy.** The public listener gets stricter `local_ratelimit` limits on `POST /account/register`, `POST /account/login`, `GET /bff/login` and `GET /bff/register` than on other routes. This is configuration in `lds.yaml`, consistent with ADR 0005's "Envoy does rate limits".
- **Lockout** stays on for login (`lockoutOnFailure: true`, ASP.NET Identity defaults: 5 failures, 5 minutes).
- **Accepted for now:** registration reveals whether an email is already registered. This is needed for a useful error message without email confirmation. Once email confirmation exists, the email case can show a neutral message instead.
- **Not now:** CAPTCHA or proof-of-work. Recorded as follow-up.

### 8. URLs are lowercase, so Envoy's routes match

Envoy's `prefix` matches are case-sensitive, while the Duende template uses `/Account/Login`. The SSO sets `RouteOptions.LowercaseUrls = true` and sets `UserInteraction.LoginUrl = "/account/login"`, `CreateAccountUrl = "/account/register"` (and the logout and error URLs likewise), so every link and redirect the SSO generates falls under the anonymous `/account/*` rule. A wrongly cased path would otherwise hit the catch-all rule and get 401.

### The flow end to end

```mermaid
sequenceDiagram
    autonumber
    participant B as Browser
    participant E as Envoy
    participant BFF as BFF
    participant SSO as SSO (IdentityServer)

    B->>E: GET / (no session)
    Note over E: anonymous list, no token needed
    E->>BFF: GET /
    BFF-->>B: SPA
    B->>E: GET /bff/user
    E->>BFF: GET /bff/user
    BFF-->>B: 401
    B->>E: GET /bff/register?returnUrl=/app/
    E->>BFF: (rate limited, passed through)
    Note over BFF: state, nonce, code_verifier<br/>in a short-lived __Host- cookie
    BFF-->>B: 302 /connect/authorize?prompt=create (code + PKCE)
    B->>E: GET /connect/authorize?prompt=create
    E->>SSO: (passed through)
    SSO-->>B: 302 /account/register?returnUrl=…

    B->>E: GET /account/register?returnUrl=…
    E->>SSO: (passed through)
    SSO-->>B: registration form
    B->>E: POST /account/register (anti-forgery token)
    E->>SSO: (rate limited, passed through)
    Note over SSO: UserManager.CreateAsync + AddClaimsAsync<br/>no role, EmailConfirmed = false<br/>SignInAsync (SSO session cookie)
    SSO-->>B: 302 returnUrl (/connect/authorize/callback)
    B->>E: GET /connect/authorize/callback
    E->>SSO: (passed through)
    SSO-->>B: 302 /signin-oidc?code=…&state=…

    B->>E: GET /signin-oidc?code=…&state=…
    E->>BFF: (passed through)
    Note over BFF: state must match the cookie
    BFF->>SSO: POST /connect/token (code, code_verifier, client secret)
    SSO-->>BFF: id_token, access_token, refresh_token
    BFF-->>B: Set-Cookie __Host-session (new id), 302 /app/

    B->>E: GET /api/history (no token)
    E-->>B: 401 (deny-by-default)
    B->>E: GET /bff/api/history (cookie + X-CSRF)
    E->>BFF: (passed through)
    BFF->>E: GET /api/history (Bearer access_token), internal listener
    Note over E: jwt_authn + rbac
```

The login path is the same with `/bff/login` instead of `/bff/register` (no `prompt=create`): IdentityServer redirects to `/account/login`, whose "Create an account" link leads to the same registration page with the same `returnUrl`.

Until the BFF exists, the pages work with any authorization code client (for example the console client), or by opening `/account/register` and `/account/login` on the SSO directly.

## Alternatives considered

- **Envoy allows everything by default and lists the protected prefixes (`/api/*`, `/hubs/*`).** Simpler to write. Rejected: every new upstream route is public until someone remembers to protect it. With deny-by-default the mistake goes the other way, a new route returns 401 until it is deliberately made anonymous, which is visible at once and safe.
- **Keep the SPA as a catch-all route to the BFF.** Lets the SPA use any path. Rejected: an anonymous catch-all makes deny-by-default meaningless, because every unknown path goes to the BFF without a token check. Serving the SPA under explicit prefixes (`/app/*`) costs a little routing discipline in the SPA.
- **Redirect back to the login page after registration.** One authentication entry point, which makes email confirmation and 2FA easier to slot in. Rejected: it adds a step with no security benefit (the user has just proved they know the password they chose), and continuing the authorization request gives the same protection, because tokens are still only issued through the code exchange with PKCE.
- **The registration page issues tokens itself (for example by calling the token endpoint, or a custom grant).** Rejected: it would be a second token-issuing path that bypasses the client's authorization request, and it would need its own client authentication. Continuing the authorization request (Decision 4) gives the client tokens with no new code in IdentityServer.
- **Registration in the SPA, calling a registration API on the SSO.** A single-design UI. Rejected: the password would pass through the SPA and the BFF, the SSO would gain a public JSON API with its own CSRF and abuse protection, and every future client (mobile) would have to build the form again. Credential entry stays on the SSO's pages, the standard OIDC model in which clients never see passwords.
- **ASP.NET Core Identity's default UI (`AddDefaultUI`, scaffolded `/Identity/Account/Register`).** Ready-made pages. Rejected: it brings its own login, logout and account pages and paths (`/Identity/*`) that overlap with IdentityServer's interaction pages, and the cookie and redirect behaviour of the two would have to be reconciled. One small page in the existing style is clearer.
- **Duende User Management (or another identity product) for self-service sign-up.** More features (passwordless, lifecycle). Rejected for this step: a larger change to how users are stored, and a licensing question. Can be revisited together with 2FA.
- **A "User" role assigned on registration.** Makes "not an administrator" explicit as data. Rejected for now: no rule checks it yet. The absence of the `Administrator` role is enough. Revisited when per-user permissions arrive (Decision 5).

## Consequences

- **Anyone who can reach the SSO can create an account and is signed in immediately.** That is intended, and it makes rate limiting (Decision 7) part of the deliverable, not an extra.
- **Unconfirmed email addresses** are stored and issued with `email_verified: false`. No component may treat the email as an identity proof until confirmation exists.
- **Envoy's anonymous list is security-critical configuration.** ADR 0005's route integration test is extended: every path on the list must work without a token, and a sample of other paths (including a path with no route) must return 401 without a token.
- **ADR 0005 is refined:** deny-by-default `jwt_authn` with an explicit anonymous list, and no SPA catch-all. Its route table gets a note pointing here.
- **The SPA's routes move under `/app/*`,** and its entry page and assets are served from `/`, `/assets/*` and `/favicon.ico`. The web client's router and Vite configuration follow this when the BFF serves it.
- **The BFF gets `/bff/register`** next to `/bff/login`, and its anonymous endpoints must implement the protections in Decision 2.
- **The SSO's UI grows a page,** and the login page gets a link. The user-creation code is shared with `Bootstrap.Users`.
- **Configuration changes:** `email` in `chatty-web-client`'s allowed scopes and `name` in `chatty-api`'s user claims, in `appsettings.Development.json` and in every target that seeds the SSO configuration. The existing `Bootstrap` seeding already syncs changed scopes and claims into an existing database.
- **Seeded administrators move to email user names.** `ConfigurationUser.UserName` is removed; seeding finds administrators by email and sets an existing administrator's `UserName` to its email if it differs, so the local administrator keeps working on an existing database.
- **No database migration** is expected: user claims use the existing `AspNetUserClaims` table, and `ApplicationUser` gets no new columns.
- **Deployment targets:** no new service, port or configuration key; Aspire and compose are unaffected beyond the SSO's own configuration values.

### Follow-up work

- [x] Implementation plan for this ADR (registration page, `CreateAccountUrl` and `prompt=create`, login page link, shared user creation, configuration, tests).
- [x] Integration tests with `WebApplicationFactory` (`tests/ChattyDuck.Core.SSO.Tests`): register inside an authorization request and receive a code without a second login; `prompt=create` lands on the registration page; duplicate email rejected while a duplicate first and last name is accepted; login by email; `name` is "First Last", `preferred_username` is the email, and the access token carries `name` but not the email; weak password; invalid `returnUrl` is dropped; posted role field is ignored; registered user has no `Administrator` role.
- [ ] `deploy/shared/envoy/lds.yaml`: deny-by-default `jwt_authn` rules, the anonymous list, and rate limits on the registration and login endpoints.
- [x] Add a note to ADR 0005's route table pointing to this ADR.
- [ ] BFF: `/bff/register`, and the anonymous-endpoint protections in Decision 2 (when the BFF is built, ADR 0003).
- [ ] Web client: move client-side routes under `/app/*`.
- [ ] Email confirmation (then `RequireConfirmedEmail`, neutral "already registered" message, new registration exit), in a new ADR.
- [ ] 2FA / passkeys, in a new ADR.
- [ ] CAPTCHA or proof-of-work on registration, if abuse ever shows up.
- [ ] Revisit roles and per-user claims when the first permission beyond `chatty:read` is needed.

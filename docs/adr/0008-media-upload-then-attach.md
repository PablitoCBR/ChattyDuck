# 0008. Media attachments: upload first, then attach to a message

- **Status:** Accepted
- **Date:** 2026-11-29
- **Related:** [0004](0004-local-development-environment.md) (Aspire resources, configuration contract), [0005](0005-envoy-as-edge-proxy-and-api-gateway.md) (Envoy `jwt_authn` + `rbac`, internal listener, scopes per route), [0006](0006-user-registration-and-login-flow.md) (`sub` is the user key, claims in access tokens), [0007](0007-bff-downstream-communication.md) (BFF proxying, back channel to the SSO)

## Context

Users want to send images and other files in chats. This needs a place to store files, a way to get them there, and rules for who may read them.

### Why files can't travel with the chat message

Chat messages go through the Messenger's SignalR hub (`/hubs/chat`). That doesn't suit files:

- **Size.** SignalR's default maximum incoming message size is **32 KB**. Raising it to tens of megabytes means every hub connection can force the server to buffer a large message in memory.
- **One connection for everything.** A WebSocket carries frames in order. A 20 MB upload on the same connection would hold up every chat message, typing indicator and presence update behind it (head-of-line blocking).
- **No HTTP features.** Over the hub there is no streaming request body, no `Content-Length` check before reading, no `Range` requests, no standard retries and no upload progress. HTTP has all of these.
- **The Messenger would relay bytes it doesn't need.** It would receive the file only to send it on to storage, doubling the traffic and its memory use.

So **files are uploaded separately, before the message is sent**, and the message only refers to them. Slack, Teams and Discord work roughly this way.

### The proposal: the Chatty Media API

This ADR also **proposes a new Core service, the Chatty Media API**:

| Item | Value |
|---|---|
| Project | `src/core/ChattyDuck.Core.Media` (`ChattyDuck.Core.Media`) |
| Layer | Core. It reads and writes BLOB Storage (Storage layer, already in `docs/system_overview_diagram.mmd`) and consumes message events from the message broker |
| Aspire resource / compose service | `chattyduck-core-media` |
| Public route (Envoy) | `/api/media` |
| Token audience | `chatty-api`, the existing ChattyDuck ApiResource. No new audience |
| Scopes | New scopes on `chatty-api`: `media:write` (upload, delete), `media:read` (download) |
| Responsibility | Store attachment bytes, record who owns each item (`sub`) and which conversation and message it is attached to, serve it to authorized readers, delete it, and clean up uploads that are never attached |

### Constraints

- **Identity comes from the token.** Every service that acts for a user (the Messenger, the Media API) authenticates the caller with a JWT bearer token and takes the user's identity from the validated token's `sub`, never from the request body or a header.
- **Layering.** Clients reach services only through Envoy (Edge). No Edge component and no client reaches BLOB Storage directly.
- **ADR 0005.** All API traffic passes Envoy's token and scope checks. The internal listener (`:10000`) applies the same route rules as the public one.
- **Vendor neutrality (CLAUDE.md).** The storage engine (Azurite or MinIO locally, Azure Blob Storage, GCS) sits behind an abstraction inside the Media API. The same applies to the message broker: this ADR relies only on publish/subscribe with durable, at-least-once delivery, not on a particular broker product.
- **Tech neutrality.** Uploading is plain HTTP and message events are a broker-neutral contract. Any client stack and any consumer runtime can use them.

## Decision

### 1. Two steps: upload, then attach through the message event

1. **Upload.** The user's app uploads the file to the Media API over HTTP through Envoy. The Media API stores it as **`pending`**, owned by the user's `sub`, and returns a stable **`mediaId`**.
2. **Send.** The app sends the chat message through the hub like any other message, with a list of `mediaId`s. The Messenger publishes a `MessagePosted` event to the message broker. **The Messenger never calls the Media API.**
3. **Attach.** The Media API has its **own subscription** to `MessagePosted`, independent of every other consumer (Hot Storage, later the Notifier). For each `mediaId` in the event it checks the item and marks it `attached` to that conversation and message.

```mermaid
sequenceDiagram
    autonumber
    actor U as User app
    participant EP as Envoy public :8443
    participant MA as Media API (Core)
    participant B as BLOB Storage
    participant M as Messenger (Edge)
    participant Q as Message broker
    participant HS as Hot Storage (Core)

    Note over U,B: Step 1: upload (HTTP, independent of the chat)
    U->>EP: POST /api/media (Bearer token, file body, streamed)
    EP->>EP: jwt_authn: aud chatty-api, rbac: media:write, body size limit
    EP->>MA: forward request + token
    MA->>MA: validate token, check size and type, owner = sub
    MA->>B: store blob
    MA-->>U: 201 mediaId m-7f3a, status pending

    Note over U,Q: Step 2: send the message
    U->>EP: hub SendMessage(c-42, text, mediaIds [m-7f3a])
    EP->>M: WebSocket frame (token checked at upgrade)
    M->>M: sender = sub, sender is a member of c-42, mediaIds well-formed and within the count limit
    M->>Q: publish MessagePosted (message id, sender sub, c-42, text, mediaIds [m-7f3a]), no tokens, no URLs
    M-->>U: message accepted

    Note over Q,HS: Step 3: independent consumers
    Q-->>MA: deliver MessagePosted (Media API subscription)
    MA->>MA: m-7f3a owner == sender sub? pending, or already attached to this message?
    MA->>MA: mark attached (c-42, message id), or reject the reference
    Q-->>HS: deliver MessagePosted (Hot Storage subscription), persist message
```

Web clients do the same through the BFF: the SPA uploads to `/bff/api/media`, and the BFF streams the body to Envoy's internal listener with the user's token (ADR 0007). The BFF must **stream** request bodies, never buffer a whole file in memory. Mobile clients call Envoy's public `/api/media` directly.

### 2. Upload rules in the Media API

- **Owner is `sub`**, taken from the validated token only.
- **Size limit** from configuration (`Media__MaxUploadBytes`), enforced twice: by Envoy's per-route body limit on `/api/media`, so oversized requests are rejected before they reach the service, and by the Media API while streaming, so a missing or wrong `Content-Length` doesn't get around it.
- **Content type** is detected from the file's bytes, not taken from the client's `Content-Type` header, and checked against an allow-list.
- **New items are `pending`.** An item that is never attached is deleted after a retention period (`Media__PendingRetention`, for example 24 hours). Users who pick a file and then don't send the message would otherwise fill storage.
- **Rate limits** on uploads are set in Envoy (ADR 0006, Decision 7 pattern).

### 3. Attach rules: the Media API decides from the event

Responsibilities are split:

- **The Messenger** decides whether the sender may post the message: the sender is the token's `sub` and is a member of the conversation. It also rejects malformed `mediaId`s and more attachments than the configured limit, which it can check without asking the Media API. It does **not** check whether the referenced items exist or who owns them.
- **The Media API** decides whether each referenced item may be attached. For every `mediaId` in `MessagePosted`, the item is attached only if **all** of these hold:
  - the item exists and its owner is the event's sender `sub` (Ada can't attach Bob's file);
  - the item is `pending`, or is already attached to **this same message** (an item belongs to one message).

  Membership is not checked again here: a `MessagePosted` event only exists for a message the Messenger accepted from a member.

The Media API then marks the item `attached` and records the conversation and message id. Read authorization later uses that conversation ("is the reader a member of `c-42`?").

**Processing is idempotent.** The broker delivers at least once, so the same event can arrive twice. Attaching an item to the message it is already attached to is a no-op success.

**A rejected reference stays unresolved.** The message is already delivered and persisted when the Media API sees it. A `mediaId` that fails the checks is never attached, so no reader is ever served it (Decision 6 serves only attached items): clients show "attachment unavailable". How the sender learns about a rejected reference (for example a `MediaAttachmentRejected` event delivered by the Notifier) is a follow-up.

**Until the event is processed, the item is still `pending`.** A reader who opens the message in that window gets a "not available yet" answer and retries. Only the owner may read their own `pending` items, for example to preview an upload.

### 4. Tokens: the existing audience, guarded by new scopes

- **The Media API does not get an audience of its own.** It is part of the ChattyDuck API, the ApiResource `chatty-api`, like the Messenger and the Historical API. The new functionality is guarded by **new scopes on `chatty-api`**: `media:write` and `media:read`.
- User-facing clients (`chatty-web-client`, the future mobile client) request the scopes `chatty:read chatty:write media:read media:write`. Because all of them belong to `chatty-api`, Duende issues **one access token with the single audience `chatty-api`**:

  ```jsonc
  {
    "iss": "https://localhost:8443",
    "aud": "chatty-api",
    "client_id": "chatty-web-client",
    "sub": "3f2b8c1e-5d6a-4e7b-9c0d-1a2b3c4d5e6f",
    "scope": ["openid", "profile", "chatty:read", "chatty:write",
              "media:read", "media:write", "offline_access"],
    "exp": 1795256220
  }
  ```

- **Envoy checks the audience on every route and the scope per route** (`jwt_authn` for the audience, `rbac` for the scope, ADR 0005). The audience is the same everywhere; the scope is what separates media access from chat access:

  | Route | Audience | Scope |
  |---|---|---|
  | `/hubs/chat` | `chatty-api` | `chatty:write` to send; `chatty:read` to connect (the scope-to-hub-method split is decided with the Messenger's authorization) |
  | `/api/history` | `chatty-api` | `chatty:read` |
  | `POST /api/media`, `DELETE /api/media/{id}` | `chatty-api` | `media:write` |
  | `GET /api/media/{id}` | `chatty-api` | `media:read` |

- There is **no attach endpoint**. Attaching happens only through `MessagePosted`, so no HTTP route can attach an item to a message.
- The Media API **validates the token itself as well** (signature, `iss`, `exp`, `aud` is `chatty-api`, and the scope the endpoint requires), in case a request reaches it without passing Envoy. Because the audience is shared, the scope check is what keeps a chat-only token out of the Media API, so it is enforced in both places.
- This ADR introduces the scopes `chatty:write` (sending messages), `media:write` and `media:read`, all on `chatty-api`. Following ADR 0005, they are added to the SSO, to the clients' `AllowedScopes` and to the Envoy routes in the same change.

**Token exchange (RFC 8693) is not used, and the Messenger forwards no tokens to the Media API.** The user calls the Media API directly for uploads and downloads, and the Messenger never calls it. Section "Alternatives considered" says when token exchange would be needed.

### 5. The message event carries ids, not tokens or URLs

`MessagePosted` carries the message id, the sender's `sub`, the conversation, the text and a list of `mediaId`s. It never carries:

- **tokens**: events are durable, read by several consumers (Hot Storage, the Media API, later the Notifier) and may be replayed long after a token has expired;
- **URLs**: a URL that expires rots in persisted history, and a URL that doesn't expire is a permanent key to the file. A stable `mediaId` lets the read path change later without rewriting stored messages.

**The event is trusted as the Messenger's statement.** The Media API takes the sender's `sub` from the event, not from a token, so it trusts whoever may publish `MessagePosted`. Broker permissions enforce that: only the Messenger's broker identity may publish `MessagePosted`, and consumers such as the Media API and Hot Storage may only subscribe to it.

### 6. Read path: readers get the bytes through the Media API

**Decided: option A.** Messages store a `mediaId`, and a reader always fetches an attachment with `GET /api/media/{mediaId}` through Envoy. The Media API authorizes every read and streams the bytes from BLOB Storage. Clients never receive a blob URL, signed or not.

Rules for every read:

- The token passes Envoy and the Media API checks (`aud` `chatty-api`, scope `media:read`, Decision 4).
- An `attached` item is served only if the reader's `sub` is a member of the item's conversation **at the time of the read**.
- A `pending` item is served only to its owner.
- Anything else, including an item that doesn't exist, gets the same `404`, so a `mediaId` reveals nothing about files the reader may not see.
- The response supports `Range` requests and caching headers that keep it private to the reader (`Cache-Control: private`), so a shared cache never stores it.

The comparison that led to the choice. Permission control over who can read a user's file, and for how long, was the deciding factor:

| | A. Through the Media API (chosen) | B. Direct blob link | C. Hybrid |
|---|---|---|---|
| What the client gets | `/api/media/{mediaId}` | A public blob URL, or a pre-signed / SAS URL | `/api/media/{mediaId}`, answered with a `302` to a pre-signed URL valid for seconds |
| How bytes are served | The Media API checks membership and streams them | Blob storage serves them | The Media API checks membership; blob storage serves the bytes |
| Who may read | Checked on **every read**: the reader's `sub` must be a member of the conversation | **Anyone holding the URL.** A public URL has no control at all. A pre-signed URL is a bearer capability until it expires | Checked on every read, then a very short capability |
| Revoke, delete, leave a conversation | Takes effect immediately | A pre-signed URL can't be revoked before it expires | Takes effect at the next read, with at most seconds of exposure |
| Leaks via logs, screenshots, sharing | The link alone is useless without a token | The URL works for whoever copies it | The id is useless alone, and the short URL is rarely worth stealing |
| Layering (Client → Edge → Core → Storage) | Kept | **Broken**: clients reach the Storage layer directly | Kept for authorization; only the byte download goes to storage |
| Vendor neutrality (CLAUDE.md) | Kept: storage hidden behind the Media API | URLs and signing are vendor-specific (Azure SAS, GCS signed URLs, S3 pre-signed) and leak into clients | Vendor-specific signing stays inside the Media API |
| Load and cost | All bytes flow through the Media API | Storage serves bytes directly; cheapest | Media API handles only authorization; storage serves bytes |
| Browser `<img>` tags | Need the token: the web client goes through the BFF cookie, mobile adds the bearer header | Work with no token | The redirect works, but the first request still needs the token |

How option A answers the criteria:

1. **Revocation.** Deleting a file, leaving a conversation or closing an account takes effect at the next read, with no window in which an issued URL still works.
2. **Per-read authorization.** Membership is checked on every read. ChattyDuck has no media for which "anyone with the link" is acceptable.
3. **Volume.** At ChattyDuck's scale, streaming bytes through the Media API is an acceptable cost. If it stops being one, option C can be added later without changing clients' URLs or stored messages, because both use the same `/api/media/{mediaId}` (see Alternatives considered).
4. **Layering and vendor neutrality.** Both are kept: clients reach only Envoy, and the storage engine and its URL formats stay inside the Media API.
5. **Membership data.** The Media API must answer "is `sub` a member of `c-42`" quickly on every read. Where that data comes from is still open (Consequences, follow-ups).

### 7. Configuration keys

New keys, following the existing style (ADR 0004, ADR 0007). The same keys apply in every environment; only the values differ:

| Service | Key | Example (compose) | Used for |
|---|---|---|---|
| Media API | `Sso__Authority` | `https://localhost:8443` | Expected `iss` of incoming tokens |
| Media API | `Sso__BackChannelUrl` | `http://chattyduck-core-sso:8080` | JWKS for token signature checks |
| Media API | `Media__MaxUploadBytes` | `26214400` (25 MB) | Upload size limit (Envoy's route limit uses the same value) |
| Media API | `Media__PendingRetention` | `24:00:00` | How long an unattached upload is kept |
| Messenger | `Messenger__MaxAttachmentsPerMessage` | `10` | Upper bound on `mediaId`s in one message |

The Media API also reads the message broker connection keys, the same keys every other broker client uses. The blob storage connection key is defined by the storage engine ADR (follow-up).

## Alternatives considered

- **Send files through the hub** (as a large SignalR message, or with SignalR client-to-server streaming through the Messenger). Not chosen for the reasons in Context: the 32 KB default limit, head-of-line blocking of chat traffic on the same connection, no HTTP upload features, and the Messenger relaying bytes it doesn't need. It would also make the Messenger call the Media API on the user's behalf.
- **A separate ApiResource `chatty-media`** (its own audience), so user tokens carry `aud: ["chatty-api", "chatty-media"]`. It would let a token be valid at the Media API and not at the chat services, or the other way round. Not chosen: the Media API is part of the same ChattyDuck API, in one trust domain behind Envoy, and scopes already separate what a client may do. A second audience would make every user token multi-audience and make every route name its audience explicitly, for isolation this design doesn't need. It becomes worth it if media is opened to clients or partners that must not reach the chat API at all.
- **The Messenger attaches synchronously before publishing**, calling `POST /api/media/{mediaId}/attachments` through Envoy's internal listener with the forwarded user token. The earlier draft of this ADR. Its one advantage: the Messenger can reject a message with an invalid `mediaId` before recipients see it. Not chosen:
  - it couples the Messenger (Edge) to the Media API's availability: if the Media API is down, messages with attachments are rejected;
  - it creates an "attached but never published" inconsistency when the attach succeeds and publishing fails, which needs an outbox or reconciliation;
  - the Messenger has to forward user tokens and know the Media API's address;
  - it adds an attach endpoint whose own authorization (including a membership check) has to be kept equivalent to the Messenger's.

  With the event-driven attach, a message is the single source of truth: an item is attached if and only if a published message refers to it and the owner matches.
- **The Messenger exchanges the user's token (RFC 8693) for a delegated Media API token** for a synchronous attach call. Not chosen: there is no Messenger-to-Media API call at all. Token exchange adds a custom grant in the SSO, makes the caller an OAuth client with token caching, and adds a failure mode. **It becomes the right tool when:**
  - a service calls an API in **another trust zone** (a third party, another team, a plugin or bot runtime we trust less) and the token should be downscoped first;
  - the downstream must know the **intermediary** for audit or for rules (`act` claim);
  - ChattyDuck moves to **per-service audiences** for isolation and a service still needs the user's identity downstream;
  - we **federate** with another identity provider.
- **Client credentials for the Messenger plus an `X-User-Id` header** for a synchronous attach call. Not chosen: the user's identity would be a string the Messenger claims instead of something the SSO signed, on an HTTP route any authenticated caller can reach. The event-driven attach also trusts the Messenger's word for the sender, but only on a broker destination that only the Messenger may publish to (Decision 5).
- **Clients upload directly to blob storage with a pre-signed upload URL** from the Media API. It takes upload bytes off the Media API. Not chosen now: it breaks the layering, puts vendor-specific URLs in clients, and makes size and content checks happen after the fact. It can be reconsidered if upload volume becomes a problem.
- **Readers download directly from blob storage** with a public or pre-signed URL (option B in Decision 6). Not chosen: anyone holding the URL can read the file until it expires, access can't be revoked, clients would reach the Storage layer, and vendor-specific URLs would leak into clients and possibly into stored history.
- **Hybrid: the Media API authorizes, then redirects to a short-lived pre-signed URL** (option C in Decision 6). Not chosen now: it adds signing, clock and redirect handling for a load benefit ChattyDuck doesn't need yet, and leaves a short window in which the URL works for whoever has it. It is the natural next step if streaming through the Media API becomes a bottleneck, because clients keep using `/api/media/{mediaId}`.
- **The Messenger writes to BLOB Storage itself** (no Media API). Not chosen: an Edge service would reach the Storage layer, and the Messenger would own file permissions, deletion and downloads, which isn't its job.

## Consequences

- **Sending a message with a file takes two client calls** (upload, then send). Clients can show upload progress, retry the upload on its own, and send the message when it completes.
- **A new Core service, the Media API,** with its own project, health check, Dockerfile or container publishing, Aspire resource `chattyduck-core-media`, compose service, broker subscription and Envoy routes (CLAUDE.md deployability rules). Until all of these exist, the gaps are listed in the follow-ups below.
- **The Messenger does not depend on the Media API.** If the Media API is down, messages with attachments are still accepted and delivered; their attachments become available once the Media API catches up on its subscription.
- **Attachments are eventually consistent.** Recipients can see a message before its attachments are attached, and a message can refer to a `mediaId` that is never attached (wrong owner, already used, or deleted). Clients handle "not available yet" and "unavailable" for attachments.
- **The sender is not told synchronously about a bad reference.** The Messenger accepts the message before the Media API checks it. Feedback to the sender is a follow-up.
- **Pending retention must outlast any consumer backlog.** If the Media API's subscription lags behind by more than `Media__PendingRetention`, cleanup could delete an item before the event that attaches it is processed. The retention is set well above any expected backlog, and cleanup is not run while the subscription is far behind.
- **The Media API trusts `MessagePosted` for the sender's identity.** Broker permissions per service identity (publish for the Messenger only, subscribe for consumers) become part of the security model and have to be configured in every environment.
- **One audience, separated by scopes.** Every user token has `aud: chatty-api` and is accepted by the audience check on every ChattyDuck route, including media. Access to media depends entirely on the `media:*` scopes, so every media route needs its scope check, in Envoy and in the Media API. A route that forgets the scope check is open to any ChattyDuck token.
- **New scopes `chatty:write`, `media:write` and `media:read` on `chatty-api`.** `chatty-web-client`'s `AllowedScopes`, the BFF's requested scopes and the Envoy routes change together. Third-party clients get media scopes only if a future decision allows it.
- **All attachment bytes flow through the Media API** on download as well as upload. Its capacity, Envoy's timeouts on `GET /api/media/{id}` and `Range` support for large files matter, and the Media API scales with media traffic, not only with uploads.
- **Attachments need the user's credentials to load.** A plain `<img src>` sends no bearer token: the web client loads attachments through the BFF (`/bff/api/media/{id}`, cookie session, ADR 0007), and the mobile client adds the bearer header itself. No attachment can be embedded or shared outside an authenticated client.
- **The Media API needs conversation membership data** for every read (Decision 6, criterion 5). Where that data lives and how the Media API gets it (a call to another Core service, or its own copy kept up to date from broker events) is not decided here.
- **Envoy carries large request bodies** on `/api/media`, so that route gets its own body limit and timeouts, separate from the small limits on other routes.
- **Internal traffic still carries tokens over plain HTTP** (BFF to Envoy internal, Envoy to the Media API), as accepted in ADR 0007 for local targets.

### Follow-up work

- [ ] Separate ADR: the blob storage engine (for example Azurite or MinIO locally, Azure Blob Storage, GCS) behind a storage abstraction in the Media API, so no vendor SDK reaches service logic.
- [ ] SSO: add the ApiScopes `chatty:write`, `media:write` and `media:read` to the ApiResource `chatty-api`; add them to `chatty-web-client`'s `AllowedScopes`. Integration test: a token requested with the media scopes has the single audience `chatty-api` and carries those scopes.
- [ ] Envoy: `/api/media` routes with `aud: chatty-api` and the scopes in Decision 4, a larger body limit and timeouts for uploads, upload rate limits, and `chatty:write` on message-sending routes (ADR 0005).
- [ ] BFF (when built): request the new scopes, and stream `/bff/api/media` request bodies without buffering.
- [ ] Messenger: authenticate hub connections with JWT bearer tokens, take the sender's identity from `sub` only, check membership and the attachment count limit, and add the message id and `mediaIds` to the send-message contract and to `MessagePosted`.
- [ ] Message broker: a subscription for the Media API that receives every `MessagePosted` independently of other consumers, and per-service broker permissions (only the Messenger publishes `MessagePosted`).
- [ ] Media API: create `src/core/ChattyDuck.Core.Media`, add it to `ChattyDuck.slnx`, add a health check, the Aspire resource `chattyduck-core-media` and the compose service, or record the gap in the deployment files (CLAUDE.md, ADR 0004).
- [ ] Media API: upload (size, content-type detection, `pending`), the idempotent `MessagePosted` consumer (owner, status), cleanup of expired pending items that respects consumer lag, and delete.
- [ ] Media API: the read endpoint (`GET /api/media/{mediaId}`) with the per-read rules in Decision 6, `Range` support and private caching headers.
- [ ] Media API: source of conversation membership data for reads.
- [ ] Decide how a sender learns about rejected attachment references (for example a `MediaAttachmentRejected` event delivered by the Notifier).
- [ ] Malware scanning of uploads (before an item can be attached, or asynchronously).
- [x] Update `docs/system_overview_diagram.mmd` with the Media API and its broker subscription once this ADR is accepted.
- [ ] Add the keys in Decision 7 to `docs/configuration.md`.

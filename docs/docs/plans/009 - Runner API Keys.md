# Runner API Keys

## Overview

Runners currently authenticate to the server with Microsoft Entra ID: each runner holds a tenant ID, client ID, client
secret and scope, gets an app-only token with MSAL (`RunnerAccessTokenProvider`), and the server accepts any valid
token for its API through the `RunnerBearer` JWT scheme. That has two weaknesses — the `RunnerApi` policy checks no
role or app, and the runner's identity is just the `RunnerName` it sends in the request — and it makes every runner
need an Entra app registration and an expiring secret.

This plan replaces it with **server-issued runner API keys**. An admin creates a runner on a new **Runner Keys** page,
which generates a random key shown once. The runner sends it as `Authorization: Bearer <key>`. The server stores only
a hash, derives the runner's identity from the key, and accepts the key **only** on the endpoints a runner needs. Entra
ID runner authentication is removed with no compatibility period.

## Business Domain

Authentication (runner-to-server authentication and runner credential management).

## Goals

- A runner authenticates with one setting: `Runner:ApiKey`, sent as `Authorization: Bearer <key>` on every HTTPS
  request. The runner no longer uses SignalR (its only use was one-way status updates, which plain HTTPS does as well).
- Keys are created, shown once, rotated and revoked on a new **Runner Keys** page; each key belongs to exactly one
  runner.
- A runner key works **only** on the runner endpoints (below). It is rejected by every page, the MCP endpoint, all other
  API controllers and the UI SignalR hub.
- The server takes the runner's identity from the key, never from the request: a runner can only see, claim and update
  its own jobs.
- Entra ID (`AzureAd:*`, MSAL, the `RunnerBearer` scheme) is removed from the runner path entirely. Users still sign in
  to the web app with Entra ID as today.

## Non-Goals

- Backwards compatibility: existing runners stop authenticating until they are given a key (no dual-scheme period).
- Changing user sign-in (OpenID Connect + cookies) or MCP API keys.
- Roles/permissions for who may manage runner keys (the app has no roles today; any signed-in user can, like the
  rest of the UI).
- Key expiry dates, multiple simultaneous keys per runner, or certificate/mTLS authentication.
- The .NET 11 upgrade (plan 010, which follows this plan).

---

## Architecture / Design

### Affected Projects

| Project | Role |
|---|---|
| `Sannel.Encoding.Manager.Data` | New `RunnerApiKey` entity and `DbSet` |
| `Sannel.Encoding.Manager.Migrations.Sqlite` / `.Postgres` | `AddRunnerApiKeys` migration in **both** providers |
| `Sannel.Encoding.Manager.Web` | `RunnerKey` authentication scheme + handler, tightened `RunnerApi` policy, runner identity from claims in `RunnerController` and `LogIngestionController`; new Runner Keys page; removes the `RunnerBearer` scheme and the `RunnerStatusHub` (`/hubs/runner-status`) |
| `Sannel.Encoding.Runner` | Sends the key as a Bearer header on HTTPS; removes SignalR, `RunnerAccessTokenProvider`, MSAL / `Microsoft.Identity.Web`, the `AzureAd` config section; learns its name from the server; throttles progress updates; `configure` prompts for the key |
| `tests/Sannel.Encoding.Manager.Web.Tests`, `tests/Sannel.Encoding.Runner.Tests` | Tests for the handler, scoping, identity checks and the runner client |
| Docs, examples, container docs | Runner setup without Entra; Runner Keys page |

### Endpoints a runner key may use (complete list)

Everything a runner does today, and nothing else:

| Endpoint | Today | After |
|---|---|---|
| `POST api/runner/heartbeat` | body `{ RunnerName }` | no body; runner from key |
| `GET api/runner/{name}/enabled` | name in route | `GET api/runner/enabled` |
| `GET api/runner/{name}/jobs/{jobId}/cancel-requested` | name in route | `GET api/runner/jobs/{jobId}/cancel-requested` |
| `POST api/runner/claim-next` | body `{ RunnerName }` | no body; claims for the key's runner |
| `PUT api/runner/items/{id}/status` | any item | only items whose `RunnerName` is the key's runner (else 403) |
| `GET api/runner/me` | — | **new**: `{ name, isEnabled }` so the runner learns its name at startup |
| `POST api/logs/ingest` (`LogIngestionController`) | body `Source` | `Source` set from the key (body value ignored) |
| SignalR `/hubs/runner-status` → `UpdateJobStatus(jobId, …)` | any job | **removed**; progress goes through `PUT items/{id}/status` |

Routes change because backwards compatibility is not kept: the runner name is no longer a parameter anywhere.

### Feature Folder Structure

```
src/Sannel.Encoding.Manager.Web/Features/
├── Runner/
│   ├── Authentication/                      # NEW
│   │   ├── RunnerKeyAuthenticationHandler.cs
│   │   ├── RunnerKeyAuthenticationOptions.cs
│   │   └── RunnerKeyDefaults.cs              # Scheme "RunnerKey", Policy "RunnerApi", KeyPrefix "ser_", claim names
│   ├── Controllers/RunnerController.cs       # routes without {name}; identity from User; new GET me
│   ├── (Hubs/RunnerStatusHub.cs removed)
│   └── Services/RunnerJobService.cs           # methods take the authenticated runner (id + name)
├── RunnerKeys/                               # NEW feature slice (the new page)
│   ├── Pages/RunnerKeysPage.razor(.cs)        # @page "/runner-keys"
│   ├── Components/
│   │   ├── CreateRunnerDialog.razor(.cs)
│   │   ├── RunnerKeyRevealCard.razor(.cs)      # shown once, copy button, config snippets
│   │   └── RotateRunnerKeyDialog.razor(.cs)
│   ├── Dto/RunnerKeyInfo.cs, GeneratedRunnerKey.cs
│   └── Services/IRunnerKeyService.cs, RunnerKeyService.cs
├── Logging/Controllers/LogIngestionController.cs  # Source from claims
└── Shared/Layout/NavMenu.razor                 # "Runner Keys" entry under Runners

src/Sannel.Encoding.Runner/Features/
├── Runner/Services/
│   ├── RunnerApiKeyHandler.cs                  # replaces RunnerBearerTokenHandler
│   ├── RunnerApiClient.cs                      # HTTPS only (SignalR removed)
│   ├── ThrottledProgressSender.cs              # progress: changed values only, ≤ 1 per 2 s, one request at a time
│   └── RunnerIdentity.cs                       # name fetched from GET api/runner/me
│   (RunnerAccessTokenProvider.cs, IRunnerAccessTokenProvider.cs removed)
├── Runner/Options/RunnerOptions.cs             # ApiKey added; Name removed
└── Configuration/ConfigureCommand.cs           # prompts Runner:ServiceBaseUrl + Runner:ApiKey (encrypted)
```

The existing MCP key code (`Features/Mcp/Authentication/ApiKeyAuthenticationHandler.cs`, `Services/UserApiKeyService.cs`,
`Components/NewKeyRevealCard.razor`, `Components/RotateKeyConfirmDialog.razor`) is the pattern to follow: random key,
SHA-256 hash lookup with a fixed-time compare, prefix kept for display, last-used throttled to once a minute, reveal
once. Shared hashing/generation can move to a small internal helper used by both.

### Data Model Changes

New entity `RunnerApiKey` (`Sannel.Encoding.Manager.Data/Features/Runner/Entities/RunnerApiKey.cs`):

| Property | Type | Notes |
|---|---|---|
| `Id` | `Guid` | PK |
| `RunnerId` | `Guid` | FK → `Runner.Id`, **unique** (one active key per runner), cascade delete |
| `KeyHash` | `string(64)` | lower-case hex SHA-256 of the full key, **unique index** (lookup) |
| `KeyPrefix` | `string(12)` | first characters, e.g. `ser_Ab12Cd`, for display and logs |
| `CreatedAt` | `DateTimeOffset` | |
| `CreatedBy` | `string?` | display name of the user who generated it |
| `LastUsedAt` | `DateTimeOffset?` | updated at most once per minute |

`Runner` is unchanged except for the navigation `RunnerApiKey? ApiKey`. `Runner.Name` gets a **unique index** if it
does not already have one (the name is now the identity shown everywhere).

Behavior change: runner rows are **created on the Runner Keys page**, no longer auto-created by the first heartbeat
(`RegisterOrUpdateRunnerAsync` only updates `LastSeenAt` for the authenticated runner).

**Migrations required for BOTH providers** (`AddRunnerApiKeys`), using the commands in `copilot-instructions.md`.
Existing runner rows are kept (history, enabled flag) and simply have no key until one is generated.

### API / Controller Changes

See the endpoint table above. Response codes:

- No/invalid/revoked key → **401** with `WWW-Authenticate: Bearer realm="runner"`.
- Valid key on a non-runner endpoint → **401** (the scheme is not tried there; see Authorization below), never a page or
  data.
- Valid key, job belongs to another runner (`PUT items/{id}/status`, hub `UpdateJobStatus`,
  `cancel-requested`) → **403**.
- Disabled runner: authentication still succeeds (so `GET me`/`enabled` can report it), but `claim-next` returns 204
  as today.

### Authentication and Authorization

- **Scheme `RunnerKey`** (`RunnerKeyAuthenticationHandler`):
  - Reads only `Authorization: Bearer ser_…`. **No query-string token** (`?access_token=`) and no custom header, so the
    key never appears in URLs or nginx access logs.
  - Rejects anything without the `ser_` prefix without a database hit (so MCP `sem_` keys and Entra JWTs fail fast).
  - Looks up the hash, compares with `CryptographicOperations.FixedTimeEquals`, loads the runner, and issues a principal
    with claims `runner_id`, `runner_name`, `runner_key_id`, authentication type `RunnerKey`. No `name`/`oid` user
    claims, so nothing user-facing treats it as a user.
  - Logs failed attempts at Warning with the key prefix only (never the key).
- **Policy `RunnerApi`**: `AddAuthenticationSchemes("RunnerKey")` + `RequireAuthenticatedUser()` +
  `RequireClaim("runner_id")`. Applied to `RunnerController` and `LogIngestionController`.
- **Scoping ("only what runners need")**: the `RunnerKey` scheme is never the default scheme and is named only by the
  `RunnerApi` policy. Pages and other controllers use the fallback policy (default cookie/OIDC scheme) and the MCP
  endpoint uses `McpApi` (`McpApiKey` scheme), so a runner key is not even evaluated there. Integration tests assert
  this for every route group.
- **Removed**: `AddMicrosoftIdentityWebApi(..., jwtBearerScheme: "RunnerBearer")` in `Program.cs`. The Entra app
  registration no longer needs an exposed API scope or app permission for runners.

### Service Layer

```
IRunnerKeyService                                  // Features/RunnerKeys/Services
  Task<IReadOnlyList<RunnerKeyInfo>> ListAsync(ct)  // runner id, name, enabled, key prefix, created, last used, last seen
  Task<GeneratedRunnerKey> CreateRunnerAsync(string name, ClaimsPrincipal user, ct)   // new Runner + key; name unique
  Task<GeneratedRunnerKey> RotateAsync(Guid runnerId, ClaimsPrincipal user, ct)       // replaces the key; old one stops at once
  Task<bool> RevokeAsync(Guid runnerId, ct)                                           // deletes the key; runner row kept
  Task<AuthenticatedRunner?> FindByKeyAsync(string rawKey, ct)                        // used by the handler
  Task TouchLastUsedAsync(Guid keyId, ct)                                             // throttled

GeneratedRunnerKey { RunnerId, RunnerName, RawKey /* returned once, never stored */, KeyPrefix }
key format: "ser_" + Base64Url(RandomNumberGenerator.GetBytes(32))   // 256-bit
```

`IRunnerJobService` methods change from `string runnerName` parameters to the authenticated runner (id + name) taken
from claims by the controller/hub; `UpdateJobStatusAsync` gains an ownership check.

`RunnerManagementService` (Runners page) keeps enable/disable/reset/delete; deleting a runner deletes its key
(cascade).

### UI Changes

New page **Runner Keys** at `/runner-keys` (`RunnerKeysPage`), linked from the nav menu (icon
`Icons.Material.Filled.VpnKey`) and from a button on the Runners page:

- `MudTable` of runners: Name, Key (prefix or "No key" `MudChip`), Created, Last used, Last seen, Enabled; row actions
  `MudIconButton`s for **Rotate** and **Revoke** (`MudDialog` confirmations).
- **Add runner** `MudButton` → `CreateRunnerDialog` (`MudTextField` for the name, validated unique and non-empty).
- After create/rotate, `RunnerKeyRevealCard` (`MudAlert` warning "shown once" + read-only `MudTextField` with a copy
  button) shows the key and ready-to-paste setup snippets:
  - `config/appsettings.json` (`Runner:ServiceBaseUrl`, `Runner:ApiKey`) or `configure` command,
  - environment variables / compose (`Runner__ServiceBaseUrl`, `Runner__ApiKey`).
- `ISnackbar` confirmations; the key is held only in component state and cleared when the card is dismissed.

### Runner / Background Processing

- `RunnerOptions`: add `ApiKey`; **remove `Name`** (the server knows it). Remove the `AzureAd` section from
  `appsettings.json`.
- Startup: call `GET api/runner/me` (with retry/backoff) to get the name used for log `Source` and messages. A 401 at
  startup logs a clear error ("Runner:ApiKey is missing, revoked or invalid — generate one on the Runner Keys page")
  and keeps retrying on the poll interval instead of crashing.
- `RunnerApiKeyHandler` (DelegatingHandler) sets `Authorization: Bearer <key>` on both named `HttpClient`s (API and
  remote log shipping), and both clients call `RedactLoggedHeaders(["Authorization"])` so HttpClient logging can never
  capture the key, whatever the log level.
- **SignalR removed.** The runner only used it to send status one way (cancel checks and claims were already HTTP), so
  status and progress go through `PUT api/runner/items/{id}/status`. `ThrottledProgressSender` keeps the request rate
  low: HandBrake reports progress many times a second, but a value is sent only when it changed, at most every 2 s,
  and never with a request still in flight (so updates arrive in order). Terminal statuses are sent directly.
  `Microsoft.AspNetCore.SignalR.Client` is removed from the runner and `/hubs/runner-status` from the server.
- Recommend storing `Runner:ApiKey` encrypted with `configure` (or a podman secret) rather than a plain environment
  variable, which `podman inspect` shows; the Runner Keys page lists `configure` first.
- `configure`: prompt `Runner:ServiceBaseUrl` and `Runner:ApiKey` (encrypted `enc:`); drop the four `AzureAd` prompts.
- Remove `RunnerAccessTokenProvider`, `IRunnerAccessTokenProvider`, `RunnerBearerTokenHandler` and the
  `Microsoft.Identity.Web` package reference from the runner.

---

## Diagrams

### Issuing a key and authenticating
```mermaid
sequenceDiagram
    actor Admin
    participant Page as Runner Keys page
    participant Svc as RunnerKeyService
    participant DB as Database
    participant Runner
    participant Handler as RunnerKey handler
    participant API as RunnerController / Hub / Logs

    Admin->>Page: Add runner "runner-01"
    Page->>Svc: CreateRunnerAsync("runner-01")
    Svc->>DB: insert Runner + RunnerApiKey(hash, prefix)
    Svc-->>Page: GeneratedRunnerKey (raw key, once)
    Page-->>Admin: show key + config snippet
    Admin->>Runner: set Runner:ApiKey (configure / env)

    Runner->>API: GET api/runner/me  (Authorization: Bearer ser_…)
    API->>Handler: authenticate (RunnerApi policy)
    Handler->>DB: find key by SHA-256 hash
    Handler-->>API: principal {runner_id, runner_name}
    API-->>Runner: { name: "runner-01", isEnabled: true }
    Runner->>API: POST claim-next / PUT items/{id}/status / hub UpdateJobStatus
    API->>API: job.RunnerName == runner_name ? proceed : 403
```

### Where a runner key is accepted
```mermaid
flowchart TD
    R["Request with Bearer ser_…"] --> E{"Endpoint policy"}
    E -->|"RunnerApi: api/runner/*, api/logs/ingest"| H["RunnerKey handler"]
    E -->|"Fallback (pages, other API controllers, /hubs/queue)"| C["Cookie / OIDC only"] --> X1["401 / sign-in redirect"]
    E -->|"McpApi (/mcp)"| M["McpApiKey handler: needs sem_ prefix"] --> X2["401"]
    H --> V{"Key valid?"}
    V -->|no / revoked| X3["401"]
    V -->|yes| O{"Job owned by this runner?"}
    O -->|no| X4["403"]
    O -->|yes| OK["200"]
```

### Data model
```mermaid
erDiagram
    Runner ||--o| RunnerApiKey : "has (0..1)"
    Runner {
        Guid Id PK
        string Name "unique"
        bool IsEnabled
        DateTimeOffset LastSeenAt
        Guid CurrentJobId
    }
    RunnerApiKey {
        Guid Id PK
        Guid RunnerId FK "unique"
        string KeyHash "unique, SHA-256 hex"
        string KeyPrefix
        DateTimeOffset CreatedAt
        string CreatedBy
        DateTimeOffset LastUsedAt
    }
```

---

## Acceptance Criteria

1. On the Runner Keys page a signed-in user can add a runner, see its key exactly once with copyable config snippets,
   rotate it (old key rejected immediately) and revoke it (runner row and history kept).
2. Only the SHA-256 hash and prefix are stored; the raw key is never logged, stored or shown again.
3. A runner configured with only `Runner:ServiceBaseUrl` and `Runner:ApiKey` (no `AzureAd` settings) heartbeats, claims,
   encodes, reports progress over HTTPS, ships logs and finishes a job end to end.
4. The runner's name in the UI, logs (`Source`) and queue items comes from the key; the runner config has no `Name`.
5. A valid runner key gets no access on any UI page, `api/filesystem/*`, `api/jellyfin/*` or `/hubs/queue` (user
   sign-in challenge, 302) or on `/mcp` (401) — covered by integration tests against the real app per route group.
6. A runner key cannot update, cancel-check or report status for another runner's job (403), and `claim-next` only
   assigns jobs to the key's runner.
7. Requests with no key, a malformed key, an MCP `sem_` key, an Entra JWT, or a revoked key get 401 with
   `WWW-Authenticate: Bearer realm="runner"`; failures are logged with the key prefix only.
8. The key is never sent in a URL (the server reads it only from the `Authorization` header) and is redacted from
   the runner's HttpClient logs.
9. The `RunnerBearer` scheme, `RunnerAccessTokenProvider`, MSAL usage and the runner's `Microsoft.Identity.Web` package
   are removed; the solution builds and all tests pass.
10. `AddRunnerApiKeys` migrations exist for SQLite and PostgreSQL and apply cleanly to an existing database.
11. Docs updated: `docs/docs/installation/runner.md`, `container.md` (runner section), `.github/copilot-instructions.md`
    (Authentication section), `CHANGELOG.md` (noting that existing runners need a key after upgrading).

---

## Open Questions

None. Defaults chosen in this plan (change them during review if needed):

- Key format `ser_` + 256-bit random, one active key per runner, no expiry (revoke/rotate instead).
- Any signed-in user may manage runner keys (no roles exist in the app today).
- Runner rows are created only from the Runner Keys page; heartbeats no longer auto-register runners.
- Route shapes change (runner name removed from routes) since backwards compatibility is not kept.

# Sannel Encoding Manager - Copilot Instructions

## Build, Test, and Run Commands

All commands run from the repository root.

```pwsh
# Restore, build, and test (full CI pass)
dotnet restore
dotnet build --configuration Release
dotnet test --configuration Release --verbosity normal

# Run a single test class or method
dotnet test --project tests/Sannel.Encoding.Manager.HandBrake.Tests --filter-class "*HandBrakeServiceTests"
dotnet test --project tests/Sannel.Encoding.Manager.HandBrake.Tests --filter-method "*HandBrakeServiceTests.SomeMethodName"

# Run the web app locally
dotnet run --project src/Sannel.Encoding.Manager.Web/Sannel.Encoding.Manager.Web.csproj

# Run the encoding runner locally
dotnet run --project src/Sannel.Encoding.Runner/Sannel.Encoding.Runner.csproj

# Build the server and runner container images with podman, using the latest HandBrake release
# (-Target all|server|runner, -Push, -IfHandBrakeUpdated)
pwsh scripts/container/build.ps1
```

## Solution Structure

This is a multi-project .NET 11 solution (`Sannel.Encoding.Manager.slnx`). Shared build settings live at the repo root:
`global.json` (SDK pin, Microsoft.Testing.Platform for `dotnet test`), `Directory.Build.props` (target framework,
nullable, implicit usings, version, runtime async) and `Directory.Packages.props` (every package version — project files
reference packages **without** a `Version`; add or bump versions only there).

| Project | Role |
|---|---|
| `Sannel.Encoding.Manager.Web` | Blazor Server web app — UI + API for managing encoding jobs |
| `Sannel.Encoding.Runner` | Worker service — polls the web API, runs HandBrakeCLI, ships logs back |
| `Sannel.Encoding.Manager.Data` | EF Core `AppDbContext`, all entity definitions, and the `Features/` data layer |
| `Sannel.Encoding.Manager.HandBrake` | HandBrakeCLI wrapper — scan, encode, parse JSON output |
| `Sannel.Encoding.Manager.Jellyfin` | Typed HTTP client for the Jellyfin API |
| `Sannel.Encoding.Manager.Migrations.Sqlite` | EF Core migrations for SQLite |
| `Sannel.Encoding.Manager.Migrations.Postgres` | EF Core migrations for PostgreSQL |

`AppDbContext` lives in `Sannel.Encoding.Manager.Data` but is referenced by the Web project via a project reference. Entity classes are co-located with their feature slices inside the Data project (`Features/<Feature>/Entities/`).

## Authentication

The web app has three authentication schemes:

- **OpenIdConnect + Cookie** (Microsoft Identity Web, `AzureAd` config section) — for interactive Blazor UI users. This is the default scheme.
- **`RunnerKey`** (`Features/Runner/Authentication/RunnerKeyAuthenticationHandler.cs`) — runner API keys sent as `Authorization: Bearer ser_…`, issued on the Runner Keys page (`Features/RunnerKeys`) and stored as SHA-256 hashes. Only the `"RunnerApi"` policy names this scheme, and it is applied only to `RunnerController` (`api/runner/*`) and `LogIngestionController` (`api/logs/ingest`). The principal carries `runner_id` / `runner_name` claims; use `AuthenticatedRunner.FromPrincipal(User)` for the runner's identity and never trust a runner name from the request.
- **`McpApiKey`** — per-user MCP keys (`sem_…`) for `/mcp`, under the `"McpApi"` policy.

All pages require authentication by default (fallback policy = `RequireAuthenticatedUser`, default scheme only). Use `[AllowAnonymous]` to opt out.

The runner (`Sannel.Encoding.Runner`) authenticates with `Runner:ApiKey` (added as a Bearer header by `RunnerApiKeyHandler`, redacted from HttpClient logs) and talks to the server over HTTPS only — it does not use SignalR. It learns its name from `GET api/runner/me`.

## Encrypted Configuration

Both projects support an encrypted JSON config overlay that takes precedence over `appsettings.json`. Run the `configure` subcommand to set it up:

```pwsh
dotnet run --project src/Sannel.Encoding.Manager.Web -- configure
dotnet run --project src/Sannel.Encoding.Runner -- configure
```

Values prefixed with `enc:` in the config file are transparently decrypted at startup. This file should be in `.gitignore` (it may contain secrets).

To read a value back, use the web app's `decrypt` subcommand. It uses the key ring in `config/keys/`, so run it as the user the server runs as:

```pwsh
dotnet run --project src/Sannel.Encoding.Manager.Web -- decrypt AzureAd:ClientSecret   # one value
dotnet run --project src/Sannel.Encoding.Manager.Web -- decrypt --all                  # every encrypted value
```

The app's ASP.NET Data Protection keys (Jellyfin API keys / SFTP passwords in the database, sign-in cookies, runner credentials) are persisted to the same `config/keys/` folder (`ConfigProtector.KeyDirectory`, or `DataProtection:KeyPath`), so they survive container updates. The server image sets `DataProtection__KeyPath=/app/keys`, its own volume (`./keys` in the compose examples), because the mounted `/app/config` is often not writable by the container user. Never call `AddDataProtection` elsewhere or store new secrets with a different key location.

## Jellyfin

- `Sannel.Encoding.Manager.Jellyfin` is the typed client. It authenticates with `Authorization: MediaBrowser Token="…"` (`JellyfinAuthHandler`); Jellyfin 12 rejects the legacy `X-Emby-Token` header and `api_key` query string with 401.
- Reading one item with an API key needs a `userId` (`GET /Items/{id}?userId=`, else 400); `JellyfinMetadataService` reads as the first enabled administrator.
- **Metadata edits** go through `IJellyfinMetadataService` (`Features/Jellyfin/Services`), used by the MCP `JellyfinTools`. Jellyfin's `POST /Items/{id}` copies the editable fields from the body, so always edit the complete item JSON from `GetItemJsonAsync` (`JellyfinItemEditor.Apply` changes only the requested fields) and send it all back — never post a partial DTO. Every change (edit, re-identify, refresh, library scan, collections, playlists, images) is written to `JellyfinMetadataChanges`. The MCP server exposes specific Jellyfin operations only — no generic API passthrough — and never deletes anything or touches credentials or user permissions. Playlists are private to their owner and the users they're shared with, so `JellyfinMetadataService.Playlists.cs` reads a playlist as the first user who can see it. Images Jellyfin cannot download (`upload_jellyfin_image`) are read from a configured root and posted base64-encoded to `POST /Items/{id}/Images/{type}`. `create_jellyfin_image_upload` instead issues a single-use, 10-minute token (`IJellyfinImageUploadTokens`, in memory) for the anonymous `POST api/jellyfin/image-uploads/{token}` (`JellyfinImageUploadController`), whose body is the image file; the token is the only authorization, so it must stay single-use and short-lived.
- `JellyfinMetadataIntegrationTests` runs against a disposable Jellyfin when `JELLYFIN_TEST_URL` and `JELLYFIN_TEST_API_KEY` are set (skipped otherwise).

## Disc Work Queue

Everything that reads a disc — HandBrake scans (`BackgroundScanCoordinator`, used by both the Scan page and MCP), menu inspections (`DiscMenuService`) and ffmpeg interlace probes (`InterlaceService`) — goes through `IDiscWorkQueue` (`Features/DiscWork/`). Only one disc is worked on at a time: discs wait in FIFO order, and the active disc's items (including ones it queues while active, such as a scan's interlace probes) run one at a time before the next disc starts. `DiscWorkQueueWorker` (a hosted service) is the only consumer. Never start disc work with `Task.Run` or call `IHandBrakeService.ScanAsync` directly from the web app; enqueue it, and do not await other queue items from inside a queued item (that deadlocks).

The **Disc Scan Queue** page (`Features/DiscWork/Pages/DiscWorkQueuePage`, `/disc-queue`) updates live: it subscribes to `IDiscWorkQueue.Changed` (raised when an item is queued, starts, finishes or is cancelled) and re-renders, which Blazor Server pushes to the browser over the circuit's SignalR connection. The queue and the page share one process, so no hub is needed. Handlers of `Changed` run on the queue's thread: hop onto the dispatcher with `InvokeAsync` and never block.

## Output Verification

When `AppSettings.LibraryRoots` is set, encoded files are verified by the server and moved from the output
root (`TrackDestinationRoot`, the "tracks" folder) into the library (`Features/Verification/`). The runner reports each
file with `POST api/runner/items/{id}/outputs`; each becomes an `EncodeOutputFile` row, and the `Pending` / `Verified`
rows are the queue. `OutputVerificationWorker` is the only consumer and handles one file at a time: length
(`ffmpeg -i`), then a full-decode error scan, then copy → size check → delete source.

The expected length comes from the server (`ISourceLengthService`: ffmpeg on the source file, or the stored
`DiscScanCache` scan for a disc title / chapter range); when the server cannot measure it, a disc title is verified with no source length and a media file falls
back to the runner's reported length.

A file goes to `<library root>/<category folder>/<path below AppSettings.TracksFolder>`. The category
(`EncodeQueueItem.LibraryCategory`: `Anime`, `AnimeMovies`, `Shows`, `Movies`) is detected per job by
`ILibraryCategoryDetector` (TVDB for series, OMDb for movies); `ILibraryDestinationResolver` picks the root (the one
that already has the title in that category — matched by its `[tvdbid-…]` / `[imdbid-…]` tag, then by name — else most free space). Anime must only land in the anime
folders, shows in Shows, movies in Movies: when the category is unknown the file is `AwaitingCategory` and stays in
the output root until `SetCategoryAsync` is called — never guess a category or fall back to a default folder.

A job with `EncodeQueueItem.HoldOutputs` set keeps its verified files in the output root (`Held`) and still finishes;
`SetHoldAsync(false)` releases them to be moved.

`ImportAsync` (MCP `queue_verification`) verifies files already in the output root without encoding: it creates a
verify-only job with `Mode` `"Import"` (`OutputVerificationService.ImportMode`). Such a job must never reach a runner:
the claim query skips it, `ResetToQueuedAsync` / `RequeueBadTracksAsync` refuse it and its bad files fail the job.

A job whose files are still being checked is
`"Verifying"`; the worker settles it as `Finished`, `Queued` again for only the bad tracks
(`RetryTrackIndexesJson` → `ClaimedJobResponse.OnlyTrackIndexes`, up to `Verification:MaxRetries`) or `Failed`.
Never copy or delete encoded outputs elsewhere, and never mark a file bad because ffmpeg could not run
(`OutputCheckUnavailable`). Jellyfin-sourced jobs are not verified.

## Logs

The server (`DatabaseLoggerProvider`) and every runner (shipped to `api/logs/ingest`) store Warning-and-above entries in `LogEntries`. Each entry records who wrote it (`Source`: "Server" or the runner name), the runner it is about (`RunnerName`) and the encode job it is about (`JobId`). Server entries get these from the `{JobId}` / `{RunnerName}` placeholders of the log message (`LogEntryLinks.FromState`), so name them that way in any log call about a job or runner. Runner entries are tied to the job that runner was working on at the entry's timestamp (`LogEntryLinks.JobAt`). Read logs through `ILogQueryService`; the MCP `get_logs` / `get_log_entry` tools (`LogTools`) and the queue detail dialog use it. A failed job keeps its `RunnerName` and stores the reason in `EncodeQueueItem.LastError`.

## SignalR

`QueueHub` (`Features/Queue/Hubs/QueueHub.cs`) broadcasts real-time queue updates to connected Blazor UI clients. It is mapped at `/hubs/queue` and requires the `RunnerApi` policy for runner-originated pushes while UI clients use cookie auth.

## Testing

- **Framework**: xUnit v3 (`xunit.v3`, run through Microsoft.Testing.Platform) + NSubstitute (mocking). Test projects are executables (`<OutputType>Exe</OutputType>`); use `TestContext.Current.CancellationToken` for cancellation tokens and `Assert.SkipWhen` for platform-specific tests.
- Test projects live under `tests/`
- Use `NSubstitute.Substitute.For<T>()` to create mocks; see `HandBrakeServiceTests` for the established factory-method pattern (`CreateMockRunner`, `CreateService`).
- No test database setup needed — data-layer tests mock `AppDbContext` or use in-memory providers.

## Scripting Constraints

- **Do NOT use Python** for any scripting or command-line operations.
- Use **PowerShell** (`pwsh`) for all scripting tasks instead.

## File Editing

- When `replace_string_in_file` fails, **always** diagnose the reason (usually whitespace/indentation mismatch) and retry with corrected content — do NOT fall back to shell scripts to perform file edits.
- Re-read the exact surrounding lines from the file to get the correct literal whitespace, then retry the tool.

## Project Overview

This is a Blazor Server (.NET 11) web application for managing encoding workflows. The project uses **MudBlazor** as its UI component library and follows **Vertical Slice Architecture**.

## Architecture: Vertical Slice

This project is organized by **feature (vertical slice)**, not by technical concern (horizontal layers). Each feature contains all of its own UI components, pages, services, and models in one folder.

### Folder Structure

```
src/Sannel.Encoding.Manager.Web/
├── Components/                    # Root-level Blazor plumbing (App.razor, Routes.razor, _Imports.razor)
│   ├── App.razor                  # HTML host page
│   ├── Routes.razor               # Router configuration
│   ├── _Imports.razor             # Global usings for Components folder
│   └── Pages/                     # Infrastructure pages only (Error, NotFound)
│       ├── Error.razor
│       └── NotFound.razor
├── Features/                      # All feature slices live here
│   ├── _Imports.razor             # Shared usings for all features
│   ├── Shared/                    # Cross-cutting concerns shared across features
│   │   └── Layout/                # App shell layout
│   │       ├── MainLayout.razor   # MudBlazor layout with AppBar, Drawer, MainContent
│   │       ├── NavMenu.razor      # MudNavMenu navigation
│   │       ├── ReconnectModal.razor
│   │       ├── ReconnectModal.razor.css
│   │       └── ReconnectModal.razor.js
│   ├── Home/                      # Home feature
│   │   ├── Pages/
│   │   │   └── HomePage.razor
│   │   └── Components/            # (empty - no sub-components)
│   ├── Counter/                   # Counter feature
│   │   ├── Pages/
│   │   │   └── CounterPage.razor
│   │   └── Components/            # (empty - no sub-components)
│   ├── Filesystem/                # Filesystem feature
│   │   ├── Pages/
│   │   │   ├── FilesystemPage.razor
│   │   │   └── FilesystemPage.razor.cs
│   │   ├── Components/            # Reusable sub-components
│   │   ├── Dto/
│   │   │   ├── BrowseResponse.cs
│   │   │   ├── FileEntryResponse.cs
│   │   │   └── DirectoryEntryResponse.cs
│   │   ├── Controllers/
│   │   │   └── FilesystemController.cs
│   │   ├── Services/
│   │   │   ├── FilesystemService.cs
│   │   │   └── IFilesystemService.cs
│   │   ├── Repositories/          # Data access layer (if needed)
│   │   ├── Options/
│   │   │   └── FilesystemOptions.cs
│   │   └── _Imports.razor         # Feature-specific usings (optional)
│   └── Weather/                   # Weather feature
│       ├── Pages/
│       │   └── WeatherPage.razor
│       └── Components/            # (empty - no sub-components)
├── Program.cs                     # App startup and DI configuration
└── wwwroot/                       # Static assets
    └── app.css                    # Minimal app-level CSS overrides
```

### Adding a New Feature

When creating a new feature:

1. Create a new folder under `Features/` named after the feature (e.g., `Features/Encoding/`).
2. Organize all related files into the following subfolders:
   - **Pages**: Page components with `@page` directives that serve as views for this feature
   - **Components**: Reusable sub-components (child components, partials) for this feature
   - **Dto**: Data transfer objects and models specific to this feature
   - **Controllers**: ASP.NET Core controllers for API endpoints
   - **Services**: Business logic services for this feature
   - **Repositories**: Data access/repository classes for this feature (if needed)
   - **Options**: Configuration and options classes for this feature
3. Register any new services in `Program.cs`.
4. Add a navigation entry in `Features/Shared/Layout/NavMenu.razor`.

**Do NOT** place new pages in `Components/Pages/` — that folder is reserved for infrastructure pages (Error, NotFound).

### Example Feature Structure

```
Features/Encoding/
├── Pages/                      # Page components with @page directive
│   ├── EncodingPage.razor      # @page "/encoding"
│   └── EncodingPage.razor.cs   # Code-behind with partial class
├── Components/                 # Reusable sub-components for this feature
│   ├── EncodingForm.razor      # Child component for the form
│   └── EncodingList.razor      # Child component for listing items
├── Dto/                        # DTOs and models for this feature
│   ├── EncodingJob.cs          # DTO for encoding jobs
│   ├── EncodingRequest.cs      # Request DTO
│   └── EncodingResponse.cs     # Response DTO
├── Controllers/                # API controllers for this feature
│   └── EncodingController.cs   # REST API endpoints
├── Services/                   # Business logic services
│   ├── EncodingService.cs      # Service for encoding operations
│   └── IEncodingService.cs     # Service interface
├── Repositories/               # Data access layer (if needed)
│   ├── EncodingRepository.cs   # Repository for data access
│   └── IEncodingRepository.cs  # Repository interface
├── Options/                    # Configuration and options
│   └── EncodingOptions.cs      # Configuration options
└── _Imports.razor              # Optional: feature-specific usings (advanced)
```

### Blazor Code-Behind Pattern

For Blazor pages (`.razor` files), use code-behind files (`.razor.cs`) instead of `@code` blocks:

**MyPage.razor:**
```razor
@page "/mypage"
@rendermode InteractiveServer

<PageTitle>My Page</PageTitle>

<MudText>@_message</MudText>
<MudButton OnClick="HandleClick">Click Me</MudButton>
```

**MyPage.razor.cs:**
```csharp
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace Sannel.Encoding.Manager.Web.Features.MyFeature;

public partial class MyPage : ComponentBase
{
	[Inject]
	private IMyService MyService { get; set; } = default!;

	[Inject]
	private ISnackbar Snackbar { get; set; } = default!;

	private string _message = "Hello";

	protected override async Task OnInitializedAsync()
	{
		this._message = await this.MyService.GetMessageAsync();
	}

	private void HandleClick()
	{
		this.Snackbar.Add("Clicked!", Severity.Success);
	}
}
```

**Key points:**
- Code-behind class is `partial` and inherits from `ComponentBase`
- Dependencies injected via `[Inject]` attribute on properties
- Use `this.` qualifier for all member access (fields, properties, methods)
- No `@inject` directives in the `.razor` file when using code-behind

## UI Framework: MudBlazor

- **MudBlazor** (v9.x) is the **sole UI component library**. Do not use Bootstrap or raw HTML for controls.
- All MudBlazor providers are configured in `Features/Shared/Layout/MainLayout.razor`:
  - `MudThemeProvider` (with light/dark mode toggle)
  - `MudPopoverProvider`
  - `MudDialogProvider`
  - `MudSnackbarProvider`
- MudBlazor services are registered in `Program.cs` via `builder.Services.AddMudServices()`.
- MudBlazor CSS and JS are loaded in `Components/App.razor`.
- The `@using MudBlazor` directive is in both `Components/_Imports.razor` and `Features/_Imports.razor`.

### MudBlazor Usage Guidelines

- Use `MudText` instead of `<h1>`, `<p>`, etc. with appropriate `Typo` values.
- Use `MudButton` instead of `<button>`.
- Use `MudTable` instead of `<table>`.
- Use `MudTextField`, `MudSelect`, `MudCheckBox`, etc. for form inputs.
- Use `MudDialog` for modals/dialogs.
- Use `MudSnackbar` (injected `ISnackbar`) for toast notifications.
- Use `MudCard` for content containers.
- Use `MudGrid` / `MudItem` for responsive layouts.
- Use MudBlazor `Color` enum values for theming consistency.
- Refer to [MudBlazor documentation](https://mudblazor.com/docs/overview) for component reference.

## Rendering Modes

- The app uses **Blazor Server** with interactive server rendering.
- Pages that need interactivity should include `@rendermode InteractiveServer`.
- Pages using streaming should include `@attribute [StreamRendering]`.

## Key Conventions

- **Namespace convention**: `Sannel.Encoding.Manager.Web.Features.<FeatureName>`
- **Page naming**: Feature pages are named `<Feature>Page.razor` (e.g., `HomePage.razor`, `CounterPage.razor`).
- **Code-behind files**: Blazor pages should use code-behind files (`.razor.cs`) instead of `@code` blocks. The code-behind class should be a `partial class` inheriting from `ComponentBase`, with injected dependencies as properties marked with `[Inject]` attribute.
- **Private fields**: Use underscore prefix (e.g., `_currentCount`, `_forecasts`).
- **Nullable**: Nullable reference types are enabled project-wide.
- **Implicit usings**: Enabled — no need to import common .NET namespaces.
- **.NET version**: net11.0 (C# 15). Runtime async is on for every project. Prefer C# 15 unions for internal "one of several states" results (see `DiscMenuJobStatus`) and the .NET 11 `Process` helpers through `IProcessRunner`.

## Code Style (.editorconfig)

These rules are enforced via `.editorconfig` and must be followed in all generated C# code.

### File Organization
- **One public class/struct/record per file** — each file should contain only a single public type.
- Private types and utilities within a file are acceptable.
- Use clear, descriptive filenames matching the public type name (e.g., `MyClass.cs` for `public class MyClass`).

### Formatting
- **Indentation**: Tabs (not spaces) for all files except `.yml` (2 spaces).
- **Line endings**: CRLF.
- **Braces**: Always on their own line (`csharp_new_line_before_open_brace = all`). `else`, `catch`, and `finally` also go on their own line.
- **Braces are required** for all control flow blocks — never omit them (`csharp_prefer_braces = true:error`).
- Single-line statements are not allowed (`csharp_preserve_single_line_statements = false`).
- Single-line blocks are preserved (`csharp_preserve_single_line_blocks = true`).

### `var` usage
- Use `var` for built-in types (`csharp_style_var_for_built_in_types = true:warning`).
- Use `var` when the type is apparent from the right-hand side (`csharp_style_var_when_type_is_apparent = true:suggestion`).
- Use `var` elsewhere where appropriate (`csharp_style_var_elsewhere = true:suggestion`).

### Language features
- Prefer expression-bodied members for methods, constructors, operators, properties, indexers, and accessors.
- Prefer pattern matching over `is`-with-cast and `as`-with-null-check.
- Prefer object and collection initializers.
- Prefer null-coalescing (`??`) and null-conditional (`?.`) operators.
- Prefer `throw` expressions and conditional delegate calls.
- Use explicit tuple names (`dotnet_style_explicit_tuple_names = true:warning`).
- Qualify field, property, method, and event access with `this.` (`dotnet_style_qualification_for_* = true:silent`).
- Use language keywords (`int`, `string`, etc.) instead of BCL type names for both locals/parameters and member access.

## Database Migrations

This project supports **two database providers**: SQLite and PostgreSQL. Each provider has its own dedicated migration project with an `IDesignTimeDbContextFactory` implementation:

```
src/
├── Sannel.Encoding.Manager.Migrations.Sqlite/
│   ├── Sannel.Encoding.Manager.Migrations.Sqlite.csproj
│   ├── SqliteDesignTimeDbContextFactory.cs
│   └── Migrations/                # namespace: Sannel.Encoding.Manager.Migrations.Sqlite.Migrations
│       ├── <timestamp>_<Name>.cs
│       ├── <timestamp>_<Name>.Designer.cs
│       └── AppDbContextModelSnapshot.cs
└── Sannel.Encoding.Manager.Migrations.Postgres/
    ├── Sannel.Encoding.Manager.Migrations.Postgres.csproj
    ├── PostgresDesignTimeDbContextFactory.cs
    └── Migrations/                # namespace: Sannel.Encoding.Manager.Migrations.Postgres.Migrations
        ├── <timestamp>_<Name>.cs
        ├── <timestamp>_<Name>.Designer.cs
        └── AppDbContextModelSnapshot.cs
```

### CRITICAL: Every schema change requires migrations for BOTH providers

**When any entity model changes, you MUST create a migration in BOTH the SQLite and Postgres projects.** Forgetting one provider will cause runtime failures when that provider is selected. Always run both commands below.

### Adding a new migration

**Always supply `--project`, `--output-dir`, and `--namespace`.** Omitting `--namespace` causes EF to place the migration in the wrong namespace and overwrite the wrong provider's snapshot.

Run both commands from the repository root:

```pwsh
# 1. SQLite — always create this migration
dotnet ef migrations add <MigrationName> `
    --project src/Sannel.Encoding.Manager.Migrations.Sqlite/Sannel.Encoding.Manager.Migrations.Sqlite.csproj `
    --output-dir Migrations `
    --namespace Sannel.Encoding.Manager.Migrations.Sqlite.Migrations

# 2. Postgres — always create this migration too
dotnet ef migrations add <MigrationName> `
    --project src/Sannel.Encoding.Manager.Migrations.Postgres/Sannel.Encoding.Manager.Migrations.Postgres.csproj `
    --output-dir Migrations `
    --namespace Sannel.Encoding.Manager.Migrations.Postgres.Migrations
```

### ### Version Management

The project uses `CHANGELOG.md` to track versions and changes.
- The current version is **0.0.4** (set once, in `Directory.Build.props`).
- Always update `CHANGELOG.md` when making changes to reflect the work performed in the current version.

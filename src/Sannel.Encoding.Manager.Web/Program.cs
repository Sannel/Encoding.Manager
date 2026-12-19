using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.DataProtection;
using Sannel.Encoding.Manager.Web.Features.Shared.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting.Systemd;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging.EventLog;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Web;
using Microsoft.Identity.Web.UI;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using MudBlazor.Services;
using Sannel.Encoding.Manager.Web.Components;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.Data.Options;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Services;
using Sannel.Encoding.Manager.Web.Features.DiscMenu.Options;
using Sannel.Encoding.Manager.Web.Features.DiscMenu.Services;
using Sannel.Encoding.Manager.Web.Features.DiscWork.Services;
using Sannel.Encoding.Manager.Web.Features.Interlace.Options;
using Sannel.Encoding.Manager.Web.Features.Interlace.Services;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Options;
using Sannel.Encoding.Manager.Web.Features.Mcp;
using Sannel.Encoding.Manager.Web.Features.Mcp.Authentication;
using Sannel.Encoding.Manager.Web.Features.Mcp.Options;
using Sannel.Encoding.Manager.Web.Features.Mcp.Services;
using Sannel.Encoding.Manager.Web.Features.Mcp.Tools;
using Sannel.Encoding.Manager.Web.Features.Scan.Services;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Queue.Hubs;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;
using Sannel.Encoding.Manager.Web.Features.Runner.Authentication;
using Sannel.Encoding.Manager.Web.Features.Runner.Services;
using Sannel.Encoding.Manager.Web.Features.RunnerKeys.Services;
using Sannel.Encoding.Manager.Web.Features.Runners.Services;
using Sannel.Encoding.Manager.Web.Features.Settings.Services;
using Sannel.Encoding.Manager.Web.Features.Tvdb.Options;
using Sannel.Encoding.Manager.Web.Features.Tvdb.Services;
using Sannel.Encoding.Manager.Web.Features.Omdb.Options;
using Sannel.Encoding.Manager.Web.Features.Omdb.Services;
using Sannel.Encoding.Manager.HandBrake;
using Sannel.Encoding.Manager.Web.Features.Utility.HandBrake;
using Sannel.Encoding.Manager.Web.Features.Configuration;
using Sannel.Encoding.Manager.Web.Features.Logging.Services;
using Sannel.Encoding.Manager.Web.Features.Queue.Options;
using Sannel.Encoding.Manager.Web.Features.Logging.Entities;

// Handle the 'configure' subcommand before building the web host.
if (args.Length > 0 && args[0].Equals("configure", StringComparison.OrdinalIgnoreCase))
{
	ConfigureCommand.Run();
	return;
}

// 'decrypt <Section:Key>' prints decrypted values from config/appsettings.json.
if (args.Length > 0 && args[0].Equals("decrypt", StringComparison.OrdinalIgnoreCase))
{
	Environment.ExitCode = DecryptCommand.Run(args[1..]);
	return;
}

var builder = WebApplication.CreateBuilder(args);

if (OperatingSystem.IsWindows())
{
	// Configure for Windows Service hosting
	builder.Host.UseWindowsService();
}

if (OperatingSystem.IsLinux())
{
	// Configure for systemd hosting (Linux)
	builder.Host.UseSystemd();
}

// Configure Event Log logging on Windows (only logs errors and above)
if (OperatingSystem.IsWindows())
{
	builder.Logging.AddEventLog(eventLogSettings =>
	{
		eventLogSettings.SourceName = "Sannel Encoding Manager";
		eventLogSettings.LogName = "Application";
	});
	// Filter to only Error and Critical level messages for Event Log
	builder.Logging.AddFilter("Microsoft.Extensions.Logging.EventLog.EventLogLoggerProvider", LogLevel.Warning);
}

// Encrypted config overlay — loaded after appsettings.json so it takes precedence.
// Values prefixed with "enc:" are transparently decrypted at startup.
// Add config/appsettings.json to .gitignore — it may contain secrets.
builder.Configuration.AddEncryptedJsonFile(ConfigureCommand.ConfigFilePath, optional: true);

// Microsoft Entra (Azure AD) authentication
builder.Services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)
    .AddMicrosoftIdentityWebApp(builder.Configuration.GetSection("AzureAd"))
    .EnableTokenAcquisitionToCallDownstreamApi()
    .AddInMemoryTokenCaches();

// Runner API keys (Authorization: Bearer ser_…), issued on the Runner Keys page. The scheme is only named by the
// RunnerApi policy, so a runner key is never evaluated on pages, MCP or any other endpoint.
builder.Services.AddAuthentication()
    .AddScheme<RunnerKeyAuthenticationOptions, RunnerKeyAuthenticationHandler>(RunnerKeyDefaults.Scheme, _ => { });

// Per-user API keys for the MCP endpoint
builder.Services.AddAuthentication()
    .AddScheme<ApiKeyAuthenticationOptions, ApiKeyAuthenticationHandler>(ApiKeyDefaults.Scheme, _ => { });

// Require authentication for all pages by default; use [AllowAnonymous] to opt out
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();

    options.AddPolicy(RunnerKeyDefaults.Policy, policy =>
        policy.AddAuthenticationSchemes(RunnerKeyDefaults.Scheme)
              .RequireAuthenticatedUser()
              .RequireClaim(RunnerKeyDefaults.RunnerIdClaim));

    options.AddPolicy(ApiKeyDefaults.Policy, policy =>
        policy.AddAuthenticationSchemes(ApiKeyDefaults.Scheme)
              .RequireAuthenticatedUser());
});

// Razor Pages are required for the Microsoft Identity login/logout UI
builder.Services.AddRazorPages()
    .AddMicrosoftIdentityUI();

builder.Services.Configure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme, options =>
{
    options.Events.OnRedirectToLogin = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/hubs") || context.Request.Path.StartsWithSegments("/mcp"))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };

    options.Events.OnRedirectToAccessDenied = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/hubs") || context.Request.Path.StartsWithSegments("/mcp"))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
});

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddMudServices();

// Pause open Blazor circuits gracefully when the app stops (ASP.NET Core 11 Circuit.RequestCircuitPauseAsync).
builder.Services.AddSingleton<CircuitShutdownPauser>();
builder.Services.AddScoped<CircuitHandler, CircuitTrackingHandler>();

// Expose authentication state to Blazor components
builder.Services.AddCascadingAuthenticationState();

// HandBrake CLI integration
builder.Services.Configure<HandBrakeOptions>(builder.Configuration.GetSection("HandBrake"));
builder.Services.PostConfigure<HandBrakeOptions>(o => o.ContentRootPath = builder.Environment.ContentRootPath);
builder.Services.AddSingleton<IProcessRunner, ProcessRunner>();
builder.Services.AddSingleton<IScanCacheProvider, EfCoreScanCacheProvider>();
builder.Services.AddSingleton<IHandBrakeService, HandBrakeService>();

// Filesystem browsing
builder.Services.Configure<FilesystemOptions>(builder.Configuration.GetSection("Filesystem"));
builder.Services.AddSingleton<IFilesystemService, FilesystemService>();

// Data Protection: Jellyfin API keys / SFTP passwords in the database, sign-in cookies and runner credentials are
// encrypted with these keys. Without an explicit location ASP.NET Core keeps them inside the process or container,
// so every container update made the stored secrets unreadable. They live with the configure key ring
// (config/keys/) unless DataProtection:KeyPath says otherwise; the container image sets it to /app/keys (its own volume) because
// the mounted config folder is usually not writable by the container's app user.
var dataProtectionKeyPath = builder.Configuration["DataProtection:KeyPath"];
builder.Services.AddDataProtection()
    .SetApplicationName("Sannel.Encoding.Manager.Web")
    .PersistKeysToFileSystem(new DirectoryInfo(
        string.IsNullOrWhiteSpace(dataProtectionKeyPath)
            ? Sannel.Encoding.Manager.Web.Features.Configuration.ConfigProtector.KeyDirectory
            : dataProtectionKeyPath));

// Database (Entity Framework Core — SQLite or PostgreSQL)
// AddDbContextFactory registers both IDbContextFactory<AppDbContext> (singleton) and AppDbContext (scoped),
// which allows transient services such as TvdbService to safely create short-lived contexts via the factory.
builder.Services.Configure<DatabaseOptions>(builder.Configuration.GetSection("Database"));
var dbOptions = builder.Configuration.GetSection("Database").Get<DatabaseOptions>() ?? new DatabaseOptions();
builder.Services.AddDbContextFactory<AppDbContext>(options =>
{
    switch (dbOptions.Provider.ToLowerInvariant())
    {
        case "postgres":
        case "postgresql":
            options.UseNpgsql(dbOptions.ConnectionString,
                b => b.MigrationsAssembly("Sannel.Encoding.Manager.Migrations.Postgres"));
            break;
        default:
            // Ensure the directory exists for the SQLite database file
            var dataSource = dbOptions.ConnectionString
                .Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Trim())
                .FirstOrDefault(p => p.StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase))
                ?.Substring("Data Source=".Length)
                ?? "data/encoding.db";
            var dir = Path.GetDirectoryName(dataSource);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            options.UseSqlite(dbOptions.ConnectionString,
                b => b.MigrationsAssembly("Sannel.Encoding.Manager.Migrations.Sqlite"));
            break;
    }
});

// Application settings
builder.Services.AddScoped<ISettingsService, SettingsService>();

// Logging
builder.Logging.AddDBLogProvider();

// Encoding queue
builder.Services.Configure<QueueOptions>(builder.Configuration.GetSection("Queue"));
builder.Services.AddSingleton<QueueChangeNotifier>();
builder.Services.AddScoped<IEncodeQueueService, EncodeQueueService>();
builder.Services.AddScoped<Sannel.Encoding.Manager.Web.Features.Logging.Services.ILogQueryService, Sannel.Encoding.Manager.Web.Features.Logging.Services.LogQueryService>();
builder.Services.AddScoped<IPresetService, PresetService>();

// Disc work queue: scans, menu inspections and interlace probes run one disc at a time, one item at a time
builder.Services.AddSingleton<DiscWorkQueue>();
builder.Services.AddSingleton<IDiscWorkQueue>(sp => sp.GetRequiredService<DiscWorkQueue>());
builder.Services.AddHostedService<DiscWorkQueueWorker>();

// Shared encode-job submission (Scan page + MCP) and background disc scans
builder.Services.AddScoped<IEncodeJobSubmissionService, EncodeJobSubmissionService>();
builder.Services.AddSingleton<IBackgroundScanCoordinator, BackgroundScanCoordinator>();

// Disc menu inspection (runs the DiscMenu.Probe child process)
builder.Services.Configure<DiscMenuOptions>(builder.Configuration.GetSection("DiscMenu"));
builder.Services.PostConfigure<DiscMenuOptions>(o => o.ContentRootPath = builder.Environment.ContentRootPath);
builder.Services.AddSingleton<IDiscMenuProbeRunner, DiscMenuProbeRunner>();
builder.Services.AddSingleton<IDiscMenuService, DiscMenuService>();

// Interlace detection (DVD = interlaced; Blu-ray titles and media files probed with ffmpeg idet)
builder.Services.Configure<InterlaceOptions>(builder.Configuration.GetSection("Interlace"));
builder.Services.Configure<PresetDefaultsOptions>(builder.Configuration.GetSection("Presets"));
builder.Services.AddSingleton<InterlaceClassifier>();
builder.Services.AddSingleton<IFfmpegLocator, FfmpegLocator>();
builder.Services.AddSingleton<IInterlaceProbeService, InterlaceProbeService>();
builder.Services.AddSingleton<IInterlaceService, InterlaceService>();

// Output verification: encoded files are checked one at a time (length, then an ffmpeg error scan), moved from the
// output root into their category's folder (Anime / Anime Movies / Shows / Movies) on a library root, and re-encoded when bad
builder.Services.Configure<Sannel.Encoding.Manager.Web.Features.Verification.Options.VerificationOptions>(
    builder.Configuration.GetSection("Verification"));
builder.Services.AddSingleton<Sannel.Encoding.Manager.Web.Features.Verification.Services.IOutputFileVerifier,
    Sannel.Encoding.Manager.Web.Features.Verification.Services.OutputFileVerifier>();
builder.Services.AddSingleton<Sannel.Encoding.Manager.Web.Features.Verification.Services.IOutputFileMover,
    Sannel.Encoding.Manager.Web.Features.Verification.Services.OutputFileMover>();
builder.Services.AddSingleton<Sannel.Encoding.Manager.Web.Features.Verification.Services.ISourceLengthService,
    Sannel.Encoding.Manager.Web.Features.Verification.Services.SourceLengthService>();
builder.Services.AddSingleton<Sannel.Encoding.Manager.Web.Features.Verification.Services.IFreeSpaceProvider,
    Sannel.Encoding.Manager.Web.Features.Verification.Services.FreeSpaceProvider>();
builder.Services.AddSingleton<Sannel.Encoding.Manager.Web.Features.Verification.Services.ILibraryCategoryDetector,
    Sannel.Encoding.Manager.Web.Features.Verification.Services.LibraryCategoryDetector>();
builder.Services.AddSingleton<Sannel.Encoding.Manager.Web.Features.Verification.Services.ILibraryDestinationResolver,
    Sannel.Encoding.Manager.Web.Features.Verification.Services.LibraryDestinationResolver>();
builder.Services.AddSingleton<Sannel.Encoding.Manager.Web.Features.Verification.Services.IOutputVerificationService,
    Sannel.Encoding.Manager.Web.Features.Verification.Services.OutputVerificationService>();
builder.Services.AddHostedService<Sannel.Encoding.Manager.Web.Features.Verification.BackgroundServices.OutputVerificationWorker>();

// Runner job service
builder.Services.AddScoped<IRunnerJobService, RunnerJobService>();

// Runner management (web UI)
builder.Services.AddScoped<IRunnerManagementService, RunnerManagementService>();

// Runner API keys (Runner Keys page + RunnerKey authentication)
builder.Services.AddScoped<IRunnerKeyService, RunnerKeyService>();

// TheTVDB integration
builder.Services.Configure<TvdbOptions>(builder.Configuration.GetSection("Tvdb"));
builder.Services.AddHttpClient<ITvdbService, TvdbService>((sp, client) =>
{
    var options = sp.GetRequiredService<IOptions<TvdbOptions>>().Value;
    client.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
});

// OMDb integration for movies. Fall back to legacy "Imdb" config if present.
builder.Services.AddOptions<OmdbOptions>()
    .Configure<IConfiguration>((options, configuration) =>
    {
        configuration.GetSection("Omdb").Bind(options);

        if (string.IsNullOrWhiteSpace(options.ApiKey) && string.IsNullOrWhiteSpace(options.BaseUrl))
        {
            configuration.GetSection("Imdb").Bind(options);
        }
    });
builder.Services.AddHttpClient<IOmdbService, OmdbService>();

// Jellyfin integration
builder.Services.Configure<Sannel.Encoding.Manager.Web.Features.Jellyfin.Options.JellyfinOptions>(
    builder.Configuration.GetSection("Jellyfin"));
builder.Services.AddSingleton<Sannel.Encoding.Manager.Jellyfin.IJellyfinClientFactory,
    Sannel.Encoding.Manager.Jellyfin.JellyfinClientFactory>();
builder.Services.AddScoped<Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.JellyfinServerService>();
builder.Services.AddScoped<Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.IJellyfinServerService>(
    sp => sp.GetRequiredService<Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.JellyfinServerService>());
builder.Services.AddScoped<Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.IJellyfinSyncService,
    Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.JellyfinSyncService>();
builder.Services.AddScoped<Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.IJellyfinSftpService,
    Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.JellyfinSftpService>();
builder.Services.AddSingleton<Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.IJellyfinPathBuilder,
    Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.JellyfinPathBuilder>();
builder.Services.AddScoped<Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.IJellyfinEncodeService,
    Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.JellyfinEncodeService>();
builder.Services.AddScoped<Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.IJellyfinMetadataService,
    Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.JellyfinMetadataService>();
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.IJellyfinImageUploadTokens,
    Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.JellyfinImageUploadTokens>();
builder.Services.AddHostedService<Sannel.Encoding.Manager.Web.Features.Jellyfin.BackgroundServices.PlayStateSyncWorker>();
builder.Services.AddHostedService<Sannel.Encoding.Manager.Web.Features.Jellyfin.BackgroundServices.JellyfinUploadWorker>();
builder.Services.AddScoped<Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.IJellyfinMetadataSyncService,
    Sannel.Encoding.Manager.Web.Features.Jellyfin.Services.JellyfinMetadataSyncService>();
builder.Services.AddHostedService<Sannel.Encoding.Manager.Web.Features.Jellyfin.BackgroundServices.MetadataSyncWorker>();

// MVC Controllers for API endpoints
builder.Services.AddControllers();
builder.Services.AddSignalR();

// MCP server (AI clients authenticate with per-user API keys)
builder.Services.Configure<McpOptions>(builder.Configuration.GetSection("Mcp"));
var mcpOptions = builder.Configuration.GetSection("Mcp").Get<McpOptions>() ?? new McpOptions();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IUserApiKeyService, UserApiKeyService>();
builder.Services.AddSingleton<IForcedRescanLimiter, ForcedRescanLimiter>();
builder.Services.AddScoped<McpCaller>();
builder.Services.AddScoped<McpQueueRequestBuilder>();
if (mcpOptions.Enabled)
{
    var mcpJson = new JsonSerializerOptions(McpJsonUtilities.DefaultOptions);
    mcpJson.Converters.Add(new JsonStringEnumConverter());
    builder.Services.AddMcpServer(options =>
        {
            options.ServerInfo = new Implementation
            {
                Name = mcpOptions.ServerName,
                Title = "Sannel Encoding Manager",
                Version = typeof(Program).Assembly.GetName().Version?.ToString() ?? "1.0.0",
            };
            options.ServerInstructions = McpServerInstructions.Text;
        })
        .WithHttpTransport(options => options.Stateless = true)
        .WithTools<FilesystemTools>(mcpJson)
        .WithTools<ScanTools>(mcpJson)
        .WithTools<MetadataTools>(mcpJson)
        .WithTools<PresetTools>(mcpJson)
        .WithTools<QueueTools>(mcpJson)
        .WithTools<DiscMenuTools>(mcpJson)
        .WithTools<JellyfinTools>(mcpJson)
        .WithTools<JellyfinEncodeTools>(mcpJson)
        .WithTools<RunnerTools>(mcpJson)
        .WithTools<SettingsTools>(mcpJson)
        .WithTools<LogTools>(mcpJson);
}

var app = builder.Build();

static void TryLogCrash(IServiceProvider services, Exception? ex, string category)
{
	Console.Error.WriteLine($"[CRASH] {category}: {ex}");
	try
	{
		var factory = services.GetRequiredService<IDbContextFactory<AppDbContext>>();
		using var ctx = factory.CreateDbContext();
		ctx.LogEntries.Add(new LogEntry
		{
			Level = "Critical",
			Category = category,
			Message = ex?.Message ?? "Unhandled exception",
			Exception = ex?.ToString(),
			Source = "Server",
		});
		ctx.SaveChanges();
	}
	catch { }
}

AppDomain.CurrentDomain.UnhandledException += (_, args) =>
	TryLogCrash(app.Services, args.ExceptionObject as Exception, "AppDomain.UnhandledException");

TaskScheduler.UnobservedTaskException += (_, args) =>
{
	args.SetObserved();
	TryLogCrash(app.Services, args.Exception, "TaskScheduler.UnobservedTaskException");
};

// Apply any pending EF Core migrations automatically on startup
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseWhen(
	context => !context.Request.Path.StartsWithSegments("/api") && !context.Request.Path.StartsWithSegments("/hubs") && !context.Request.Path.StartsWithSegments("/mcp"),
	branch => branch.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));
app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorPages(); // Microsoft Identity login/logout endpoints
app.MapControllers(); // API controllers
app.MapHub<QueueHub>("/hubs/queue");
if (mcpOptions.Enabled)
{
    app.MapMcp("/mcp").RequireAuthorization(ApiKeyDefaults.Policy);
}

// Liveness check for nginx / container health checks: anonymous and short-circuited (skips the rest of the pipeline).
app.MapGet("/health", [ShortCircuit] () => "Healthy").AllowAnonymous();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode(options =>
        // Stateful reconnect: a circuit survives a brief network drop (e.g. through nginx) without losing its state.
        options.ConfigureConnection = connection => connection.AllowStatefulReconnects = true);

await app.RunAsync();

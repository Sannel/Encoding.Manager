using Microsoft.Extensions.Logging.EventLog;
using Microsoft.Extensions.Options;
using Sannel.Encoding.Manager.HandBrake;
using Sannel.Encoding.Runner;
using Sannel.Encoding.Runner.Features.Configuration;
using Sannel.Encoding.Runner.Features.Logging.Services;
using Sannel.Encoding.Runner.Features.Runner.Options;
using Sannel.Encoding.Runner.Features.Runner.Services;

var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.1";
Console.WriteLine($"Sannel Encoding Runner v{version}");

// Handle the 'configure' subcommand before building the host.
if (args.Length > 0 && args[0].Equals("configure", StringComparison.OrdinalIgnoreCase))
{
	ConfigureCommand.Run();
	return;
}

var builder = Host.CreateApplicationBuilder(args);

if (OperatingSystem.IsWindows())
{
	builder.Services.AddWindowsService();
}

if (OperatingSystem.IsLinux())
{
	builder.Services.AddSystemd();
}

// Configure Event Log logging on Windows (only logs errors and above)
if (OperatingSystem.IsWindows())
{
	builder.Logging.AddEventLog(eventLogSettings =>
	{
		eventLogSettings?.SourceName = "Sannel Encoding Runner";
		eventLogSettings?.LogName = "Application";
	});
	// Filter to only Error and Critical level messages for Event Log
	builder.Logging.AddFilter("Microsoft.Extensions.Logging.EventLog.EventLogLoggerProvider", LogLevel.Warning);
}

// Encrypted config overlay — loaded after appsettings.json so it takes precedence.
// Values prefixed with "enc:" are transparently decrypted at startup.
// Add config/appsettings.json to .gitignore — it may contain secrets.
builder.Configuration.AddEncryptedJsonFile(ConfigureCommand.ConfigFilePath, optional: true);

// Options
builder.Services.Configure<RunnerOptions>(builder.Configuration.GetSection("Runner"));
builder.Services.Configure<HandBrakeOptions>(builder.Configuration.GetSection("HandBrake"));
builder.Services.PostConfigure<HandBrakeOptions>(o => o.ContentRootPath = AppContext.BaseDirectory);
builder.Services.Configure<FilesystemOptions>(builder.Configuration.GetSection("Filesystem"));

// HandBrake services
builder.Services.AddSingleton<IProcessRunner, ProcessRunner>();
builder.Services.AddSingleton<IScanCacheProvider, NoOpScanCacheProvider>();
builder.Services.AddSingleton<IHandBrakeService, HandBrakeService>();

// Runner services
builder.Services.AddSingleton<PathNormalizer>();
// Every request to the server carries the runner API key (Authorization: Bearer ser_…). The header is redacted from
// HttpClient logging so the key never reaches a log, whatever the log level.
builder.Services.AddTransient<RunnerApiKeyHandler>();
builder.Services.AddHttpClient<IRunnerApiClient, RunnerApiClient>()
	.AddHttpMessageHandler<RunnerApiKeyHandler>()
	.RedactLoggedHeaders(["Authorization"]);
builder.Services.AddHttpClient(nameof(IRunnerApiClient), (sp, client) =>
{
	var runnerOpts = sp.GetRequiredService<IOptions<RunnerOptions>>().Value;
	var baseUrl = runnerOpts.ServiceBaseUrl?.Trim().TrimEnd('/') + "/";
	client.BaseAddress = new Uri(baseUrl);
}).AddHttpMessageHandler<RunnerApiKeyHandler>()
	.RedactLoggedHeaders(["Authorization"]);

// Remote log shipping to server. The server records entries under the runner the key belongs to, so the source sent
// here is only a placeholder.
builder.Services.AddSingleton<ILoggerProvider>(sp =>
	new RemoteLoggerProvider(sp.GetRequiredService<IHttpClientFactory>(), "runner"));

// Worker
builder.Services.AddHostedService<EncodingWorkerService>();

var host = builder.Build();

var startupLogger = host.Services.GetRequiredService<ILoggerFactory>()
	.CreateLogger("Sannel.Encoding.Runner.Startup");
var configuration = host.Services.GetRequiredService<IConfiguration>();

var tenantId = configuration["AzureAd:TenantId"]?.Trim();
var clientId = configuration["AzureAd:ClientId"]?.Trim();
var clientSecret = configuration["AzureAd:ClientSecret"]?.Trim();
var configuredScope = configuration["AzureAd:Scope"]?.Trim();

if (!IsConfigured(tenantId))
{
	startupLogger.LogWarning("AzureAd:TenantId is not configured. Token acquisition will fail.");
}

if (!IsConfigured(clientId))
{
	startupLogger.LogWarning("AzureAd:ClientId is not configured. Token acquisition will fail.");
}

if (!IsConfigured(clientSecret))
{
	startupLogger.LogWarning("AzureAd:ClientSecret is not configured. Token acquisition will fail.");
}

if (string.IsNullOrWhiteSpace(configuredScope))
{
	if (IsConfigured(clientId))
	{
		startupLogger.LogWarning(
			"AzureAd:Scope is not configured. Runner will fall back to scope 'api://{ClientId}/.default'. Configure AzureAd:Scope explicitly to avoid audience mismatch.",
			clientId);
	}
	else
	{
		startupLogger.LogWarning(
			"AzureAd:Scope is not configured and AzureAd:ClientId is missing. Token acquisition will fail until Azure AD settings are configured.");
	}
}

static bool IsConfigured(string? value) =>
	!string.IsNullOrWhiteSpace(value)
	&& !value.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase);

host.Run();

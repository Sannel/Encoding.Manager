using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Sannel.Encoding.Manager.Web.Tests.Features.RunnerKeys;

/// <summary>
/// Runs the real web app (Program.cs) against a throw-away SQLite database. User sign-in (OpenID Connect) gets a fixed
/// discovery document so challenges redirect without contacting Entra ID.
/// </summary>
public sealed class ServerFactory : WebApplicationFactory<Program>
{
	private readonly string _directory = Path.Combine(Path.GetTempPath(), "sem-web-tests-" + Guid.NewGuid().ToString("N"));

	protected override void ConfigureWebHost(IWebHostBuilder builder)
	{
		Directory.CreateDirectory(this._directory);
		builder.UseEnvironment("Testing");
		builder.UseSetting("Database:Provider", "sqlite");
		builder.UseSetting("Database:ConnectionString", $"Data Source={Path.Combine(this._directory, "test.db")}");
		builder.UseSetting("AzureAd:Instance", "https://login.example.test/");
		builder.UseSetting("AzureAd:Domain", "example.test");
		builder.UseSetting("AzureAd:TenantId", "11111111-1111-1111-1111-111111111111");
		builder.UseSetting("AzureAd:ClientId", "22222222-2222-2222-2222-222222222222");
		builder.UseSetting("AzureAd:ClientSecret", "test-secret");
		builder.UseSetting("Mcp:Enabled", "true");
		builder.UseSetting("HandBrake:ScanOutputPath", Path.Combine(this._directory, "scans"));
		builder.UseSetting("DiscMenu:OutputPath", Path.Combine(this._directory, "menus"));
		builder.ConfigureTestServices(services =>
			services.PostConfigure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, options =>
			{
				var configuration = new OpenIdConnectConfiguration
				{
					Issuer = "https://login.example.test/",
					AuthorizationEndpoint = "https://login.example.test/authorize",
					TokenEndpoint = "https://login.example.test/token",
				};
				options.Configuration = configuration;
				options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
			}));
	}

	protected override void Dispose(bool disposing)
	{
		base.Dispose(disposing);
		if (disposing)
		{
			try
			{
				Directory.Delete(this._directory, recursive: true);
			}
			catch (IOException)
			{
				// The SQLite file can still be locked briefly; it is in the temp folder.
			}
		}
	}
}

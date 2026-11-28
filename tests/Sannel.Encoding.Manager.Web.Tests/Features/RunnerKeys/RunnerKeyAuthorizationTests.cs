using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.Mcp.Services;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.RunnerKeys.Dto;
using Sannel.Encoding.Manager.Web.Features.RunnerKeys.Services;
using Sannel.Encoding.Manager.Web.Tests.Features.Configuration;

namespace Sannel.Encoding.Manager.Web.Tests.Features.RunnerKeys;

/// <summary>
/// End-to-end checks against the real app: a runner key works only on the runner endpoints, only for its own runner,
/// and nothing else authenticates there. Shares a collection with tests that write the app's config file.
/// </summary>
[Collection(nameof(DecryptCommandTests))]
public sealed class RunnerKeyAuthorizationTests : IClassFixture<ServerFactory>
{
	private readonly ServerFactory _factory;

	public RunnerKeyAuthorizationTests(ServerFactory factory) => this._factory = factory;

	[Fact]
	public async Task RunnerKeyIdentifiesTheRunner()
	{
		var runner = await this.CreateRunnerAsync();
		using var client = this.Client(runner.Key);

		var me = await client.GetFromJsonAsync<MeResponse>("api/runner/me");

		Assert.NotNull(me);
		Assert.Equal(runner.RunnerName, me.Name);
		Assert.True(me.IsEnabled);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("ser_not-a-real-key")]
	[InlineData("eyJhbGciOiJSUzI1NiJ9.e30.c2ln")]
	public async Task RunnerEndpointsRejectMissingOrForeignCredentials(string? token)
	{
		using var client = this.Client(token);

		var response = await client.GetAsync("api/runner/me");

		Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
		Assert.Contains("realm=\"runner\"", response.Headers.WwwAuthenticate.ToString());
	}

	[Fact]
	public async Task McpKeyIsNotAcceptedOnRunnerEndpoints()
	{
		using var scope = this._factory.Services.CreateScope();
		var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("oid", Guid.NewGuid().ToString()), new Claim("name", "Test User")], "test"));
		var mcpKey = await scope.ServiceProvider.GetRequiredService<IUserApiKeyService>().CreateOrRotateAsync(user);
		using var client = this.Client(mcpKey.Key);

		var response = await client.PostAsync("api/runner/claim-next", content: null);

		Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
	}

	[Fact]
	public async Task RevokedAndRotatedKeysStopWorking()
	{
		var runner = await this.CreateRunnerAsync();
		using var scope = this._factory.Services.CreateScope();
		var keys = scope.ServiceProvider.GetRequiredService<IRunnerKeyService>();

		var rotated = await keys.RotateAsync(runner.RunnerId, new ClaimsPrincipal());
		using (var oldClient = this.Client(runner.Key))
		{
			Assert.Equal(HttpStatusCode.Unauthorized, (await oldClient.GetAsync("api/runner/me")).StatusCode);
		}

		using (var newClient = this.Client(rotated.Key))
		{
			Assert.Equal(HttpStatusCode.OK, (await newClient.GetAsync("api/runner/me")).StatusCode);
			await keys.RevokeAsync(runner.RunnerId);
			Assert.Equal(HttpStatusCode.Unauthorized, (await newClient.GetAsync("api/runner/me")).StatusCode);
		}
	}

	[Theory]
	[InlineData("GET", "/")]
	[InlineData("GET", "/runner-keys")]
	[InlineData("GET", "/api/filesystem/configured-directories")]
	[InlineData("GET", "/api/jellyfin/servers/00000000-0000-0000-0000-000000000001/destination-roots")]
	[InlineData("POST", "/hubs/queue/negotiate?negotiateVersion=1")]
	[InlineData("POST", "/mcp")]
	public async Task RunnerKeyIsRejectedEverywhereElse(string method, string path)
	{
		var runner = await this.CreateRunnerAsync();
		using var client = this.Client(runner.Key);

		var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

		// Pages, other APIs and the UI hub challenge with user sign-in (302); MCP rejects non-MCP keys (401).
		Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Redirect, HttpStatusCode.Unauthorized });
	}

	[Fact]
	public async Task RunnerCannotTouchAnotherRunnersJob()
	{
		var mine = await this.CreateRunnerAsync();
		var other = await this.CreateRunnerAsync();
		var otherJob = await this.AddJobAsync(other.RunnerName);
		var myJob = await this.AddJobAsync(mine.RunnerName);
		using var client = this.Client(mine.Key);

		var foreignUpdate = await client.PutAsJsonAsync($"api/runner/items/{otherJob}/status", new { Status = "Failed", Error = "spoofed" });
		var foreignCancel = await client.GetAsync($"api/runner/jobs/{otherJob}/cancel-requested");
		var ownUpdate = await client.PutAsJsonAsync($"api/runner/items/{myJob}/status", new { Status = "Encoding", ProgressPercent = 10 });

		Assert.Equal(HttpStatusCode.Forbidden, foreignUpdate.StatusCode);
		Assert.Equal(HttpStatusCode.Forbidden, foreignCancel.StatusCode);
		Assert.Equal(HttpStatusCode.OK, ownUpdate.StatusCode);
		await using var ctx = await this.DbAsync();
		Assert.Equal("Encoding", (await ctx.EncodeQueueItems.AsNoTracking().SingleAsync(i => i.Id == otherJob)).Status);
		Assert.Equal(10, (await ctx.EncodeQueueItems.AsNoTracking().SingleAsync(i => i.Id == myJob)).ProgressPercent);
	}

	[Fact]
	public async Task DisabledRunnerGetsNoWork()
	{
		var runner = await this.CreateRunnerAsync();
		await using (var ctx = await this.DbAsync())
		{
			await ctx.Runners.Where(r => r.Id == runner.RunnerId).ExecuteUpdateAsync(s => s.SetProperty(r => r.IsEnabled, false));
		}

		await this.AddJobAsync(runnerName: null, status: "Queued");
		using var client = this.Client(runner.Key);

		var response = await client.PostAsync("api/runner/claim-next", content: null);

		Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
	}

	[Fact]
	public async Task LogSourceComesFromTheKey()
	{
		var runner = await this.CreateRunnerAsync();
		using var client = this.Client(runner.Key);
		var marker = Guid.NewGuid().ToString("N");

		var response = await client.PostAsJsonAsync("api/logs/ingest", new
		{
			Source = "spoofed-runner",
			Entries = new[] { new { Timestamp = DateTimeOffset.UtcNow, Level = "Warning", Category = "Test", Message = marker } },
		});

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		await using var ctx = await this.DbAsync();
		var entry = await ctx.LogEntries.AsNoTracking().SingleAsync(e => e.Message == marker);
		Assert.Equal(runner.RunnerName, entry.Source);
	}

	private HttpClient Client(string? bearer)
	{
		var client = this._factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
		if (bearer is not null)
		{
			client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
		}

		return client;
	}

	private async Task<GeneratedRunnerKey> CreateRunnerAsync()
	{
		using var scope = this._factory.Services.CreateScope();
		return await scope.ServiceProvider.GetRequiredService<IRunnerKeyService>()
			.CreateRunnerAsync("runner-" + Guid.NewGuid().ToString("N")[..8], new ClaimsPrincipal());
	}

	private async Task<Guid> AddJobAsync(string? runnerName, string status = "Encoding")
	{
		await using var ctx = await this.DbAsync();
		var item = new EncodeQueueItem { DiscPath = "discs/test", Status = status, RunnerName = runnerName, SortOrder = -1 };
		ctx.EncodeQueueItems.Add(item);
		await ctx.SaveChangesAsync();
		return item.Id;
	}

	private Task<AppDbContext> DbAsync() =>
		this._factory.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();

	private sealed record MeResponse(string Name, bool IsEnabled);
}

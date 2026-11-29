using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Sannel.Encoding.Manager.Jellyfin;
using Sannel.Encoding.Manager.Jellyfin.Dto;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Entities;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Jellyfin;

public sealed class JellyfinMetadataServiceTests : IDisposable
{
	private static readonly JellyfinChangeAuthor Author = new("Adam", "oid-1", "MCP");

	private readonly SqliteConnection _connection = new("Data Source=:memory:");
	private readonly IDbContextFactory<AppDbContext> _dbFactory;
	private readonly IDataProtectionProvider _protection = new EphemeralDataProtectionProvider();
	private readonly IJellyfinClient _client = Substitute.For<IJellyfinClient>();
	private readonly IJellyfinClientFactory _clientFactory = Substitute.For<IJellyfinClientFactory>();
	private readonly JellyfinServerService _servers;
	private JellyfinServer _server = default!;

	public JellyfinMetadataServiceTests()
	{
		this._connection.Open();
		this._dbFactory = new TestDbFactory(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(this._connection).Options);
		using (var ctx = this._dbFactory.CreateDbContext())
		{
			ctx.Database.EnsureCreated();
		}

		this._servers = new JellyfinServerService(this._dbFactory, this._protection);
		this._clientFactory.CreateClient(Arg.Any<string>(), Arg.Any<string>()).Returns(this._client);
		this._client.GetUsersAsync(Arg.Any<CancellationToken>()).Returns(
		[
			new JellyfinUser { Id = "viewer", Policy = new JellyfinUserPolicy() },
			new JellyfinUser { Id = "admin-1", Policy = new JellyfinUserPolicy { IsAdministrator = true } },
		]);
	}

	private async Task<JellyfinMetadataService> CreateAsync()
	{
		this._server = await this._servers.CreateServerAsync(new JellyfinServerDto
		{
			Name = "Living Room",
			BaseUrl = "http://jellyfin:8096",
			ApiKey = "secret-key",
		}, TestContext.Current.CancellationToken);
		return new JellyfinMetadataService(this._dbFactory, this._servers, this._clientFactory, NullLogger<JellyfinMetadataService>.Instance);
	}

	private static JsonObject Movie() => new()
	{
		["Id"] = "a1b2",
		["Name"] = "Addams Family",
		["Type"] = "Movie",
		["Overview"] = "Old",
		["Genres"] = new JsonArray("Comedy"),
		["MediaStreams"] = new JsonArray(new JsonObject { ["Codec"] = "av1" }),
	};

	[Fact]
	public async Task UpdateSendsTheWholeItemWithTheChangeAndLogsIt()
	{
		var service = await this.CreateAsync();
		this._client.GetItemJsonAsync("a1b2", "admin-1", Arg.Any<CancellationToken>()).Returns(Movie());
		JsonObject? sent = null;
		await this._client.UpdateItemJsonAsync("a1b2", Arg.Do<JsonObject>(o => sent = o), Arg.Any<CancellationToken>());

		var result = await service.UpdateItemAsync("living room", "a1b2", new JellyfinItemChanges { Name = "The Addams Family" }, Author, TestContext.Current.CancellationToken);

		this._clientFactory.Received().CreateClient("http://jellyfin:8096", "secret-key");
		Assert.NotNull(sent);
		Assert.Equal("The Addams Family", sent["Name"]!.GetValue<string>());
		Assert.Equal("av1", sent["MediaStreams"]![0]!["Codec"]!.GetValue<string>());
		Assert.Equal("Old", sent["Overview"]!.GetValue<string>());

		var change = Assert.Single(result.Changes);
		Assert.Equal("Name", change.Field);
		Assert.NotNull(result.ChangeLogId);

		var log = Assert.Single(await service.GetChangesAsync(null, null, 0, 10, TestContext.Current.CancellationToken));
		Assert.Equal(result.ChangeLogId, log.Id);
		Assert.Equal("Update", log.Action);
		Assert.Equal("a1b2", log.ItemId);
		Assert.Equal("The Addams Family", log.ItemName);
		Assert.Equal("Living Room", log.ServerName);
		Assert.Equal("Adam", log.ChangedBy);
		Assert.Equal("MCP", log.Via);
		var details = JsonNode.Parse(log.DetailsJson)!.AsArray().Single()!;
		Assert.Equal("Addams Family", details["oldValue"]!.GetValue<string>());
		Assert.Equal("The Addams Family", details["newValue"]!.GetValue<string>());
	}

	[Fact]
	public async Task AnEditThatChangesNothingIsNotSavedOrLogged()
	{
		var service = await this.CreateAsync();
		this._client.GetItemJsonAsync("a1b2", "admin-1", Arg.Any<CancellationToken>()).Returns(Movie());

		var result = await service.UpdateItemAsync(this._server.Id.ToString(), "a1b2", new JellyfinItemChanges { Name = "Addams Family" }, Author, TestContext.Current.CancellationToken);

		Assert.Empty(result.Changes);
		Assert.Null(result.ChangeLogId);
		await this._client.DidNotReceive().UpdateItemJsonAsync(Arg.Any<string>(), Arg.Any<JsonObject>(), Arg.Any<CancellationToken>());
		Assert.Empty(await service.GetChangesAsync(null, null, 0, 10, TestContext.Current.CancellationToken));
	}

	[Fact]
	public async Task InvalidChangesAreRejectedWithoutSaving()
	{
		var service = await this.CreateAsync();
		this._client.GetItemJsonAsync("a1b2", "admin-1", Arg.Any<CancellationToken>()).Returns(Movie());

		var ex = await Assert.ThrowsAsync<JellyfinMetadataException>(() =>
			service.UpdateItemAsync("Living Room", "a1b2", new JellyfinItemChanges { PremiereDate = "soon" }, Author, TestContext.Current.CancellationToken));

		Assert.Contains("PremiereDate", ex.Message);
		await this._client.DidNotReceive().UpdateItemJsonAsync(Arg.Any<string>(), Arg.Any<JsonObject>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task UnknownServersListTheConfiguredOnes()
	{
		var service = await this.CreateAsync();

		var ex = await Assert.ThrowsAsync<JellyfinMetadataException>(() => service.ResolveServerAsync("Bedroom", TestContext.Current.CancellationToken));

		Assert.Contains("Living Room", ex.Message);
	}

	[Fact]
	public async Task AKeyThatCanNoLongerBeDecryptedSaysToReEnterIt()
	{
		var service = await this.CreateAsync();
		await using (var ctx = await this._dbFactory.CreateDbContextAsync(TestContext.Current.CancellationToken))
		{
			// Simulates a key saved with encryption keys that are gone (e.g. lost in a container update).
			var row = await ctx.JellyfinServers.SingleAsync(TestContext.Current.CancellationToken);
			row.ApiKey = new EphemeralDataProtectionProvider().CreateProtector("Jellyfin.Credentials").Protect("old");
			await ctx.SaveChangesAsync(TestContext.Current.CancellationToken);
		}

		var ex = await Assert.ThrowsAsync<JellyfinMetadataException>(() => service.GetItemAsync("Living Room", "a1b2", TestContext.Current.CancellationToken));

		Assert.Contains("Re-enter the API key", ex.Message);
	}

	[Fact]
	public async Task EpisodesCannotBeSearchedAtTheProviders()
	{
		var service = await this.CreateAsync();
		var episode = Movie();
		episode["Type"] = "Episode";
		this._client.GetItemJsonAsync("a1b2", "admin-1", Arg.Any<CancellationToken>()).Returns(episode);

		var ex = await Assert.ThrowsAsync<JellyfinMetadataException>(() =>
			service.RemoteSearchAsync("Living Room", "a1b2", null, null, null, null, TestContext.Current.CancellationToken));

		Assert.Contains("episodes", ex.Message);
		await this._client.DidNotReceive().RemoteSearchAsync(Arg.Any<string>(), Arg.Any<JsonObject>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ApplyingAMatchSendsItsProviderIdsAndLogsThePreviousOnes()
	{
		var service = await this.CreateAsync();
		var item = Movie();
		item["ProviderIds"] = new JsonObject { ["Tmdb"] = "1" };
		this._client.GetItemJsonAsync("a1b2", "admin-1", Arg.Any<CancellationToken>()).Returns(item);
		JsonObject? applied = null;
		await this._client.ApplyRemoteSearchResultAsync("a1b2", Arg.Do<JsonObject>(o => applied = o), false, Arg.Any<CancellationToken>());

		await service.ApplyRemoteMatchAsync("Living Room", "a1b2", new Dictionary<string, string> { ["Tmdb"] = "2907" }, "The Addams Family", 1991, "TheMovieDb", false, Author, TestContext.Current.CancellationToken);

		Assert.Equal("2907", applied!["ProviderIds"]!["Tmdb"]!.GetValue<string>());
		Assert.Equal(1991, applied["ProductionYear"]!.GetValue<int>());
		var log = Assert.Single(await service.GetChangesAsync(this._server.Id, "a1b2", 0, 10, TestContext.Current.CancellationToken));
		Assert.Equal("ApplyRemoteMatch", log.Action);
		Assert.Equal("1", JsonNode.Parse(log.DetailsJson)!["previousProviderIds"]!["Tmdb"]!.GetValue<string>());
	}

	[Fact]
	public async Task RefreshModesAreValidated()
	{
		var service = await this.CreateAsync();

		await Assert.ThrowsAsync<JellyfinMetadataException>(() =>
			service.RefreshItemAsync("Living Room", "a1b2", "Everything", "Default", false, false, Author, TestContext.Current.CancellationToken));
	}

	[Fact]
	public async Task JellyfinErrorsComeBackReadable()
	{
		var service = await this.CreateAsync();
		this._client.GetItemJsonAsync("a1b2", "admin-1", Arg.Any<CancellationToken>())
			.Returns<JsonObject?>(_ => throw new HttpRequestException("Jellyfin returned 401 Unauthorized"));

		var ex = await Assert.ThrowsAsync<JellyfinMetadataException>(() => service.GetItemAsync("Living Room", "a1b2", TestContext.Current.CancellationToken));

		Assert.Equal("Living Room: Jellyfin returned 401 Unauthorized", ex.Message);
	}

	public void Dispose() => this._connection.Dispose();

	private sealed class TestDbFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
	{
		public AppDbContext CreateDbContext() => new(options);
	}
}

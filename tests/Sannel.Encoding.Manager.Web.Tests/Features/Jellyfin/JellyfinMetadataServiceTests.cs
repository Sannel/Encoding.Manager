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
	public async Task AddToCollectionAddsOnlyMissingItemsAndLogsIt()
	{
		var service = await this.CreateAsync();
		var ct = TestContext.Current.CancellationToken;
		this._client.GetItemJsonAsync("box1", "admin-1", Arg.Any<CancellationToken>())
			.Returns(new JsonObject { ["Id"] = "box1", ["Name"] = "Hallmark Christmas", ["Type"] = "BoxSet" });
		this._client.GetItemJsonAsync("m1", "admin-1", Arg.Any<CancellationToken>())
			.Returns(new JsonObject { ["Id"] = "m1", ["Name"] = "Finding Santa", ["Type"] = "Movie" });
		this._client.GetItemJsonAsync("m2", "admin-1", Arg.Any<CancellationToken>())
			.Returns(new JsonObject { ["Id"] = "m2", ["Name"] = "Holiday Date", ["Type"] = "Movie" });
		this._client.GetItemsJsonAsync(Arg.Is<GetItemsRequest>(r => r.ParentId == "box1" && r.Recursive), Arg.Any<CancellationToken>())
			.Returns(new JsonObject { ["Items"] = new JsonArray(new JsonObject { ["Id"] = "m2" }) });

		var result = await service.ChangeCollectionAsync("Living Room", "box1", ["m1", "m2", "m1"], add: true, Author, ct);

		await this._client.Received(1).AddToCollectionAsync("box1", Arg.Is<IEnumerable<string>>(ids => ids.SequenceEqual(new[] { "m1" })), Arg.Any<CancellationToken>());
		Assert.Equal("Finding Santa", Assert.Single(result.Changed).Value);
		Assert.Equal("m2", Assert.Single(result.Skipped).Key);
		Assert.NotNull(result.ChangeLogId);
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct);
		var entry = Assert.Single(ctx.JellyfinMetadataChanges);
		Assert.Equal("AddToCollection", entry.Action);
		Assert.Equal("box1", entry.ItemId);
		Assert.Contains("Finding Santa", entry.DetailsJson);
	}

	[Fact]
	public async Task CollectionChangesRefuseNonCollectionsAndUnknownItems()
	{
		var service = await this.CreateAsync();
		var ct = TestContext.Current.CancellationToken;
		this._client.GetItemJsonAsync("a1b2", "admin-1", Arg.Any<CancellationToken>()).Returns(Movie());
		this._client.GetItemJsonAsync("box1", "admin-1", Arg.Any<CancellationToken>())
			.Returns(new JsonObject { ["Id"] = "box1", ["Name"] = "Hallmark Christmas", ["Type"] = "BoxSet" });

		await Assert.ThrowsAsync<JellyfinMetadataException>(() => service.ChangeCollectionAsync("Living Room", "a1b2", ["box1"], true, Author, ct));
		await Assert.ThrowsAsync<JellyfinMetadataException>(() => service.ChangeCollectionAsync("Living Room", "box1", ["missing"], true, Author, ct));
		await Assert.ThrowsAsync<JellyfinMetadataException>(() => service.ChangeCollectionAsync("Living Room", "box1", [" "], false, Author, ct));

		await this._client.DidNotReceiveWithAnyArgs().AddToCollectionAsync(default!, default!, default);
		await this._client.DidNotReceiveWithAnyArgs().RemoveFromCollectionAsync(default!, default!, default);
	}

	[Fact]
	public async Task CreateCollectionChecksItemsCreatesItAndLogsIt()
	{
		var service = await this.CreateAsync();
		var ct = TestContext.Current.CancellationToken;
		this._client.GetItemsJsonAsync(Arg.Is<GetItemsRequest>(r => r.IncludeItemTypes == "BoxSet"), Arg.Any<CancellationToken>())
			.Returns(new JsonObject { ["Items"] = new JsonArray(new JsonObject { ["Id"] = "box1", ["Name"] = "Hallmark Christmas" }) });
		this._client.GetItemJsonAsync("m1", "admin-1", Arg.Any<CancellationToken>())
			.Returns(new JsonObject { ["Id"] = "m1", ["Name"] = "Snoopy, Come Home", ["Type"] = "Movie" });
		this._client.CreateCollectionAsync("Charlie Brown", Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>()).Returns("box2");

		var result = await service.CreateCollectionAsync("Living Room", " Charlie Brown ", ["m1", "m1"], Author, ct);

		await this._client.Received(1).CreateCollectionAsync("Charlie Brown", Arg.Is<IEnumerable<string>>(ids => ids.SequenceEqual(new[] { "m1" })), Arg.Any<CancellationToken>());
		Assert.Equal("box2", result.CollectionId);
		Assert.Equal("Snoopy, Come Home", Assert.Single(result.Items).Value);
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct);
		var entry = Assert.Single(ctx.JellyfinMetadataChanges);
		Assert.Equal("CreateCollection", entry.Action);
		Assert.Equal("box2", entry.ItemId);
	}

	[Fact]
	public async Task CreateCollectionRefusesDuplicateNamesAndUnknownItems()
	{
		var service = await this.CreateAsync();
		var ct = TestContext.Current.CancellationToken;
		this._client.GetItemsJsonAsync(Arg.Is<GetItemsRequest>(r => r.IncludeItemTypes == "BoxSet"), Arg.Any<CancellationToken>())
			.Returns(new JsonObject { ["Items"] = new JsonArray(new JsonObject { ["Id"] = "box1", ["Name"] = "Hallmark Christmas" }) });

		await Assert.ThrowsAsync<JellyfinMetadataException>(() => service.CreateCollectionAsync("Living Room", "hallmark christmas", [], Author, ct));
		await Assert.ThrowsAsync<JellyfinMetadataException>(() => service.CreateCollectionAsync("Living Room", "Peanuts", ["missing"], Author, ct));
		await Assert.ThrowsAsync<JellyfinMetadataException>(() => service.CreateCollectionAsync("Living Room", " ", [], Author, ct));

		await this._client.DidNotReceiveWithAnyArgs().CreateCollectionAsync(default!, default!, default);
	}

	private static JsonObject Playlist() => new() { ["Id"] = "pl1", ["Name"] = "Road Trip", ["Type"] = "Playlist" };

	private static JsonObject Entries(params (string EntryId, string Id, string Name)[] entries) => new()
	{
		["Items"] = new JsonArray(entries.Select(e => (JsonNode)new JsonObject { ["PlaylistItemId"] = e.EntryId, ["Id"] = e.Id, ["Name"] = e.Name }).ToArray()),
	};

	[Fact]
	public async Task CreatePlaylistIsOwnedByTheNamedUserAndLogged()
	{
		var service = await this.CreateAsync();
		var ct = TestContext.Current.CancellationToken;
		this._client.GetItemJsonAsync("m1", "admin-1", Arg.Any<CancellationToken>())
			.Returns(new JsonObject { ["Id"] = "m1", ["Name"] = "Elf", ["Type"] = "Movie" });
		JsonObject? sent = null;
		this._client.CreatePlaylistAsync(Arg.Do<JsonObject>(o => sent = o), Arg.Any<CancellationToken>()).Returns("pl9");

		var result = await service.CreatePlaylistAsync("Living Room", "Christmas", ["m1"], "VIEWER", false, Author, ct);

		Assert.Equal("pl9", result["PlaylistId"]!.GetValue<string>());
		Assert.Equal("viewer", sent!["UserId"]!.GetValue<string>());
		Assert.Equal("m1", sent["Ids"]![0]!.GetValue<string>());
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct);
		Assert.Equal("CreatePlaylist", Assert.Single(ctx.JellyfinMetadataChanges).Action);
	}

	[Fact]
	public async Task PlaylistsAreReadAsAUserWhoCanSeeThem()
	{
		var service = await this.CreateAsync();
		var ct = TestContext.Current.CancellationToken;
		this._client.GetItemJsonAsync("pl1", "viewer", Arg.Any<CancellationToken>()).Returns(Playlist());
		this._client.GetPlaylistItemsJsonAsync("pl1", "viewer", Arg.Any<CancellationToken>()).Returns(Entries(("e1", "m1", "Elf")));

		var result = await service.GetPlaylistItemsAsync("Living Room", "pl1", ct);

		await this._client.Received(1).GetPlaylistItemsJsonAsync("pl1", "viewer", Arg.Any<CancellationToken>());
		Assert.Equal("e1", result["Items"]![0]!["PlaylistItemId"]!.GetValue<string>());
	}

	[Fact]
	public async Task AddToPlaylistSkipsItemsAlreadyInIt()
	{
		var service = await this.CreateAsync();
		var ct = TestContext.Current.CancellationToken;
		this._client.GetItemJsonAsync("pl1", "admin-1", Arg.Any<CancellationToken>()).Returns(Playlist());
		this._client.GetItemJsonAsync("m1", "admin-1", Arg.Any<CancellationToken>()).Returns(new JsonObject { ["Id"] = "m1", ["Name"] = "Elf" });
		this._client.GetItemJsonAsync("m2", "admin-1", Arg.Any<CancellationToken>()).Returns(new JsonObject { ["Id"] = "m2", ["Name"] = "Home Alone" });
		this._client.GetPlaylistItemsJsonAsync("pl1", "admin-1", Arg.Any<CancellationToken>()).Returns(Entries(("e1", "m1", "Elf")));

		var result = await service.AddToPlaylistAsync("Living Room", "pl1", ["m1", "m2"], false, Author, ct);

		await this._client.Received(1).AddToPlaylistAsync("pl1", Arg.Is<IEnumerable<string>>(ids => ids.SequenceEqual(new[] { "m2" })), "admin-1", Arg.Any<CancellationToken>());
		Assert.Equal("m1", result["AlreadyInPlaylist"]![0]!["Id"]!.GetValue<string>());
		Assert.NotNull(result["ChangeLogId"]);
	}

	[Fact]
	public async Task MovingAPlaylistItemUsesItsEntryIdAndChecksTheIndex()
	{
		var service = await this.CreateAsync();
		var ct = TestContext.Current.CancellationToken;
		this._client.GetItemJsonAsync("pl1", "admin-1", Arg.Any<CancellationToken>()).Returns(Playlist());
		this._client.GetPlaylistItemsJsonAsync("pl1", "admin-1", Arg.Any<CancellationToken>())
			.Returns(Entries(("e1", "m1", "Elf"), ("e2", "m2", "Home Alone"), ("e3", "m1", "Elf")));

		var moved = await service.MovePlaylistItemAsync("Living Room", "pl1", "m2", 0, Author, ct);
		await Assert.ThrowsAsync<JellyfinMetadataException>(() => service.MovePlaylistItemAsync("Living Room", "pl1", "m1", 0, Author, ct));
		await Assert.ThrowsAsync<JellyfinMetadataException>(() => service.MovePlaylistItemAsync("Living Room", "pl1", "e3", 3, Author, ct));

		Assert.Equal(1, moved["From"]!.GetValue<int>());
		await this._client.Received(1).MovePlaylistItemAsync("pl1", "e2", 0, Arg.Any<CancellationToken>());
		await this._client.ReceivedWithAnyArgs(1).MovePlaylistItemAsync(default!, default!, default, default);
	}

	[Fact]
	public async Task NonPlaylistsAreRefused()
	{
		var service = await this.CreateAsync();
		this._client.GetItemJsonAsync("a1b2", "admin-1", Arg.Any<CancellationToken>()).Returns(Movie());

		await Assert.ThrowsAsync<JellyfinMetadataException>(() =>
			service.UpdatePlaylistAsync("Living Room", "a1b2", "New", null, Author, TestContext.Current.CancellationToken));

		await this._client.DidNotReceiveWithAnyArgs().UpdatePlaylistAsync(default!, default!, default);
	}

	[Fact]
	public async Task SetImageDownloadsItAndLogsThePreviousOne()
	{
		var service = await this.CreateAsync();
		var ct = TestContext.Current.CancellationToken;
		this._client.GetItemJsonAsync("a1b2", "admin-1", Arg.Any<CancellationToken>()).Returns(Movie());
		this._client.GetItemImagesJsonAsync("a1b2", Arg.Any<CancellationToken>())
			.Returns(new JsonArray(new JsonObject { ["ImageType"] = "Primary", ["ImageIndex"] = null, ["Path"] = "/old/poster.jpg" }));

		await service.SetImageFromUrlAsync("Living Room", "a1b2", "primary", "https://image.tmdb.org/p.jpg", Author, ct);

		await this._client.Received(1).DownloadRemoteImageAsync("a1b2", "Primary", "https://image.tmdb.org/p.jpg", Arg.Any<CancellationToken>());
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct);
		var entry = Assert.Single(ctx.JellyfinMetadataChanges);
		Assert.Equal("SetImage", entry.Action);
		Assert.Contains("/old/poster.jpg", entry.DetailsJson);
	}

	[Theory]
	[InlineData("Poster", "https://x/p.jpg")]
	[InlineData("Primary", "file:///etc/passwd")]
	[InlineData("Primary", "not a url")]
	public async Task SetImageRefusesUnknownTypesAndNonHttpUrls(string imageType, string url)
	{
		var service = await this.CreateAsync();

		await Assert.ThrowsAsync<JellyfinMetadataException>(() =>
			service.SetImageFromUrlAsync("Living Room", "a1b2", imageType, url, Author, TestContext.Current.CancellationToken));

		await this._client.DidNotReceiveWithAnyArgs().DownloadRemoteImageAsync(default!, default!, default!, default);
	}

	[Fact]
	public async Task UploadImageSendsItWithItsTypeAndLogsWhereItCameFrom()
	{
		var service = await this.CreateAsync();
		var ct = TestContext.Current.CancellationToken;
		this._client.GetItemJsonAsync("a1b2", "admin-1", Arg.Any<CancellationToken>()).Returns(Movie());
		this._client.GetItemImagesJsonAsync("a1b2", Arg.Any<CancellationToken>()).Returns([]);
		byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x01];

		await service.UploadImageAsync("Living Room", "a1b2", "primary", png, "Q:posters/a.png", Author, ct);

		await this._client.Received(1).UploadImageAsync("a1b2", "Primary", png, "image/png", Arg.Any<CancellationToken>());
		await using var ctx = await this._dbFactory.CreateDbContextAsync(ct);
		var entry = Assert.Single(ctx.JellyfinMetadataChanges);
		Assert.Equal("SetImage", entry.Action);
		Assert.Contains("Q:posters/a.png", entry.DetailsJson);
	}

	[Theory]
	[InlineData("Poster", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 })]
	[InlineData("Primary", new byte[] { 0x47, 0x49, 0x46, 0x38 })]
	[InlineData("Primary", new byte[0])]
	public async Task UploadImageRefusesUnknownTypesAndNonImages(string imageType, byte[] image)
	{
		var service = await this.CreateAsync();

		await Assert.ThrowsAsync<JellyfinMetadataException>(() =>
			service.UploadImageAsync("Living Room", "a1b2", imageType, image, "Q:x", Author, TestContext.Current.CancellationToken));

		await this._client.DidNotReceiveWithAnyArgs().UploadImageAsync(default!, default!, default!, default!, default);
	}

	[Theory]
	[InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xDB }, "image/jpeg")]
	[InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 1, 2, 3, 4, 0x57, 0x45, 0x42, 0x50 }, "image/webp")]
	[InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 1, 2, 3, 4, 0x57, 0x41, 0x56, 0x45 }, null)]
	public void DetectImageContentTypeReadsTheFileSignature(byte[] data, string? expected) =>
		Assert.Equal(expected, JellyfinMetadataService.DetectImageContentType(data));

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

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
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Jellyfin;

/// <summary>
/// Runs the metadata tools against a real, disposable Jellyfin server. Skipped unless JELLYFIN_TEST_URL and
/// JELLYFIN_TEST_API_KEY are set; the server needs a movie library with at least one movie. The test changes that
/// movie's metadata and puts it back, so never point it at a server you care about.
/// </summary>
public sealed class JellyfinMetadataIntegrationTests : IDisposable
{
	private static readonly string? Url = Environment.GetEnvironmentVariable("JELLYFIN_TEST_URL");
	private static readonly string? ApiKey = Environment.GetEnvironmentVariable("JELLYFIN_TEST_API_KEY");
	private static readonly JellyfinChangeAuthor Author = new("integration-test", null, "MCP");

	private readonly SqliteConnection _connection = new("Data Source=:memory:");

	public void Dispose() => this._connection.Dispose();

	[Fact]
	public async Task EditsRoundTripWithoutLosingOtherMetadata()
	{
		Assert.SkipWhen(string.IsNullOrEmpty(Url) || string.IsNullOrEmpty(ApiKey), "Set JELLYFIN_TEST_URL and JELLYFIN_TEST_API_KEY to run against a disposable Jellyfin server.");
		var ct = TestContext.Current.CancellationToken;
		var service = await this.CreateServiceAsync(ct);

		var search = await service.SearchItemsAsync("test", new GetItemsRequest { IncludeItemTypes = "Movie", Limit = 1 }, ct);
		var movieId = search["Items"]!.AsArray().First()!["Id"]!.GetValue<string>();
		var client = new JellyfinClientFactory(Substitute.For<IHttpClientFactory>()).CreateClient(Url!, ApiKey!);
		var adminId = (await client.GetUsersAsync(ct)).First(u => u.Policy?.IsAdministrator == true).Id;
		var original = (await client.GetItemJsonAsync(movieId, adminId, ct))!;

		var result = await service.UpdateItemAsync("test", movieId, new JellyfinItemChanges
		{
			Overview = "Integration test overview",
			Tags = ["sem-test"],
			Genres = ["Comedy", "Fantasy"],
			ProviderIds = new() { ["Imdb"] = "tt0101272" },
			LockedFields = ["Overview"],
			CommunityRating = 7.5f,
			PremiereDate = "1991-11-22",
		}, Author, ct);
		Assert.NotEmpty(result.Changes);

		var after = (await client.GetItemJsonAsync(movieId, adminId, ct))!;
		Assert.Equal("Integration test overview", after["Overview"]!.GetValue<string>());
		Assert.Equal(["sem-test"], after["Tags"]!.AsArray().Select(t => t!.GetValue<string>()));
		Assert.Equal(["Comedy", "Fantasy"], after["Genres"]!.AsArray().Select(t => t!.GetValue<string>()));
		Assert.Equal("tt0101272", after["ProviderIds"]!["Imdb"]!.GetValue<string>());
		Assert.Equal(["Overview"], after["LockedFields"]!.AsArray().Select(t => t!.GetValue<string>()));
		Assert.Equal(7.5, after["CommunityRating"]!.GetValue<double>(), 3);
		Assert.StartsWith("1991-11-22", after["PremiereDate"]!.GetValue<string>());

		// Fields the edit did not name must survive the full-item POST unchanged.
		foreach (var field in new[] { "Name", "OriginalTitle", "ProductionYear", "Path", "Studios", "People", "Taglines", "OfficialRating", "ProductionLocations" })
		{
			Assert.True(JsonNode.DeepEquals(Normalize(original[field]), Normalize(after[field])), $"{field} changed: {original[field]?.ToJsonString()} -> {after[field]?.ToJsonString()}");
		}

		// A repeat of the same edit is a no-op.
		var repeat = await service.UpdateItemAsync("test", movieId, new JellyfinItemChanges { Overview = "Integration test overview", Tags = ["sem-test"] }, Author, ct);
		Assert.Empty(repeat.Changes);

		var options = await service.GetMetadataOptionsAsync("test", movieId, ct);
		Assert.NotEmpty(options["ParentalRatings"]!.AsArray());

		await service.RefreshItemAsync("test", movieId, "Default", "None", false, false, Author, ct);

		// Put the movie back the way it was.
		var restore = (await client.GetItemJsonAsync(movieId, adminId, ct))!;
		foreach (var field in new[] { "Overview", "Tags", "Genres", "ProviderIds", "LockedFields", "CommunityRating", "PremiereDate" })
		{
			restore[field] = original[field]?.DeepClone();
		}

		await client.UpdateItemJsonAsync(movieId, restore, ct);
		var log = await service.GetChangesAsync(null, movieId, 0, 10, ct);
		Assert.Equal(["Refresh", "Update"], log.Select(l => l.Action));
	}

	/// <summary>Jellyfin may return a missing list as [] or omit it; treat both as empty.</summary>
	private static JsonNode? Normalize(JsonNode? node) => node is null ? new JsonArray() : node;

	private async Task<JellyfinMetadataService> CreateServiceAsync(CancellationToken ct)
	{
		this._connection.Open();
		var dbFactory = new TestDbFactory(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(this._connection).Options);
		await using (var ctx = dbFactory.CreateDbContext())
		{
			await ctx.Database.EnsureCreatedAsync(ct);
		}

		var servers = new JellyfinServerService(dbFactory, new EphemeralDataProtectionProvider());
		await servers.CreateServerAsync(new JellyfinServerDto { Name = "test", BaseUrl = Url!, ApiKey = ApiKey! }, ct);
		return new JellyfinMetadataService(dbFactory, servers, new JellyfinClientFactory(Substitute.For<IHttpClientFactory>()), NullLogger<JellyfinMetadataService>.Instance);
	}

	private sealed class TestDbFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
	{
		public AppDbContext CreateDbContext() => new(options);
	}
}

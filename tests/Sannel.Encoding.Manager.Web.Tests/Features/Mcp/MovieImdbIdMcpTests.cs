using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using NSubstitute;
using Sannel.Encoding.Manager.Web.Features.Mcp.Dto;
using Sannel.Encoding.Manager.Web.Features.Mcp.Tools;
using Sannel.Encoding.Manager.Web.Features.Omdb.Dto;
using Sannel.Encoding.Manager.Web.Features.Omdb.Services;
using Sannel.Encoding.Manager.Web.Features.Tvdb.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Mcp;

/// <summary>The IMDb id travels through the MCP tools as "imdbId", with the same JSON options as the server.</summary>
public class MovieImdbIdMcpTests
{
	private static readonly JsonSerializerOptions _mcpJson = CreateMcpJson();

	private static JsonSerializerOptions CreateMcpJson()
	{
		var options = new JsonSerializerOptions(McpJsonUtilities.DefaultOptions);
		options.Converters.Add(new JsonStringEnumConverter());
		return options;
	}

	[Fact]
	public async Task OmdbSearchMovie_ReturnsImdbId()
	{
		var omdb = Substitute.For<IOmdbService>();
		omdb.IsConfigured.Returns(true);
		omdb.SearchMovieAsync("Spirited", Arg.Any<CancellationToken>()).Returns(new OmdbMovie
		{
			ImdbId = "tt10999120",
			Title = "Spirited",
			Year = "2022",
			Genres = "Comedy, Family, Musical",
		});
		var tools = new MetadataTools(Substitute.For<ITvdbService>(), omdb);

		var movie = await tools.SearchMovieAsync("Spirited", TestContext.Current.CancellationToken);
		using var json = JsonDocument.Parse(JsonSerializer.Serialize(movie, _mcpJson));

		Assert.Equal("tt10999120", json.RootElement.GetProperty("imdbId").GetString());
		Assert.Equal("Spirited", json.RootElement.GetProperty("title").GetString());
		Assert.Equal("2022", json.RootElement.GetProperty("year").GetString());
		Assert.Equal("Comedy, Family, Musical", json.RootElement.GetProperty("genres").GetString());
	}

	[Fact]
	public void OmdbSearchMovie_DescriptionMentionsImdbId()
	{
		var tool = McpServerTool.Create(
			typeof(MetadataTools).GetMethod(nameof(MetadataTools.SearchMovieAsync))!,
			new MetadataTools(Substitute.For<ITvdbService>(), Substitute.For<IOmdbService>()),
			new McpServerToolCreateOptions { SerializerOptions = _mcpJson });

		Assert.Equal("omdb_search_movie", tool.ProtocolTool.Name);
		Assert.Contains("imdbId", tool.ProtocolTool.Description, StringComparison.Ordinal);
	}

	[Fact]
	public void QueueEncodeJob_SchemaHasOptionalImdbId()
	{
		var tool = McpServerTool.Create(
			typeof(QueueTools).GetMethod(nameof(QueueTools.QueueEncodeJobAsync))!,
			static _ => throw new InvalidOperationException("Not invoked."),
			new McpServerToolCreateOptions { SerializerOptions = _mcpJson });

		var request = tool.ProtocolTool.InputSchema.GetProperty("properties").GetProperty("request");
		var properties = request.GetProperty("properties");

		Assert.True(properties.TryGetProperty("imdbId", out _));
		Assert.True(properties.TryGetProperty("movieYear", out _));
		if (request.TryGetProperty("required", out var required))
		{
			Assert.DoesNotContain(required.EnumerateArray(), r => r.GetString() == "imdbId");
		}

		Assert.Contains("imdbId", tool.ProtocolTool.Description, StringComparison.Ordinal);
	}

	[Fact]
	public void QueueEncodeJob_RequestReadsImdbId()
	{
		var request = JsonSerializer.Deserialize<McpQueueEncodeRequest>(
			"""{"root":"T","selection":"file","path":"a.mkv","movieYear":"2022","imdbId":"tt10999120","tracks":[{"outputName":"Spirited"}]}""",
			_mcpJson);

		Assert.Equal("tt10999120", request!.ImdbId);
		Assert.Equal("2022", request.MovieYear);
	}

	[Fact]
	public void GetQueue_SummarySerializesImdbId()
	{
		var summary = new McpQueueItemSummary
		{
			Id = Guid.NewGuid(),
			DiscPath = "Discs/SPIRITED",
			Mode = "Titles",
			Status = "Queued",
			TrackCount = 1,
			CreatedAt = DateTimeOffset.UtcNow,
			ImdbId = "tt10999120",
		};

		using var json = JsonDocument.Parse(JsonSerializer.Serialize(summary, _mcpJson));

		Assert.Equal("tt10999120", json.RootElement.GetProperty("imdbId").GetString());
	}
}

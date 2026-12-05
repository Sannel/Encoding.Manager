using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Sannel.Encoding.Manager.Web.Features.Mcp.Dto;
using Sannel.Encoding.Manager.Web.Features.Omdb.Dto;
using Sannel.Encoding.Manager.Web.Features.Omdb.Services;
using Sannel.Encoding.Manager.Web.Features.Tvdb.Dto;
using Sannel.Encoding.Manager.Web.Features.Tvdb.Services;

namespace Sannel.Encoding.Manager.Web.Features.Mcp.Tools;

/// <summary>MCP tools for TheTVDB and OMDb lookups used to name output files.</summary>
[McpServerToolType]
public class MetadataTools
{
	private readonly ITvdbService _tvdbService;
	private readonly IOmdbService _omdbService;

	public MetadataTools(ITvdbService tvdbService, IOmdbService omdbService)
	{
		this._tvdbService = tvdbService;
		this._omdbService = omdbService;
	}

	[McpServerTool(Name = "tvdb_list_cached_series", ReadOnly = true, Idempotent = true)]
	[Description("Lists TV series previously looked up on TheTVDB (id and name), for quick reuse.")]
	public Task<IReadOnlyList<TvdbCachedSeries>> ListCachedSeriesAsync(CancellationToken ct) =>
		this._tvdbService.GetCachedSeriesAsync(ct);

	[McpServerTool(Name = "tvdb_search_series", ReadOnly = true, Idempotent = true)]
	[Description("Searches TheTVDB for TV series by name (like the GUI's TV show search). Returns seriesId, name, year and overview; pass the chosen seriesId to tvdb_get_episodes.")]
	public async Task<IReadOnlyList<TvdbSeriesSearchResult>> SearchSeriesAsync(
		[Description("Series name (or part of it) to search for.")] string name,
		CancellationToken ct = default)
	{
		try
		{
			return await this._tvdbService.SearchSeriesAsync(name, ct);
		}
		catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
		{
			throw new McpException($"TheTVDB search failed: {ex.Message}");
		}
	}

	[McpServerTool(Name = "tvdb_get_episodes",ReadOnly = true, Idempotent = true)]
	[Description("Returns a TV series' name and every episode (season, episode number, name) from TheTVDB. Episode names become output names; season/episode numbers go on each track.")]
	public async Task<McpEpisodesResult> GetEpisodesAsync(
		[Description("TheTVDB series id (e.g. 73739).")] int seriesId,
		[Description("Episode order: Default, Dvd, Bluray or Streaming. Disc releases often match Dvd order.")] TvdbEpisodeOrderType orderType = TvdbEpisodeOrderType.Default,
		CancellationToken ct = default)
	{
		try
		{
			var name = await this._tvdbService.GetSeriesNameAsync(seriesId, ct);
			var episodes = await this._tvdbService.GetEpisodesAsync(seriesId, orderType, ct);
			return new McpEpisodesResult
			{
				SeriesId = seriesId,
				SeriesName = name,
				OrderType = orderType.ToString(),
				Episodes = episodes,
			};
		}
		catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
		{
			throw new McpException($"TheTVDB lookup failed: {ex.Message}");
		}
	}

	[McpServerTool(Name = "omdb_search_movies", ReadOnly = true, Idempotent = true)]
	[Description("Searches OMDb for movies by title (like the GUI's movie search) and returns all matches (imdbId, title, year). Use omdb_get_movie with the chosen imdbId for full details.")]
	public async Task<IReadOnlyList<OmdbSearchResult>> SearchMoviesAsync(
		[Description("Movie title to search for.")] string title,
		CancellationToken ct = default)
	{
		this.EnsureOmdbConfigured();

		try
		{
			return await this._omdbService.SearchMoviesListAsync(title, ct);
		}
		catch (HttpRequestException ex)
		{
			throw new McpException($"OMDb search failed: {ex.Message}");
		}
	}

	[McpServerTool(Name = "omdb_get_movie", ReadOnly = true, Idempotent = true)]
	[Description("Returns an OMDb movie's title, year, plot and genres for an IMDb id (e.g. tt1234567), typically one picked from omdb_search_movies.")]
	public async Task<OmdbMovie> GetMovieAsync(
		[Description("IMDb id, e.g. tt1234567.")] string imdbId,
		CancellationToken ct = default)
	{
		this.EnsureOmdbConfigured();

		try
		{
			return await this._omdbService.GetMovieAsync(imdbId, ct)
				?? throw new McpException($"No movie found with id \"{imdbId}\".");
		}
		catch (HttpRequestException ex)
		{
			throw new McpException($"OMDb lookup failed: {ex.Message}");
		}
	}

	[McpServerTool(Name = "omdb_search_movie", ReadOnly = true, Idempotent = true)]
	[Description("Searches OMDb for a movie by title and returns its imdbId, title, year, plot and genres (first match). Pass imdbId and year to queue_encode_job (imdbId, movieYear). The first match is the most popular title, so check the year; use omdb_search_movies when it may be a remake or a similar title.")]
	public async Task<OmdbMovie> SearchMovieAsync(
		[Description("Movie title to search for.")] string title,
		CancellationToken ct = default)
	{
		this.EnsureOmdbConfigured();

		try
		{
			return await this._omdbService.SearchMovieAsync(title, ct)
				?? throw new McpException($"No movie found matching \"{title}\".");
		}
		catch (HttpRequestException ex)
		{
			throw new McpException($"OMDb lookup failed: {ex.Message}");
		}
	}

	private void EnsureOmdbConfigured()
	{
		if (!this._omdbService.IsConfigured)
		{
			throw new McpException("OMDb is not configured on this server (Omdb:ApiKey).");
		}
	}
}

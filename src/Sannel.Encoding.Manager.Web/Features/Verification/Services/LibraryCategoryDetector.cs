using Sannel.Encoding.Manager.Web.Features.Omdb.Dto;
using Sannel.Encoding.Manager.Web.Features.Omdb.Services;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Tvdb.Dto;
using Sannel.Encoding.Manager.Web.Features.Tvdb.Services;
using Sannel.Encoding.Manager.Web.Features.Verification.Entities;

namespace Sannel.Encoding.Manager.Web.Features.Verification.Services;

/// <inheritdoc />
public sealed class LibraryCategoryDetector : ILibraryCategoryDetector
{
	private readonly IServiceScopeFactory _scopeFactory;
	private readonly ILogger<LibraryCategoryDetector> _logger;

	public LibraryCategoryDetector(IServiceScopeFactory scopeFactory, ILogger<LibraryCategoryDetector> logger)
	{
		this._scopeFactory = scopeFactory;
		this._logger = logger;
	}

	/// <inheritdoc />
	public async Task<string?> DetectAsync(EncodeQueueItem job, CancellationToken ct = default)
	{
		// The TVDB and OMDb clients are typed HttpClients (transient), so they are resolved per call.
		await using var scope = this._scopeFactory.CreateAsyncScope();
		try
		{
			if (job.TvdbId is { } tvdbId and not 0)
			{
				var tvdb = scope.ServiceProvider.GetRequiredService<ITvdbService>();
				var series = await tvdb.GetSeriesClassificationAsync(tvdbId, ct).ConfigureAwait(false);
				return series is null ? null : ForSeries(series);
			}

			if (!string.IsNullOrWhiteSpace(job.ImdbId))
			{
				var omdb = scope.ServiceProvider.GetRequiredService<IOmdbService>();
				var movie = await omdb.GetMovieAsync(job.ImdbId.Trim(), ct).ConfigureAwait(false);
				return movie is null ? null : ForMovie(movie);
			}
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			this._logger.LogWarning(ex, "Could not look up job {JobId} to choose its library folder", job.Id);
		}

		return null;
	}

	/// <summary>
	/// Anime when TVDB lists the "Anime" genre, or when the series is animation whose original language or country is
	/// Japanese; a show otherwise.
	/// </summary>
	public static string ForSeries(TvdbSeriesClassification series)
	{
		var isAnime = HasGenre(series.Genres, "Anime")
			|| (HasGenre(series.Genres, "Animation")
				&& (IsJapan(series.OriginalLanguage) || IsJapan(series.OriginalCountry)));
		return isAnime ? LibraryCategory.Anime : LibraryCategory.Shows;
	}

	/// <summary>
	/// An anime movie when OMDb lists the "Animation" genre and the movie's first country is Japan or its original
	/// (first) language is Japanese; a movie otherwise.
	/// </summary>
	public static string ForMovie(OmdbMovie movie)
	{
		var isAnime = HasGenre(Split(movie.Genres), "Animation")
			&& (string.Equals(Split(movie.Country).FirstOrDefault(), "Japan", StringComparison.OrdinalIgnoreCase)
				|| string.Equals(Split(movie.Language).FirstOrDefault(), "Japanese", StringComparison.OrdinalIgnoreCase));
		return isAnime ? LibraryCategory.AnimeMovies : LibraryCategory.Movies;
	}

	private static bool HasGenre(IEnumerable<string> genres, string genre) =>
		genres.Any(g => string.Equals(g.Trim(), genre, StringComparison.OrdinalIgnoreCase));

	private static bool IsJapan(string? code) =>
		string.Equals(code, "jpn", StringComparison.OrdinalIgnoreCase) || string.Equals(code, "ja", StringComparison.OrdinalIgnoreCase);

	private static string[] Split(string list) =>
		list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

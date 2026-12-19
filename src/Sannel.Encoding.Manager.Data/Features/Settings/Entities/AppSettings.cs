namespace Sannel.Encoding.Manager.Web.Features.Settings.Entities;

/// <summary>
/// Singleton application settings row — always stored with Id = 1.
/// </summary>
public class AppSettings
{
	public int Id { get; set; } = 1;

	/// <summary>
	/// Output file path template for TV shows. Supported variables:
	/// {SourceDisk}, {TVDBShow}, {TVDBID}, {SeasonNumber}, {EpisodeName}.
	///
	/// {SeasonNumber} expands to "Season 01" / "Season 12".
	/// {EpisodeName}  expands to "s01e05 - Title.mkv"; omits season/episode when
	/// unknown; falls back to "Title {N} Ch {start}-{end}" when no episode title.
	/// </summary>
	public string TrackDestinationTemplate { get; set; } =
		@"{TVDBShow}\Season {SeasonNumber}\{EpisodeName}";

	/// <summary>
	/// Default movie template: a Jellyfin-friendly <c>Title (Year) [imdbid-tt…]</c> folder holding
	/// <c>Title (Year) - Resolution.mkv</c> files. Empty groups such as <c>()</c> and <c>[imdbid-]</c> are dropped
	/// when the year or IMDb id is not known.
	/// </summary>
	public const string DefaultMovieTrackDestinationTemplate =
		"Movies/{MovieTitle} ({MovieYear}) [imdbid-{IMDBID}]/{MovieName} ({MovieYear}) - {Resolution}";

	/// <summary>
	/// Output file path template for movies. Supported variables:
	/// {SourceDisk}, {MovieName}, {MovieTitle}, {MovieYear}, {IMDBID}, {Resolution}.
	///
	/// {MovieName} expands to the track's output name (the movie title, or an extra's name).
	/// {MovieTitle} expands to the job's movie title, shared by every track of a job with an IMDb id so extras
	/// land in the movie's folder; without an IMDb id it is the same as {MovieName}.
	/// {MovieYear} expands to the release year from OMDb.
	/// {IMDBID} expands to the IMDb id (e.g. "tt10999120").
	/// {Resolution} expands to "1080p", "720p", "480p", "4k", etc. (auto-detected or manually selected).
	/// Empty <c>()</c>, <c>[]</c> and <c>[imdbid-]</c> groups and dangling " - " separators are removed.
	/// </summary>
	public string MovieTrackDestinationTemplate { get; set; } = DefaultMovieTrackDestinationTemplate;


	/// <summary>
	/// The label of the configured filesystem root to use as the base output directory.
	/// Matches a label from FilesystemOptions.Roots.
	/// </summary>
	public string? TrackDestinationRoot { get; set; }

	/// <summary>
	/// Comma-separated labels of the filesystem roots that hold the library (e.g. "G,H"). Verified files are moved
	/// into the folder of their job's category on one of them. Null or empty turns output verification off: files
	/// stay where the runner wrote them.
	/// </summary>
	public string? LibraryRoots { get; set; }

	/// <summary>
	/// Folder inside <see cref="TrackDestinationRoot"/> that the templates write into (e.g. "tracks"). It is left out
	/// of the library path: <c>tracks/Show/Season 01/e01.mkv</c> becomes <c>Shows/Show/Season 01/e01.mkv</c>.
	/// </summary>
	public string? TracksFolder { get; set; }

	/// <summary>Folder on each library root for anime series.</summary>
	public string AnimeFolder { get; set; } = "Anime";

	/// <summary>Folder on each library root for anime films.</summary>
	public string AnimeMoviesFolder { get; set; } = "Anime Movies";

	/// <summary>Folder on each library root for every other series.</summary>
	public string ShowsFolder { get; set; } = "Shows";

	/// <summary>Folder on each library root for every other film.</summary>
	public string MoviesFolder { get; set; } = "Movies";

	/// <summary>Default audio codec: "Opus" or "Aac".</summary>
	public string AudioDefault { get; set; } = "Opus";

	/// <summary>Comma-separated ISO 639-2 audio language codes (e.g. "eng,jpn").</summary>
	public string AudioLanguages { get; set; } = "eng";

	/// <summary>Comma-separated ISO 639-2 subtitle language codes (e.g. "eng").</summary>
	public string SubtitleLanguages { get; set; } = "eng";

	/// <summary>
	/// ISO 639-2 language code for preferred TVDB metadata language (e.g. "eng").
	/// When a series' original language differs from this value, translated names are fetched.
	/// </summary>
	public string TvdbLanguage { get; set; } = "eng";
}

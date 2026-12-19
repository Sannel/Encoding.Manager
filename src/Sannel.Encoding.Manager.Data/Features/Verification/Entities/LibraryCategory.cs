namespace Sannel.Encoding.Manager.Web.Features.Verification.Entities;

/// <summary>
/// The library folder a job's verified files belong in (values of <c>EncodeQueueItem.LibraryCategory</c>). A file is
/// only ever moved into the folder of its job's category.
/// </summary>
public static class LibraryCategory
{
	/// <summary>Anime series.</summary>
	public const string Anime = "Anime";

	/// <summary>Anime films.</summary>
	public const string AnimeMovies = "AnimeMovies";

	/// <summary>Every other series.</summary>
	public const string Shows = "Shows";

	/// <summary>Every other film.</summary>
	public const string Movies = "Movies";

	public static IReadOnlyList<string> All { get; } = [Anime, AnimeMovies, Shows, Movies];

	/// <summary>The canonical spelling of <paramref name="value"/> (case and spaces ignored), or null when it is not a category.</summary>
	public static string? Normalize(string? value)
	{
		var compact = value?.Replace(" ", string.Empty, StringComparison.Ordinal).Trim();
		return string.IsNullOrEmpty(compact)
			? null
			: All.FirstOrDefault(c => string.Equals(c, compact, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>"Anime Movies" for <see cref="AnimeMovies"/>; the value itself otherwise.</summary>
	public static string Display(string category) => category == AnimeMovies ? "Anime Movies" : category;
}

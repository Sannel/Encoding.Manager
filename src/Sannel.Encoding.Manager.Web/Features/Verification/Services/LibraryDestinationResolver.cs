using System.Text.RegularExpressions;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Services;
using Sannel.Encoding.Manager.Web.Features.Settings.Entities;
using Sannel.Encoding.Manager.Web.Features.Verification.Dto;
using Sannel.Encoding.Manager.Web.Features.Verification.Entities;

namespace Sannel.Encoding.Manager.Web.Features.Verification.Services;

/// <inheritdoc />
public sealed partial class LibraryDestinationResolver : ILibraryDestinationResolver
{
	private readonly IFilesystemService _filesystem;
	private readonly IFreeSpaceProvider _freeSpace;

	public LibraryDestinationResolver(IFilesystemService filesystem, IFreeSpaceProvider freeSpace)
	{
		this._filesystem = filesystem;
		this._freeSpace = freeSpace;
	}

	/// <summary>The labels in <see cref="AppSettings.LibraryRoots"/>.</summary>
	public static IReadOnlyList<string> ParseRoots(string? libraryRoots) =>
		(libraryRoots ?? string.Empty)
			.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToList();

	/// <summary>The folder configured for a category, or null when it is not a category or its folder is blank.</summary>
	public static string? CategoryFolder(AppSettings settings, string category)
	{
		var folder = LibraryCategory.Normalize(category) switch
		{
			LibraryCategory.Anime => settings.AnimeFolder,
			LibraryCategory.AnimeMovies => settings.AnimeMoviesFolder,
			LibraryCategory.Shows => settings.ShowsFolder,
			LibraryCategory.Movies => settings.MoviesFolder,
			_ => null,
		};
		folder = folder?.Replace('\\', '/').Trim().Trim('/');
		return string.IsNullOrEmpty(folder) ? null : folder;
	}

	/// <summary>
	/// The file's path inside a category folder: its path relative to the output root without the tracks folder, and
	/// without a leading category folder (the default movie template starts with "Movies/"), so the category alone
	/// decides which library folder it lands in.
	/// </summary>
	public static string PathInCategory(AppSettings settings, string relativePath)
	{
		var path = relativePath.Replace('\\', '/').Trim('/');
		path = StripLeading(path, settings.TracksFolder);
		foreach (var category in LibraryCategory.All)
		{
			var stripped = StripLeading(path, CategoryFolder(settings, category));
			if (!ReferenceEquals(stripped, path))
			{
				return stripped;
			}
		}

		return path;
	}

	/// <inheritdoc />
	public LibraryDestinationResult Resolve(AppSettings settings, string category, string relativePath, long fileSizeBytes)
	{
		if (CategoryFolder(settings, category) is not { } categoryFolder)
		{
			return new LibraryDestinationUnavailable($"No library folder is configured for '{category}'.");
		}

		var pathInCategory = PathInCategory(settings, relativePath);
		if (pathInCategory.Length == 0)
		{
			return new LibraryDestinationUnavailable("The file has no name below the tracks folder.");
		}

		var slash = pathInCategory.IndexOf('/');
		var titleFolder = slash > 0 ? pathInCategory[..slash] : null;
		var belowTitle = slash > 0 ? pathInCategory[(slash + 1)..] : pathInCategory;
		var idTags = titleFolder is null ? [] : IdTags(titleFolder);

		List<Candidate> candidates = [];
		foreach (var label in ParseRoots(settings.LibraryRoots))
		{
			try
			{
				var rootPath = this._filesystem.ResolvePhysicalPath(label, string.Empty);
				if (!Directory.Exists(rootPath))
				{
					continue;
				}

				// A title that is already in this category on this root keeps its folder, whatever it is called there.
				var (existing, match) = titleFolder is null
					? (null, TitleMatch.None)
					: FindTitleFolder(this._filesystem.ResolvePhysicalPath(label, categoryFolder), titleFolder, idTags);
				var destinationPath = existing is null
					? $"{categoryFolder}/{pathInCategory}"
					: $"{categoryFolder}/{existing}/{belowTitle}";

				candidates.Add(new Candidate(
					label,
					destinationPath,
					this._filesystem.ResolvePhysicalPath(label, destinationPath),
					this._freeSpace.GetAvailableBytes(rootPath),
					match));
			}
			catch (ArgumentException)
			{
				// Not a root of this server, or the path is not allowed there: this root cannot take the file.
			}
		}

		if (candidates.Count == 0)
		{
			return new LibraryDestinationUnavailable("None of the library roots is reachable from the server.");
		}

		// Unknown free space (e.g. a UNC share on Windows) is not a reason to refuse a root.
		var withRoom = candidates.Where(c => c.FreeBytes is null || c.FreeBytes >= fileSizeBytes).ToList();
		if (withRoom.Count == 0)
		{
			return new LibraryDestinationUnavailable(
				$"No library root has room for the file ({fileSizeBytes / 1024.0 / 1024 / 1024:0.0} GiB).");
		}

		// Keep a title together: join its folder where it already is (same provider id first, then same name).
		// Otherwise the emptiest drive (roots keep their configured order among equals and when free space is unknown).
		var chosen = withRoom.Where(c => c.Match != TitleMatch.None).OrderBy(c => c.Match).FirstOrDefault()
			?? withRoom.OrderByDescending(c => c.FreeBytes ?? -1).First();
		return new LibraryDestination(chosen.Label, chosen.RelativePath, chosen.PhysicalPath);
	}

	/// <summary>The provider id tags in a folder name, e.g. "[tvdbid-78490]" or "[imdbid-tt0245429]".</summary>
	internal static IReadOnlyList<string> IdTags(string folderName) =>
		IdTagPattern().Matches(folderName).Select(m => m.Value).ToList();

	/// <summary>
	/// The folder of a title inside a category folder: one whose name carries the same provider id tag (so
	/// "Monk (2002) [tvdbid-78490]" is found for "Monk [tvdbid-78490]"), else one with exactly the same name.
	/// </summary>
	private static (string? Name, TitleMatch Match) FindTitleFolder(string categoryPath, string titleFolder, IReadOnlyList<string> idTags)
	{
		if (!Directory.Exists(categoryPath))
		{
			return (null, TitleMatch.None);
		}

		if (idTags.Count > 0)
		{
			try
			{
				var byId = Directory.EnumerateDirectories(categoryPath)
					.Select(d => Path.GetFileName(d))
					.Where(name => idTags.Any(tag => name.Contains(tag, StringComparison.OrdinalIgnoreCase)))
					// The same id in two folders: prefer the name the template gives, then the first by name.
					.OrderBy(name => string.Equals(name, titleFolder, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
					.ThenBy(name => name, StringComparer.OrdinalIgnoreCase)
					.FirstOrDefault();
				if (byId is not null)
				{
					return (byId, TitleMatch.Id);
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				// The folder cannot be listed: fall back to the name check.
			}
		}

		return Directory.Exists(Path.Combine(categoryPath, titleFolder))
			? (titleFolder, TitleMatch.Name)
			: (null, TitleMatch.None);
	}

	[GeneratedRegex(@"\[(tvdbid|imdbid|tmdbid)-[^\]\s]+\]", RegexOptions.IgnoreCase)]
	private static partial Regex IdTagPattern();

	/// <summary>Removes <paramref name="folder"/> from the start of <paramref name="path"/>; returns the same instance when it is not there.</summary>
	private static string StripLeading(string path, string? folder)
	{
		folder = folder?.Replace('\\', '/').Trim().Trim('/');
		return !string.IsNullOrEmpty(folder) && path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)
			? path[(folder.Length + 1)..]
			: path;
	}

	/// <summary>How a root already holds the title, best first.</summary>
	private enum TitleMatch
	{
		Id,
		Name,
		None,
	}

	private sealed record Candidate(string Label, string RelativePath, string PhysicalPath, long? FreeBytes, TitleMatch Match);
}

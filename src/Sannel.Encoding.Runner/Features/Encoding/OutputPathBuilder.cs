using System.Text.RegularExpressions;
using Sannel.Encoding.Runner.Features.Runner.Dto;
using Sannel.Encoding.Runner.Features.Runner.Services;

namespace Sannel.Encoding.Runner.Features.Encoding;

/// <summary>
/// Builds a track's output <c>.mkv</c> path by expanding the job's destination template
/// (<see cref="ClaimedJobResponse.TrackDestinationTemplate"/>) under the destination root.
/// </summary>
public partial class OutputPathBuilder
{
	private readonly PathNormalizer _pathNormalizer;

	public OutputPathBuilder(PathNormalizer pathNormalizer) => this._pathNormalizer = pathNormalizer;

	/// <summary>Returns the native output path for <paramref name="track"/>, always ending in <c>.mkv</c>.</summary>
	/// <param name="job">The claimed job.</param>
	/// <param name="track">The track being encoded.</param>
	/// <param name="jobTracks">Every track of the job; used to find the movie title shared by its extras.</param>
	/// <param name="rootLookup">Root label → local path on this runner.</param>
	public string Build(
		ClaimedJobResponse job,
		EncodeTrackConfig track,
		IReadOnlyList<EncodeTrackConfig> jobTracks,
		IReadOnlyDictionary<string, string> rootLookup)
	{
		var sourceDisk = Path.GetFileName(
			job.DiscPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, '/'))
			?? job.DiscPath;

		var imdbId = string.IsNullOrWhiteSpace(job.ImdbId) ? string.Empty : job.ImdbId.Trim();
		var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		{
			["{TVDBShow}"] = job.TvdbShowName ?? "Unknown",
			["{ShowName}"] = job.TvdbShowName ?? "Unknown",
			["{MovieName}"] = track.OutputName ?? "Unknown",
			["{MovieTitle}"] = imdbId.Length > 0 ? ResolveMovieTitle(jobTracks, track) : track.OutputName ?? "Unknown",
			["{IMDBID}"] = imdbId,
			["{TVDBID}"] = job.TvdbId?.ToString() ?? string.Empty,
			["{SourceDisk}"] = sourceDisk,
			["{EpisodeName}"] = BuildEpisodeName(track),
			["{OutputName}"] = track.OutputName ?? string.Empty,
			["{SeasonNumber}"] = (track.SeasonNumber ?? 0).ToString("D2"),
			["{EpisodeNumber}"] = (track.EpisodeNumber ?? 0).ToString("D2"),
			["{TitleNumber}"] = track.TitleNumber.ToString("D2"),
			["{MovieYear}"] = ResolveMovieYear(track),
			["{Resolution}"] = track.Resolution ?? string.Empty,
		};

		var destRoot = string.Empty;
		if (!string.IsNullOrWhiteSpace(job.TrackDestinationRoot)
			&& rootLookup.TryGetValue(job.TrackDestinationRoot, out var root))
		{
			destRoot = root;
		}

		var expanded = this._pathNormalizer.ExpandTemplate(job.TrackDestinationTemplate, variables, destRoot);

		if (string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(expanded)))
		{
			var fallbackName = string.IsNullOrWhiteSpace(track.OutputName)
				? $"Title {track.TitleNumber:D2}"
				: this._pathNormalizer.SanitizeSegment(track.OutputName);
			expanded = Path.Combine(expanded.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), fallbackName);
		}

		if (!expanded.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase))
		{
			expanded += ".mkv";
		}

		return expanded;
	}

	/// <summary>
	/// The movie title of a job: the output name most of its tracks share (several versions of the feature), else the
	/// first track's. Extras use it for {MovieTitle} so they land in the movie's folder.
	/// </summary>
	public static string ResolveMovieTitle(IReadOnlyList<EncodeTrackConfig> jobTracks, EncodeTrackConfig track)
	{
		var title = jobTracks
			.Select((t, index) => (Name: t.OutputName?.Trim() ?? string.Empty, Index: index))
			.Where(t => t.Name.Length > 0)
			.GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
			.OrderByDescending(g => g.Count())
			.ThenBy(g => g.Min(t => t.Index))
			.Select(g => g.First().Name)
			.FirstOrDefault();

		return title ?? track.OutputName ?? "Unknown";
	}

	/// <summary>The track's year, else a year found in its output name or source path, else empty.</summary>
	public static string ResolveMovieYear(EncodeTrackConfig track)
	{
		if (!string.IsNullOrWhiteSpace(track.MovieYear))
		{
			return track.MovieYear.Trim();
		}

		foreach (var candidate in new[] { track.OutputName, track.SourceRelativePath })
		{
			if (string.IsNullOrWhiteSpace(candidate))
			{
				continue;
			}

			var match = YearRegex().Match(candidate);
			if (match.Success)
			{
				return match.Value;
			}
		}

		return string.Empty;
	}

	/// <summary>"s01e05 - Name", the name alone, or a "Title N" fallback.</summary>
	public static string BuildEpisodeName(EncodeTrackConfig track)
	{
		var hasSeason = track.SeasonNumber.HasValue;
		var hasEpisode = track.EpisodeNumber.HasValue && track.EpisodeNumber.Value > 0;
		var hasName = !string.IsNullOrWhiteSpace(track.OutputName);

		if (hasSeason && hasEpisode)
		{
			var prefix = $"s{track.SeasonNumber!.Value:D2}e{track.EpisodeNumber!.Value:D2}";
			return hasName ? $"{prefix} - {track.OutputName}" : prefix;
		}

		if (hasName)
		{
			return track.OutputName;
		}

		if (track.StartChapter.HasValue && track.EndChapter.HasValue)
		{
			return $"Title {track.TitleNumber} Ch {track.StartChapter}-{track.EndChapter}";
		}

		return $"Title {track.TitleNumber}";
	}

	[GeneratedRegex(@"(?<!\d)(19\d{2}|20\d{2})(?!\d)", RegexOptions.CultureInvariant)]
	private static partial Regex YearRegex();
}

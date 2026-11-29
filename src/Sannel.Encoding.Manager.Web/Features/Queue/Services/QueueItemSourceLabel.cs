using System.Text.Json;
using Sannel.Encoding.Manager.Web.Features.Queue.Dto;

namespace Sannel.Encoding.Manager.Web.Features.Queue.Services;

/// <summary>
/// The short "source" label the Encoding Queue page shows for a job: the video file name for a single-file job,
/// otherwise the disc or folder name. Long names are cut to <see cref="MaxLength"/> characters with an ellipsis;
/// <see cref="Full"/> keeps the whole path for a tooltip.
/// </summary>
public sealed record QueueItemSourceLabel(string Display, string Full)
{
	/// <summary>Longest label shown before it is cut with "…".</summary>
	public const int MaxLength = 45;

	/// <param name="name">The job's display name; when set it is shown instead of the source name.</param>
	/// <param name="discPath">The job's disc or folder path.</param>
	/// <param name="tracksJson">The job's tracks, used to find a single-file job's video.</param>
	public static QueueItemSourceLabel For(string? name, string discPath, string tracksJson)
	{
		var source = SingleSourceFile(tracksJson);

		// Track sources are relative to the job's folder (DiscPath).
		var full = source is null
			? discPath
			: string.IsNullOrEmpty(discPath) ? source : $"{discPath.TrimEnd('/', '\\')}/{source}";
		var shown = !string.IsNullOrWhiteSpace(name) ? name.Trim()
			: source is not null ? PathName(source)
			: PathName(discPath);
		return new QueueItemSourceLabel(Truncate(shown), full);
	}

	/// <summary>The source path of a job with exactly one track that names a source file (a file job), else null.</summary>
	private static string? SingleSourceFile(string tracksJson)
	{
		try
		{
			var tracks = JsonSerializer.Deserialize<List<EncodeTrackConfig>>(tracksJson);
			return tracks is [{ SourceRelativePath: { Length: > 0 } path }] ? path.Replace('\\', '/') : null;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static string PathName(string path)
	{
		var trimmed = path.TrimEnd('/', '\\');
		var name = trimmed[(trimmed.LastIndexOfAny(['/', '\\']) + 1)..];
		return name.Length > 0 ? name : path;
	}

	internal static string Truncate(string text) =>
		text.Length <= MaxLength ? text : string.Concat(text.AsSpan(0, MaxLength - 1).TrimEnd(), "…");
}

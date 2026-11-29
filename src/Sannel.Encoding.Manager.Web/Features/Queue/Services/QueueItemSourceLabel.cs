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

	public static QueueItemSourceLabel For(string discPath, string tracksJson)
	{
		var folder = PathName(discPath);
		var source = SingleSourceFile(tracksJson);
		if (source is null)
		{
			return new QueueItemSourceLabel(Truncate(folder), discPath);
		}

		// Track sources are relative to the job's folder (DiscPath).
		var full = string.IsNullOrEmpty(discPath) ? source : $"{discPath.TrimEnd('/', '\\')}/{source}";
		return new QueueItemSourceLabel(Truncate(PathName(source)), full);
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

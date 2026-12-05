namespace Sannel.Encoding.Manager.Web.Features.Mcp.Dto;

/// <summary>Input of <c>queue_encode_job</c>.</summary>
public class McpQueueEncodeRequest
{
	/// <summary>Configured root label.</summary>
	public string Root { get; set; } = string.Empty;

	/// <summary>Root-relative path of the disc folder, media folder, or single file.</summary>
	public string? Path { get; set; }

	/// <summary>"disc", "folder" or "file".</summary>
	public string Selection { get; set; } = string.Empty;

	/// <summary>Optional short display name for the queue (e.g. "The Addams Family (1991)").</summary>
	public string? Name { get; set; }

	/// <summary>"Titles" or "Chapters" — required for selection "disc", ignored otherwise.</summary>
	public string? Mode { get; set; }

	/// <summary>Preset label from <c>list_presets</c>. Null for no preset.</summary>
	public string? PresetLabel { get; set; }

	/// <summary>TVDB series id; the series name is looked up and stored with the job.</summary>
	public int? TvdbSeriesId { get; set; }

	/// <summary>Movie release year, applied to every track.</summary>
	public string? MovieYear { get; set; }

	/// <summary>
	/// Movie IMDb id from OMDb (e.g. "tt10999120"); tags the movie folder with [imdbid-…] so Jellyfin matches it
	/// exactly. Movies only — not allowed with <see cref="TvdbSeriesId"/>.
	/// </summary>
	public string? ImdbId { get; set; }

	public List<McpQueueTrack> Tracks { get; set; } = [];
}

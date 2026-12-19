namespace Sannel.Encoding.Manager.Web.Features.Runner.Dto;

/// <summary>Response returned when a runner successfully claims a job.</summary>
public class ClaimedJobResponse
{
	public Guid JobId { get; set; }
	public string DiscPath { get; set; } = string.Empty;
	public string? DiscRootLabel { get; set; }
	public string Mode { get; set; } = string.Empty;
	public string? TvdbShowName { get; set; }
	public int? TvdbId { get; set; }

	/// <summary>IMDb id of a movie job (e.g. "tt10999120"); expands {IMDBID} in the movie template. Null when not set.</summary>
	public string? ImdbId { get; set; }
	public string AudioDefault { get; set; } = string.Empty;
	public string TracksJson { get; set; } = "[]";

	/// <summary>
	/// Indexes into the tracks of the only tracks to encode on this run (the ones whose files failed verification).
	/// Null means every track. The full track list is still sent because output paths depend on it.
	/// </summary>
	public int[]? OnlyTrackIndexes { get; set; }

	/// <summary>
	/// Map of preset label -> { RootLabel, RelativePath }.
	/// Runner resolves each preset file from its own local filesystem roots.
	/// </summary>
	public Dictionary<string, PresetLocation> PresetMap { get; set; } = [];

	/// <summary>Output path template with variable placeholders.</summary>
	public string TrackDestinationTemplate { get; set; } = string.Empty;

	/// <summary>Filesystem root label for the output directory.</summary>
	public string? TrackDestinationRoot { get; set; }

	/// <summary>Comma-separated ISO 639-2 audio language codes.</summary>
	public string[] AudioLanguages { get; set; } = [];

	/// <summary>Comma-separated ISO 639-2 subtitle language codes.</summary>
	public string[] SubtitleLanguages { get; set; } = [];

	/// <summary>Jellyfin download URL when the source is a Jellyfin server. Null for local disc jobs.</summary>
	public string? JellyfinDownloadUrl { get; set; }

	/// <summary>Decrypted Jellyfin API key for downloading the source item.</summary>
	public string? JellyfinApiKey { get; set; }

	/// <summary>Destination SFTP host for Jellyfin uploads.</summary>
	public string? JellyfinSftpHost { get; set; }

	/// <summary>Destination SFTP port for Jellyfin uploads.</summary>
	public int? JellyfinSftpPort { get; set; }

	/// <summary>Destination SFTP username for Jellyfin uploads.</summary>
	public string? JellyfinSftpUsername { get; set; }

	/// <summary>Decrypted destination SFTP password for Jellyfin uploads.</summary>
	public string? JellyfinSftpPassword { get; set; }

	/// <summary>Destination SFTP path (including file name) for Jellyfin uploads.</summary>
	public string? JellyfinSftpRemotePath { get; set; }
}

/// <summary>Location of a preset file relative to a filesystem root.</summary>
public class PresetLocation
{
	public string PresetName { get; set; } = string.Empty;
	public string RootLabel { get; set; } = string.Empty;
	public string RelativePath { get; set; } = string.Empty;
}

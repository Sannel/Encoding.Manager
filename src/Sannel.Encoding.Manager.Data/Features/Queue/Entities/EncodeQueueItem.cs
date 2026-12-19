namespace Sannel.Encoding.Manager.Web.Features.Queue.Entities;

/// <summary>A disk-level encode job. Individual track configs are stored in <see cref="TracksJson"/>.</summary>
public class EncodeQueueItem
{
	public Guid Id { get; set; } = Guid.NewGuid();

	/// <summary>
	/// Optional display name chosen by the user or an AI client when queueing (e.g. "The Addams Family (1991)").
	/// The queue shows it instead of the source name. Null when not set.
	/// </summary>
	public string? Name { get; set; }

	/// <summary>Physical path to the disc image / directory.</summary>
	public string DiscPath { get; set; } = string.Empty;

	/// <summary>"Titles" or "Chapters".</summary>
	public string Mode { get; set; } = "Titles";

	public string? TvdbShowName { get; set; }

	/// <summary>TVDB series ID used for template variable expansion.</summary>
	public int? TvdbId { get; set; }

	/// <summary>
	/// IMDb id of the movie (e.g. "tt10999120"), used to tag the movie folder with <c>[imdbid-…]</c> so Jellyfin
	/// identifies it exactly. Null for TV jobs and for movie jobs queued without one.
	/// </summary>
	public string? ImdbId { get; set; }

	/// <summary>"Opus" or "Aac".</summary>
	public string AudioDefault { get; set; } = "Opus";

	/// <summary>
	/// JSON-serialized array of EncodeTrackConfig — only tracks with a non-empty OutputName.
	/// </summary>
	public string TracksJson { get; set; } = "[]";

	/// <summary>
	/// "Queued", "Encoding", "CancelRequested", "Canceled", "Verifying" (the runner is done and the server is still
	/// checking and moving the encoded files), "Finished", or "Failed".
	/// </summary>
	public string Status { get; set; } = "Queued";

	/// <summary>
	/// JSON array of the track indexes (into <see cref="TracksJson"/>) to encode on the next run, set when files failed
	/// verification so only those tracks are encoded again. Null means every track.
	/// </summary>
	public string? RetryTrackIndexesJson { get; set; }

	/// <summary>
	/// The library folder the job's verified files go to: "Anime", "AnimeMovies", "Shows" or "Movies"
	/// (<c>LibraryCategory</c>). Detected from TVDB / OMDb when the first file is ready to move, or set by hand; null
	/// until then. Files of a job without a category are never moved.
	/// </summary>
	public string? LibraryCategory { get; set; }

	/// <summary>
	/// True to keep the job's verified files in the output root instead of moving them into the library. They are
	/// still verified (and bad ones encoded again); they are moved once this is turned off.
	/// </summary>
	public bool HoldOutputs { get; set; }

	/// <summary>How many times the job has been queued again because files failed verification.</summary>
	public int VerifyAttempt { get; set; }

	public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

	/// <summary>Name of the runner that claimed this job.</summary>
	public string? RunnerName { get; set; }

	/// <summary>When encoding started.</summary>
	public DateTimeOffset? StartedAt { get; set; }

	/// <summary>When encoding completed or failed.</summary>
	public DateTimeOffset? CompletedAt { get; set; }

	/// <summary>
	/// Why the last encode attempt failed (the runner's error, or why the server failed it). Cleared when the job is
	/// queued again or a runner claims it.
	/// </summary>
	public string? LastError { get; set; }

	/// <summary>
	/// Filesystem root label for <see cref="DiscPath"/>.
	/// When set, DiscPath is root-relative (forward-slash). When null, DiscPath is an absolute path.
	/// </summary>
	public string? DiscRootLabel { get; set; }

	/// <summary>Encoding progress percentage (0-100) reported by the runner.</summary>
	public int? ProgressPercent { get; set; }

	/// <summary>Current file/track progress percentage (0-100) reported by the runner.</summary>
	public int? CurrentTrackProgressPercent { get; set; }

	/// <summary>
	/// JSON-serialized list of per-track encoding commands (sanitized with label paths).
	/// </summary>
	public string? EncodingCommandsJson { get; set; }

	/// <summary>
	/// True when this item has been cleared from default queue view.
	/// </summary>
	public bool IsArchived { get; set; }

	/// <summary>
	/// User-defined sort position. Lower value = higher priority. Assigned on add; swapped on reorder.
	/// </summary>
	public int SortOrder { get; set; }

	/// <summary>Display name of the user who created this item. Null for items created before auditing existed.</summary>
	public string? CreatedBy { get; set; }

	/// <summary>Entra ID object id (<c>oid</c>) of the user who created this item.</summary>
	public string? CreatedByObjectId { get; set; }

	/// <summary>How the item was created: "UI" or "MCP". Null for items created before auditing existed.</summary>
	public string? CreatedVia { get; set; }

	// ── Jellyfin integration (all nullable — non-Jellyfin jobs leave these null) ──

	/// <summary>FK → JellyfinServer used as the source.</summary>
	public Guid? JellyfinSourceServerId { get; set; }

	/// <summary>Item ID on the source Jellyfin server.</summary>
	public string? JellyfinSourceItemId { get; set; }

	/// <summary>FK → JellyfinServer to refresh after encode.</summary>
	public Guid? JellyfinDestServerId { get; set; }

	/// <summary>FK → JellyfinDestinationRoot selected for SFTP delivery.</summary>
	public Guid? JellyfinDestRootId { get; set; }

	/// <summary>Auto-built relative path within the destination root.</summary>
	public string? JellyfinDestRelativePath { get; set; }

	/// <summary>"Pending", "Uploading", "Uploaded", or "Failed".</summary>
	public string? JellyfinUploadStatus { get; set; }
}

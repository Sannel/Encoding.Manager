namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Entities;

/// <summary>
/// One change made to a Jellyfin item's metadata through this app (the MCP Jellyfin tools): a field edit, a
/// re-identify, a refresh or a library scan. Kept so every AI or user change can be reviewed and undone by hand.
/// </summary>
public class JellyfinMetadataChange
{
	public Guid Id { get; set; } = Guid.NewGuid();

	public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

	public Guid ServerId { get; set; }

	/// <summary>Server name at the time of the change (servers can be renamed or deleted later).</summary>
	public string ServerName { get; set; } = string.Empty;

	/// <summary>Jellyfin item id; null for a whole-library scan.</summary>
	public string? ItemId { get; set; }

	public string? ItemName { get; set; }

	public string? ItemType { get; set; }

	/// <summary>"Update", "ApplyRemoteMatch", "Refresh" or "RefreshLibrary".</summary>
	public string Action { get; set; } = string.Empty;

	/// <summary>
	/// JSON details: for "Update" an array of { field, oldValue, newValue } (values as JSON); for the other actions the
	/// options used (match picked, refresh modes).
	/// </summary>
	public string DetailsJson { get; set; } = "[]";

	/// <summary>Display name of the user (or the MCP key's owner) who made the change.</summary>
	public string? ChangedBy { get; set; }

	public string? ChangedByObjectId { get; set; }

	/// <summary>"MCP" or "UI".</summary>
	public string Via { get; set; } = "MCP";
}

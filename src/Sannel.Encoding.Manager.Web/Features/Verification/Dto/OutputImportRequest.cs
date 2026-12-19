namespace Sannel.Encoding.Manager.Web.Features.Verification.Dto;

/// <summary>
/// Files already in the output root (encoded earlier, or by a job that no longer exists) to verify and move into the
/// library without encoding them.
/// </summary>
public sealed class OutputImportRequest
{
	/// <summary>A folder or a media file, relative to the output root (e.g. "tracks/Dig (2026) [tvdbid-463422]").</summary>
	public required string RelativePath { get; init; }

	/// <summary>Display name of the job; the folder or file name when blank.</summary>
	public string? Name { get; init; }

	/// <summary>TVDB series id, used to detect the library folder (anime or show) and to find the show in the library.</summary>
	public int? TvdbId { get; init; }

	/// <summary>IMDb id of a movie, used to detect the library folder (anime movie or movie).</summary>
	public string? ImdbId { get; init; }

	/// <summary>A <c>LibraryCategory</c> value to use instead of detecting it.</summary>
	public string? LibraryCategory { get; init; }

	/// <summary>Keep the verified files in the output root instead of moving them.</summary>
	public bool HoldOutputs { get; init; }

	public string? CreatedBy { get; init; }

	public string? CreatedByObjectId { get; init; }

	/// <summary>"UI" or "MCP".</summary>
	public string? CreatedVia { get; init; }
}

using Sannel.Encoding.Manager.Web.Features.Queue.Entities;

namespace Sannel.Encoding.Manager.Web.Features.Verification.Services;

/// <summary>Works out which library folder (<c>LibraryCategory</c>) a job belongs in from TVDB / OMDb.</summary>
public interface ILibraryCategoryDetector
{
	/// <summary>
	/// The job's category, or null when it cannot be told (no TVDB / IMDb id, the title is unknown there, or the
	/// service cannot be reached). Never guesses: a job without an answer waits for one to be set by hand.
	/// </summary>
	Task<string?> DetectAsync(EncodeQueueItem job, CancellationToken ct = default);
}

using Sannel.Encoding.Manager.Web.Features.DiscWork.Dto;

namespace Sannel.Encoding.Manager.Web.Features.DiscWork.Services;

/// <summary>
/// Serializes every piece of work that reads a disc (HandBrake scans, menu inspections, interlace probes) so only one
/// disc is worked on at a time. Discs wait in FIFO order; once a disc is active, all of its items — including ones
/// added while it is active — run one at a time before the next disc starts.
/// </summary>
public interface IDiscWorkQueue
{
	/// <summary>
	/// Adds an item for <paramref name="discKey"/> and returns a task that completes with the work's result once it has
	/// run. The item is registered synchronously, before this method returns.
	/// </summary>
	/// <param name="kind">What the work does (for status and logs).</param>
	/// <param name="discKey">The disc folder (or media folder) the work reads; see <see cref="DiscWorkQueue.NormalizeKey"/>.</param>
	/// <param name="description">Human-readable description for logs and snapshots.</param>
	/// <param name="work">The work; receives a token that is cancelled when the app stops.</param>
	/// <param name="ct">Cancels the item while it is still pending.</param>
	Task<T> EnqueueAsync<T>(DiscWorkKind kind, string discKey, string description, Func<CancellationToken, Task<T>> work, CancellationToken ct = default);

	/// <summary>
	/// Where a disc stands: 0 when it is the active disc (or next to start), N when N other discs are ahead of it,
	/// or null when it has no queued or running work.
	/// </summary>
	int? GetDiscPosition(string discKey);

	/// <summary>Returns the running item and the pending items in run order.</summary>
	DiscWorkQueueSnapshot GetSnapshot();

	/// <summary>
	/// Raised after the queue changes: an item was added, started, finished or cancelled. It is raised outside the
	/// queue's lock on whichever thread made the change, so handlers must be quick and must not block (call
	/// <see cref="GetSnapshot"/> to see the new state). Exceptions thrown by handlers are logged and ignored.
	/// </summary>
	event Action? Changed;
}

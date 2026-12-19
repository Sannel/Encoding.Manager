using Sannel.Encoding.Manager.Web.Features.Queue.Dto;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;

namespace Sannel.Encoding.Manager.Web.Features.Queue.Services;

public enum MoveDirection
{
	Up,
	Down,
}

public interface IEncodeQueueService
{
	Task AddItemAsync(EncodeQueueItem item, CancellationToken ct = default);
	Task<IReadOnlyList<EncodeQueueItem>> GetPagedItemsAsync(int skip, int take, bool includeCleared = false, CancellationToken ct = default);

	/// <summary>Reads one queue item (cleared ones included), or null when there is none with that id.</summary>
	Task<EncodeQueueItem?> GetItemAsync(Guid id, CancellationToken ct = default);
	Task DeleteItemAsync(Guid id, CancellationToken ct = default);
	Task UpdateTracksAsync(Guid id, List<EncodeTrackConfig> tracks, CancellationToken ct = default);

	/// <summary>Sets or clears a queue item's display name (normalized with <see cref="QueueItemName"/>). False when not found.</summary>
	Task<bool> UpdateNameAsync(Guid id, string? name, CancellationToken ct = default);
	Task<bool> ResetToQueuedAsync(Guid id, CancellationToken ct = default);
	Task<bool> CancelEncodingAsync(Guid id, CancellationToken ct = default);
	Task<int> ClearFinishedAsync(CancellationToken ct = default);
	Task<bool> MoveItemAsync(Guid id, MoveDirection direction, CancellationToken ct = default);
	Task<bool> MoveToIndexAsync(Guid id, int targetIndex, CancellationToken ct = default);

	/// <summary>
	/// Moves a queued item ahead of every other queued item, so it is the next job a runner claims.
	/// Jobs that are already encoding are not affected.
	/// </summary>
	Task<MoveToNextResult> MoveToNextAsync(Guid id, CancellationToken ct = default);
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.SignalR;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.Queue.Dto;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Queue.Hubs;
using Sannel.Encoding.Manager.Web.Features.Shared.Services;
using Sannel.Encoding.Manager.Web.Features.Verification.Services;

namespace Sannel.Encoding.Manager.Web.Features.Queue.Services;

public class EncodeQueueService : IEncodeQueueService
{
	private readonly IDbContextFactory<AppDbContext> _dbFactory;
	private readonly IHubContext<QueueHub> _hubContext;
	private readonly QueueChangeNotifier _notifier;

	public EncodeQueueService(IDbContextFactory<AppDbContext> dbFactory, IHubContext<QueueHub> hubContext, QueueChangeNotifier notifier)
	{
		_dbFactory = dbFactory;
		_hubContext = hubContext;
		_notifier = notifier;
	}

	/// <inheritdoc />
	public async Task AddItemAsync(EncodeQueueItem item, CancellationToken ct = default)
	{
		item.DiscPath = PathHelper.ToForwardSlash(item.DiscPath);
		item.IsArchived = false;
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		item.SortOrder = (await ctx.EncodeQueueItems.MaxAsync(i => (int?)i.SortOrder, ct).ConfigureAwait(false) ?? -1) + 1;
		ctx.EncodeQueueItems.Add(item);
		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
		await NotifyQueueItemUpsertedAsync(item, ct).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task<IReadOnlyList<EncodeQueueItem>> GetPagedItemsAsync(int skip, int take, bool includeCleared = false, CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var query = ctx.EncodeQueueItems.AsQueryable();
		if (!includeCleared)
		{
			query = query.Where(i => !i.IsArchived);
		}

		return await query
			.OrderBy(i => i.SortOrder)
			.ThenBy(i => i.Id)
			.Skip(skip)
			.Take(take)
			.ToListAsync(ct)
			.ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task DeleteItemAsync(Guid id, CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var deletedCount = await ctx.EncodeQueueItems
			.Where(i => i.Id == id)
			.ExecuteDeleteAsync(ct)
			.ConfigureAwait(false);

		if (deletedCount > 0)
		{
			await NotifyQueueItemDeletedAsync(id, ct).ConfigureAwait(false);
		}
	}

	/// <inheritdoc />
	public async Task UpdateTracksAsync(Guid id, List<EncodeTrackConfig> tracks, CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var item = await ctx.EncodeQueueItems.FirstOrDefaultAsync(i => i.Id == id, ct).ConfigureAwait(false);
		if (item is null)
		{
			return;
		}

		item.TracksJson = JsonSerializer.Serialize(tracks);
		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
		await NotifyQueueItemUpsertedAsync(item, ct).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task<bool> UpdateNameAsync(Guid id, string? name, CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var item = await ctx.EncodeQueueItems.FirstOrDefaultAsync(i => i.Id == id, ct).ConfigureAwait(false);
		if (item is null)
		{
			return false;
		}

		item.Name = QueueItemName.Normalize(name);
		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
		await NotifyQueueItemUpsertedAsync(item, ct).ConfigureAwait(false);
		return true;
	}

	/// <inheritdoc />
	public async Task<EncodeQueueItem?> GetItemAsync(Guid id, CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		return await ctx.EncodeQueueItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, ct).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task<bool> ResetToQueuedAsync(Guid id, CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var item = await ctx.EncodeQueueItems.FirstOrDefaultAsync(i => i.Id == id, ct).ConfigureAwait(false);
		if (item is null)
		{
			return false;
		}

		var isFailed = string.Equals(item.Status, "Failed", StringComparison.OrdinalIgnoreCase);
		var isFinished = string.Equals(item.Status, "Finished", StringComparison.OrdinalIgnoreCase);
		var isCanceled = string.Equals(item.Status, "Canceled", StringComparison.OrdinalIgnoreCase);
		var isCancelRequested = string.Equals(item.Status, "CancelRequested", StringComparison.OrdinalIgnoreCase);
		var isVerifying = string.Equals(item.Status, "Verifying", StringComparison.OrdinalIgnoreCase);
		if (!isFailed && !isFinished && !isCanceled && !isCancelRequested && !isVerifying)
		{
			return false;
		}

		// A verify-only job has nothing to encode; a runner must never be handed one.
		if (OutputVerificationService.IsImport(item))
		{
			return false;
		}

		// A manual reset encodes every track again, so the earlier verification results no longer apply.
		await ctx.EncodeOutputFiles.Where(f => f.QueueItemId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
		item.RetryTrackIndexesJson = null;
		item.VerifyAttempt = 0;

		// The runner and times of the last encode are kept so the job still shows who encoded it and when;
		// claiming the job replaces them. A job with a start time needs an end time, or that runner's later logs
		// are tied to it (LogEntryLinks treats a job with no end as still running).
		item.Status = "Queued";
		if (item.StartedAt is not null)
		{
			item.CompletedAt ??= DateTimeOffset.UtcNow;
		}

		item.LastError = null;
		item.ProgressPercent = null;
		item.CurrentTrackProgressPercent = null;
		item.IsArchived = false;
		item.SortOrder = (await ctx.EncodeQueueItems.MaxAsync(i => (int?)i.SortOrder, ct).ConfigureAwait(false) ?? -1) + 1;

		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
		await NotifyQueueItemUpsertedAsync(item, ct).ConfigureAwait(false);
		return true;
	}

	/// <inheritdoc />
	public async Task<bool> CancelEncodingAsync(Guid id, CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var item = await ctx.EncodeQueueItems.FirstOrDefaultAsync(i => i.Id == id, ct).ConfigureAwait(false);
		if (item is null)
		{
			return false;
		}

		var isEncoding = string.Equals(item.Status, "Encoding", StringComparison.OrdinalIgnoreCase);
		if (!isEncoding)
		{
			return false;
		}

		item.Status = "CancelRequested";
		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
		await NotifyQueueItemUpsertedAsync(item, ct).ConfigureAwait(false);
		return true;
	}

	/// <inheritdoc />
	public async Task<int> ClearFinishedAsync(CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var finishedItems = await ctx.EncodeQueueItems
			.Where(i => i.Status == "Finished" && !i.IsArchived)
			.ToListAsync(ct)
			.ConfigureAwait(false);

		if (finishedItems.Count == 0)
		{
			return 0;
		}

		foreach (var item in finishedItems)
		{
			item.IsArchived = true;
		}

		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);

		foreach (var item in finishedItems)
		{
			await NotifyQueueItemUpsertedAsync(item, ct).ConfigureAwait(false);
		}

		return finishedItems.Count;
	}

	/// <inheritdoc />
	public async Task<bool> MoveItemAsync(Guid id, MoveDirection direction, CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);

		var item = await ctx.EncodeQueueItems
			.FirstOrDefaultAsync(i => i.Id == id, ct)
			.ConfigureAwait(false);

		if (item is null || !string.Equals(item.Status, "Queued", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}

		EncodeQueueItem? neighbor;
		if (direction == MoveDirection.Up)
		{
			// Find the nearest Queued item with a lower SortOrder
			neighbor = await ctx.EncodeQueueItems
				.Where(i => i.Status == "Queued" && i.SortOrder < item.SortOrder)
				.OrderByDescending(i => i.SortOrder)
				.ThenByDescending(i => i.Id)
				.FirstOrDefaultAsync(ct)
				.ConfigureAwait(false);
		}
		else
		{
			// Find the nearest Queued item with a higher SortOrder
			neighbor = await ctx.EncodeQueueItems
				.Where(i => i.Status == "Queued" && i.SortOrder > item.SortOrder)
				.OrderBy(i => i.SortOrder)
				.ThenBy(i => i.Id)
				.FirstOrDefaultAsync(ct)
				.ConfigureAwait(false);
		}

		if (neighbor is null)
		{
			return false;
		}

		var targetSortOrder = neighbor.SortOrder;

		// Push all items sitting at the target SortOrder out of the way,
		// then slot the moving item into that position.
		if (direction == MoveDirection.Up)
		{
			await ctx.EncodeQueueItems
				.Where(i => i.SortOrder == targetSortOrder)
				.ExecuteUpdateAsync(s => s.SetProperty(i => i.SortOrder, i => i.SortOrder + 1), ct)
				.ConfigureAwait(false);
		}
		else
		{
			await ctx.EncodeQueueItems
				.Where(i => i.SortOrder == targetSortOrder)
				.ExecuteUpdateAsync(s => s.SetProperty(i => i.SortOrder, i => i.SortOrder - 1), ct)
				.ConfigureAwait(false);
		}

		item.SortOrder = targetSortOrder;
		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);

		// Reload the neighbor to get its updated SortOrder before notifying
		var updatedNeighbor = await ctx.EncodeQueueItems
			.FirstOrDefaultAsync(i => i.Id == neighbor.Id, ct)
			.ConfigureAwait(false);

		await NotifyQueueItemUpsertedAsync(item, ct).ConfigureAwait(false);
		if (updatedNeighbor is not null)
		{
			await NotifyQueueItemUpsertedAsync(updatedNeighbor, ct).ConfigureAwait(false);
		}

		return true;
	}

	/// <inheritdoc />
	public async Task<bool> MoveToIndexAsync(Guid id, int targetIndex, CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var allItems = await ctx.EncodeQueueItems
			.Where(i => !i.IsArchived)
			.OrderBy(i => i.SortOrder)
			.ToListAsync(ct)
			.ConfigureAwait(false);

		var item = allItems.FirstOrDefault(i => i.Id == id);
		if (item is null || !string.Equals(item.Status, "Queued", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}

		// Clamp: cannot move above the last non-Queued item
		var lastLockedIndex = -1;
		for (var i = 0; i < allItems.Count; i++)
		{
			var status = allItems[i].Status;
			if (!string.Equals(status, "Queued", StringComparison.OrdinalIgnoreCase)
				&& !string.Equals(status, "Finished", StringComparison.OrdinalIgnoreCase)
				&& !string.Equals(status, "Failed", StringComparison.OrdinalIgnoreCase)
				&& !string.Equals(status, "Canceled", StringComparison.OrdinalIgnoreCase))
			{
				lastLockedIndex = i;
			}
		}

		var clampedIndex = Math.Max(targetIndex, lastLockedIndex + 1);
		clampedIndex = Math.Min(clampedIndex, allItems.Count - 1);

		// Perform the move and re-sequence SortOrder
		allItems.Remove(item);
		allItems.Insert(clampedIndex, item);
		for (var i = 0; i < allItems.Count; i++)
		{
			allItems[i].SortOrder = i;
		}

		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
		foreach (var updated in allItems)
		{
			await NotifyQueueItemUpsertedAsync(updated, ct).ConfigureAwait(false);
		}

		return true;
	}

	/// <inheritdoc />
	public async Task<MoveToNextResult> MoveToNextAsync(Guid id, CancellationToken ct = default)
	{
		await using var ctx = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
		var item = await ctx.EncodeQueueItems
			.AsNoTracking()
			.FirstOrDefaultAsync(i => i.Id == id, ct)
			.ConfigureAwait(false);
		if (item is null)
		{
			return MoveToNextResult.NotFound;
		}

		if (item.IsArchived || !string.Equals(item.Status, "Queued", StringComparison.OrdinalIgnoreCase))
		{
			return MoveToNextResult.NotQueued;
		}

		// Runners claim the Queued item with the lowest SortOrder, so the item goes just before the first Queued one.
		var allItems = await ctx.EncodeQueueItems
			.Where(i => !i.IsArchived)
			.OrderBy(i => i.SortOrder)
			.ThenBy(i => i.CreatedAt)
			.ToListAsync(ct)
			.ConfigureAwait(false);

		var tracked = allItems.First(i => i.Id == id);
		var firstQueuedIndex = allItems.FindIndex(i => string.Equals(i.Status, "Queued", StringComparison.OrdinalIgnoreCase));
		if (allItems[firstQueuedIndex].Id == id)
		{
			return MoveToNextResult.AlreadyNext;
		}

		// The first Queued item is ahead of the moving one, so its index is unchanged after the removal.
		allItems.Remove(tracked);
		allItems.Insert(firstQueuedIndex, tracked);

		var changed = new List<EncodeQueueItem>();
		for (var i = 0; i < allItems.Count; i++)
		{
			if (allItems[i].SortOrder != i)
			{
				allItems[i].SortOrder = i;
				changed.Add(allItems[i]);
			}
		}

		await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
		foreach (var updated in changed)
		{
			await NotifyQueueItemUpsertedAsync(updated, ct).ConfigureAwait(false);
		}

		return MoveToNextResult.Moved;
	}

	private Task NotifyQueueItemUpsertedAsync(EncodeQueueItem item, CancellationToken ct)
	{
		_notifier.NotifyItemUpserted(item);
		return _hubContext.Clients.All.SendAsync("QueueItemUpserted", item, ct);
	}

	private Task NotifyQueueItemDeletedAsync(Guid id, CancellationToken ct)
	{
		if (id == Guid.Empty)
		{
			return Task.CompletedTask;
		}

		_notifier.NotifyItemDeleted(id);
		return _hubContext.Clients.All.SendAsync("QueueItemDeleted", id, ct);
	}
}

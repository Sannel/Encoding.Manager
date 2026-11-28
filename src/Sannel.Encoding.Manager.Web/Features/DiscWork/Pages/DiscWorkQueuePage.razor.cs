using Microsoft.AspNetCore.Components;
using MudBlazor;
using Sannel.Encoding.Manager.Web.Features.DiscWork.Dto;
using Sannel.Encoding.Manager.Web.Features.DiscWork.Services;

namespace Sannel.Encoding.Manager.Web.Features.DiscWork.Pages;

/// <summary>
/// Live view of the disc work queue: the item running now and the discs waiting behind it, with each disc's pending
/// scans, menu inspections and interlace probes. The queue is in-memory, so the page polls its snapshot.
/// </summary>
public partial class DiscWorkQueuePage : ComponentBase, IAsyncDisposable
{
	private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2);

	[Inject]
	private IDiscWorkQueue Queue { get; set; } = default!;

	private readonly CancellationTokenSource _cts = new();
	private PeriodicTimer? _timer;
	private Task? _refreshLoop;
	private DiscWorkQueueSnapshot _snapshot = new() { Pending = [] };
	private IReadOnlyList<DiscGroupView> _groups = [];
	private DateTimeOffset _now = DateTimeOffset.UtcNow;

	protected override void OnInitialized() => this.TakeSnapshot();

	protected override void OnAfterRender(bool firstRender)
	{
		if (firstRender)
		{
			this._timer = new PeriodicTimer(RefreshInterval);
			this._refreshLoop = this.RefreshLoopAsync(this._timer, this._cts.Token);
		}
	}

	private async Task RefreshLoopAsync(PeriodicTimer timer, CancellationToken ct)
	{
		try
		{
			while (await timer.WaitForNextTickAsync(ct))
			{
				await this.InvokeAsync(() =>
				{
					this.TakeSnapshot();
					this.StateHasChanged();
				});
			}
		}
		catch (OperationCanceledException)
		{
			// Page closed.
		}
		catch (ObjectDisposedException)
		{
			// Circuit gone.
		}
	}

	private void Refresh() => this.TakeSnapshot();

	private void TakeSnapshot()
	{
		this._snapshot = this.Queue.GetSnapshot();
		this._now = DateTimeOffset.UtcNow;
		this._groups = Group(this._snapshot);
	}

	/// <summary>
	/// Groups the pending items by disc in run order. The active disc comes first (it holds the running item even when
	/// it has nothing pending); every other disc follows in the order it will start.
	/// </summary>
	internal static IReadOnlyList<DiscGroupView> Group(DiscWorkQueueSnapshot snapshot)
	{
		var groups = new List<DiscGroupView>();
		if (snapshot.ActiveDisc is { } active)
		{
			groups.Add(new DiscGroupView(active, IsActive: true, []));
		}

		foreach (var item in snapshot.Pending)
		{
			var group = groups.Find(g => string.Equals(g.DiscKey, item.DiscKey, StringComparison.Ordinal));
			if (group is null)
			{
				group = new DiscGroupView(item.DiscKey, IsActive: false, []);
				groups.Add(group);
			}

			group.Items.Add(item);
		}

		return groups;
	}

	private string Elapsed(DateTimeOffset since)
	{
		var elapsed = this._now - since;
		if (elapsed < TimeSpan.Zero)
		{
			elapsed = TimeSpan.Zero;
		}

		return elapsed.TotalHours >= 1
			? elapsed.ToString(@"h\:mm\:ss")
			: elapsed.ToString(@"m\:ss");
	}

	private static string DiscName(string discKey) =>
		Path.GetFileName(Path.TrimEndingDirectorySeparator(discKey)) is { Length: > 0 } name ? name : discKey;

	private static string KindLabel(DiscWorkKind kind) => kind switch
	{
		DiscWorkKind.Scan => "Scan",
		DiscWorkKind.MenuInspection => "Menu inspection",
		DiscWorkKind.InterlaceProbe => "Interlace probe",
		_ => kind.ToString(),
	};

	private static string KindIcon(DiscWorkKind kind) => kind switch
	{
		DiscWorkKind.Scan => Icons.Material.Filled.Search,
		DiscWorkKind.MenuInspection => Icons.Material.Filled.Menu,
		DiscWorkKind.InterlaceProbe => Icons.Material.Filled.Texture,
		_ => Icons.Material.Filled.Album,
	};

	public async ValueTask DisposeAsync()
	{
		await this._cts.CancelAsync();
		this._timer?.Dispose();
		if (this._refreshLoop is not null)
		{
			await this._refreshLoop;
		}

		this._cts.Dispose();
		GC.SuppressFinalize(this);
	}

	/// <summary>One disc and its pending items, in run order.</summary>
	internal sealed record DiscGroupView(string DiscKey, bool IsActive, List<DiscWorkItemInfo> Items);
}

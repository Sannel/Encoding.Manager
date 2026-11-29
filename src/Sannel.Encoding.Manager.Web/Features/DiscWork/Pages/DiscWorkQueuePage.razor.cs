using Microsoft.AspNetCore.Components;
using MudBlazor;
using Sannel.Encoding.Manager.Web.Features.DiscWork.Dto;
using Sannel.Encoding.Manager.Web.Features.DiscWork.Services;

namespace Sannel.Encoding.Manager.Web.Features.DiscWork.Pages;

/// <summary>
/// Live view of the disc work queue: the item running now and the discs waiting behind it, with each disc's pending
/// scans, menu inspections and interlace probes. The page re-renders as soon as the queue raises
/// <see cref="IDiscWorkQueue.Changed"/>; Blazor Server pushes each render to the browser over the circuit's SignalR
/// connection. A 1-second tick only moves the elapsed-time clocks.
/// </summary>
public partial class DiscWorkQueuePage : ComponentBase, IAsyncDisposable
{
	private static readonly TimeSpan ClockInterval = TimeSpan.FromSeconds(1);

	[Inject]
	private IDiscWorkQueue Queue { get; set; } = default!;

	private readonly CancellationTokenSource _cts = new();
	private PeriodicTimer? _clock;
	private Task? _clockLoop;
	private DiscWorkQueueSnapshot _snapshot = new() { Pending = [] };
	private IReadOnlyList<DiscGroupView> _groups = [];
	private DateTimeOffset _now = DateTimeOffset.UtcNow;
	private DateTimeOffset _updatedAt = DateTimeOffset.UtcNow;

	protected override void OnInitialized()
	{
		this.Queue.Changed += this.OnQueueChanged;
		this.TakeSnapshot();
	}

	protected override void OnAfterRender(bool firstRender)
	{
		if (firstRender)
		{
			this._clock = new PeriodicTimer(ClockInterval);
			this._clockLoop = this.ClockLoopAsync(this._clock, this._cts.Token);
		}
	}

	/// <summary>Raised on the queue's thread: hop onto the circuit's dispatcher and never block the queue.</summary>
	private void OnQueueChanged() => _ = this.InvokeAsync(() =>
	{
		if (this._cts.IsCancellationRequested)
		{
			return;
		}

		this.TakeSnapshot();
		this.StateHasChanged();
	});

	private async Task ClockLoopAsync(PeriodicTimer timer, CancellationToken ct)
	{
		try
		{
			while (await timer.WaitForNextTickAsync(ct))
			{
				// Only re-render while something has a running clock.
				if (this._snapshot.Running is null && this._groups.Count == 0)
				{
					continue;
				}

				await this.InvokeAsync(() =>
				{
					this._now = DateTimeOffset.UtcNow;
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
		this._now = this._updatedAt = DateTimeOffset.UtcNow;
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
		this.Queue.Changed -= this.OnQueueChanged;
		await this._cts.CancelAsync();
		this._clock?.Dispose();
		if (this._clockLoop is not null)
		{
			await this._clockLoop;
		}

		this._cts.Dispose();
		GC.SuppressFinalize(this);
	}

	/// <summary>One disc and its pending items, in run order.</summary>
	internal sealed record DiscGroupView(string DiscKey, bool IsActive, List<DiscWorkItemInfo> Items);
}

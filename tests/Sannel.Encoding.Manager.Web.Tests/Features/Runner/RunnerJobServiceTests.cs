using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Queue.Hubs;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;
using Sannel.Encoding.Manager.Web.Features.Runner.Services;
using RunnerEntity = Sannel.Encoding.Manager.Web.Features.Runner.Entities.Runner;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Runner;

public sealed class RunnerJobServiceTests : IDisposable
{
	private readonly SqliteConnection _connection = new("Data Source=:memory:");
	private readonly IDbContextFactory<AppDbContext> _dbFactory;

	public RunnerJobServiceTests()
	{
		this._connection.Open();
		this._dbFactory = new TestDbFactory(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(this._connection).Options);
		using var ctx = this._dbFactory.CreateDbContext();
		ctx.Database.EnsureCreated();
	}

	[Fact]
	public async Task ClaimingAJobFailsOtherActiveJobsOnTheSameRunner()
	{
		var stale = NewItem("Encoding", sortOrder: 0, runner: "runner-1");
		var staleCancel = NewItem("CancelRequested", sortOrder: 1, runner: "runner-1");
		var otherRunner = NewItem("Encoding", sortOrder: 2, runner: "runner-2");
		var finished = NewItem("Finished", sortOrder: 3, runner: "runner-1");
		var next = NewItem("Queued", sortOrder: 4);
		await this.SeedAsync(stale, staleCancel, otherRunner, finished, next);

		var claimed = await this.CreateService().ClaimNextJobAsync("runner-1");

		Assert.NotNull(claimed);
		Assert.Equal(next.Id, claimed.JobId);
		await using var ctx = await this._dbFactory.CreateDbContextAsync();
		var items = await ctx.EncodeQueueItems.AsNoTracking().ToDictionaryAsync(i => i.Id);
		Assert.Equal("Failed", items[stale.Id].Status);
		Assert.NotNull(items[stale.Id].CompletedAt);
		Assert.Null(items[stale.Id].ProgressPercent);
		Assert.Equal("Failed", items[staleCancel.Id].Status);
		Assert.Equal("Encoding", items[otherRunner.Id].Status);
		Assert.Equal("Finished", items[finished.Id].Status);
		Assert.Equal("Encoding", items[next.Id].Status);
		Assert.Equal("runner-1", items[next.Id].RunnerName);
		var runner = await ctx.Runners.AsNoTracking().SingleAsync(r => r.Name == "runner-1");
		Assert.Equal(next.Id, runner.CurrentJobId);
	}

	[Fact]
	public async Task NothingIsFailedWhenThereIsNoJobToClaim()
	{
		var active = NewItem("Encoding", sortOrder: 0, runner: "runner-1");
		await this.SeedAsync(active);

		Assert.Null(await this.CreateService().ClaimNextJobAsync("runner-1"));

		await using var ctx = await this._dbFactory.CreateDbContextAsync();
		Assert.Equal("Encoding", (await ctx.EncodeQueueItems.AsNoTracking().SingleAsync()).Status);
	}

	private RunnerJobService CreateService() => new(
		this._dbFactory,
		NullLogger<RunnerJobService>.Instance,
		Substitute.For<IHubContext<QueueHub>>(),
		new QueueChangeNotifier(),
		new EphemeralDataProtectionProvider());

	private async Task SeedAsync(params EncodeQueueItem[] items)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync();
		ctx.Runners.Add(new RunnerEntity { Name = "runner-1" });
		ctx.Runners.Add(new RunnerEntity { Name = "runner-2" });
		ctx.EncodeQueueItems.AddRange(items);
		await ctx.SaveChangesAsync();
	}

	private static EncodeQueueItem NewItem(string status, int sortOrder, string? runner = null) => new()
	{
		DiscPath = $"discs/{sortOrder}",
		Status = status,
		SortOrder = sortOrder,
		RunnerName = runner,
		ProgressPercent = status == "Encoding" ? 40 : null,
	};

	public void Dispose() => this._connection.Dispose();

	private sealed class TestDbFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
	{
		public AppDbContext CreateDbContext() => new(options);
	}
}

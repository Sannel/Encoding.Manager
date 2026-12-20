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
using Sannel.Encoding.Manager.Web.Features.Verification.Entities;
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

	[Fact]
	public async Task AFailedJobKeepsItsRunnerAndRecordsTheError()
	{
		var job = NewItem("Encoding", sortOrder: 0, runner: "runner-1");
		await this.SeedAsync(job);

		var updated = await this.CreateService().UpdateJobStatusAsync(job.Id, "Failed", null, null, "HandBrakeCLI exited with code 3.");

		Assert.True(updated);
		await using var ctx = await this._dbFactory.CreateDbContextAsync();
		var item = await ctx.EncodeQueueItems.AsNoTracking().SingleAsync();
		Assert.Equal("Failed", item.Status);
		Assert.Equal("runner-1", item.RunnerName);
		Assert.Equal("HandBrakeCLI exited with code 3.", item.LastError);
	}

	[Fact]
	public async Task AnAbandonedJobSaysWhichRunnerAbandonedIt()
	{
		var stale = NewItem("Encoding", sortOrder: 0, runner: "runner-1");
		var next = NewItem("Queued", sortOrder: 1);
		next.LastError = "old failure";
		await this.SeedAsync(stale, next);

		await this.CreateService().ClaimNextJobAsync("runner-1");

		await using var ctx = await this._dbFactory.CreateDbContextAsync();
		var items = await ctx.EncodeQueueItems.AsNoTracking().ToDictionaryAsync(i => i.Id);
		Assert.Equal("runner-1", items[stale.Id].RunnerName);
		Assert.Contains("runner-1", items[stale.Id].LastError);
		Assert.Null(items[next.Id].LastError);
	}

	[Fact]
	public void LongErrorsAreShortened()
	{
		var error = RunnerJobService.TruncateError(new string('x', RunnerJobService.MaxErrorLength + 50));

		Assert.Equal(RunnerJobService.MaxErrorLength, error!.Length);
		Assert.EndsWith("…", error);
		Assert.Null(RunnerJobService.TruncateError("  "));
	}

	[Fact]
	public async Task FinishedWithReportedOutputsWaitsForVerification()
	{
		var withOutputs = NewItem("Encoding", sortOrder: 0, runner: "runner-1");
		var without = NewItem("Encoding", sortOrder: 1, runner: "runner-2");
		await this.SeedAsync(withOutputs, without);
		await using (var ctx = await this._dbFactory.CreateDbContextAsync())
		{
			ctx.EncodeOutputFiles.Add(new EncodeOutputFile { QueueItemId = withOutputs.Id, RelativePath = "a.mkv" });
			await ctx.SaveChangesAsync();
		}

		var service = this.CreateService();
		await service.UpdateJobStatusAsync(withOutputs.Id, "Finished", 100, null, null);
		await service.UpdateJobStatusAsync(without.Id, "Finished", 100, null, null);

		await using var check = await this._dbFactory.CreateDbContextAsync();
		var verifying = await check.EncodeQueueItems.SingleAsync(i => i.Id == withOutputs.Id);
		Assert.Equal("Verifying", verifying.Status);
		Assert.Null(verifying.CompletedAt);
		Assert.Equal("Finished", (await check.EncodeQueueItems.SingleAsync(i => i.Id == without.Id)).Status);
	}

	[Fact]
	public async Task ClaimCarriesTheTracksToEncodeAgain()
	{
		var retry = NewItem("Queued", sortOrder: 0);
		retry.RetryTrackIndexesJson = "[1,3]";
		await this.SeedAsync(retry);

		var claimed = await this.CreateService().ClaimNextJobAsync("runner-1");

		Assert.Equal([1, 3], claimed!.OnlyTrackIndexes!);
		Assert.Null(RunnerJobService.ParseRetryTrackIndexes(null));
		Assert.Null(RunnerJobService.ParseRetryTrackIndexes("[]"));
		Assert.Null(RunnerJobService.ParseRetryTrackIndexes("not json"));
	}

	[Fact]
	public async Task AJobQueuedAgainKeepsItsLastRunnerButBelongsToNoneUntilClaimed()
	{
		var retry = NewItem("Queued", sortOrder: 0, runner: "runner-1");
		retry.StartedAt = DateTimeOffset.UtcNow.AddHours(-2);
		retry.CompletedAt = DateTimeOffset.UtcNow.AddHours(-1);
		retry.RetryTrackIndexesJson = "[0]";
		await this.SeedAsync(retry);
		var service = this.CreateService();

		// The runner that last encoded it cannot report on it while it waits in the queue.
		Assert.Equal(JobOwnership.OtherRunner, await service.GetJobOwnershipAsync(retry.Id, "runner-1"));

		await service.ClaimNextJobAsync("runner-2");

		Assert.Equal(JobOwnership.Owned, await service.GetJobOwnershipAsync(retry.Id, "runner-2"));
		Assert.Equal(JobOwnership.OtherRunner, await service.GetJobOwnershipAsync(retry.Id, "runner-1"));
		await using var check = await this._dbFactory.CreateDbContextAsync();
		var claimed = await check.EncodeQueueItems.SingleAsync(i => i.Id == retry.Id);
		Assert.Equal("runner-2", claimed.RunnerName);
		Assert.True(claimed.StartedAt > retry.StartedAt);
		Assert.Null(claimed.CompletedAt);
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

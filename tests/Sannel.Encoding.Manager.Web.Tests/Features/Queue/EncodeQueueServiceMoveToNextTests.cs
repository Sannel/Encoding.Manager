using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.Queue.Dto;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Queue.Hubs;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Queue;

public sealed class EncodeQueueServiceMoveToNextTests : IDisposable
{
	private readonly SqliteConnection _connection = new("Data Source=:memory:");
	private readonly IDbContextFactory<AppDbContext> _dbFactory;

	public EncodeQueueServiceMoveToNextTests()
	{
		this._connection.Open();
		this._dbFactory = new TestDbFactory(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(this._connection).Options);
		using var ctx = this._dbFactory.CreateDbContext();
		ctx.Database.EnsureCreated();
	}

	[Fact]
	public async Task MovesAQueuedItemAheadOfOtherQueuedItemsButBehindActiveOnes()
	{
		var finished = NewItem("Finished", 0);
		var encoding = NewItem("Encoding", 1);
		var queuedA = NewItem("Queued", 2);
		var queuedB = NewItem("Queued", 3);
		var target = NewItem("Queued", 4);
		await this.SeedAsync(finished, encoding, queuedA, queuedB, target);

		var result = await this.CreateService().MoveToNextAsync(target.Id, TestContext.Current.CancellationToken);

		Assert.Equal(MoveToNextResult.Moved, result);
		Assert.Equal([finished.Id, encoding.Id, target.Id, queuedA.Id, queuedB.Id], await this.OrderAsync());
		Assert.Equal(target.Id, await this.NextClaimedAsync());
	}

	[Fact]
	public async Task AlreadyNextChangesNothing()
	{
		var encoding = NewItem("Encoding", 0);
		var next = NewItem("Queued", 1);
		var later = NewItem("Queued", 2);
		await this.SeedAsync(encoding, next, later);

		var result = await this.CreateService().MoveToNextAsync(next.Id, TestContext.Current.CancellationToken);

		Assert.Equal(MoveToNextResult.AlreadyNext, result);
		Assert.Equal([encoding.Id, next.Id, later.Id], await this.OrderAsync());
	}

	[Theory]
	[InlineData("Encoding")]
	[InlineData("Finished")]
	[InlineData("Failed")]
	public async Task OnlyQueuedItemsCanMove(string status)
	{
		var queued = NewItem("Queued", 0);
		var other = NewItem(status, 1);
		await this.SeedAsync(queued, other);

		var result = await this.CreateService().MoveToNextAsync(other.Id, TestContext.Current.CancellationToken);

		Assert.Equal(MoveToNextResult.NotQueued, result);
		Assert.Equal([queued.Id, other.Id], await this.OrderAsync());
	}

	[Fact]
	public async Task UnknownIdIsNotFound()
	{
		var result = await this.CreateService().MoveToNextAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

		Assert.Equal(MoveToNextResult.NotFound, result);
	}

	private EncodeQueueService CreateService() => new(
		this._dbFactory,
		Substitute.For<IHubContext<QueueHub>>(),
		new QueueChangeNotifier());

	private async Task SeedAsync(params EncodeQueueItem[] items)
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(TestContext.Current.CancellationToken);
		ctx.EncodeQueueItems.AddRange(items);
		await ctx.SaveChangesAsync(TestContext.Current.CancellationToken);
	}

	private async Task<List<Guid>> OrderAsync()
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(TestContext.Current.CancellationToken);
		return await ctx.EncodeQueueItems.AsNoTracking()
			.OrderBy(i => i.SortOrder)
			.Select(i => i.Id)
			.ToListAsync(TestContext.Current.CancellationToken);
	}

	/// <summary>The item a runner would claim next (same query as <c>RunnerJobService.ClaimNextJobAsync</c>).</summary>
	private async Task<Guid?> NextClaimedAsync()
	{
		await using var ctx = await this._dbFactory.CreateDbContextAsync(TestContext.Current.CancellationToken);
		return await ctx.EncodeQueueItems.AsNoTracking()
			.Where(i => i.Status == "Queued")
			.OrderBy(i => i.SortOrder)
			.Select(i => (Guid?)i.Id)
			.FirstOrDefaultAsync(TestContext.Current.CancellationToken);
	}

	private static EncodeQueueItem NewItem(string status, int sortOrder) => new()
	{
		DiscPath = $"discs/{sortOrder}",
		Status = status,
		SortOrder = sortOrder,
	};

	public void Dispose() => this._connection.Dispose();

	private sealed class TestDbFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
	{
		public AppDbContext CreateDbContext() => new(options);
	}
}

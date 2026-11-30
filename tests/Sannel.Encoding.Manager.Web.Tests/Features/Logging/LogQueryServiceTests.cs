using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.Logging.Dto;
using Sannel.Encoding.Manager.Web.Features.Logging.Entities;
using Sannel.Encoding.Manager.Web.Features.Logging.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Logging;

public sealed class LogQueryServiceTests : IDisposable
{
	private static readonly DateTimeOffset T0 = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
	private static readonly Guid Job = Guid.NewGuid();

	private readonly SqliteConnection _connection = new("Data Source=:memory:");
	private readonly IDbContextFactory<AppDbContext> _dbFactory;

	public LogQueryServiceTests()
	{
		this._connection.Open();
		this._dbFactory = new TestDbFactory(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(this._connection).Options);
		using var ctx = this._dbFactory.CreateDbContext();
		ctx.Database.EnsureCreated();
		ctx.LogEntries.AddRange(
			Entry("server warning", "Warning", "Server", minutes: 0),
			Entry("job failed on runner", "Error", "Server", minutes: 1, runner: "arcade-1", job: Job),
			Entry("handbrake crashed", "Critical", "arcade-1", minutes: 2, runner: "arcade-1", job: Job, exception: "System.Exception: exit 3"),
			Entry("upload slow", "Warning", "arcade-2", minutes: 3, runner: "arcade-2"));
		ctx.SaveChanges();
	}

	[Fact]
	public async Task ReturnsNewestFirstWithTheTotal()
	{
		var result = await this.QueryAsync(new LogQuery { Take = 2 });

		Assert.Equal(4, result.TotalCount);
		Assert.Equal(["upload slow", "handbrake crashed"], result.Entries.Select(e => e.Message));
	}

	[Fact]
	public async Task JobIdReturnsServerAndRunnerEntriesAboutTheJob()
	{
		var result = await this.QueryAsync(new LogQuery { JobId = Job });

		Assert.Equal(["handbrake crashed", "job failed on runner"], result.Entries.Select(e => e.Message));
	}

	[Fact]
	public async Task RunnerNameIncludesServerEntriesThatNameTheRunner()
	{
		var result = await this.QueryAsync(new LogQuery { RunnerName = "arcade-1" });

		Assert.Equal(2, result.TotalCount);
	}

	[Fact]
	public async Task SourceServerOnlyReturnsServerEntries()
	{
		var result = await this.QueryAsync(new LogQuery { Source = "server" });

		Assert.All(result.Entries, e => Assert.Equal("Server", e.Source));
		Assert.Equal(2, result.TotalCount);
	}

	[Fact]
	public async Task MinimumLevelIncludesHigherLevels()
	{
		var result = await this.QueryAsync(new LogQuery { MinimumLevel = "error" });

		Assert.Equal(["handbrake crashed", "job failed on runner"], result.Entries.Select(e => e.Message));
	}

	[Fact]
	public async Task SearchLooksInExceptionsToo()
	{
		var result = await this.QueryAsync(new LogQuery { Search = "exit 3" });

		Assert.Equal("handbrake crashed", Assert.Single(result.Entries).Message);
	}

	[Fact]
	public async Task SinceAndUntilFilterByTime()
	{
		var result = await this.QueryAsync(new LogQuery { Since = T0.AddMinutes(1), Until = T0.AddMinutes(2).ToOffset(TimeSpan.FromHours(-7)) });

		Assert.Equal(["handbrake crashed", "job failed on runner"], result.Entries.Select(e => e.Message));
	}

	[Fact]
	public async Task UnknownLevelIsRejected()
	{
		await Assert.ThrowsAsync<ArgumentException>(() => this.QueryAsync(new LogQuery { MinimumLevel = "Debug" }));
	}

	private Task<LogQueryResult> QueryAsync(LogQuery query) =>
		new LogQueryService(this._dbFactory).QueryAsync(query, TestContext.Current.CancellationToken);

	private static LogEntry Entry(string message, string level, string source, int minutes, string? runner = null, Guid? job = null, string? exception = null) => new()
	{
		Message = message,
		Level = level,
		Source = source,
		Category = "Test",
		Timestamp = T0.AddMinutes(minutes),
		RunnerName = runner,
		JobId = job,
		Exception = exception,
	};

	public void Dispose() => this._connection.Dispose();

	private sealed class TestDbFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
	{
		public AppDbContext CreateDbContext() => new(options);
	}
}

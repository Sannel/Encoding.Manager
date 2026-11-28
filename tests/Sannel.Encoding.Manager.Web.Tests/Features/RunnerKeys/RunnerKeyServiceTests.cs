using System.Security.Claims;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.RunnerKeys.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.RunnerKeys;

public sealed class RunnerKeyServiceTests : IDisposable
{
	private readonly SqliteConnection _connection = new("Data Source=:memory:");
	private readonly IDbContextFactory<AppDbContext> _dbFactory;
	private readonly RunnerKeyService _service;
	private readonly ClaimsPrincipal _user = new(new ClaimsIdentity([new Claim("name", "Admin User")], "test"));

	public RunnerKeyServiceTests()
	{
		this._connection.Open();
		this._dbFactory = new TestDbFactory(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(this._connection).Options);
		using var ctx = this._dbFactory.CreateDbContext();
		ctx.Database.EnsureCreated();
		this._service = new RunnerKeyService(this._dbFactory);
	}

	[Fact]
	public async Task CreateStoresOnlyTheHashAndFindsTheRunner()
	{
		var created = await this._service.CreateRunnerAsync("  runner-01 ", this._user);

		Assert.Equal("runner-01", created.RunnerName);
		Assert.StartsWith("ser_", created.Key);
		Assert.True(created.Key.Length > 40);
		await using var ctx = await this._dbFactory.CreateDbContextAsync();
		var stored = await ctx.RunnerApiKeys.AsNoTracking().SingleAsync();
		Assert.NotEqual(created.Key, stored.KeyHash);
		Assert.DoesNotContain(created.Key, stored.KeyHash);
		Assert.Equal("Admin User", stored.CreatedBy);
		Assert.StartsWith(stored.KeyPrefix, created.Key, StringComparison.Ordinal);

		var found = await this._service.FindByKeyAsync(created.Key);
		Assert.NotNull(found);
		Assert.Equal(created.RunnerId, found.RunnerId);
		Assert.Equal("runner-01", found.Name);
	}

	[Fact]
	public async Task NamesAreUniqueIgnoringCase()
	{
		await this._service.CreateRunnerAsync("Runner-01", this._user);

		await Assert.ThrowsAsync<InvalidOperationException>(() => this._service.CreateRunnerAsync("runner-01", this._user));
	}

	[Theory]
	[InlineData("")]
	[InlineData("   ")]
	[InlineData("bad\nname")]
	public async Task InvalidNamesAreRejected(string name) =>
		await Assert.ThrowsAsync<ArgumentException>(() => this._service.CreateRunnerAsync(name, this._user));

	[Fact]
	public async Task RotateReplacesTheKeyAndRevokeRemovesIt()
	{
		var created = await this._service.CreateRunnerAsync("runner-01", this._user);

		var rotated = await this._service.RotateAsync(created.RunnerId, this._user);
		Assert.Null(await this._service.FindByKeyAsync(created.Key));
		Assert.NotNull(await this._service.FindByKeyAsync(rotated.Key));

		Assert.True(await this._service.RevokeAsync(created.RunnerId));
		Assert.Null(await this._service.FindByKeyAsync(rotated.Key));
		Assert.False(await this._service.RevokeAsync(created.RunnerId));

		var listed = Assert.Single(await this._service.ListAsync());
		Assert.False(listed.HasKey);
		Assert.Equal("runner-01", listed.Name);
	}

	[Theory]
	[InlineData("sem_mcp-style-key")]
	[InlineData("not-a-key")]
	[InlineData("ser_unknown")]
	public async Task UnknownOrForeignKeysAreNotFound(string key) =>
		Assert.Null(await this._service.FindByKeyAsync(key));

	[Fact]
	public async Task DeletingTheRunnerDeletesItsKey()
	{
		var created = await this._service.CreateRunnerAsync("runner-01", this._user);
		await using (var ctx = await this._dbFactory.CreateDbContextAsync())
		{
			await ctx.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = ON;");
			ctx.Runners.Remove(await ctx.Runners.SingleAsync());
			await ctx.SaveChangesAsync();
		}

		Assert.Null(await this._service.FindByKeyAsync(created.Key));
	}

	public void Dispose() => this._connection.Dispose();

	private sealed class TestDbFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
	{
		public AppDbContext CreateDbContext() => new(options);
	}
}

using Microsoft.EntityFrameworkCore;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.Logging.Dto;
using Sannel.Encoding.Manager.Web.Features.Logging.Entities;

namespace Sannel.Encoding.Manager.Web.Features.Logging.Services;

/// <inheritdoc />
public class LogQueryService : ILogQueryService
{
	/// <summary>Largest page <see cref="QueryAsync"/> returns.</summary>
	public const int MaxTake = 500;

	/// <summary>The level names that are stored (Warning and above), lowest first.</summary>
	public static readonly IReadOnlyList<string> Levels = ["Warning", "Error", "Critical"];

	private readonly IDbContextFactory<AppDbContext> _contextFactory;

	public LogQueryService(IDbContextFactory<AppDbContext> contextFactory) =>
		this._contextFactory = contextFactory;

	/// <inheritdoc />
	public async Task<LogQueryResult> QueryAsync(LogQuery query, CancellationToken ct = default)
	{
		await using var context = await this._contextFactory.CreateDbContextAsync(ct);
		var entries = context.LogEntries.AsNoTracking().AsQueryable();

		if (LevelsFrom(query.MinimumLevel) is { } levels)
		{
			entries = entries.Where(e => levels.Contains(e.Level));
		}

		if (!string.IsNullOrWhiteSpace(query.Source))
		{
			var source = query.Source.Trim();
			entries = string.Equals(source, "Server", StringComparison.OrdinalIgnoreCase)
				? entries.Where(e => e.Source == null || e.Source == "Server")
				: entries.Where(e => e.Source == source);
		}

		if (!string.IsNullOrWhiteSpace(query.RunnerName))
		{
			var runner = query.RunnerName.Trim();
			entries = entries.Where(e => e.RunnerName == runner || e.Source == runner);
		}

		if (query.JobId is { } jobId)
		{
			entries = entries.Where(e => e.JobId == jobId);
		}

		if (!string.IsNullOrWhiteSpace(query.Search))
		{
			var search = query.Search.Trim();
			entries = entries.Where(e => e.Message.Contains(search) || (e.Exception != null && e.Exception.Contains(search)));
		}

		// Timestamps are stored as UTC ISO-8601 text, so comparing UTC values compares them in time order.
		if (query.Since is { } since)
		{
			var from = since.ToUniversalTime();
			entries = entries.Where(e => e.Timestamp >= from);
		}

		if (query.Until is { } until)
		{
			var to = until.ToUniversalTime();
			entries = entries.Where(e => e.Timestamp <= to);
		}

		var total = await entries.CountAsync(ct);
		var page = await entries
			.OrderByDescending(e => e.Timestamp)
			.ThenByDescending(e => e.Id)
			.Skip(Math.Max(0, query.Skip))
			.Take(Math.Clamp(query.Take, 1, MaxTake))
			.ToListAsync(ct);

		return new LogQueryResult(total, page);
	}

	/// <inheritdoc />
	public async Task<LogEntry?> GetAsync(long id, CancellationToken ct = default)
	{
		await using var context = await this._contextFactory.CreateDbContextAsync(ct);
		return await context.LogEntries.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, ct);
	}

	/// <summary>
	/// The stored level names at or above <paramref name="minimumLevel"/>, or null for no level filter.
	/// </summary>
	/// <exception cref="ArgumentException">The level is not Warning, Error or Critical.</exception>
	internal static List<string>? LevelsFrom(string? minimumLevel)
	{
		if (string.IsNullOrWhiteSpace(minimumLevel))
		{
			return null;
		}

		var all = Levels;
		for (var i = 0; i < all.Count; i++)
		{
			if (string.Equals(all[i], minimumLevel.Trim(), StringComparison.OrdinalIgnoreCase))
			{
				return all.Skip(i).ToList();
			}
		}

		throw new ArgumentException($"Unknown log level \"{minimumLevel}\"; use {string.Join(", ", all)}.", nameof(minimumLevel));
	}
}

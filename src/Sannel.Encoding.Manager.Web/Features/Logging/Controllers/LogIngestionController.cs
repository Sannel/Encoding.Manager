using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Sannel.Encoding.Manager.Web.Features.Data;
using Sannel.Encoding.Manager.Web.Features.Logging.Dto;
using Sannel.Encoding.Manager.Web.Features.Logging.Entities;
using Sannel.Encoding.Manager.Web.Features.Logging.Services;
using Sannel.Encoding.Manager.Web.Features.Runner.Authentication;

namespace Sannel.Encoding.Manager.Web.Features.Logging.Controllers;

/// <summary>Receives log entries shipped by runners. The entries' source is the authenticated runner's name.</summary>
[ApiController]
[Route("api/logs")]
[Authorize(Policy = RunnerKeyDefaults.Policy)]
public class LogIngestionController : ControllerBase
{
	private readonly IDbContextFactory<AppDbContext> _contextFactory;
	private readonly ILogger<LogIngestionController> _logger;

	public LogIngestionController(IDbContextFactory<AppDbContext> contextFactory, ILogger<LogIngestionController> logger) =>
		(this._contextFactory, this._logger) = (contextFactory, logger);

	[HttpPost("ingest")]
	public async Task<IActionResult> IngestAsync([FromBody] LogIngestRequest request)
	{
		if (request.Entries is null || request.Entries.Count == 0)
		{
			return this.BadRequest("No log entries provided.");
		}

		// The source is the runner the key belongs to; whatever the request says is ignored.
		var source = AuthenticatedRunner.FromPrincipal(this.User)?.Name;
		if (source is null)
		{
			return this.Forbid();
		}

		const int maxBatchSize = 1000;
		if (request.Entries.Count > maxBatchSize)
		{
			return this.BadRequest($"Batch size exceeds maximum of {maxBatchSize}.");
		}

		await using var context = await this._contextFactory.CreateDbContextAsync();

		// Tie each entry to the job this runner was working on when it was written, so a job's logs can be listed.
		var first = request.Entries.Min(e => e.Timestamp);
		var last = request.Entries.Max(e => e.Timestamp);
		var earliestEnd = first - LogEntryLinks.AfterJobGrace;
		var jobs = (await context.EncodeQueueItems
			.AsNoTracking()
			.Where(i => i.RunnerName == source && i.StartedAt != null)
			.Select(i => new { i.Id, i.StartedAt, i.CompletedAt })
			.ToListAsync())
			.Where(j => j.StartedAt <= last && (j.CompletedAt is null || j.CompletedAt >= earliestEnd))
			.Select(j => new RunnerJobWindow(j.Id, j.StartedAt!.Value, j.CompletedAt))
			.ToList();

		var entities = request.Entries.Select(e => new LogEntry
		{
			Timestamp = e.Timestamp,
			Level = e.Level,
			Category = e.Category,
			Message = e.Message,
			Exception = e.Exception,
			Source = source,
			RunnerName = source,
			JobId = LogEntryLinks.JobAt(e.Timestamp, jobs),
		});

		context.LogEntries.AddRange(entities);
		await context.SaveChangesAsync();

		this._logger.LogDebug("Ingested {Count} log entries from {Source}.", request.Entries.Count, source);

		return this.Ok(new { Ingested = request.Entries.Count });
	}
}

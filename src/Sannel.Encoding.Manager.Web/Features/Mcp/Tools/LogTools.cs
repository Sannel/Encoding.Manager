using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Sannel.Encoding.Manager.Web.Features.Logging.Dto;
using Sannel.Encoding.Manager.Web.Features.Logging.Entities;
using Sannel.Encoding.Manager.Web.Features.Logging.Services;
using Sannel.Encoding.Manager.Web.Features.Mcp.Dto;

namespace Sannel.Encoding.Manager.Web.Features.Mcp.Tools;

/// <summary>MCP tools that read the application logs (server and runner entries).</summary>
[McpServerToolType]
public class LogTools
{
	/// <summary>Longest exception text <c>get_logs</c> returns per entry.</summary>
	internal const int ListExceptionLength = 2000;

	private readonly ILogQueryService _logs;

	public LogTools(ILogQueryService logs) => this._logs = logs;

	[McpServerTool(Name = "get_logs", ReadOnly = true, Idempotent = true)]
	[Description("""
		Reads the application logs, newest first: warnings, errors and critical entries from the server and from every
		runner (runners ship their logs to the server). Use it to find out why something failed, e.g. an encode job
		with status "Failed" (pass its get_queue id as jobId), a runner that stopped picking up work (runnerName), or a
		scan / Jellyfin / MCP error (search). Each entry says who wrote it (source: "Server" or a runner name), which
		runner it is about (runnerName) and which queue item it is about (jobId, when known).
		Exceptions are shortened to 2000 characters here; get_log_entry returns one entry in full.
		""")]
	public async Task<McpLogPage> GetLogsAsync(
		[Description("Lowest level to include: Warning (default, everything stored), Error or Critical.")] string? minimumLevel = null,
		[Description("Encode queue item id (get_queue id): only entries about that job.")] Guid? jobId = null,
		[Description("Runner name: entries written by that runner or about it.")] string? runnerName = null,
		[Description("\"Server\" for server entries only, or a runner name for that runner's own entries.")] string? source = null,
		[Description("Text to find in the message or exception (case-sensitive on PostgreSQL).")] string? search = null,
		[Description("Only entries from the last this many minutes.")] int? sinceMinutes = null,
		[Description("Number of entries to skip (for paging).")] int skip = 0,
		[Description("Maximum number of entries to return (1-200).")] int take = 50,
		[Description("Include exception text and stack traces.")] bool includeExceptions = true,
		CancellationToken ct = default)
	{
		var query = new LogQuery
		{
			MinimumLevel = minimumLevel,
			JobId = jobId,
			RunnerName = runnerName,
			Source = source,
			Search = search,
			Since = sinceMinutes is > 0 ? DateTimeOffset.UtcNow.AddMinutes(-sinceMinutes.Value) : null,
			Skip = Math.Max(0, skip),
			Take = Math.Clamp(take, 1, 200),
		};

		LogQueryResult result;
		try
		{
			result = await this._logs.QueryAsync(query, ct);
		}
		catch (ArgumentException ex)
		{
			throw new McpException(ex.Message);
		}

		return new McpLogPage
		{
			TotalCount = result.TotalCount,
			Entries = result.Entries.Select(e => ToDto(e, includeExceptions ? ListExceptionLength : 0)).ToList(),
		};
	}

	[McpServerTool(Name = "get_log_entry", ReadOnly = true, Idempotent = true)]
	[Description("Returns one log entry in full, including its whole exception and stack trace. Get the id from get_logs.")]
	public async Task<McpLogEntry> GetLogEntryAsync(
		[Description("The log entry id from get_logs.")] long id,
		CancellationToken ct = default)
	{
		var entry = await this._logs.GetAsync(id, ct) ?? throw new McpException($"No log entry has id {id}.");
		return ToDto(entry, int.MaxValue);
	}

	/// <summary>Maps an entry, keeping at most <paramref name="exceptionLength"/> characters of its exception (0 drops it).</summary>
	internal static McpLogEntry ToDto(LogEntry entry, int exceptionLength)
	{
		var exception = exceptionLength > 0 && !string.IsNullOrEmpty(entry.Exception) ? entry.Exception : null;
		var truncated = exception is not null && exception.Length > exceptionLength;
		return new McpLogEntry
		{
			Id = entry.Id,
			Timestamp = entry.Timestamp,
			Level = entry.Level,
			Source = entry.Source ?? "Server",
			RunnerName = entry.RunnerName,
			JobId = entry.JobId,
			Category = entry.Category,
			Message = entry.Message,
			Exception = truncated ? string.Concat(exception.AsSpan(0, exceptionLength), "…") : exception,
			ExceptionTruncated = truncated,
		};
	}
}

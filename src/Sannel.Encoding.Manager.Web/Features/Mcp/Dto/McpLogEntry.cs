namespace Sannel.Encoding.Manager.Web.Features.Mcp.Dto;

/// <summary>A log entry returned by <c>get_logs</c> / <c>get_log_entry</c>.</summary>
public class McpLogEntry
{
	public required long Id { get; init; }

	public required DateTimeOffset Timestamp { get; init; }

	/// <summary>Warning, Error or Critical.</summary>
	public required string Level { get; init; }

	/// <summary>"Server", or the runner that wrote the entry.</summary>
	public required string Source { get; init; }

	/// <summary>The runner the entry is about (the runner itself, or the runner a server entry names).</summary>
	public string? RunnerName { get; init; }

	/// <summary>The encode queue item the entry is about, when known (get_queue id).</summary>
	public Guid? JobId { get; init; }

	/// <summary>The logger category, usually the class that wrote it.</summary>
	public required string Category { get; init; }

	public required string Message { get; init; }

	/// <summary>Exception and stack trace, when there was one (shortened in get_logs; get_log_entry has it all).</summary>
	public string? Exception { get; init; }

	/// <summary>True when <see cref="Exception"/> was shortened.</summary>
	public bool ExceptionTruncated { get; init; }
}

namespace Sannel.Encoding.Manager.Web.Features.Logging.Entities;

public class LogEntry
{
	public long Id { get; set; }
	public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
	public string Level { get; set; } = string.Empty;
	public string Category { get; set; } = string.Empty;
	public string Message { get; set; } = string.Empty;
	public string? Exception { get; set; }

	/// <summary>Who wrote the entry: "Server", or the name of the runner that shipped it.</summary>
	public string? Source { get; set; }

	/// <summary>
	/// The runner the entry is about. For runner entries this is the runner itself; for server entries it is the runner
	/// named in the message (e.g. "Job … failed on runner …"). Null when no runner is involved.
	/// </summary>
	public string? RunnerName { get; set; }

	/// <summary>
	/// The encode queue item the entry is about, when known: the job the runner was working on when it logged the entry,
	/// or the job named in a server entry.
	/// </summary>
	public Guid? JobId { get; set; }
}

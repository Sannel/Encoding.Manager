namespace Sannel.Encoding.Manager.Web.Features.Logging.Dto;

/// <summary>Filters for <see cref="Services.ILogQueryService.QueryAsync"/>. Every filter is optional.</summary>
public class LogQuery
{
	/// <summary>Lowest level to include: Warning, Error or Critical. Null includes everything stored.</summary>
	public string? MinimumLevel { get; set; }

	/// <summary>Who wrote the entry: "Server" or a runner name.</summary>
	public string? Source { get; set; }

	/// <summary>Entries about this runner: written by it, or server entries that name it.</summary>
	public string? RunnerName { get; set; }

	/// <summary>Entries about this encode queue item.</summary>
	public Guid? JobId { get; set; }

	/// <summary>Text to find in the message or exception.</summary>
	public string? Search { get; set; }

	/// <summary>Only entries at or after this time.</summary>
	public DateTimeOffset? Since { get; set; }

	/// <summary>Only entries at or before this time.</summary>
	public DateTimeOffset? Until { get; set; }

	public int Skip { get; set; }

	public int Take { get; set; } = 50;
}

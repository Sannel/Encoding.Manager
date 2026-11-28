using Sannel.Encoding.Manager.DiscMenu.Model;

namespace Sannel.Encoding.Manager.Web.Features.DiscMenu.Dto;

/// <summary>Snapshot of a disc menu inspection.</summary>
public class DiscMenuJobStatus
{
	public required DiscMenuJobState State { get; init; }

	public DateTimeOffset? StartedAt { get; init; }

	/// <summary>
	/// While <see cref="State"/> is <see cref="DiscMenuJobState.Queued"/>: the disc's place in the disc work queue
	/// (0 = this disc is being worked on, N = N other discs ahead).
	/// </summary>
	public int? QueuePosition { get; init; }

	public DiscMenuMap? Map { get; init; }

	/// <summary>Absolute folder holding the menu screenshots when completed.</summary>
	public string? ScreenshotFolder { get; init; }

	public string? Error { get; init; }
}

namespace Sannel.Encoding.Manager.Web.Features.Queue.Dto;

/// <summary>Outcome of <c>IEncodeQueueService.MoveToNextAsync</c>.</summary>
public enum MoveToNextResult
{
	/// <summary>The item now sits ahead of every other queued item.</summary>
	Moved,

	/// <summary>The item was already the next queued item; nothing changed.</summary>
	AlreadyNext,

	/// <summary>No queue item has that id.</summary>
	NotFound,

	/// <summary>The item is not waiting in the queue (it is encoding, finished, failed, canceled or cleared).</summary>
	NotQueued,
}

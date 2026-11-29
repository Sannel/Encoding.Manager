namespace Sannel.Encoding.Manager.Web.Features.Queue.Services;

/// <summary>Rules for a queue item's optional display name (<c>EncodeQueueItem.Name</c>).</summary>
public static class QueueItemName
{
	/// <summary>Longest name stored; longer names are cut.</summary>
	public const int MaxLength = 200;

	/// <summary>Trims the name, collapses line breaks to spaces and caps it at <see cref="MaxLength"/>; blank becomes null.</summary>
	public static string? Normalize(string? name)
	{
		if (string.IsNullOrWhiteSpace(name))
		{
			return null;
		}

		var cleaned = string.Join(' ', name.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
		return cleaned.Length <= MaxLength ? cleaned : cleaned[..MaxLength].TrimEnd();
	}
}

namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Services;

/// <summary>A Jellyfin metadata request could not be completed; the message is safe to show to the user or AI client.</summary>
public sealed class JellyfinMetadataException : Exception
{
	public JellyfinMetadataException(string message)
		: base(message)
	{
	}

	public JellyfinMetadataException(string message, Exception innerException)
		: base(message, innerException)
	{
	}
}

namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Services;

/// <summary>A stored Jellyfin credential (API key or SFTP password) could not be decrypted and must be re-entered.</summary>
public sealed class JellyfinCredentialException(string message, Exception innerException)
	: InvalidOperationException(message, innerException);

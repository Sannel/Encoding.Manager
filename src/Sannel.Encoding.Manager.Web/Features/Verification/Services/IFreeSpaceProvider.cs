namespace Sannel.Encoding.Manager.Web.Features.Verification.Services;

/// <summary>Reads how much room a drive has.</summary>
public interface IFreeSpaceProvider
{
	/// <summary>Bytes available to the server on the drive holding <paramref name="path"/>, or null when it cannot be read.</summary>
	long? GetAvailableBytes(string path);
}

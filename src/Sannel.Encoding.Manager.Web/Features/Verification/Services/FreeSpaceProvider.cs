namespace Sannel.Encoding.Manager.Web.Features.Verification.Services;

/// <inheritdoc />
public sealed class FreeSpaceProvider : IFreeSpaceProvider
{
	/// <inheritdoc />
	public long? GetAvailableBytes(string path)
	{
		try
		{
			// Unix: DriveInfo takes any path and reports the filesystem mounted there. Windows: it needs the drive
			// root ("G:\"); a UNC share has none, so its free space is unknown.
			var name = OperatingSystem.IsWindows() ? Path.GetPathRoot(Path.GetFullPath(path)) : path;
			return string.IsNullOrEmpty(name) ? null : new DriveInfo(name).AvailableFreeSpace;
		}
		catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}
}

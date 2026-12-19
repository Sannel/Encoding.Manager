using Sannel.Encoding.Manager.Web.Features.Settings.Entities;
using Sannel.Encoding.Manager.Web.Features.Verification.Dto;

namespace Sannel.Encoding.Manager.Web.Features.Verification.Services;

/// <summary>Chooses the library root and path a verified file is moved to.</summary>
public interface ILibraryDestinationResolver
{
	/// <summary>
	/// The file goes into its category's folder, keeping its path below the tracks folder. The root is the one that
	/// already holds the title's folder in that category; otherwise the reachable root with the most free space.
	/// A root without room for the file is not used.
	/// </summary>
	/// <param name="settings">Library roots, category folder names and the tracks folder.</param>
	/// <param name="category">A <c>LibraryCategory</c> value.</param>
	/// <param name="relativePath">The file's path relative to the output root.</param>
	/// <param name="fileSizeBytes">Size of the file, to check a root has room.</param>
	LibraryDestinationResult Resolve(AppSettings settings, string category, string relativePath, long fileSizeBytes);
}

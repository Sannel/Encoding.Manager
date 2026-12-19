namespace Sannel.Encoding.Manager.Web.Features.Verification.Dto;

/// <summary>Where in the library a verified file goes.</summary>
/// <param name="RootLabel">Label of the chosen library root.</param>
/// <param name="RelativePath">Path under that root, starting with the category folder (forward slashes).</param>
/// <param name="PhysicalPath">The same place as an absolute path on the server.</param>
public sealed record LibraryDestination(string RootLabel, string RelativePath, string PhysicalPath);

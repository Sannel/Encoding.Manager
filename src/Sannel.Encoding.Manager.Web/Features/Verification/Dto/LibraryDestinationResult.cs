namespace Sannel.Encoding.Manager.Web.Features.Verification.Dto;

/// <summary>Outcome of choosing a library destination for a file (a C# 15 union).</summary>
public union LibraryDestinationResult(
	LibraryDestination,
	LibraryDestinationUnavailable);

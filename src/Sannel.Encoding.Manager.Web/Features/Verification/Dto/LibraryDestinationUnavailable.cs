namespace Sannel.Encoding.Manager.Web.Features.Verification.Dto;

/// <summary>No library root can take the file.</summary>
/// <param name="Reason">Why (no root is reachable, none has room, the settings are incomplete).</param>
public sealed record LibraryDestinationUnavailable(string Reason);

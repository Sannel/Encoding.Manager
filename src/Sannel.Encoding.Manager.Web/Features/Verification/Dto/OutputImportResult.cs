namespace Sannel.Encoding.Manager.Web.Features.Verification.Dto;

/// <summary>Outcome of <c>IOutputVerificationService.ImportAsync</c>: the new job and its files, or why nothing was queued.</summary>
public sealed class OutputImportResult
{
	/// <summary>The verify-only job that was created; null when nothing was queued.</summary>
	public Guid? JobId { get; init; }

	/// <summary>The files queued for verification, relative to the output root.</summary>
	public IReadOnlyList<string> Files { get; init; } = [];

	/// <summary>Why nothing was queued; null on success.</summary>
	public string? Error { get; init; }

	public static OutputImportResult Failed(string error) => new() { Error = error };
}

namespace Sannel.Encoding.Manager.Web.Features.Verification.Services;

/// <summary>Moves a verified file from the output root to the destination root.</summary>
public interface IOutputFileMover
{
	/// <summary>
	/// Copies <paramref name="sourcePath"/> to <paramref name="destinationPath"/> (replacing any file there), checks
	/// the copy's size, deletes the source and removes the folders it leaves empty, up to but not including
	/// <paramref name="sourceRoot"/>. Throws when the copy fails; the source is then left untouched.
	/// </summary>
	Task MoveAsync(string sourcePath, string destinationPath, string sourceRoot, CancellationToken ct = default);
}

namespace Sannel.Encoding.Manager.Web.Features.Verification.Services;

/// <inheritdoc />
public sealed class OutputFileMover : IOutputFileMover
{
	/// <summary>Suffix of a copy in progress, so a half-written file is never mistaken for a finished one.</summary>
	internal const string PartialSuffix = ".partial";

	private const int BufferSize = 1024 * 1024;

	private readonly ILogger<OutputFileMover> _logger;

	public OutputFileMover(ILogger<OutputFileMover> logger) => this._logger = logger;

	/// <inheritdoc />
	public async Task MoveAsync(string sourcePath, string destinationPath, string sourceRoot, CancellationToken ct = default)
	{
		var destinationDirectory = Path.GetDirectoryName(destinationPath);
		if (!string.IsNullOrEmpty(destinationDirectory))
		{
			Directory.CreateDirectory(destinationDirectory);
		}

		var partialPath = destinationPath + PartialSuffix;
		try
		{
			long sourceLength;
			await using (var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true))
			await using (var target = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
			{
				sourceLength = source.Length;
				await source.CopyToAsync(target, BufferSize, ct);
				await target.FlushAsync(ct);
			}

			var copiedLength = new FileInfo(partialPath).Length;
			if (copiedLength != sourceLength)
			{
				throw new IOException($"The copy is {copiedLength} bytes but the source is {sourceLength} bytes.");
			}

			File.Move(partialPath, destinationPath, overwrite: true);
		}
		catch
		{
			TryDelete(partialPath);
			throw;
		}

		// The copy is confirmed: failing to tidy up the source must not undo that.
		try
		{
			File.Delete(sourcePath);
			PruneEmptyDirectories(Path.GetDirectoryName(sourcePath), sourceRoot);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			this._logger.LogWarning(ex, "Moved {Source} to {Destination} but could not remove the source", sourcePath, destinationPath);
		}
	}

	private static void PruneEmptyDirectories(string? directory, string sourceRoot)
	{
		var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceRoot));
		while (!string.IsNullOrEmpty(directory))
		{
			var current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
			if (current.Length <= root.Length
				|| !current.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
				|| Directory.EnumerateFileSystemEntries(current).Any())
			{
				return;
			}

			Directory.Delete(current);
			directory = Path.GetDirectoryName(current);
		}
	}

	private static void TryDelete(string path)
	{
		try
		{
			File.Delete(path);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// Nothing more to do: the original failure is the one that matters.
		}
	}
}

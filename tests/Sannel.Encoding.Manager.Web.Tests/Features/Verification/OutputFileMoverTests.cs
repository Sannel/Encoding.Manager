using Microsoft.Extensions.Logging.Abstractions;
using Sannel.Encoding.Manager.Web.Features.Verification.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Verification;

public sealed class OutputFileMoverTests : IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), $"mover-{Guid.NewGuid():N}");
	private readonly string _sourceRoot;
	private readonly string _destinationRoot;
	private readonly OutputFileMover _mover = new(NullLogger<OutputFileMover>.Instance);

	public OutputFileMoverTests()
	{
		this._sourceRoot = Path.Combine(this._root, "tracks");
		this._destinationRoot = Path.Combine(this._root, "library");
		Directory.CreateDirectory(this._sourceRoot);
		Directory.CreateDirectory(this._destinationRoot);
	}

	[Fact]
	public async Task MovesTheFileAndPrunesTheEmptySourceFolders()
	{
		var source = this.WriteSource("Movies/Film (1999)/Film (1999) - 1080p.mkv", "encoded");
		var destination = Path.Combine(this._destinationRoot, "Movies", "Film (1999)", "Film (1999) - 1080p.mkv");

		await this._mover.MoveAsync(source, destination, this._sourceRoot, TestContext.Current.CancellationToken);

		Assert.Equal("encoded", File.ReadAllText(destination));
		Assert.False(File.Exists(source));
		Assert.False(File.Exists(destination + OutputFileMover.PartialSuffix));
		Assert.False(Directory.Exists(Path.Combine(this._sourceRoot, "Movies")));
		Assert.True(Directory.Exists(this._sourceRoot));
	}

	[Fact]
	public async Task KeepsSourceFoldersThatStillHoldOtherFiles()
	{
		var source = this.WriteSource("Show/Season 01/e01.mkv", "one");
		var sibling = this.WriteSource("Show/Season 01/e02.mkv", "two");

		await this._mover.MoveAsync(source, Path.Combine(this._destinationRoot, "Show", "Season 01", "e01.mkv"), this._sourceRoot, TestContext.Current.CancellationToken);

		Assert.False(File.Exists(source));
		Assert.True(File.Exists(sibling));
	}

	[Fact]
	public async Task ReplacesAnExistingDestinationFile()
	{
		var source = this.WriteSource("a.mkv", "new encode");
		var destination = Path.Combine(this._destinationRoot, "a.mkv");
		File.WriteAllText(destination, "old");

		await this._mover.MoveAsync(source, destination, this._sourceRoot, TestContext.Current.CancellationToken);

		Assert.Equal("new encode", File.ReadAllText(destination));
	}

	[Fact]
	public async Task AFailedCopyLeavesTheSourceAndNoPartialFile()
	{
		var source = this.WriteSource("a.mkv", "encoded");
		// A directory where the partial file should go makes the copy fail.
		var destination = Path.Combine(this._destinationRoot, "a.mkv");
		Directory.CreateDirectory(destination + OutputFileMover.PartialSuffix);

		await Assert.ThrowsAnyAsync<Exception>(
			() => this._mover.MoveAsync(source, destination, this._sourceRoot, TestContext.Current.CancellationToken));

		Assert.Equal("encoded", File.ReadAllText(source));
		Assert.False(File.Exists(destination));
	}

	private string WriteSource(string relativePath, string content)
	{
		var path = Path.Combine(this._sourceRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, content);
		return path;
	}

	public void Dispose() => Directory.Delete(this._root, recursive: true);
}

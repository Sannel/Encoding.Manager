using System.Text.Json;
using Sannel.Encoding.Manager.Web.Features.Queue.Dto;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Queue;

public class QueueItemSourceLabelTests
{
	private static string Tracks(params string?[] sources) =>
		JsonSerializer.Serialize(sources.Select(s => new EncodeTrackConfig { SourceRelativePath = s, OutputName = "x" }).ToList());

	[Fact]
	public void SingleFileJobShowsTheVideoFileName()
	{
		var label = QueueItemSourceLabel.For(null, "Downloads/FromTor", Tracks("Addams Family Values (1993).mkv"));

		Assert.Equal("Addams Family Values (1993).mkv", label.Display);
		Assert.Equal("Downloads/FromTor/Addams Family Values (1993).mkv", label.Full);
	}

	[Fact]
	public void SingleFileInASubfolderShowsOnlyTheFileName()
	{
		var label = QueueItemSourceLabel.For(null, "Downloads/FromTor", Tracks("The Addams Family/movie.mkv"));

		Assert.Equal("movie.mkv", label.Display);
		Assert.Equal("Downloads/FromTor/The Addams Family/movie.mkv", label.Full);
	}

	[Fact]
	public void LongNamesAreCutWithAnEllipsis()
	{
		var name = "The.Addams.Family.1991.1080p.BluRay.x264.DTS-HD.MA.5.1-SOMEGROUP.mkv";

		var label = QueueItemSourceLabel.For(null, "Downloads/FromTor", Tracks(name));

		Assert.Equal(QueueItemSourceLabel.MaxLength, label.Display.Length);
		Assert.EndsWith("…", label.Display);
		Assert.StartsWith("The.Addams.Family.1991", label.Display);
		Assert.EndsWith(name, label.Full);
	}

	[Fact]
	public void MultiFileJobShowsTheFolderName()
	{
		var label = QueueItemSourceLabel.For(null, "Downloads/Continuum Seasons 1 to 4 Mp4 1080p", Tracks("a.mp4", "b.mp4"));

		Assert.Equal("Continuum Seasons 1 to 4 Mp4 1080p", label.Display);
	}

	[Fact]
	public void DiscJobShowsTheDiscFolderName()
	{
		var label = QueueItemSourceLabel.For(null, "Downloads/Disks/003/THE WIND RISES/", JsonSerializer.Serialize(new List<EncodeTrackConfig> { new() { TitleNumber = 1 } }));

		Assert.Equal("THE WIND RISES", label.Display);
	}

	[Fact]
	public void ANameWinsOverTheSourceButTheTooltipKeepsThePath()
	{
		var label = QueueItemSourceLabel.For("  The Addams Family (1991) ", "Downloads/FromTor", Tracks("taf.1991.mkv"));

		Assert.Equal("The Addams Family (1991)", label.Display);
		Assert.Equal("Downloads/FromTor/taf.1991.mkv", label.Full);
	}

	[Fact]
	public void ABlankNameFallsBackToTheSource()
	{
		Assert.Equal("taf.1991.mkv", QueueItemSourceLabel.For("   ", "Downloads/FromTor", Tracks("taf.1991.mkv")).Display);
	}

	[Theory]
	[InlineData(null, null)]
	[InlineData("   ", null)]
	[InlineData("  The Addams Family  ", "The Addams Family")]
	[InlineData("Red Dwarf\r\nBack to Earth", "Red Dwarf Back to Earth")]
	public void NamesAreNormalized(string? input, string? expected)
	{
		Assert.Equal(expected, QueueItemName.Normalize(input));
	}

	[Fact]
	public void LongNamesAreCappedWhenStored()
	{
		Assert.Equal(QueueItemName.MaxLength, QueueItemName.Normalize(new string('a', 500))!.Length);
	}

	[Fact]
	public void BadTracksJsonFallsBackToTheFolderName()
	{
		Assert.Equal("FromTor", QueueItemSourceLabel.For(null, "Downloads/FromTor", "not json").Display);
	}
}

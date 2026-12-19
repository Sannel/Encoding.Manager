using Sannel.Encoding.Manager.HandBrake;

namespace Sannel.Encoding.Runner.Tests.Features.Encoding;

public class ExpectedDurationTests
{
	private static readonly TitleInfo _title = new()
	{
		Duration = TimeSpan.FromMinutes(60),
		Chapters =
		[
			new ChapterInfo { ChapterNumber = 1, Duration = TimeSpan.FromMinutes(10) },
			new ChapterInfo { ChapterNumber = 2, Duration = TimeSpan.FromMinutes(20) },
			new ChapterInfo { ChapterNumber = 3, Duration = TimeSpan.FromMinutes(30) },
		],
	};

	[Fact]
	public void WholeTitleUsesTheTitleDuration() =>
		Assert.Equal(3600, ExpectedDuration.Seconds(_title, null, null));

	[Theory]
	[InlineData(2, 3, 3000)]
	[InlineData(1, 1, 600)]
	[InlineData(2, null, 3000)]
	[InlineData(null, 2, 1800)]
	public void ChapterRangeSumsItsChapters(int? start, int? end, double expected) =>
		Assert.Equal(expected, ExpectedDuration.Seconds(_title, start, end));

	[Fact]
	public void ARangeWithNoKnownChaptersFallsBackToTheTitle()
	{
		Assert.Equal(3600, ExpectedDuration.Seconds(_title, 7, 9));
		Assert.Equal(90, ExpectedDuration.Seconds(new TitleInfo { Duration = TimeSpan.FromSeconds(90) }, 1, 2));
	}
}

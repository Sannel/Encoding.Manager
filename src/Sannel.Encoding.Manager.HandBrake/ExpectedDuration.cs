namespace Sannel.Encoding.Manager.HandBrake;

/// <summary>Works out how long an encoded file should be from the scan of its source.</summary>
public static class ExpectedDuration
{
	/// <summary>
	/// The length in seconds of the title, or of the chapter range when one is given. 0 when it is not known (the
	/// server then skips the length check).
	/// </summary>
	public static double Seconds(TitleInfo title, int? startChapter, int? endChapter)
	{
		if ((startChapter is not null || endChapter is not null) && title.Chapters.Count > 0)
		{
			var first = startChapter ?? int.MinValue;
			var last = endChapter ?? int.MaxValue;
			var range = title.Chapters
				.Where(c => c.ChapterNumber >= first && c.ChapterNumber <= last)
				.Sum(c => c.Duration.TotalSeconds);
			if (range > 0)
			{
				return range;
			}
		}

		return Math.Max(0, title.Duration.TotalSeconds);
	}
}

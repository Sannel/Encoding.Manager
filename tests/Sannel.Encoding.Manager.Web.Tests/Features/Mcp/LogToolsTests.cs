using Sannel.Encoding.Manager.Web.Features.Logging.Entities;
using Sannel.Encoding.Manager.Web.Features.Mcp.Tools;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Queue.Pages;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Mcp;

public class LogToolsTests
{
	[Fact]
	public void LongExceptionsAreShortenedAndFlagged()
	{
		var entry = new LogEntry { Id = 7, Level = "Error", Message = "m", Exception = new string('e', 50) };

		var dto = LogTools.ToDto(entry, 10);

		Assert.Equal(11, dto.Exception!.Length);
		Assert.True(dto.ExceptionTruncated);
		Assert.Equal("Server", dto.Source);
	}

	[Fact]
	public void ExceptionsCanBeLeftOut()
	{
		var dto = LogTools.ToDto(new LogEntry { Exception = "trace" }, 0);

		Assert.Null(dto.Exception);
		Assert.False(dto.ExceptionTruncated);
	}

	[Theory]
	[InlineData("Failed", "arcade-1", "Failed on arcade-1")]
	[InlineData("Encoding", "arcade-1", "Encoding on arcade-1")]
	[InlineData("Finished", "arcade-2", "Encoded by arcade-2")]
	[InlineData("Queued", "arcade-2", "Last encoded by arcade-2")]
	[InlineData("Queued", null, null)]
	[InlineData("Failed", null, null)]
	public void QueueShowsWhichRunnerRanTheJob(string status, string? runner, string? expected) =>
		Assert.Equal(expected, QueuePage.RunnerLabel(new EncodeQueueItem { Status = status, RunnerName = runner }));
}

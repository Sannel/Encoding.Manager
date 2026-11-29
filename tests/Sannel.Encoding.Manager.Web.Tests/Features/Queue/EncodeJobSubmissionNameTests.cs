using NSubstitute;
using Sannel.Encoding.Manager.Web.Features.Queue.Dto;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;
using Sannel.Encoding.Manager.Web.Features.Scan.Dto;
using Sannel.Encoding.Manager.Web.Features.Scan.Services;
using Sannel.Encoding.Manager.Web.Features.Settings.Entities;
using Sannel.Encoding.Manager.Web.Features.Settings.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Queue;

public class EncodeJobSubmissionNameTests
{
	[Theory]
	[InlineData("  The Addams Family (1991)  ", "The Addams Family (1991)")]
	[InlineData("   ", null)]
	[InlineData(null, null)]
	public async Task TheJobNameIsStoredNormalized(string? name, string? expected)
	{
		var queue = Substitute.For<IEncodeQueueService>();
		EncodeQueueItem? added = null;
		await queue.AddItemAsync(Arg.Do<EncodeQueueItem>(i => added = i), Arg.Any<CancellationToken>());
		var settings = Substitute.For<ISettingsService>();
		settings.GetSettingsAsync(Arg.Any<CancellationToken>()).Returns(new AppSettings());
		var service = new EncodeJobSubmissionService(queue, settings);

		var result = await service.SubmitAsync(new EncodeJobSubmission
		{
			Name = name,
			DiscPath = "Downloads/FromTor",
			Mode = "Files",
			Tracks = [new EncodeTrackConfig { SourceRelativePath = "taf.1991.mkv", OutputName = "The Addams Family" }],
			CreatedVia = "MCP",
		}, TestContext.Current.CancellationToken);

		Assert.True(result.Accepted);
		Assert.NotNull(added);
		Assert.Equal(expected, added.Name);
	}
}

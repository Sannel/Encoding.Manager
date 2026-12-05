using NSubstitute;
using Sannel.Encoding.Manager.Web.Features.Queue.Dto;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;
using Sannel.Encoding.Manager.Web.Features.Scan.Dto;
using Sannel.Encoding.Manager.Web.Features.Scan.Services;
using Sannel.Encoding.Manager.Web.Features.Settings.Entities;
using Sannel.Encoding.Manager.Web.Features.Settings.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Queue;

public class EncodeJobSubmissionImdbIdTests
{
	private readonly IEncodeQueueService _queue = Substitute.For<IEncodeQueueService>();
	private readonly EncodeJobSubmissionService _service;
	private EncodeQueueItem? _added;

	public EncodeJobSubmissionImdbIdTests()
	{
		this._queue.AddItemAsync(Arg.Do<EncodeQueueItem>(i => this._added = i), Arg.Any<CancellationToken>());
		var settings = Substitute.For<ISettingsService>();
		settings.GetSettingsAsync(Arg.Any<CancellationToken>()).Returns(new AppSettings());
		this._service = new EncodeJobSubmissionService(this._queue, settings);
	}

	private Task<EncodeJobSubmissionResult> SubmitAsync(string? imdbId, int? tvdbId = null) =>
		this._service.SubmitAsync(new EncodeJobSubmission
		{
			DiscPath = "Discs/SPIRITED",
			Mode = "Titles",
			ImdbId = imdbId,
			TvdbId = tvdbId,
			Tracks = [new EncodeTrackConfig { TitleNumber = 1, OutputName = "Spirited", MovieYear = "2022" }],
			CreatedVia = "UI",
		}, TestContext.Current.CancellationToken);

	[Theory]
	[InlineData(" tt10999120 ", "tt10999120")]
	[InlineData("", null)]
	[InlineData(null, null)]
	public async Task ImdbId_IsStoredNormalized(string? imdbId, string? expected)
	{
		var result = await this.SubmitAsync(imdbId);

		Assert.True(result.Accepted);
		Assert.Equal(expected, this._added!.ImdbId);
	}

	[Fact]
	public async Task InvalidImdbId_IsRejected()
	{
		var result = await this.SubmitAsync("10999120");

		Assert.False(result.Accepted);
		Assert.Null(this._added);
	}

	[Fact]
	public async Task ImdbIdOnTvJob_IsRejected()
	{
		var result = await this.SubmitAsync("tt10999120", tvdbId: 71326);

		Assert.False(result.Accepted);
		Assert.Null(this._added);
	}
}

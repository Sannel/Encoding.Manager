using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using NSubstitute;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Services;
using Sannel.Encoding.Manager.Web.Features.Mcp.Dto;
using Sannel.Encoding.Manager.Web.Features.Mcp.Options;
using Sannel.Encoding.Manager.Web.Features.Mcp.Services;
using Sannel.Encoding.Manager.Web.Features.Mcp.Tools;
using Sannel.Encoding.Manager.Web.Features.Queue.Dto;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;
using Sannel.Encoding.Manager.Web.Features.Scan.Services;
using Sannel.Encoding.Manager.Web.Features.Tvdb.Services;
using Sannel.Encoding.Manager.Web.Features.Verification.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Mcp;

/// <summary>requeue_job starts a failed or canceled job over, and refuses every other status.</summary>
public class RequeueJobMcpTests
{
	private readonly IEncodeQueueService _queue = Substitute.For<IEncodeQueueService>();

	private QueueTools CreateTools() => new(
		new McpQueueRequestBuilder(
			Substitute.For<IFilesystemService>(),
			Substitute.For<IBackgroundScanCoordinator>(),
			Substitute.For<IPresetService>(),
			Substitute.For<ITvdbService>(),
			Options.Create(new McpOptions())),
		Substitute.For<IEncodeJobSubmissionService>(),
		this._queue,
		new McpCaller(Substitute.For<IHttpContextAccessor>()),
		Substitute.For<IOutputVerificationService>(),
		this._presets);

	private readonly IPresetService _presets = Substitute.For<IPresetService>();

	[Fact]
	public async Task UpdateQueueItemSetsTheGivenPresetsAndName()
	{
		var id = Guid.NewGuid();
		var ct = TestContext.Current.CancellationToken;
		this._presets.GetPresetsAsync(Arg.Any<CancellationToken>()).Returns([new EncodingPreset { Label = "A" }, new EncodingPreset { Label = "B" }]);
		this._queue.GetItemAsync(id, Arg.Any<CancellationToken>()).Returns(new EncodeQueueItem
		{
			Id = id,
			Status = "Queued",
			TracksJson = """[{"OutputName":"one"},{"OutputName":"two"}]""",
		});

		await this.CreateTools().UpdateQueueItemAsync(id, "New name", "A", [new McpTrackPreset { TrackIndex = 1, PresetLabel = "B" }], ct);

		await this._queue.Received(1).UpdateTracksAsync(id, Arg.Is<List<EncodeTrackConfig>>(t =>
			t.Count == 2 && t[0].PresetLabel == "A" && t[1].PresetLabel == "B" && t[1].OutputName == "two"), Arg.Any<CancellationToken>());
		await this._queue.Received(1).UpdateNameAsync(id, "New name", Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task UpdateQueueItemRejectsAnUnknownPresetOrTrack()
	{
		var id = Guid.NewGuid();
		var ct = TestContext.Current.CancellationToken;
		this._presets.GetPresetsAsync(Arg.Any<CancellationToken>()).Returns([new EncodingPreset { Label = "A" }]);
		this._queue.GetItemAsync(id, Arg.Any<CancellationToken>()).Returns(new EncodeQueueItem { Id = id, Status = "Queued", TracksJson = """[{"OutputName":"one"}]""" });

		await Assert.ThrowsAsync<McpException>(() => this.CreateTools().UpdateQueueItemAsync(id, presetLabel: "Nope", ct: ct));
		await Assert.ThrowsAsync<McpException>(() => this.CreateTools().UpdateQueueItemAsync(id, trackPresets: [new McpTrackPreset { TrackIndex = 3, PresetLabel = "A" }], ct: ct));

		await this._queue.DidNotReceive().UpdateTracksAsync(Arg.Any<Guid>(), Arg.Any<List<EncodeTrackConfig>>(), Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("up", null, true)]
	[InlineData("down", null, true)]
	[InlineData(null, 3, false)]
	public async Task MoveQueueItemUsesDirectionOrPosition(string? direction, int? position, bool byDirection)
	{
		var id = Guid.NewGuid();
		this._queue.MoveItemAsync(id, Arg.Any<MoveDirection>(), Arg.Any<CancellationToken>()).Returns(true);
		this._queue.MoveToIndexAsync(id, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);

		var result = await this.CreateTools().MoveQueueItemAsync(id, direction, position, TestContext.Current.CancellationToken);

		Assert.Equal("Moved", result.Status);
		if (byDirection)
		{
			await this._queue.Received(1).MoveItemAsync(id, direction == "up" ? MoveDirection.Up : MoveDirection.Down, Arg.Any<CancellationToken>());
		}
		else
		{
			await this._queue.Received(1).MoveToIndexAsync(id, 3, Arg.Any<CancellationToken>());
		}
	}

	[Theory]
	[InlineData("Failed")]
	[InlineData("Canceled")]
	public async Task AFailedOrCanceledJobIsQueuedAgain(string status)
	{
		var id = Guid.NewGuid();
		var ct = TestContext.Current.CancellationToken;
		this._queue.GetItemAsync(id, Arg.Any<CancellationToken>()).Returns(new EncodeQueueItem { Id = id, Status = status });
		this._queue.ResetToQueuedAsync(id, Arg.Any<CancellationToken>()).Returns(true);

		var result = await this.CreateTools().RequeueJobAsync(id, ct);

		Assert.Equal("Queued", result.Status);
		await this._queue.Received(1).ResetToQueuedAsync(id, Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("Queued")]
	[InlineData("Encoding")]
	[InlineData("Verifying")]
	[InlineData("Finished")]
	public async Task AJobThatHasNotFailedIsLeftAlone(string status)
	{
		var id = Guid.NewGuid();
		this._queue.GetItemAsync(id, Arg.Any<CancellationToken>()).Returns(new EncodeQueueItem { Id = id, Status = status });

		await Assert.ThrowsAsync<McpException>(() => this.CreateTools().RequeueJobAsync(id, TestContext.Current.CancellationToken));

		await this._queue.DidNotReceive().ResetToQueuedAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("Queued")]
	[InlineData("Failed")]
	[InlineData("Canceled")]
	[InlineData("Finished")]
	public async Task AJobNobodyIsWorkingOnCanBeDeleted(string status)
	{
		var id = Guid.NewGuid();
		this._queue.GetItemAsync(id, Arg.Any<CancellationToken>()).Returns(new EncodeQueueItem { Id = id, Status = status });

		var result = await this.CreateTools().DeleteQueueItemAsync(id, TestContext.Current.CancellationToken);

		Assert.Equal("Deleted", result.Status);
		await this._queue.Received(1).DeleteItemAsync(id, Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("Encoding")]
	[InlineData("Verifying")]
	[InlineData("CancelRequested")]
	public async Task AJobBeingWorkedOnIsNotDeleted(string status)
	{
		var id = Guid.NewGuid();
		this._queue.GetItemAsync(id, Arg.Any<CancellationToken>()).Returns(new EncodeQueueItem { Id = id, Status = status });

		await Assert.ThrowsAsync<McpException>(() => this.CreateTools().DeleteQueueItemAsync(id, TestContext.Current.CancellationToken));

		await this._queue.DidNotReceive().DeleteItemAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task AnUnknownJobIsReported()
	{
		var id = Guid.NewGuid();
		this._queue.GetItemAsync(id, Arg.Any<CancellationToken>()).Returns((EncodeQueueItem?)null);

		await Assert.ThrowsAsync<McpException>(() => this.CreateTools().RequeueJobAsync(id, TestContext.Current.CancellationToken));
	}
}

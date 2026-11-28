using Sannel.Encoding.Manager.DiscMenu.Model;
using Sannel.Encoding.Manager.Web.Features.DiscMenu.Dto;
using Sannel.Encoding.Manager.Web.Features.Mcp.Tools;

namespace Sannel.Encoding.Manager.Web.Tests.Features.DiscMenu;

/// <summary>The union-based status must map to the same MCP result shape clients already rely on.</summary>
public class DiscMenuStatusMappingTests
{
	private static readonly DateTimeOffset _at = new(2026, 11, 28, 8, 0, 0, TimeSpan.Zero);

	[Fact]
	public void QueuedReportsPositionAndPolling()
	{
		var result = DiscMenuTools.ToResult(new MenuInspectionQueued(_at, 2));

		Assert.Equal("Queued", result.Status);
		Assert.Equal(2, result.QueuePosition);
		Assert.NotNull(result.PollAfterSeconds);
		Assert.Null(result.MenuMap);
	}

	[Fact]
	public void RunningIsReportedAsInspecting()
	{
		var result = DiscMenuTools.ToResult(new MenuInspectionRunning(_at));

		Assert.Equal("Inspecting", result.Status);
		Assert.NotNull(result.PollAfterSeconds);
	}

	[Fact]
	public void CompletedCarriesTheMap()
	{
		var map = new DiscMenuMap();

		var result = DiscMenuTools.ToResult(new MenuInspectionCompleted(_at, map, "/tmp/menus"));

		Assert.Equal("Completed", result.Status);
		Assert.Same(map, result.MenuMap);
		Assert.Null(result.PollAfterSeconds);
		Assert.Null(result.Error);
	}

	[Theory]
	[InlineData(false, "Failed")]
	[InlineData(true, "Unavailable")]
	public void FailuresCarryTheError(bool unavailable, string expectedStatus)
	{
		DiscMenuJobStatus status = unavailable
			? new MenuInspectionUnavailable(null, "libbluray missing")
			: new MenuInspectionFailed(_at, "libbluray missing");

		var result = DiscMenuTools.ToResult(status);

		Assert.Equal(expectedStatus, result.Status);
		Assert.Equal("libbluray missing", result.Error);
		Assert.Null(result.MenuMap);
	}
}

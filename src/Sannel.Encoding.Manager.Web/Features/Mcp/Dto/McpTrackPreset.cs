using System.ComponentModel;

namespace Sannel.Encoding.Manager.Web.Features.Mcp.Dto;

/// <summary>The preset to use for one track of a queued job (<c>update_queue_item</c>).</summary>
public class McpTrackPreset
{
	[Description("0-based index of the track in the job.")]
	public required int TrackIndex { get; init; }

	[Description("Preset label from list_presets.")]
	public required string PresetLabel { get; init; }
}

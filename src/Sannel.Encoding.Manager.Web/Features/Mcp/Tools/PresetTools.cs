using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Services;
using Sannel.Encoding.Manager.Web.Features.Mcp.Dto;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;

namespace Sannel.Encoding.Manager.Web.Features.Mcp.Tools;

/// <summary>MCP tools for HandBrake presets.</summary>
[McpServerToolType]
public class PresetTools
{
	private readonly IPresetService _presetService;
	private readonly IFilesystemService _filesystem;

	public PresetTools(IPresetService presetService, IFilesystemService filesystem)
	{
		this._presetService = presetService;
		this._filesystem = filesystem;
	}

	[McpServerTool(Name = "list_presets", ReadOnly = true, Idempotent = true)]
	[Description("Lists the HandBrake presets configured on the server. Pass a label as presetLabel to queue_encode_job.")]
	public async Task<IReadOnlyList<McpPresetDto>> ListPresetsAsync(CancellationToken ct) =>
		(await this._presetService.GetPresetsAsync(ct))
			.Select(p => new McpPresetDto { Label = p.Label, PresetName = p.PresetName })
			.ToList();

	[McpServerTool(Name = "add_preset", Destructive = false)]
	[Description("""
		Adds a HandBrake preset, like "Add Preset" on the Settings page: a preset JSON file exported from HandBrake, found
		with list_roots / browse_directory. The preset name is read from the file. label is the name jobs use.
		""")]
	public async Task<McpPresetDto> AddPresetAsync(
		[Description("Label jobs will use as presetLabel, e.g. \"4K AV1\".")] string label,
		[Description("Root label (from list_roots).")] string rootLabel,
		[Description("Path of the .json preset file relative to the root.")] string relativePath,
		CancellationToken ct)
	{
		label = (label ?? string.Empty).Trim();
		if (label.Length == 0)
		{
			throw new McpException("label is required.");
		}

		var existing = await this._presetService.GetPresetsAsync(ct);
		if (existing.Any(p => string.Equals(p.Label, label, StringComparison.OrdinalIgnoreCase)))
		{
			throw new McpException($"A preset is already labelled '{label}'.");
		}

		var path = McpToolHelpers.NormalizePath(relativePath);
		if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
		{
			throw new McpException("The preset must be a .json file exported from HandBrake.");
		}

		var fullPath = McpToolHelpers.Guard(() => this._filesystem.ResolvePhysicalPath(rootLabel, path));
		var presetName = PresetService.ExtractPresetNameFromFile(fullPath)
			?? throw new McpException($"No HandBrake preset could be read from {rootLabel}:{path}.");

		await this._presetService.AddPresetAsync(new EncodingPreset
		{
			Label = label,
			PresetName = presetName,
			RootLabel = rootLabel,
			RelativePath = path,
		}, ct);
		return new McpPresetDto { Label = label, PresetName = presetName };
	}

	[McpServerTool(Name = "delete_preset", Destructive = true)]
	[Description("""
		Removes a preset, like the delete button on the Settings page (the JSON file is left alone). Queued jobs that
		name it can no longer be encoded until they get another preset (update_queue_item). Confirm with the user first.
		""")]
	public async Task<McpPresetDto> DeletePresetAsync(
		[Description("The preset's label (from list_presets).")] string label,
		CancellationToken ct)
	{
		var presets = await this._presetService.GetPresetsAsync(ct);
		var preset = presets.FirstOrDefault(p => string.Equals(p.Label, label?.Trim(), StringComparison.OrdinalIgnoreCase))
			?? throw new McpException($"No preset is labelled '{label}'. Presets: {string.Join(", ", presets.Select(p => p.Label))}.");
		await this._presetService.DeletePresetAsync(preset.Id, ct);
		return new McpPresetDto { Label = preset.Label, PresetName = preset.PresetName };
	}
}

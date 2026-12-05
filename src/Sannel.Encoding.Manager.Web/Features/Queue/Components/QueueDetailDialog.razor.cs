using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Options;
using MudBlazor;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Options;
using Sannel.Encoding.Manager.Web.Features.Logging.Dto;
using Sannel.Encoding.Manager.Web.Features.Logging.Entities;
using Sannel.Encoding.Manager.Web.Features.Logging.Services;
using Sannel.Encoding.Manager.Web.Features.Queue.Dto;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;

namespace Sannel.Encoding.Manager.Web.Features.Queue.Components;

public partial class QueueDetailDialog : ComponentBase
{
	[CascadingParameter]
	private IMudDialogInstance MudDialog { get; set; } = default!;

	[Parameter]
	public required EncodeQueueItem Item { get; set; }

	[Inject]
	private IPresetService PresetService { get; set; } = default!;

	[Inject]
	private IEncodeQueueService EncodeQueueService { get; set; } = default!;

	[Inject]
	private IOptions<FilesystemOptions> FilesystemOptions { get; set; } = default!;

	[Inject]
	private ISnackbar Snackbar { get; set; } = default!;

	[Inject]
	private ILogQueryService LogQueryService { get; set; } = default!;

	/// <summary>Most log entries the dialog shows for one job; the Logs page (filtered by job) has the rest.</summary>
	internal const int MaxJobLogs = 100;

	private IReadOnlyList<EncodingPreset> _presets = [];
	private List<EncodeTrackConfig> _tracks = [];

	/// <summary>The movie year of the job's tracks, when set.</summary>
	private string? MovieYear =>
		this._tracks.Select(t => t.MovieYear).FirstOrDefault(y => !string.IsNullOrWhiteSpace(y));
	private List<string> _encodingCommands = [];
	private string _discRootLabel = string.Empty;
	private string _discRelativePath = string.Empty;
	private string? _globalPresetLabel;
	private bool _isSaving;
	private string? _name;
	private IReadOnlyList<LogEntry> _jobLogs = [];
	private int _jobLogTotal;

	protected override async Task OnInitializedAsync()
	{
		this._name = this.Item.Name;
		this._presets = await this.PresetService.GetPresetsAsync();
		try
		{
			this._tracks = JsonSerializer.Deserialize<List<EncodeTrackConfig>>(this.Item.TracksJson) ?? [];
		}
		catch
		{
			this._tracks = [];
		}

		this.ParseDiscPath(this.Item.DiscPath);
		await this.LoadJobLogsAsync();

		if (!string.IsNullOrEmpty(this.Item.EncodingCommandsJson))
		{
			try
			{
				this._encodingCommands = JsonSerializer.Deserialize<List<string>>(this.Item.EncodingCommandsJson) ?? [];
			}
			catch
			{
				this._encodingCommands = [];
			}
		}
	}

	private async Task LoadJobLogsAsync()
	{
		try
		{
			var result = await this.LogQueryService.QueryAsync(new LogQuery { JobId = this.Item.Id, Take = MaxJobLogs });
			this._jobLogs = result.Entries;
			this._jobLogTotal = result.TotalCount;
		}
		catch (Exception ex)
		{
			this.Snackbar.Add($"Could not load this job's logs: {ex.Message}", Severity.Warning);
		}
	}

	private static Color LevelColor(string level) => level switch
	{
		"Warning" => Color.Warning,
		"Error" or "Critical" => Color.Error,
		_ => Color.Default,
	};

	private void ParseDiscPath(string discPath)
	{
		if (!string.IsNullOrWhiteSpace(this.Item.DiscRootLabel))
		{
			this._discRootLabel = this.Item.DiscRootLabel;
			this._discRelativePath = string.IsNullOrWhiteSpace(discPath)
				? "/"
				: discPath.Replace('\\', '/');
			return;
		}

		foreach (var root in this.FilesystemOptions.Value.Roots)
		{
			var canonicalRoot = Path.GetFullPath(root.Path);
			var canonicalDisc = Path.GetFullPath(discPath);
			if (canonicalDisc.StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase))
			{
				var relative = Path.GetRelativePath(canonicalRoot, canonicalDisc);
				this._discRootLabel = root.Label;
				this._discRelativePath = relative.Replace('\\', '/');
				return;
			}
		}

		this._discRootLabel = string.Empty;
		this._discRelativePath = Path.GetFileName(discPath.TrimEnd(Path.DirectorySeparatorChar)) ?? discPath;
	}

	private bool ShowSourcePath =>
		this._tracks.Any(track => !string.IsNullOrWhiteSpace(track.SourceRelativePath));

	private bool ShowTitleColumn =>
		!string.Equals(this.Item.Mode, "Files", StringComparison.OrdinalIgnoreCase);

	private bool ShowAnglesColumn =>
		this._tracks.Any(t => t.AngleCount > 1);

	private void ApplyGlobalPreset(string? label)
	{
		this._globalPresetLabel = label;
		foreach (var track in this._tracks)
		{
			track.PresetLabel = label;
		}
	}

	private async Task SaveAsync()
	{
		this._isSaving = true;
		try
		{
			if (!string.Equals(QueueItemName.Normalize(this._name), this.Item.Name, StringComparison.Ordinal))
			{
				await this.EncodeQueueService.UpdateNameAsync(this.Item.Id, this._name);
			}

			await this.EncodeQueueService.UpdateTracksAsync(this.Item.Id, this._tracks);
			this.Snackbar.Add("Queue item updated.", Severity.Success);
			this.MudDialog.Close(DialogResult.Ok(true));
		}
		catch (Exception ex)
		{
			this.Snackbar.Add($"Failed to save: {ex.Message}", Severity.Error);
		}
		finally
		{
			this._isSaving = false;
		}
	}

	private void Cancel() => this.MudDialog.Cancel();
}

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
using Sannel.Encoding.Manager.Web.Features.Verification.Entities;
using Sannel.Encoding.Manager.Web.Features.Verification.Services;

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

	[Inject]
	private IOutputVerificationService VerificationService { get; set; } = default!;

	[Inject]
	private Sannel.Encoding.Manager.Web.Features.Settings.Services.ISettingsService SettingsService { get; set; } = default!;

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
	private IReadOnlyList<EncodeOutputFile> _outputFiles = [];
	private bool _verificationEnabled;
	private string? _libraryCategory;
	private bool _holdOutputs;
	private IReadOnlyList<LogEntry> _jobLogs = [];
	private int _jobLogTotal;

	protected override async Task OnInitializedAsync()
	{
		this._name = this.Item.Name;
		this._libraryCategory = LibraryCategory.Normalize(this.Item.LibraryCategory);
		this._holdOutputs = this.Item.HoldOutputs;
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
		await this.LoadOutputFilesAsync();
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

	private bool NeedsCategory =>
		this._outputFiles.Any(f => f.Status == EncodeOutputFileStatus.AwaitingCategory);

	private async Task SetLibraryCategoryAsync(string? category)
	{
		if (await this.VerificationService.SetCategoryAsync(this.Item.Id, category))
		{
			this._libraryCategory = category;
			this.Item.LibraryCategory = category;
			await this.LoadOutputFilesAsync();
			this.Snackbar.Add(
				category is null ? "The library folder will be detected automatically." : $"Library folder set to {LibraryCategory.Display(category)}.",
				Severity.Success);
		}
		else
		{
			this.Snackbar.Add("The library folder could not be changed.", Severity.Error);
		}
	}

	private async Task LoadOutputFilesAsync()
	{
		try
		{
			this._outputFiles = await this.VerificationService.GetFilesAsync(this.Item.Id);
			this._verificationEnabled = OutputVerificationService.IsEnabled(await this.SettingsService.GetSettingsAsync());
		}
		catch (Exception ex)
		{
			this.Snackbar.Add($"Could not load this job's verification results: {ex.Message}", Severity.Warning);
		}
	}

	/// <summary>A failed job with bad (or unmoved) files can be queued again for just those tracks.</summary>
	private bool CanRequeueBadTracks =>
		string.Equals(this.Item.Status, "Failed", StringComparison.OrdinalIgnoreCase)
		&& this._outputFiles.Any(f => f.Status is EncodeOutputFileStatus.Bad or EncodeOutputFileStatus.CopyFailed);

	/// <summary>
	/// Rejected files can be checked again in place while they are still on disk: on a failed job, or one waiting in
	/// the queue for its re-encode.
	/// </summary>
	private bool CanVerifyAgain =>
		(string.Equals(this.Item.Status, "Failed", StringComparison.OrdinalIgnoreCase)
			|| (string.Equals(this.Item.Status, "Queued", StringComparison.OrdinalIgnoreCase)
				&& !string.IsNullOrEmpty(this.Item.RetryTrackIndexesJson)))
		&& this._outputFiles.Any(f => f.Status is EncodeOutputFileStatus.Bad or EncodeOutputFileStatus.CopyFailed);

	private async Task VerifyAgainAsync()
	{
		if (await this.VerificationService.VerifyAgainAsync(this.Item.Id))
		{
			this.Snackbar.Add("The rejected files will be checked again; nothing is re-encoded.", Severity.Success);
			this.MudDialog.Close(DialogResult.Ok(true));
		}
		else
		{
			this.Snackbar.Add("This job has no rejected files to check again, or a runner already started re-encoding it.", Severity.Warning);
		}
	}

	private async Task RequeueBadTracksAsync()
	{
		if (await this.VerificationService.RequeueBadTracksAsync(this.Item.Id))
		{
			this.Snackbar.Add("Queued again to re-encode the bad files.", Severity.Success);
			this.MudDialog.Close(DialogResult.Ok(true));
		}
		else
		{
			this.Snackbar.Add("This job has no bad files to re-encode.", Severity.Warning);
		}
	}

	private async Task SetHoldOutputsAsync(bool hold)
	{
		if (await this.VerificationService.SetHoldAsync(this.Item.Id, hold))
		{
			this._holdOutputs = hold;
			this.Item.HoldOutputs = hold;
			await this.LoadOutputFilesAsync();
			this.Snackbar.Add(
				hold ? "Verified files will stay in the output root." : "Verified files will be moved into the library.",
				Severity.Success);
		}
		else
		{
			this.Snackbar.Add("The setting could not be changed.", Severity.Error);
		}
	}

	private static string FormatDuration(double? seconds) =>
		seconds is > 0 ? TimeSpan.FromSeconds(Math.Round(seconds.Value)).ToString(@"h\:mm\:ss") : "—";

	private static Color OutputStatusColor(string status) => status switch
	{
		EncodeOutputFileStatus.Copied => Color.Success,
		EncodeOutputFileStatus.Bad or EncodeOutputFileStatus.CopyFailed => Color.Error,
		EncodeOutputFileStatus.Verifying or EncodeOutputFileStatus.Copying or EncodeOutputFileStatus.Verified => Color.Info,
		EncodeOutputFileStatus.AwaitingCategory or EncodeOutputFileStatus.Held => Color.Warning,
		_ => Color.Default,
	};

	private static string OutputStatusLabel(string status) => status switch
	{
		EncodeOutputFileStatus.Pending => "Waiting",
		EncodeOutputFileStatus.Verified => "Verified, waiting to move",
		EncodeOutputFileStatus.AwaitingCategory => "Needs library folder",
		EncodeOutputFileStatus.Held => "Verified, kept in output root",
		EncodeOutputFileStatus.Copying => "Moving",
		EncodeOutputFileStatus.Copied => "Verified and moved",
		EncodeOutputFileStatus.CopyFailed => "Move failed",
		_ => status,
	};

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

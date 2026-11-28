using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Dto;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Services;
using Sannel.Encoding.Manager.Web.Features.Scan.Components;
using Sannel.Encoding.Manager.Web.Features.Scan.Dto;
using Sannel.Encoding.Manager.Web.Features.Scan.Services;
using Sannel.Encoding.Manager.HandBrake;
using Sannel.Encoding.Manager.Web.Features.Shared.Services;

namespace Sannel.Encoding.Manager.Web.Features.Scan.Pages;

public partial class ScanPage : ComponentBase, IDisposable
{
	/// <summary>How long each status check waits for the queued scan before the page refreshes its progress text.</summary>
	private static readonly TimeSpan _pollInterval = TimeSpan.FromSeconds(2);

	[Inject]
	private IFilesystemService FilesystemService { get; set; } = default!;

	[Inject]
	private IBackgroundScanCoordinator ScanCoordinator { get; set; } = default!;

	[Inject]
	private ISnackbar Snackbar { get; set; } = default!;

	[Inject]
	private IJSRuntime JS { get; set; } = default!;

	[SupplyParameterFromQuery(Name = "root")]
	private string? Root { get; set; }

	[SupplyParameterFromQuery(Name = "path")]
	private string? Path { get; set; }

	[SupplyParameterFromQuery(Name = "discType")]
	private string? DiscType { get; set; }

	[SupplyParameterFromQuery(Name = "selectionType")]
	private string? SelectionType { get; set; }

	private readonly CancellationTokenSource _disposed = new();
	private bool _isScanning;
	private string? _scanProgress;
	private string? _errorMessage;
	private HandBrakeScanResult? _scanResult;
	private IReadOnlyList<FileEntryResponse> _folderFiles = [];
	private ScanMode _selectedMode = ScanMode.Titles;
	private string _selectedFormat = "TV";
	private FolderFilesModeView? _folderFilesModeView;
	private MovieFilesModeView? _movieFilesModeView;

	private bool IsFolderSelection =>
		string.Equals(this.SelectionType, "folder", StringComparison.OrdinalIgnoreCase);

	private bool IsFileSelection =>
		string.Equals(this.SelectionType, "file", StringComparison.OrdinalIgnoreCase);

	private bool IsTvFormat => string.Equals(this._selectedFormat, "TV", StringComparison.OrdinalIgnoreCase);

	private bool IsMovieFormat => string.Equals(this._selectedFormat, "Movie", StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// For folder mode: the folder path itself.
	/// For single-file mode: the parent directory of the selected file.
	/// </summary>
	private string? FolderFilesDiscRelativePath => this.IsFileSelection
		? (System.IO.Path.GetDirectoryName(this.Path?.Replace('/', System.IO.Path.DirectorySeparatorChar))
			?.Replace(System.IO.Path.DirectorySeparatorChar, '/') is { Length: > 0 } dir ? dir : null)
		: this.Path;

	private string PageTitleText => (this.IsFolderSelection || this.IsFileSelection) ? "Select Tracks" : "Scan Disc";

	private string PageHeading => this.IsFileSelection ? "Single File" : this.IsFolderSelection ? "Folder Tracks" : "Scan Disc";

	private string LoadingMessage => (this.IsFolderSelection || this.IsFileSelection) ? "Finding media files…" : this._scanProgress ?? "Scanning disc…";

	private string RefreshButtonText => (this.IsFolderSelection || this.IsFileSelection) ? "Refresh Files" : "Rescan Disc";

	protected override async Task OnInitializedAsync()
	{
		if (string.IsNullOrWhiteSpace(this.Root) || (!this.IsFolderSelection && string.IsNullOrWhiteSpace(this.Path)))
		{
			this._errorMessage = this.IsFolderSelection
				? "Missing required parameters: root must be provided."
				: "Missing required parameters: root and path must be provided.";
			return;
		}

		if (this.IsFileSelection && string.IsNullOrWhiteSpace(this.Path))
		{
			this._errorMessage = "Missing required parameters: root and path must be provided for file selection.";
			return;
		}

		await this.RunScan();
	}

	private async Task RunScan(bool forceRescan = false)
	{
		this._isScanning = true;
		this._errorMessage = null;
		this._scanResult = null;
		this._folderFiles = [];

		try
		{
			if (this.IsFileSelection)
			{
				// Single-file mode: wrap the one file as a single-element list reusing FolderFilesModeView.
				var fileName = System.IO.Path.GetFileName(this.Path!.Replace('/', System.IO.Path.DirectorySeparatorChar));
				this._folderFiles =
				[
					new FileEntryResponse
					{
						Name = fileName,
						RelativePath = fileName,
						SizeBytes = 0,
					}
				];
				return;
			}

			if (this.IsFolderSelection)
			{
				this._folderFiles = await this.FilesystemService.GetMediaFilesRecursiveAsync(this.Root!, this.Path);
				return;
			}

			// Through the disc work queue (one disc at a time), shared with MCP scans of the same disc.
			var token = this._disposed.Token;
			var status = await this.ScanCoordinator.StartOrGetAsync(this.Root!, this.Path!, forceRescan, _pollInterval, token);
			while (status.State is BackgroundJobState.Queued or BackgroundJobState.Running)
			{
				this._scanProgress = DescribeProgress(status);
				this.StateHasChanged();
				status = await this.ScanCoordinator.StartOrGetAsync(this.Root!, this.Path!, false, _pollInterval, token);
			}

			if (status is { State: BackgroundJobState.Completed, Result: { } result })
			{
				this._scanResult = result;
			}
			else
			{
				this._errorMessage = $"Scan failed: {status.Error ?? "Unknown error"}";
				this.Snackbar.Add("Scan failed.", Severity.Error);
			}
		}
		catch (OperationCanceledException) when (this._disposed.IsCancellationRequested)
		{
			// The user left the page; the scan keeps running in the queue.
		}
		catch (ArgumentException)
		{
			this._errorMessage = "Invalid path: the specified path is not allowed.";
		}
		catch (Exception ex)
		{
			this._errorMessage = $"Scan error: {ex.Message}";
			this.Snackbar.Add(this._errorMessage, Severity.Error);
		}
		finally
		{
			this._isScanning = false;
			this._scanProgress = null;
		}
	}

	private static string DescribeProgress(ScanJobStatus status) => status switch
	{
		{ State: BackgroundJobState.Running } => "Scanning disc…",
		{ QueuePosition: > 0 and var position } => $"Queued — {position} disc(s) ahead…",
		_ => "Queued — starting shortly…",
	};

	public void Dispose()
	{
		this._disposed.Cancel();
		this._disposed.Dispose();
	}

	private void OnModeChanged(ScanMode mode)
	{
		this._selectedMode = mode;
	}

	private void ClearAllTrackNames()
	{
		if (this.IsTvFormat)
		{
			this._folderFilesModeView?.ClearAllTrackNames();
		}
		else if (this.IsMovieFormat)
		{
			this._movieFilesModeView?.ClearAllTrackNames();
		}
	}

	private async Task ForceRescan() => await this.RunScan(forceRescan: true);

	private async Task OnAddedToQueue() => await this.JS.TryInvokeVoidAsync("history.back");
}

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using MudBlazor;
using Sannel.Encoding.Manager.HandBrake;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Services;
using Sannel.Encoding.Manager.Web.Features.Interlace.Dto;
using Sannel.Encoding.Manager.Web.Features.Interlace.Services;
using Sannel.Encoding.Manager.Web.Features.Omdb.Dto;
using Sannel.Encoding.Manager.Web.Features.Omdb.Services;
using Sannel.Encoding.Manager.Web.Features.Queue.Dto;
using Sannel.Encoding.Manager.Web.Features.Queue.Entities;
using Sannel.Encoding.Manager.Web.Features.Queue.Services;
using Sannel.Encoding.Manager.Web.Features.Scan.Dto;
using Sannel.Encoding.Manager.Web.Features.Scan.Services;
using Sannel.Encoding.Manager.Web.Features.Scan.Utilities;
using Sannel.Encoding.Manager.Web.Features.Shared.Services;
using Sannel.Encoding.Manager.Web.Features.Tvdb.Dto;
using Sannel.Encoding.Manager.Web.Features.Tvdb.Services;

namespace Sannel.Encoding.Manager.Web.Features.Scan.Components;

/// <summary>
/// Base component that provides TVDB episode loading, per-row naming state, and cascade logic
/// for mode views that embed naming columns directly in their tables.
/// </summary>
public abstract class NamingComponentBase : ComponentBase, IDisposable
{
	[Inject]
	private ITvdbService TvdbService { get; set; } = default!;

	[Inject]
	private IOmdbService OmdbService { get; set; } = default!;

	[Inject]
	private ISnackbar Snackbar { get; set; } = default!;

	[Inject]
	private IEncodeJobSubmissionService SubmissionService { get; set; } = default!;

	[Inject]
	private IPresetService PresetService { get; set; } = default!;

	[CascadingParameter]
	private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

	[Inject]
	private IDialogService DialogService { get; set; } = default!;

	[Inject]
	private IInterlaceService InterlaceService { get; set; } = default!;

	[Inject]
	private IFilesystemService FilesystemService { get; set; } = default!;

	protected sealed class NamingRowData
	{
		public string Name { get; set; } = string.Empty;
		public int? Season { get; set; }
		public TvdbEpisode? Episode { get; set; }
		public string? Resolution { get; set; }

		/// <summary>Preset the user picked for this row; only used once <see cref="PresetChosen"/> is set.</summary>
		public string? PresetLabel { get; set; }

		/// <summary>True once the user changed this row's preset; until then it follows the row's interlace verdict.</summary>
		public bool PresetChosen { get; set; }
	}

	/// <summary>Interlace verdict per row key (title number, segment number or file index).</summary>
	protected readonly Dictionary<int, InterlaceResult> _interlace = [];

	private CancellationTokenSource? _interlacePolling;

	protected string _showId = string.Empty;
	protected bool _isTvdbLoading;
	protected string? _tvdbErrorMessage;
	protected string? _seriesName;
	protected TvdbEpisodeOrderType _episodeOrderType = TvdbEpisodeOrderType.Default;
	protected IReadOnlyList<TvdbEpisode> _allEpisodes = [];
	protected IReadOnlyList<int> _seasons = [];
	protected readonly Dictionary<int, NamingRowData> _namingRows = [];

	/// <summary>Movie search/lookup fields (used in Movie mode).</summary>
	protected string _movieTitle = string.Empty;
	protected bool _isOmdbLoading;
	protected string? _omdbErrorMessage;
	protected string? _movieName;
	protected string? _movieYear;
	protected string? _movieGenres;

	/// <summary>IMDb id of the movie (filled from OMDb, editable). Blank means none.</summary>
	protected string? _imdbId;

	/// <summary>Field validation for the IMDb id box: null when blank or valid.</summary>
	protected static string? ValidateImdbId(string? value) =>
		ImdbIdFormat.TryNormalize(value, out _) ? null : ImdbIdFormat.InvalidMessage;

	/// <summary>Available HandBrake presets loaded from the database.</summary>
	protected IReadOnlyList<EncodingPreset> _presets = [];

	/// <summary>Available video resolutions for dropdown selection.</summary>
	protected IReadOnlyList<string> _availableResolutions = ResolutionDetector.GetAvailableResolutions();

	/// <summary>The job preset selected on the scan page (used by tracks without their own preset).</summary>
	protected string? _selectedPresetLabel;

	/// <summary>Optional display name for the queued job (shown in the queue instead of the source name).</summary>
	protected string? _jobName;

	/// <summary>Previously looked-up TVDB series from the local cache, for quick re-selection.</summary>
	protected IReadOnlyList<TvdbCachedSeries> _cachedSeries = [];

	/// <summary>The series currently selected in the cached-show dropdown.</summary>
	protected TvdbCachedSeries? _selectedCachedShow;

	protected override async Task OnInitializedAsync()
	{
		this._presets = await this.PresetService.GetPresetsAsync();
		this._cachedSeries = await this.TvdbService.GetCachedSeriesAsync();
	}

	protected bool CanCascade =>
		this._namingRows.Values.Any(r => r.Episode is not null);

	protected NamingRowData GetNamingRow(int key)
	{
		if (!this._namingRows.TryGetValue(key, out var row))
		{
			row = new NamingRowData();
			this._namingRows[key] = row;
		}

		return row;
	}

	/// <summary>Invoked after an item is successfully added to the queue.</summary>
	[Parameter]
	public EventCallback OnAddedToQueue { get; set; }

	/// <summary>
	/// Filters tracks with an empty OutputName, builds one disk-level queue item,
	/// stamps AudioDefault from settings, persists, and shows a snackbar summary.
	/// </summary>
	protected async Task AddDiskToQueueAsync(string discPath, string? discRootLabel, string mode, IReadOnlyList<EncodeTrackConfig> tracks)
	{
		var tvdbId = int.TryParse(this._showId.Trim(), out var parsedId) ? parsedId : (int?)null;
		var user = this.AuthenticationStateTask is null ? null : (await this.AuthenticationStateTask).User;
		var result = await this.SubmissionService.SubmitAsync(new EncodeJobSubmission
		{
			Name = this._jobName,
			DiscPath = discPath,
			RootLabel = discRootLabel,
			Mode = mode,
			PresetLabel = this._selectedPresetLabel,
			TvdbShowName = this._seriesName,
			TvdbId = tvdbId,
			ImdbId = this._imdbId,
			Tracks = tracks,
			CreatedBy = UserIdentity.GetDisplayName(user),
			CreatedByObjectId = UserIdentity.GetObjectId(user),
			CreatedVia = "UI",
		});

		if (!result.Accepted)
		{
			this.Snackbar.Add(result.RejectionReason ?? "Nothing was queued.", Severity.Warning);
			return;
		}

		this._jobName = null;
		var subject = string.Equals(mode, "Files", StringComparison.OrdinalIgnoreCase) ? "Folder" : "Disc";
		this.Snackbar.Add($"{subject} added to queue with {result.TrackCount} track(s).", Severity.Success);
		await this.OnAddedToQueue.InvokeAsync();
	}

	protected IReadOnlyList<TvdbEpisode> EpisodesForSeason(int? season)
	{
		if (season is null)
		{
			return [];
		}

		return this._allEpisodes
			.Where(e => e.SeasonNumber == season)
			.OrderBy(e => e.EpisodeNumber)
			.ToList();
	}

	protected async Task OnCachedShowSelected(TvdbCachedSeries? series)
	{
		this._selectedCachedShow = series;
		if (series is null)
		{
			return;
		}

		this._showId = series.SeriesId.ToString();
		await this.OnLoadFromTvdbClicked();
	}

	protected virtual string? GetDefaultSearchTerm() => null;

	protected async Task OpenTvdbSearchDialogAsync()
	{
		var options = new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true };
		var defaultTerm = this.GetDefaultSearchTerm();
		var parameters = new DialogParameters<TvdbSearchDialog>
		{
			{ x => x.InitialSearchTerm, defaultTerm ?? string.Empty },
		};
		var dialog = await this.DialogService.ShowAsync<TvdbSearchDialog>("Search for TV Show", parameters, options);
		var result = await dialog.Result;
		if (result is { Canceled: false, Data: TvdbSeriesSearchResult selected })
		{
			this._showId = selected.SeriesId.ToString();
			this._selectedCachedShow = null;
			await this.OnLoadFromTvdbClicked();
			// Refresh the cached-series dropdown so the newly loaded show appears
			this._cachedSeries = await this.TvdbService.GetCachedSeriesAsync();
		}
	}

	protected async Task OpenOmdbSearchDialogAsync()
	{
		var options = new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true };
		var defaultTerm = this.GetDefaultSearchTerm();
		var parameters = new DialogParameters<OmdbSearchDialog>
		{
			{ x => x.InitialSearchTerm, defaultTerm ?? string.Empty },
		};
		var dialog = await this.DialogService.ShowAsync<OmdbSearchDialog>("Search for Movie", parameters, options);
		var result = await dialog.Result;
		if (result is { Canceled: false, Data: OmdbSearchResult selected })
		{
			await this.OnLoadFromOmdbByIdAsync(selected.ImdbId);
		}
	}

	protected async Task OnLoadFromOmdbByIdAsync(string imdbId)
	{
		if (!this.OmdbService.IsConfigured)
		{
			this._omdbErrorMessage = "OMDb is not configured. Set the OMDb API key in application settings.";
			return;
		}

		this._isOmdbLoading = true;
		this._omdbErrorMessage = null;

		try
		{
			var movie = await this.OmdbService.GetMovieAsync(imdbId);
			if (movie is null)
			{
				this._omdbErrorMessage = "Movie not found.";
				this._movieName = null;
				this._movieYear = null;
				this._movieGenres = null;
				this._imdbId = null;
				return;
			}

			this._movieTitle = movie.Title;
			this._movieName = movie.Title;
			this._movieYear = movie.Year;
			this._movieGenres = movie.Genres;
			this._imdbId = movie.ImdbId;

			this.Snackbar.Add($"Loaded '{movie.Title}' ({movie.Year}) from OMDb.", Severity.Success);
		}
		catch (Exception ex)
		{
			this._omdbErrorMessage = $"Failed to load from OMDb: {ex.Message}";
			this._movieName = null;
			this._movieYear = null;
			this._movieGenres = null;
			this._imdbId = null;
		}
		finally
		{
			this._isOmdbLoading = false;
		}
	}

	protected async Task OnLoadFromTvdbClicked()
	{
		if (!int.TryParse(this._showId.Trim(), out var seriesId))
		{
			this._tvdbErrorMessage = "Show ID must be a whole number (e.g. 73739).";
			return;
		}

		this._isTvdbLoading = true;
		this._tvdbErrorMessage = null;

		try
		{
			this._seriesName = await this.TvdbService.GetSeriesNameAsync(seriesId);
			var episodes = await this.TvdbService.GetEpisodesAsync(seriesId, this._episodeOrderType);
			this._allEpisodes = episodes;
			this._seasons = episodes
				.Select(e => e.SeasonNumber)
				.Distinct()
				.OrderBy(s => s)
				.ToList();

			this.Snackbar.Add($"Loaded {episodes.Count} episode(s) from TVDB.", Severity.Success);
		}
		catch (Exception ex)
		{
			this._tvdbErrorMessage = $"Failed to load from TVDB: {ex.Message}";
			this._seriesName = null;
			this._allEpisodes = [];
			this._seasons = [];
		}
		finally
		{
			this._isTvdbLoading = false;
		}
	}

	protected void OnSeasonChanged(int key, int? value)
	{
		var row = this.GetNamingRow(key);
		row.Season = value;
		row.Episode = null;
	}

	protected void OnEpisodeSelected(int key, TvdbEpisode? ep)
	{
		var row = this.GetNamingRow(key);
		row.Episode = ep;
		if (ep is not null)
		{
			row.Name = ep.Name;
		}
	}

	protected virtual string GetFallbackAutoName(int key) => string.Empty;

	protected void ApplyEpisodeName(int key)
	{
		var row = this.GetNamingRow(key);
		if (row.Episode is not null)
		{
			row.Name = row.Episode.Name;
		}
		else
		{
			var fallback = this.GetFallbackAutoName(key);
			if (!string.IsNullOrEmpty(fallback))
			{
				row.Name = fallback;
			}
		}
	}

	protected void ApplyAllEpisodeNames()
	{
		foreach (var key in this._namingRows.Keys)
		{
			this.ApplyEpisodeName(key);
		}
	}

	protected void ClearNamingRow(int key)
	{
		if (this._namingRows.TryGetValue(key, out var row))
		{
			row.Name = string.Empty;
			row.Season = null;
			row.Episode = null;
			row.Resolution = null;
		}
	}

	/// <summary>The row's interlace verdict, or null when not known (yet).</summary>
	protected virtual InterlaceResult? GetInterlace(int key) => this._interlace.GetValueOrDefault(key);

	/// <summary>
	/// The row's preset: the user's choice once made, otherwise the preset its interlace verdict recommends. Null means
	/// "use the job preset" (pending / unknown verdicts).
	/// </summary>
	protected string? GetRowPreset(int key)
	{
		var row = this.GetNamingRow(key);
		return row.PresetChosen ? row.PresetLabel : this.GetInterlace(key)?.RecommendedPreset;
	}

	protected void OnRowPresetChanged(int key, string? preset)
	{
		var row = this.GetNamingRow(key);
		row.PresetLabel = preset;
		row.PresetChosen = true;
	}

	/// <summary>
	/// Loads verdicts with <paramref name="load"/> and keeps reloading every few seconds while any is pending (probes run
	/// in the background). Calling it again replaces the previous loop.
	/// </summary>
	protected void TrackInterlace(Func<CancellationToken, Task<IReadOnlyDictionary<int, InterlaceResult>>> load)
	{
		this._interlacePolling?.Cancel();
		this._interlacePolling?.Dispose();
		var polling = new CancellationTokenSource(TimeSpan.FromMinutes(30));
		this._interlacePolling = polling;
		_ = Task.Run(async () =>
		{
			try
			{
				while (!polling.IsCancellationRequested)
				{
					var verdicts = await load(polling.Token);
					await this.InvokeAsync(() =>
					{
						this._interlace.Clear();
						foreach (var (key, verdict) in verdicts)
						{
							this._interlace[key] = verdict;
						}

						this.StateHasChanged();
					});

					if (!verdicts.Values.Any(v => v.Verdict == InterlaceVerdict.Pending))
					{
						return;
					}

					await Task.Delay(TimeSpan.FromSeconds(5), polling.Token);
				}
			}
			catch (OperationCanceledException)
			{
				// Replaced, timed out or the component went away.
			}
			catch (ObjectDisposedException)
			{
				// The circuit closed while polling.
			}
		});
	}

	/// <summary>Verdicts for scanned disc titles, keyed by title number.</summary>
	protected Task<IReadOnlyDictionary<int, InterlaceResult>> LoadTitleVerdictsAsync(HandBrakeScanResult scan, IReadOnlyList<TitleInfo> titles, CancellationToken ct) =>
		this.InterlaceService.GetDiscTitlesAsync(scan.InputPath, titles, ct);

	/// <summary>Verdicts for media files (relative to the selected folder), keyed by the row key.</summary>
	protected async Task<IReadOnlyDictionary<int, InterlaceResult>> LoadFileVerdictsAsync(
		IReadOnlyList<(int Key, string RelativePath)> files, string? rootLabel, string? folder, CancellationToken ct)
	{
		var folderPath = rootLabel is null ? folder ?? string.Empty : this.FilesystemService.ResolvePhysicalPath(rootLabel, folder ?? string.Empty);
		var physical = files.Select(f => Path.GetFullPath(Path.Combine(folderPath, f.RelativePath))).ToList();
		var verdicts = await this.InterlaceService.GetFilesAsync(physical, ct);
		var byKey = new Dictionary<int, InterlaceResult>();
		for (var i = 0; i < files.Count; i++)
		{
			if (verdicts.TryGetValue(physical[i], out var verdict))
			{
				byKey[files[i].Key] = verdict;
			}
		}

		return byKey;
	}

	public void Dispose()
	{
		this._interlacePolling?.Cancel();
		this._interlacePolling?.Dispose();
		this._interlacePolling = null;
		GC.SuppressFinalize(this);
	}

	protected void OnResolutionChanged(int key, string? resolution)
	{
		var row = this.GetNamingRow(key);
		row.Resolution = resolution;
	}

	protected void OnEpisodeOrderTypeChanged(TvdbEpisodeOrderType type)
	{
		this._episodeOrderType = type;
		// Clear loaded episode data so the user reloads with the new order
		this._allEpisodes = [];
		this._seasons = [];
		this._tvdbErrorMessage = null;
	}

	protected async Task OnLoadFromOmdbClicked()
	{
		if (!this.OmdbService.IsConfigured)
		{
			this._omdbErrorMessage = "OMDb is not configured. Set the OMDb API key in application settings.";
			return;
		}

		if (string.IsNullOrWhiteSpace(this._movieTitle))
		{
			this._omdbErrorMessage = "Enter a movie title to search.";
			return;
		}

		this._isOmdbLoading = true;
		this._omdbErrorMessage = null;

		try
		{
			var movie = await this.OmdbService.SearchMovieAsync(this._movieTitle);
			if (movie is null)
			{
				this._omdbErrorMessage = "No movie found with that title.";
				this._movieName = null;
				this._movieYear = null;
				this._movieGenres = null;
				this._imdbId = null;
				return;
			}

			this._movieName = movie.Title;
			this._movieYear = movie.Year;
			this._movieGenres = movie.Genres;
			this._imdbId = movie.ImdbId;

			this.Snackbar.Add($"Loaded '{movie.Title}' ({movie.Year}) from OMDb.", Severity.Success);
		}
		catch (Exception ex)
		{
			this._omdbErrorMessage = $"Failed to load from OMDb: {ex.Message}";
			this._movieName = null;
			this._movieYear = null;
			this._movieGenres = null;
			this._imdbId = null;
		}
		finally
		{
			this._isOmdbLoading = false;
		}
	}

	protected void ApplyMovieName(int key)
	{
		var row = this.GetNamingRow(key);
		if (!string.IsNullOrEmpty(this._movieName))
		{
			row.Name = this._movieName;
		}
		else
		{
			var fallback = this.GetFallbackAutoName(key);
			if (!string.IsNullOrEmpty(fallback))
			{
				row.Name = fallback;
			}
		}
	}

	protected void ApplyAllMovieNames()
	{
		foreach (var key in this._namingRows.Keys)
		{
			this.ApplyMovieName(key);
		}
	}

	protected void ApplyDetectedResolution(int key, int width, int height)
	{
		var resolution = ResolutionDetector.DetectResolution(width, height);
		this.OnResolutionChanged(key, resolution);
	}

	protected void ApplyAllDetectedResolutions(int width, int height)
	{
		var resolution = ResolutionDetector.DetectResolution(width, height);
		foreach (var key in this._namingRows.Keys)
		{
			this.OnResolutionChanged(key, resolution);
		}
	}

	protected void CascadeRows(IReadOnlyList<int> orderedKeys)
	{
		var lastFilledIndex = -1;
		for (var i = orderedKeys.Count - 1; i >= 0; i--)
		{
			var r = this.GetNamingRow(orderedKeys[i]);
			if (r.Episode is not null)
			{
				lastFilledIndex = i;
				break;
			}
		}

		if (lastFilledIndex < 0)
		{
			return;
		}

		var firstRow = this.GetNamingRow(orderedKeys[lastFilledIndex]);
		var sorted = this._allEpisodes
			.OrderBy(e => e.SeasonNumber)
			.ThenBy(e => e.EpisodeNumber)
			.ToList();

		var startIndex = sorted.FindIndex(e =>
			e.SeasonNumber == firstRow.Episode!.SeasonNumber
			&& e.EpisodeNumber == firstRow.Episode.EpisodeNumber);

		if (startIndex < 0)
		{
			return;
		}

		var nextEpIdx = startIndex + 1;
		for (var i = lastFilledIndex + 1; i < orderedKeys.Count && nextEpIdx < sorted.Count; i++, nextEpIdx++)
		{
			var ep = sorted[nextEpIdx];
			var row = this.GetNamingRow(orderedKeys[i]);
			if (row.Episode is not null || !string.IsNullOrWhiteSpace(row.Name))
			{
				nextEpIdx--;
			}
			else
			{
				row.Season = ep.SeasonNumber;
				row.Episode = ep;
				row.Name = ep.Name;
			}
		}
	}
}

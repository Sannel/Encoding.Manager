using System.ComponentModel;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Sannel.Encoding.Manager.Web.Features.Filesystem.Options;
using Sannel.Encoding.Manager.Web.Features.Settings.Dto;
using Sannel.Encoding.Manager.Web.Features.Settings.Entities;
using Sannel.Encoding.Manager.Web.Features.Settings.Services;

namespace Sannel.Encoding.Manager.Web.Features.Mcp.Tools;

/// <summary>
/// MCP tools for the Settings page: read and change the application settings. The settings hold no secrets; keys and
/// passwords (Jellyfin servers, runner keys, MCP keys) are never read or written here.
/// </summary>
[McpServerToolType]
public class SettingsTools
{
	private readonly ISettingsService _settings;
	private readonly IOptions<FilesystemOptions> _filesystem;

	public SettingsTools(ISettingsService settings, IOptions<FilesystemOptions> filesystem)
	{
		this._settings = settings;
		this._filesystem = filesystem;
	}

	[McpServerTool(Name = "get_settings", ReadOnly = true, Idempotent = true)]
	[Description("""
		Reads the Settings page: output root, library roots and folders, output path templates, audio/subtitle languages
		and the TVDB language, plus the filesystem root labels that can be used as roots.
		""")]
	public async Task<JsonObject> GetSettingsAsync(CancellationToken ct)
	{
		var s = await this._settings.GetSettingsAsync(ct);
		return new JsonObject
		{
			["OutputRoot"] = s.TrackDestinationRoot,
			["LibraryRoots"] = new JsonArray(SplitList(s.LibraryRoots).Select(r => (JsonNode)JsonValue.Create(r)!).ToArray()),
			["TracksFolder"] = s.TracksFolder,
			["AnimeFolder"] = s.AnimeFolder,
			["AnimeMoviesFolder"] = s.AnimeMoviesFolder,
			["ShowsFolder"] = s.ShowsFolder,
			["MoviesFolder"] = s.MoviesFolder,
			["TvTemplate"] = s.TrackDestinationTemplate,
			["MovieTemplate"] = s.MovieTrackDestinationTemplate,
			["AudioDefault"] = s.AudioDefault,
			["AudioLanguages"] = new JsonArray(SplitList(s.AudioLanguages).Select(l => (JsonNode)JsonValue.Create(l)!).ToArray()),
			["SubtitleLanguages"] = new JsonArray(SplitList(s.SubtitleLanguages).Select(l => (JsonNode)JsonValue.Create(l)!).ToArray()),
			["TvdbLanguage"] = s.TvdbLanguage,
			["AvailableRoots"] = new JsonArray(this._filesystem.Value.Roots.Select(r => (JsonNode)JsonValue.Create(r.Label)!).ToArray()),
		};
	}

	[McpServerTool(Name = "update_settings", Destructive = true, Idempotent = true)]
	[Description("""
		Changes settings, like Save on the Settings page. Only the values given change; leave the others out.
		Roots are root labels (get_settings AvailableRoots). libraryRoots: an empty list turns output verification off.
		Languages are ISO 639-2 codes (e.g. "eng", "jpn"). audioDefault: "Opus" or "Aac".
		These settings apply to every job, so confirm the change with the user first.
		""")]
	public async Task<JsonObject> UpdateSettingsAsync(
		[Description("Output root label (where runners write the tracks folder).")] string? outputRoot = null,
		[Description("Library root labels.")] IReadOnlyList<string>? libraryRoots = null,
		[Description("Folder inside the output root the templates write into, e.g. \"tracks\"; empty clears it.")] string? tracksFolder = null,
		[Description("Library folder for anime series.")] string? animeFolder = null,
		[Description("Library folder for anime films.")] string? animeMoviesFolder = null,
		[Description("Library folder for other series.")] string? showsFolder = null,
		[Description("Library folder for other films.")] string? moviesFolder = null,
		[Description("Output path template for TV shows.")] string? tvTemplate = null,
		[Description("Output path template for movies.")] string? movieTemplate = null,
		[Description("\"Opus\" or \"Aac\".")] string? audioDefault = null,
		[Description("Audio language codes to keep.")] IReadOnlyList<string>? audioLanguages = null,
		[Description("Subtitle language codes to keep.")] IReadOnlyList<string>? subtitleLanguages = null,
		[Description("TVDB metadata language code.")] string? tvdbLanguage = null,
		CancellationToken ct = default)
	{
		var s = await this._settings.GetSettingsAsync(ct);
		var roots = this._filesystem.Value.Roots.Select(r => r.Label).ToList();
		var errors = new List<string>();

		string? Root(string label)
		{
			var match = roots.FirstOrDefault(r => string.Equals(r, label.Trim(), StringComparison.OrdinalIgnoreCase));
			if (match is null)
			{
				errors.Add($"Unknown root '{label}'. Roots: {string.Join(", ", roots)}.");
			}

			return match;
		}

		IReadOnlyList<string> Languages(IReadOnlyList<string> codes, string what)
		{
			var known = LanguageList.Languages.Select(l => l.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
			var list = codes.Select(c => c.Trim().ToLowerInvariant()).Where(c => c.Length > 0).Distinct().ToList();
			var unknown = list.Where(c => !known.Contains(c)).ToList();
			if (unknown.Count > 0)
			{
				errors.Add($"Unknown {what} language code(s): {string.Join(", ", unknown)}.");
			}

			return list;
		}

		if (outputRoot is not null)
		{
			s.TrackDestinationRoot = outputRoot.Trim().Length == 0 ? null : Root(outputRoot);
		}

		if (libraryRoots is not null)
		{
			var picked = libraryRoots.Select(Root).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
			s.LibraryRoots = picked.Count == 0 ? null : string.Join(",", roots.Where(picked.Contains));
		}

		if (tracksFolder is not null)
		{
			s.TracksFolder = string.IsNullOrWhiteSpace(tracksFolder) ? null : tracksFolder.Trim().Trim('/', '\\');
		}

		s.AnimeFolder = animeFolder?.Trim() ?? s.AnimeFolder;
		s.AnimeMoviesFolder = animeMoviesFolder?.Trim() ?? s.AnimeMoviesFolder;
		s.ShowsFolder = showsFolder?.Trim() ?? s.ShowsFolder;
		s.MoviesFolder = moviesFolder?.Trim() ?? s.MoviesFolder;

		if (tvTemplate is not null)
		{
			if (string.IsNullOrWhiteSpace(tvTemplate))
			{
				errors.Add("The TV template cannot be empty.");
			}

			s.TrackDestinationTemplate = tvTemplate.Trim();
		}

		if (movieTemplate is not null)
		{
			if (string.IsNullOrWhiteSpace(movieTemplate))
			{
				errors.Add("The movie template cannot be empty.");
			}

			s.MovieTrackDestinationTemplate = movieTemplate.Trim();
		}

		if (audioDefault is not null)
		{
			if (Enum.TryParse<AudioDefault>(audioDefault.Trim(), ignoreCase: true, out var audio))
			{
				s.AudioDefault = audio.ToString();
			}
			else
			{
				errors.Add("audioDefault must be \"Opus\" or \"Aac\".");
			}
		}

		if (audioLanguages is not null)
		{
			s.AudioLanguages = string.Join(",", Languages(audioLanguages, "audio"));
		}

		if (subtitleLanguages is not null)
		{
			s.SubtitleLanguages = string.Join(",", Languages(subtitleLanguages, "subtitle"));
		}

		if (tvdbLanguage is not null)
		{
			s.TvdbLanguage = Languages([tvdbLanguage], "TVDB").FirstOrDefault() ?? s.TvdbLanguage;
		}

		// The same checks as the Settings page.
		string[] folders = [s.AnimeFolder, s.AnimeMoviesFolder, s.ShowsFolder, s.MoviesFolder];
		if (!string.IsNullOrWhiteSpace(s.LibraryRoots))
		{
			if (string.IsNullOrWhiteSpace(s.TrackDestinationRoot))
			{
				errors.Add("Library roots need an output root to take the encoded files from.");
			}

			if (folders.Any(string.IsNullOrWhiteSpace)
				|| folders.Select(f => f.Trim().Trim('/', '\\')).Distinct(StringComparer.OrdinalIgnoreCase).Count() != folders.Length)
			{
				errors.Add("Each of the four library folders needs its own name.");
			}
		}

		if (errors.Count > 0)
		{
			throw new McpException("Nothing was saved:\n- " + string.Join("\n- ", errors));
		}

		await this._settings.SaveSettingsAsync(s, ct);
		return await this.GetSettingsAsync(ct);
	}

	private static IEnumerable<string> SplitList(string? value) =>
		(value ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

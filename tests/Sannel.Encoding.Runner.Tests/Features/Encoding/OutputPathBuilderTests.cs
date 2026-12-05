using Sannel.Encoding.Runner.Features.Encoding;
using Sannel.Encoding.Runner.Features.Runner.Dto;
using Sannel.Encoding.Runner.Features.Runner.Services;

namespace Sannel.Encoding.Runner.Tests.Features.Encoding;

public sealed class OutputPathBuilderTests
{
	private const string MovieTemplate = "Movies/{MovieTitle} ({MovieYear}) [imdbid-{IMDBID}]/{MovieName} ({MovieYear}) - {Resolution}";
	private static readonly string _outRoot = Path.Combine(Path.GetTempPath(), "out");
	private static readonly Dictionary<string, string> _roots = new(StringComparer.OrdinalIgnoreCase) { ["Out"] = _outRoot };

	private readonly OutputPathBuilder _builder = new(new PathNormalizer());

	private static ClaimedJobResponse MovieJob(string? imdbId, string template = MovieTemplate) => new()
	{
		DiscPath = "Discs/SPIRITED",
		ImdbId = imdbId,
		TrackDestinationTemplate = template,
		TrackDestinationRoot = "Out",
	};

	private static EncodeTrackConfig Track(string name, string? year, string? resolution = "1080p") => new()
	{
		TitleNumber = 1,
		OutputName = name,
		MovieYear = year,
		Resolution = resolution,
	};

	private static string Expected(params string[] parts) => Path.Combine([_outRoot, .. parts]);

	private string Build(ClaimedJobResponse job, EncodeTrackConfig track, params EncodeTrackConfig[] others) =>
		this._builder.Build(job, track, [track, .. others], _roots);

	[Fact]
	public void Movie_WithYearAndImdbId_TagsFolderAndKeepsYearInFileName()
	{
		var path = this.Build(MovieJob("tt10999120"), Track("Spirited", "2022"));

		Assert.Equal(Expected("Movies", "Spirited (2022) [imdbid-tt10999120]", "Spirited (2022) - 1080p.mkv"), path);
	}

	[Fact]
	public void Movie_WithImdbIdButNoYear_DropsTheEmptyYear()
	{
		var path = this.Build(MovieJob("tt10999120"), Track("Spirited", null));

		Assert.Equal(Expected("Movies", "Spirited [imdbid-tt10999120]", "Spirited - 1080p.mkv"), path);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("   ")]
	public void Movie_WithoutImdbId_KeepsTitleAndYearFolder(string? imdbId)
	{
		var path = this.Build(MovieJob(imdbId), Track("Miracle on 34th Street", "1994"));

		Assert.Equal(Expected("Movies", "Miracle on 34th Street (1994)", "Miracle on 34th Street (1994) - 1080p.mkv"), path);
	}

	[Fact]
	public void Movie_WithoutYearOrImdbId_UsesTitleOnly()
	{
		var path = this.Build(MovieJob(null), Track("Spirited", null));

		Assert.Equal(Expected("Movies", "Spirited", "Spirited - 1080p.mkv"), path);
	}

	[Fact]
	public void Movie_WithoutResolution_DropsTheDanglingSeparator()
	{
		var path = this.Build(MovieJob("tt10999120"), Track("Spirited", "2022", resolution: null));

		Assert.Equal(Expected("Movies", "Spirited (2022) [imdbid-tt10999120]", "Spirited (2022).mkv"), path);
	}

	[Fact]
	public void Movie_InvalidCharactersInTitleAreSanitized()
	{
		var path = this.Build(MovieJob("tt0133093"), Track("Matrix: Reloaded?", "2003"));

		Assert.Equal(Expected("Movies", "Matrix_ Reloaded_ (2003) [imdbid-tt0133093]", "Matrix_ Reloaded_ (2003) - 1080p.mkv"), path);
	}

	[Fact]
	public void Movie_ExtrasWithImdbId_GoIntoTheMovieFolder()
	{
		var feature4k = Track("Spirited", "2022", "4k");
		var feature1080 = Track("Spirited", "2022");
		var extra = Track("Behind the Scenes", "2022");
		var job = MovieJob("tt10999120");

		var extraPath = this._builder.Build(job, extra, [extra, feature4k, feature1080], _roots);
		var featurePath = this._builder.Build(job, feature4k, [extra, feature4k, feature1080], _roots);

		Assert.Equal(Expected("Movies", "Spirited (2022) [imdbid-tt10999120]", "Behind the Scenes (2022) - 1080p.mkv"), extraPath);
		Assert.Equal(Expected("Movies", "Spirited (2022) [imdbid-tt10999120]", "Spirited (2022) - 4k.mkv"), featurePath);
	}

	[Fact]
	public void Movie_ExtrasWithoutImdbId_KeepTheirOwnFolder()
	{
		var feature = Track("Spirited", "2022");
		var extra = Track("Behind the Scenes", "2022");

		var path = this._builder.Build(MovieJob(null), extra, [feature, extra], _roots);

		Assert.Equal(Expected("Movies", "Behind the Scenes (2022)", "Behind the Scenes (2022) - 1080p.mkv"), path);
	}

	[Fact]
	public void Movie_TitleIsTheFirstTrackWhenNoNameRepeats()
	{
		var feature = Track("Spirited", "2022");
		var extra = Track("Bloopers", "2022");

		Assert.Equal("Spirited", OutputPathBuilder.ResolveMovieTitle([feature, extra], extra));
	}

	[Fact]
	public void Movie_OldTemplateWithoutImdbVariable_StillWorks()
	{
		var path = this.Build(
			MovieJob("tt10999120", "Movies/{MovieName} ({MovieYear})/{MovieName} - {Resolution}"),
			Track("Spirited", "2022"));

		Assert.Equal(Expected("Movies", "Spirited (2022)", "Spirited - 1080p.mkv"), path);
	}

	[Fact]
	public void Tv_WithoutTvdbId_DropsTheEmptyTag()
	{
		var job = new ClaimedJobResponse
		{
			DiscPath = "Discs/RED_DWARF",
			TvdbShowName = "Red Dwarf",
			TrackDestinationTemplate = "{TVDBShow} [tvdbid-{TVDBID}]/Season {SeasonNumber}/{EpisodeName}",
			TrackDestinationRoot = "Out",
		};
		var track = new EncodeTrackConfig { TitleNumber = 1, OutputName = "The End", SeasonNumber = 1, EpisodeNumber = 1 };

		var path = this._builder.Build(job, track, [track], _roots);

		Assert.Equal(Expected("Red Dwarf", "Season 01", "s01e01 - The End.mkv"), path);
	}

	[Fact]
	public void Tv_WithTvdbId_KeepsTheTag()
	{
		var job = new ClaimedJobResponse
		{
			DiscPath = "Discs/RED_DWARF",
			TvdbShowName = "Red Dwarf",
			TvdbId = 71326,
			TrackDestinationTemplate = "{TVDBShow} [tvdbid-{TVDBID}]/Season {SeasonNumber}/{EpisodeName}",
			TrackDestinationRoot = "Out",
		};
		var track = new EncodeTrackConfig { TitleNumber = 1, OutputName = "The End", SeasonNumber = 1, EpisodeNumber = 1 };

		var path = this._builder.Build(job, track, [track], _roots);

		Assert.Equal(Expected("Red Dwarf [tvdbid-71326]", "Season 01", "s01e01 - The End.mkv"), path);
	}

	[Theory]
	[InlineData("2017", null, null, "2017")]
	[InlineData(null, "Blade Runner 2049", null, "2049")]
	[InlineData(null, "Movie", "rips/movie.1999.mkv", "1999")]
	[InlineData(null, "Movie", null, "")]
	public void ResolveMovieYear_FallsBackToNamesThenEmpty(string? year, string name, string? source, string expected)
	{
		var track = new EncodeTrackConfig { OutputName = name, MovieYear = year, SourceRelativePath = source };

		Assert.Equal(expected, OutputPathBuilder.ResolveMovieYear(track));
	}
}

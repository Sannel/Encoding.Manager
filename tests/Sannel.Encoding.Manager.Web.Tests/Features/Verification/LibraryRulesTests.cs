using System.Text.Json;
using Sannel.Encoding.Manager.Web.Features.Omdb.Dto;
using Sannel.Encoding.Manager.Web.Features.Settings.Entities;
using Sannel.Encoding.Manager.Web.Features.Tvdb.Dto;
using Sannel.Encoding.Manager.Web.Features.Tvdb.Services;
using Sannel.Encoding.Manager.Web.Features.Verification.Entities;
using Sannel.Encoding.Manager.Web.Features.Verification.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Verification;

/// <summary>The pure rules: which category a title is, and where a file's path lands inside a category folder.</summary>
public class LibraryRulesTests
{
	[Theory]
	[InlineData("jpn", "jpn", "Anime,Animation,Action", LibraryCategory.Anime)]      // Dragon Ball
	[InlineData("eng", "usa", "Anime,Animation", LibraryCategory.Anime)]             // tagged anime by TVDB
	[InlineData("jpn", "jpn", "Animation,Fantasy", LibraryCategory.Anime)]           // Japanese animation, no Anime tag
	[InlineData("eng", "usa", "Animation,Comedy", LibraryCategory.Shows)]            // Futurama
	[InlineData("jpn", "jpn", "Drama", LibraryCategory.Shows)]                       // Japanese live action
	[InlineData("eng", "usa", "Crime,Comedy", LibraryCategory.Shows)]                // Monk
	[InlineData(null, null, "", LibraryCategory.Shows)]
	public void SeriesCategory(string? language, string? country, string genres, string expected) =>
		Assert.Equal(
			expected,
			LibraryCategoryDetector.ForSeries(new TvdbSeriesClassification(
				language, country, genres.Split(',', StringSplitOptions.RemoveEmptyEntries))));

	[Theory]
	[InlineData("Animation, Biography, Drama", "Japan", "Japanese, German", LibraryCategory.AnimeMovies)]   // The Wind Rises
	[InlineData("Animation, Adventure", "United States, Japan", "Japanese", LibraryCategory.AnimeMovies)]  // original language Japanese
	[InlineData("Animation, Family", "United States", "English", LibraryCategory.Movies)]                   // Coraline
	[InlineData("Animation, Action", "United States, Japan", "English, Japanese", LibraryCategory.Movies)]  // US animation with a Japanese studio
	[InlineData("Drama", "Japan", "Japanese", LibraryCategory.Movies)]                                      // Japanese live action
	[InlineData("Biography, Drama", "United States, United Kingdom", "English", LibraryCategory.Movies)]    // Oppenheimer
	[InlineData("", "", "", LibraryCategory.Movies)]
	public void MovieCategory(string genres, string country, string language, string expected) =>
		Assert.Equal(
			expected,
			LibraryCategoryDetector.ForMovie(new OmdbMovie { Genres = genres, Country = country, Language = language }));

	[Fact]
	public void TvdbExtendedRecordIsParsed()
	{
		using var doc = JsonDocument.Parse("""
			{ "originalLanguage": "jpn", "originalCountry": "jpn",
			  "genres": [ { "id": 27, "name": "Anime" }, { "id": 17, "name": "Animation" }, { "id": 1 } ] }
			""");

		var parsed = TvdbService.ParseClassification(doc.RootElement);

		Assert.Equal("jpn", parsed.OriginalLanguage);
		Assert.Equal("jpn", parsed.OriginalCountry);
		Assert.Equal(["Anime", "Animation"], parsed.Genres);
	}

	[Theory]
	[InlineData("Anime", LibraryCategory.Anime)]
	[InlineData("anime movies", LibraryCategory.AnimeMovies)]
	[InlineData("AnimeMovies", LibraryCategory.AnimeMovies)]
	[InlineData(" shows ", LibraryCategory.Shows)]
	[InlineData("Movies", LibraryCategory.Movies)]
	[InlineData("Cartoons", null)]
	[InlineData("", null)]
	[InlineData(null, null)]
	public void CategoryNamesAreNormalized(string? value, string? expected) =>
		Assert.Equal(expected, LibraryCategory.Normalize(value));

	[Theory]
	// The live layout: templates write into Q/tracks.
	[InlineData("tracks/Monk [tvdbid-78490]/Season 01/e01.mkv", "Monk [tvdbid-78490]/Season 01/e01.mkv")]
	[InlineData("Tracks\\Elf (2003)\\Elf - 4k.mkv", "Elf (2003)/Elf - 4k.mkv")]
	// The default movie template starts with "Movies/": the category decides the folder, not the template.
	[InlineData("Movies/The Wind Rises (2014)/The Wind Rises - 1080p.mkv", "The Wind Rises (2014)/The Wind Rises - 1080p.mkv")]
	[InlineData("tracks/Anime Movies/Akira (1988)/Akira.mkv", "Akira (1988)/Akira.mkv")]
	// Nothing to strip.
	[InlineData("Monk [tvdbid-78490]/Season 01/e01.mkv", "Monk [tvdbid-78490]/Season 01/e01.mkv")]
	[InlineData("tracksuit/e01.mkv", "tracksuit/e01.mkv")]
	public void PathInsideTheCategoryFolder(string reported, string expected) =>
		Assert.Equal(expected, LibraryDestinationResolver.PathInCategory(new AppSettings { TracksFolder = "tracks" }, reported));

	[Fact]
	public void LibraryRootsAreParsed()
	{
		Assert.Equal(["G", "H"], LibraryDestinationResolver.ParseRoots(" G, H ,g,"));
		Assert.Empty(LibraryDestinationResolver.ParseRoots(null));
		Assert.False(OutputVerificationService.IsEnabled(new AppSettings { TrackDestinationRoot = "Q" }));
		Assert.False(OutputVerificationService.IsEnabled(new AppSettings { LibraryRoots = "G" }));
		Assert.True(OutputVerificationService.IsEnabled(new AppSettings { TrackDestinationRoot = "Q", LibraryRoots = "G" }));
	}
}

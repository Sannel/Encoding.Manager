using System.ComponentModel;

namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;

/// <summary>
/// Metadata edits for one Jellyfin item. Every property is optional: null means "leave unchanged". A list replaces the
/// whole list. To empty a field, name it in <see cref="ClearFields"/>.
/// </summary>
public class JellyfinItemChanges
{
	[Description("Title.")]
	public string? Name { get; set; }

	[Description("Original-language title.")]
	public string? OriginalTitle { get; set; }

	[Description("Sort title (Jellyfin's ForcedSortName).")]
	public string? ForcedSortName { get; set; }

	[Description("Plot / description.")]
	public string? Overview { get; set; }

	[Description("Replaces the taglines.")]
	public List<string>? Taglines { get; set; }

	[Description("Replaces the genres.")]
	public List<string>? Genres { get; set; }

	[Description("Replaces the tags.")]
	public List<string>? Tags { get; set; }

	[Description("Replaces the studios / networks (names).")]
	public List<string>? Studios { get; set; }

	[Description("Replaces the whole cast and crew list.")]
	public List<JellyfinPersonEdit>? People { get; set; }

	[Description("Replaces the production countries/locations.")]
	public List<string>? ProductionLocations { get; set; }

	[Description("Year, e.g. 1991.")]
	public int? ProductionYear { get; set; }

	[Description("Release / first-air date, yyyy-MM-dd.")]
	public string? PremiereDate { get; set; }

	[Description("End date (series), yyyy-MM-dd.")]
	public string? EndDate { get; set; }

	[Description("Parental rating, e.g. PG-13 or TV-14 (get_jellyfin_metadata_options lists the server's values).")]
	public string? OfficialRating { get; set; }

	[Description("Custom parental rating.")]
	public string? CustomRating { get; set; }

	[Description("Community rating 0-10.")]
	public float? CommunityRating { get; set; }

	[Description("Critic rating 0-100.")]
	public float? CriticRating { get; set; }

	[Description("Episode number (episodes) or track/part number.")]
	public int? IndexNumber { get; set; }

	[Description("Last episode number for a multi-episode file.")]
	public int? IndexNumberEnd { get; set; }

	[Description("Season number (episodes).")]
	public int? ParentIndexNumber { get; set; }

	[Description("Provider ids to set, e.g. {\"Imdb\":\"tt0101272\",\"Tmdb\":\"2907\",\"Tvdb\":\"…\"}. Merged into the existing ids; a null or empty value removes that id.")]
	public Dictionary<string, string?>? ProviderIds { get; set; }

	[Description("Replaces the locked fields (Jellyfin won't overwrite these on refresh): Cast, Genres, ProductionLocations, Studios, Tags, Name, Overview, Runtime, OfficialRating.")]
	public List<string>? LockedFields { get; set; }

	[Description("Lock the whole item so metadata refreshes never change it.")]
	public bool? LockData { get; set; }

	[Description("Series status, e.g. Continuing or Ended.")]
	public string? Status { get; set; }

	[Description("Series air time, e.g. 8:00 PM.")]
	public string? AirTime { get; set; }

	[Description("Replaces the series air days: Sunday … Saturday.")]
	public List<string>? AirDays { get; set; }

	[Description("Series episode order, e.g. aired, dvd, absolute.")]
	public string? DisplayOrder { get; set; }

	[Description("Metadata language for this item, e.g. en.")]
	public string? PreferredMetadataLanguage { get; set; }

	[Description("Metadata country code for this item, e.g. US.")]
	public string? PreferredMetadataCountryCode { get; set; }

	[Description("Fields to empty, by the property names above (e.g. [\"Overview\",\"Tags\"]). Name cannot be cleared.")]
	public List<string>? ClearFields { get; set; }
}

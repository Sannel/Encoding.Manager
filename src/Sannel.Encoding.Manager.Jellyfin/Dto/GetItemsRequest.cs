namespace Sannel.Encoding.Manager.Jellyfin.Dto;

public class GetItemsRequest
{
	public string? IncludeItemTypes { get; set; }
	public bool Recursive { get; set; } = true;
	public string Fields { get; set; } = "ProviderIds,UserData,SeriesProviderIds,Path";
	public string? ParentId { get; set; }
	public string? SearchTerm { get; set; }
	public int? StartIndex { get; set; }
	public int? Limit { get; set; }
	public string? AnyProviderIdEquals { get; set; }

	/// <summary>Only items with (true) or without (false) an overview.</summary>
	public bool? HasOverview { get; set; }

	/// <summary>Only items with (true) or without (false) an IMDb id.</summary>
	public bool? HasImdbId { get; set; }

	/// <summary>Only items with (true) or without (false) a TMDb id.</summary>
	public bool? HasTmdbId { get; set; }

	/// <summary>Only items with (true) or without (false) a TVDB id.</summary>
	public bool? HasTvdbId { get; set; }

	/// <summary>Only locked (true) or unlocked (false) items.</summary>
	public bool? IsLocked { get; set; }

	/// <summary>Comma-separated ItemSortBy values, e.g. "SortName" or "DateCreated".</summary>
	public string? SortBy { get; set; }

	/// <summary>Return the total record count (slower on big libraries). Jellyfin's default is true.</summary>
	public bool? EnableTotalRecordCount { get; set; }
}

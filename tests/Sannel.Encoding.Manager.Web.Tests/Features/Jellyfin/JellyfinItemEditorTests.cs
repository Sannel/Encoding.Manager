using System.Text.Json.Nodes;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Jellyfin;

public class JellyfinItemEditorTests
{
	/// <summary>A trimmed BaseItemDto as GET /Items/{id} returns it, including fields the editor never touches.</summary>
	private static JsonObject Movie() => JsonNode.Parse("""
		{
			"Id": "a1b2",
			"Name": "Addams Family",
			"Type": "Movie",
			"Path": "/media/movies/taf.1991.mkv",
			"Overview": "Old overview",
			"Genres": ["Comedy"],
			"Tags": ["family"],
			"Studios": [{ "Name": "Paramount", "Id": "s1" }],
			"People": [
				{ "Name": "Anjelica Huston", "Id": "p1", "Role": "Morticia", "Type": "Actor", "PrimaryImageTag": "img" }
			],
			"ProductionYear": 1990,
			"PremiereDate": "1991-11-22T00:00:00.0000000Z",
			"CommunityRating": 6.8,
			"ProviderIds": { "Imdb": "tt0101272", "Tmdb": "2907" },
			"LockedFields": [],
			"LockData": false,
			"MediaStreams": [{ "Codec": "av1" }],
			"UserData": { "Played": true }
		}
		""")!.AsObject();

	[Fact]
	public void OnlyRequestedFieldsChangeAndEverythingElseIsKept()
	{
		var item = Movie();
		var before = item.DeepClone();

		var (changes, errors) = JellyfinItemEditor.Apply(item, new JellyfinItemChanges
		{
			Name = "The Addams Family",
			ProductionYear = 1991,
		});

		Assert.Empty(errors);
		Assert.Equal(["Name", "ProductionYear"], changes.Select(c => c.Field).Order());
		Assert.Equal("The Addams Family", item["Name"]!.GetValue<string>());
		Assert.Equal(1991, item["ProductionYear"]!.GetValue<int>());

		// Every other property — editable or not — is byte-for-byte what Jellyfin sent.
		foreach (var (key, value) in before.AsObject())
		{
			if (key is not ("Name" or "ProductionYear"))
			{
				Assert.True(JsonNode.DeepEquals(value, item[key]), $"{key} changed");
			}
		}
	}

	[Fact]
	public void ChangesReportOldAndNewValues()
	{
		var item = Movie();

		var (changes, _) = JellyfinItemEditor.Apply(item, new JellyfinItemChanges { Overview = "New overview" });

		var change = Assert.Single(changes);
		Assert.Equal("Overview", change.Field);
		Assert.Equal("Old overview", change.OldValue!.GetValue<string>());
		Assert.Equal("New overview", change.NewValue!.GetValue<string>());
	}

	[Fact]
	public void SettingTheSameValuesIsNotAChange()
	{
		var item = Movie();

		var (changes, errors) = JellyfinItemEditor.Apply(item, new JellyfinItemChanges
		{
			Name = "Addams Family",
			Genres = ["Comedy"],
			Studios = ["Paramount"],
			People = [new() { Name = "Anjelica Huston", Role = "Morticia", Type = "Actor" }],
			PremiereDate = "1991-11-22",
			CommunityRating = 6.8f,
			ProviderIds = new() { ["Imdb"] = "tt0101272" },
		});

		Assert.Empty(errors);
		Assert.Empty(changes);
	}

	[Fact]
	public void ProviderIdsAreMergedAndEmptyValuesRemoveIds()
	{
		var item = Movie();

		JellyfinItemEditor.Apply(item, new JellyfinItemChanges
		{
			ProviderIds = new() { ["tmdb"] = null, ["Tvdb"] = "1234" },
		});

		var ids = item["ProviderIds"]!.AsObject();
		Assert.Equal("tt0101272", ids["Imdb"]!.GetValue<string>());
		Assert.False(ids.ContainsKey("Tmdb"));
		Assert.Equal("1234", ids["Tvdb"]!.GetValue<string>());
	}

	[Fact]
	public void ExistingPeopleKeepTheirIdAndImage()
	{
		var item = Movie();

		JellyfinItemEditor.Apply(item, new JellyfinItemChanges
		{
			People =
			[
				new() { Name = "Anjelica Huston", Role = "Morticia Addams" },
				new() { Name = "Raul Julia", Role = "Gomez Addams", Type = "Actor" },
			],
		});

		var people = item["People"]!.AsArray();
		Assert.Equal(2, people.Count);
		Assert.Equal("p1", people[0]!["Id"]!.GetValue<string>());
		Assert.Equal("img", people[0]!["PrimaryImageTag"]!.GetValue<string>());
		Assert.Equal("Morticia Addams", people[0]!["Role"]!.GetValue<string>());
		Assert.Null(people[1]!["Id"]);
	}

	[Fact]
	public void DatesAreStoredAsUtcMidnight()
	{
		var item = Movie();

		JellyfinItemEditor.Apply(item, new JellyfinItemChanges { PremiereDate = "1991-11-21" });

		Assert.Equal("1991-11-21T00:00:00.0000000Z", item["PremiereDate"]!.GetValue<string>());
	}

	[Fact]
	public void ClearFieldsEmptiesScalarsAndLists()
	{
		var item = Movie();

		var (changes, errors) = JellyfinItemEditor.Apply(item, new JellyfinItemChanges { ClearFields = ["overview", "Tags"] });

		Assert.Empty(errors);
		Assert.Equal(2, changes.Count);
		Assert.Null(item["Overview"]);
		Assert.Empty(item["Tags"]!.AsArray());
	}

	[Fact]
	public void LockedFieldsAreNormalizedToJellyfinNames()
	{
		var item = Movie();

		JellyfinItemEditor.Apply(item, new JellyfinItemChanges { LockedFields = ["name", "OVERVIEW"], LockData = true });

		Assert.Equal(["Name", "Overview"], item["LockedFields"]!.AsArray().Select(n => n!.GetValue<string>()));
		Assert.True(item["LockData"]!.GetValue<bool>());
	}

	[Fact]
	public void InvalidValuesAreAllReportedAndNothingIsChanged()
	{
		var item = Movie();
		var before = item.DeepClone();

		var (changes, errors) = JellyfinItemEditor.Apply(item, new JellyfinItemChanges
		{
			Name = "  ",
			PremiereDate = "22/11/1991",
			CommunityRating = 11,
			LockedFields = ["Taglines"],
			AirDays = ["Funday"],
			ClearFields = ["Name", "Bogus"],
		});

		Assert.Empty(changes);
		Assert.Equal(7, errors.Count);
		Assert.True(JsonNode.DeepEquals(before, item));
	}

	[Fact]
	public void ViewTrimsPeopleAndStudiosAndHidesUnrelatedFields()
	{
		var view = JellyfinItemEditor.ToView(Movie());

		Assert.Equal("Paramount", view["Studios"]!.AsArray().Single()!.GetValue<string>());
		var person = view["People"]!.AsArray().Single()!.AsObject();
		Assert.Equal(["Name", "Role", "Type"], person.Select(p => p.Key));
		Assert.False(view.ContainsKey("MediaStreams"));
		Assert.False(view.ContainsKey("UserData"));
		Assert.Equal("/media/movies/taf.1991.mkv", view["Path"]!.GetValue<string>());
	}
}

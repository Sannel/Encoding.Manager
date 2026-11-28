using Sannel.Encoding.Manager.Web.Features.DiscWork.Dto;
using Sannel.Encoding.Manager.Web.Features.DiscWork.Pages;

namespace Sannel.Encoding.Manager.Web.Tests.Features.DiscWork;

public class DiscWorkQueuePageTests
{
	private static DiscWorkItemInfo Item(string disc, DiscWorkKind kind) => new()
	{
		Kind = kind,
		DiscKey = disc,
		Description = $"{kind} {disc}",
		EnqueuedAt = DateTimeOffset.UtcNow,
	};

	[Fact]
	public void Group_PutsActiveDiscFirstEvenWithNothingPending()
	{
		var snapshot = new DiscWorkQueueSnapshot
		{
			ActiveDisc = "/discs/A",
			Running = Item("/discs/A", DiscWorkKind.Scan),
			Pending = [Item("/discs/B", DiscWorkKind.Scan)],
		};

		var groups = DiscWorkQueuePage.Group(snapshot);

		Assert.Equal(2, groups.Count);
		Assert.Equal("/discs/A", groups[0].DiscKey);
		Assert.True(groups[0].IsActive);
		Assert.Empty(groups[0].Items);
		Assert.Equal("/discs/B", groups[1].DiscKey);
		Assert.False(groups[1].IsActive);
	}

	[Fact]
	public void Group_KeepsRunOrderAndGroupsItemsPerDisc()
	{
		var snapshot = new DiscWorkQueueSnapshot
		{
			ActiveDisc = "/discs/A",
			Pending =
			[
				Item("/discs/A", DiscWorkKind.InterlaceProbe),
				Item("/discs/A", DiscWorkKind.MenuInspection),
				Item("/discs/C", DiscWorkKind.Scan),
				Item("/discs/B", DiscWorkKind.Scan),
				Item("/discs/B", DiscWorkKind.MenuInspection),
			],
		};

		var groups = DiscWorkQueuePage.Group(snapshot);

		Assert.Equal(["/discs/A", "/discs/C", "/discs/B"], groups.Select(g => g.DiscKey));
		Assert.Equal([DiscWorkKind.InterlaceProbe, DiscWorkKind.MenuInspection], groups[0].Items.Select(i => i.Kind));
		Assert.Single(groups[1].Items);
		Assert.Equal(2, groups[2].Items.Count);
	}

	[Fact]
	public void Group_IdleQueueHasNoGroups()
	{
		var groups = DiscWorkQueuePage.Group(new DiscWorkQueueSnapshot { Pending = [] });

		Assert.Empty(groups);
	}
}

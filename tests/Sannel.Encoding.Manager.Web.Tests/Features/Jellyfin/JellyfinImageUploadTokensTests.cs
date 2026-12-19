using Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Services;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Jellyfin;

public class JellyfinImageUploadTokensTests
{
	private static readonly JellyfinChangeAuthor Author = new("Tester", "oid-1", "MCP");

	[Fact]
	public void TakeReturnsTheUploadOnceThenNothing()
	{
		var tokens = new JellyfinImageUploadTokens(new ManualClock());
		var token = tokens.Create("Home", "a1b2", "Primary", Author);

		var upload = tokens.Take(token);

		Assert.NotNull(upload);
		Assert.Equal("Home", upload.Server);
		Assert.Equal("a1b2", upload.ItemId);
		Assert.Equal("Primary", upload.ImageType);
		Assert.Equal(Author, upload.Author);
		Assert.Null(tokens.Take(token));
	}

	[Fact]
	public void ExpiredTokensAreRefused()
	{
		var clock = new ManualClock();
		var tokens = new JellyfinImageUploadTokens(clock);
		var token = tokens.Create("Home", "a1b2", "Primary", Author);

		clock.Advance(tokens.Lifetime + TimeSpan.FromSeconds(1));

		Assert.Null(tokens.Take(token));
	}

	[Fact]
	public void TokensAreLongAndDistinct()
	{
		var tokens = new JellyfinImageUploadTokens(new ManualClock());

		var first = tokens.Create("Home", "a1b2", "Primary", Author);
		var second = tokens.Create("Home", "a1b2", "Primary", Author);

		Assert.Equal(64, first.Length);
		Assert.NotEqual(first, second);
		Assert.Null(tokens.Take("not-a-token"));
		Assert.Null(tokens.Take(string.Empty));
	}

	private sealed class ManualClock : TimeProvider
	{
		private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

		public override DateTimeOffset GetUtcNow() => this._now;

		public void Advance(TimeSpan by) => this._now += by;
	}
}

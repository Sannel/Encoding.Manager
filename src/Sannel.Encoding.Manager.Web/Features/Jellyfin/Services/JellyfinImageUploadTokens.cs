using System.Collections.Concurrent;
using System.Security.Cryptography;
using Sannel.Encoding.Manager.Web.Features.Jellyfin.Dto;

namespace Sannel.Encoding.Manager.Web.Features.Jellyfin.Services;

/// <inheritdoc />
public sealed class JellyfinImageUploadTokens : IJellyfinImageUploadTokens
{
	private readonly ConcurrentDictionary<string, PendingImageUpload> _pending = new(StringComparer.Ordinal);
	private readonly TimeProvider _time;

	public JellyfinImageUploadTokens(TimeProvider time) =>
		this._time = time;

	/// <inheritdoc />
	public TimeSpan Lifetime { get; } = TimeSpan.FromMinutes(10);

	/// <inheritdoc />
	public string Create(string server, string itemId, string imageType, JellyfinChangeAuthor author)
	{
		var now = this._time.GetUtcNow();
		foreach (var expired in this._pending.Where(p => p.Value.ExpiresAt <= now).Select(p => p.Key).ToList())
		{
			this._pending.TryRemove(expired, out _);
		}

		var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
		this._pending[token] = new PendingImageUpload(server, itemId, imageType, author, now + this.Lifetime);
		return token;
	}

	/// <inheritdoc />
	public PendingImageUpload? Take(string token) =>
		!string.IsNullOrEmpty(token) && this._pending.TryRemove(token, out var upload) && upload.ExpiresAt > this._time.GetUtcNow()
			? upload
			: null;
}

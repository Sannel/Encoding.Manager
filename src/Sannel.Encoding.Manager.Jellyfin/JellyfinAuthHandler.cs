namespace Sannel.Encoding.Manager.Jellyfin;

/// <summary>
/// Adds the Jellyfin API key to every request as <c>Authorization: MediaBrowser Token="…"</c>. Jellyfin 12 rejects the
/// legacy <c>X-Emby-Token</c> / <c>X-MediaBrowser-Token</c> headers and the <c>api_key</c> query parameter (401), while the
/// Authorization form also works on older servers.
/// </summary>
public class JellyfinAuthHandler : DelegatingHandler
{
	private readonly string _apiKey;

	public JellyfinAuthHandler(string apiKey) =>
		this._apiKey = apiKey;

	/// <summary>The Authorization header value for <paramref name="apiKey"/>.</summary>
	public static string HeaderValue(string apiKey) =>
		$"MediaBrowser Client=\"Sannel Encoding Manager\", Token=\"{apiKey.Replace("\"", string.Empty, StringComparison.Ordinal)}\"";

	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		request.Headers.Remove("Authorization");
		request.Headers.TryAddWithoutValidation("Authorization", HeaderValue(this._apiKey));
		return base.SendAsync(request, cancellationToken);
	}
}

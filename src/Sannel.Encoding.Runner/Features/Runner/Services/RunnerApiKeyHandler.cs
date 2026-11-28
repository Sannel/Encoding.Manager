using System.Net.Http.Headers;
using Microsoft.Extensions.Options;
using Sannel.Encoding.Runner.Features.Runner.Options;

namespace Sannel.Encoding.Runner.Features.Runner.Services;

/// <summary>Adds the runner's API key as <c>Authorization: Bearer ser_…</c> to every request to the server.</summary>
public class RunnerApiKeyHandler : DelegatingHandler
{
	private readonly IOptionsMonitor<RunnerOptions> _options;

	public RunnerApiKeyHandler(IOptionsMonitor<RunnerOptions> options) => this._options = options;

	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var key = this._options.CurrentValue.ApiKey?.Trim();
		if (!string.IsNullOrEmpty(key))
		{
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
		}

		return base.SendAsync(request, cancellationToken);
	}
}

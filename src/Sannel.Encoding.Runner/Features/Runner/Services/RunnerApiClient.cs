using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Sannel.Encoding.Runner.Features.Runner.Dto;
using Sannel.Encoding.Runner.Features.Runner.Options;

namespace Sannel.Encoding.Runner.Features.Runner.Services;

/// <summary>
/// HTTPS client for the runner API. Authentication (the runner API key) is added by <see cref="RunnerApiKeyHandler"/>.
/// </summary>
public class RunnerApiClient : IRunnerApiClient
{
	private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

	private readonly HttpClient _http;
	private readonly ILogger<RunnerApiClient> _logger;

	public RunnerApiClient(HttpClient http, IOptions<RunnerOptions> options, ILogger<RunnerApiClient> logger)
	{
		this._http = http;
		this._logger = logger;

		var serviceBaseUrl = options.Value.ServiceBaseUrl?.Trim();
		if (string.IsNullOrWhiteSpace(serviceBaseUrl))
		{
			throw new InvalidOperationException(
				"Runner configuration value 'Runner:ServiceBaseUrl' is missing. Set it to the web app base URL, for example 'https://encoding.example.com'.");
		}

		if (!Uri.TryCreate(serviceBaseUrl, UriKind.Absolute, out var parsedBaseUri)
			|| (parsedBaseUri.Scheme != Uri.UriSchemeHttp && parsedBaseUri.Scheme != Uri.UriSchemeHttps))
		{
			throw new InvalidOperationException(
				$"Runner configuration value 'Runner:ServiceBaseUrl' is invalid: '{serviceBaseUrl}'. It must be an absolute http/https URL.");
		}

		this._http.BaseAddress = new Uri(parsedBaseUri.ToString().TrimEnd('/') + "/");
	}

	public async Task<RunnerIdentityResponse> GetIdentityAsync(CancellationToken ct = default)
	{
		var response = await this._http.GetAsync("api/runner/me", ct);
		return await this.ReadJsonAsync<RunnerIdentityResponse>(response, "identity", ct)
			?? throw new InvalidOperationException("Runner API 'identity' returned an empty response.");
	}

	public async Task SendHeartbeatAsync(CancellationToken ct = default)
	{
		var response = await this._http.PostAsync("api/runner/heartbeat", content: null, ct);
		await this.EnsureSuccessAsync(response, "heartbeat", ct);
	}

	public async Task<bool> IsEnabledAsync(CancellationToken ct = default)
	{
		var responseMessage = await this._http.GetAsync("api/runner/enabled", ct);
		var response = await this.ReadJsonAsync<RunnerStatusResponse>(responseMessage, "is-enabled", ct);
		return response?.IsEnabled ?? false;
	}

	public async Task<ClaimedJobResponse?> ClaimNextJobAsync(CancellationToken ct = default)
	{
		var response = await this._http.PostAsync("api/runner/claim-next", content: null, ct);
		if (response.StatusCode == HttpStatusCode.NoContent)
		{
			return null;
		}

		return await this.ReadJsonAsync<ClaimedJobResponse>(response, "claim-next", ct);
	}

	public async Task<bool> IsCancelRequestedAsync(Guid jobId, CancellationToken ct = default)
	{
		var responseMessage = await this._http.GetAsync($"api/runner/jobs/{jobId}/cancel-requested", ct);
		var response = await this.ReadJsonAsync<CancelRequestResponse>(responseMessage, "is-cancel-requested", ct);
		return response?.CancelRequested ?? false;
	}

	public async Task UpdateJobStatusAsync(Guid jobId, string status, int? progressPercent = null, int? currentTrackProgressPercent = null, string? error = null, string? encodingCommand = null, CancellationToken ct = default)
	{
		var response = await this._http.PutAsJsonAsync(
			$"api/runner/items/{jobId}/status",
			new { Status = status, ProgressPercent = progressPercent, CurrentTrackProgressPercent = currentTrackProgressPercent, Error = error, EncodingCommand = encodingCommand },
			ct);
		await this.EnsureSuccessAsync(response, "update-status", ct);
	}

	public async Task ReportOutputAsync(Guid jobId, int trackIndex, int angle, string relativePath, double expectedDurationSeconds, CancellationToken ct = default)
	{
		var response = await this._http.PostAsJsonAsync(
			$"api/runner/items/{jobId}/outputs",
			new { TrackIndex = trackIndex, Angle = angle, RelativePath = relativePath, ExpectedDurationSeconds = expectedDurationSeconds },
			ct);
		await this.EnsureSuccessAsync(response, "report-output", ct);
	}

	private async Task EnsureSuccessAsync(HttpResponseMessage response, string operation, CancellationToken ct)
	{
		if (response.IsSuccessStatusCode)
		{
			return;
		}

		if (response.StatusCode == HttpStatusCode.Unauthorized)
		{
			throw new HttpRequestException(
				$"Runner API request '{operation}' was rejected (401): the runner API key is missing, revoked or invalid. Set 'Runner:ApiKey' to the key from the server's Runner Keys page.",
				inner: null,
				HttpStatusCode.Unauthorized);
		}

		var body = await response.Content.ReadAsStringAsync(ct);
		var snippet = BuildSnippet(body);

		this._logger.LogError(
			"Runner API request failed during {Operation}. StatusCode={StatusCode}, ReasonPhrase={ReasonPhrase}, ContentType={ContentType}, BodySnippet={BodySnippet}",
			operation,
			(int)response.StatusCode,
			response.ReasonPhrase,
			response.Content.Headers.ContentType?.MediaType,
			snippet);

		throw new HttpRequestException(
			$"Runner API request '{operation}' failed with status {(int)response.StatusCode} ({response.ReasonPhrase}). Body: {snippet}",
			inner: null,
			response.StatusCode);
	}

	private async Task<T?> ReadJsonAsync<T>(HttpResponseMessage response, string operation, CancellationToken ct)
	{
		await this.EnsureSuccessAsync(response, operation, ct);

		var body = await response.Content.ReadAsStringAsync(ct);
		if (string.IsNullOrWhiteSpace(body))
		{
			return default;
		}

		var contentType = response.Content.Headers.ContentType?.MediaType ?? "unknown";
		if (body.TrimStart().StartsWith("<", StringComparison.Ordinal))
		{
			var snippet = BuildSnippet(body);
			throw new InvalidOperationException(
				$"Runner API '{operation}' returned HTML instead of JSON. Content-Type: {contentType}. This usually means the ServiceBaseUrl is wrong or the request was redirected to interactive sign-in instead of the runner API. Body: {snippet}");
		}

		try
		{
			return JsonSerializer.Deserialize<T>(body, _json);
		}
		catch (JsonException ex)
		{
			var snippet = BuildSnippet(body);
			this._logger.LogError(
				ex,
				"Runner API response was not valid JSON during {Operation}. ContentType={ContentType}, BodySnippet={BodySnippet}",
				operation,
				contentType,
				snippet);

			throw new InvalidOperationException(
				$"Runner API '{operation}' returned invalid JSON. Content-Type: {contentType}. Body: {snippet}", ex);
		}
	}

	private static string BuildSnippet(string body)
	{
		if (string.IsNullOrWhiteSpace(body))
		{
			return "<empty>";
		}

		var normalized = body.Replace("\r", " ").Replace("\n", " ").Trim();
		return normalized.Length <= 300
			? normalized
			: normalized[..300] + "...";
	}
}

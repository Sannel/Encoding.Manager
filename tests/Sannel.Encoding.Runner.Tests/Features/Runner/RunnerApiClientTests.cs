using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Sannel.Encoding.Runner.Features.Runner.Options;
using Sannel.Encoding.Runner.Features.Runner.Services;

namespace Sannel.Encoding.Runner.Tests.Features.Runner;

public class RunnerApiClientTests
{
	[Fact]
	public async Task SendsTheKeyAsBearerAndNoRunnerName()
	{
		var capture = new CapturingHandler(HttpStatusCode.OK, """{"name":"runner-01","isEnabled":true}""");
		var client = CreateClient(capture, "ser_test-key");

		var identity = await client.GetIdentityAsync();
		await client.IsCancelRequestedAsync(Guid.Parse("11111111-1111-1111-1111-111111111111"));

		Assert.Equal("runner-01", identity.Name);
		Assert.All(capture.Requests, r =>
		{
			Assert.Equal("Bearer", r.Authorization?.Scheme);
			Assert.Equal("ser_test-key", r.Authorization?.Parameter);
			Assert.DoesNotContain("ser_", r.Uri.ToString());     // never in the URL
		});
		Assert.Equal("https://encode.example.test/api/runner/me", capture.Requests[0].Uri.ToString());
		Assert.Equal("https://encode.example.test/api/runner/jobs/11111111-1111-1111-1111-111111111111/cancel-requested", capture.Requests[1].Uri.ToString());
	}

	[Fact]
	public async Task UnauthorizedExplainsTheKeyProblem()
	{
		var client = CreateClient(new CapturingHandler(HttpStatusCode.Unauthorized, string.Empty), "ser_revoked");

		var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetIdentityAsync());

		Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
		Assert.Contains("Runner:ApiKey", ex.Message);
		Assert.DoesNotContain("ser_revoked", ex.Message);
	}

	private static RunnerApiClient CreateClient(CapturingHandler capture, string apiKey)
	{
		var options = new RunnerOptions { ServiceBaseUrl = "https://encode.example.test", ApiKey = apiKey };
		var keyHandler = new RunnerApiKeyHandler(new StaticOptionsMonitor(options)) { InnerHandler = capture };
		return new RunnerApiClient(new HttpClient(keyHandler), Options.Create(options), NullLogger<RunnerApiClient>.Instance);
	}

	private sealed record CapturedRequest(Uri Uri, System.Net.Http.Headers.AuthenticationHeaderValue? Authorization);

	private sealed class CapturingHandler(HttpStatusCode status, string body) : HttpMessageHandler
	{
		public List<CapturedRequest> Requests { get; } = [];

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			this.Requests.Add(new CapturedRequest(request.RequestUri!, request.Headers.Authorization));
			var responseBody = request.RequestUri!.AbsolutePath.EndsWith("cancel-requested", StringComparison.Ordinal)
				? """{"cancelRequested":false}"""
				: body;
			return Task.FromResult(new HttpResponseMessage(status)
			{
				Content = new StringContent(responseBody, System.Text.Encoding.UTF8, "application/json"),
			});
		}
	}

	private sealed class StaticOptionsMonitor(RunnerOptions value) : IOptionsMonitor<RunnerOptions>
	{
		public RunnerOptions CurrentValue => value;

		public RunnerOptions Get(string? name) => value;

		public IDisposable? OnChange(Action<RunnerOptions, string?> listener) => null;
	}
}

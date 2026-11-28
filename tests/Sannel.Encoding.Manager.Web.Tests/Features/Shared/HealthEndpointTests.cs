using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Sannel.Encoding.Manager.Web.Tests.Features.Configuration;
using Sannel.Encoding.Manager.Web.Tests.Features.RunnerKeys;

namespace Sannel.Encoding.Manager.Web.Tests.Features.Shared;

/// <summary>The liveness endpoint answers without sign-in (it is short-circuited past authentication).</summary>
[Collection(nameof(DecryptCommandTests))]
public sealed class HealthEndpointTests : IClassFixture<ServerFactory>
{
	private readonly ServerFactory _factory;

	public HealthEndpointTests(ServerFactory factory) => this._factory = factory;

	[Fact]
	public async Task HealthIsAnonymous()
	{
		using var client = this._factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

		var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
	}
}

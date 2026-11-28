using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Sannel.Encoding.Manager.Web.Features.RunnerKeys.Services;

namespace Sannel.Encoding.Manager.Web.Features.Runner.Authentication;

/// <summary>
/// Authenticates runners with their API key sent as <c>Authorization: Bearer ser_…</c>. The key is only read from
/// that header (never from the query string), so it does not end up in URLs or access logs.
/// </summary>
public class RunnerKeyAuthenticationHandler : AuthenticationHandler<RunnerKeyAuthenticationOptions>
{
	private const string _bearer = "Bearer ";

	public RunnerKeyAuthenticationHandler(
		IOptionsMonitor<RunnerKeyAuthenticationOptions> options,
		ILoggerFactory logger,
		UrlEncoder encoder)
		: base(options, logger, encoder)
	{
	}

	protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
	{
		var authorization = this.Request.Headers.Authorization.ToString();
		if (!authorization.StartsWith(_bearer, StringComparison.OrdinalIgnoreCase))
		{
			return AuthenticateResult.NoResult();
		}

		var key = authorization[_bearer.Length..].Trim();
		if (!key.StartsWith(RunnerKeyDefaults.KeyPrefix, StringComparison.Ordinal))
		{
			// Not a runner key (e.g. an MCP key or a JWT): rejected without a database lookup.
			return AuthenticateResult.Fail("Not a runner API key.");
		}

		var keyService = this.Context.RequestServices.GetRequiredService<IRunnerKeyService>();
		var runner = await keyService.FindByKeyAsync(key, this.Context.RequestAborted);
		if (runner is null)
		{
			this.Logger.LogWarning("Rejected runner request with unknown or revoked API key {KeyPrefix}", RunnerKeyService.SafePrefix(key));
			return AuthenticateResult.Fail("Invalid runner API key.");
		}

		await keyService.TouchLastUsedAsync(runner.KeyId, this.Context.RequestAborted);

		Claim[] claims =
		[
			new(RunnerKeyDefaults.RunnerIdClaim, runner.RunnerId.ToString()),
			new(RunnerKeyDefaults.RunnerNameClaim, runner.Name),
			new(RunnerKeyDefaults.KeyIdClaim, runner.KeyId.ToString()),
		];
		var identity = new ClaimsIdentity(claims, this.Scheme.Name, RunnerKeyDefaults.RunnerNameClaim, ClaimTypes.Role);
		return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), this.Scheme.Name));
	}

	protected override Task HandleChallengeAsync(AuthenticationProperties properties)
	{
		this.Response.StatusCode = StatusCodes.Status401Unauthorized;
		this.Response.Headers.WWWAuthenticate = "Bearer realm=\"runner\"";
		return Task.CompletedTask;
	}
}

using System.Collections.Concurrent;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace Sannel.Encoding.Manager.Web.Features.Shared.Services;

/// <summary>
/// Keeps track of open Blazor circuits and, when the app is stopping (e.g. a container update), asks each browser to
/// pause its circuit gracefully (ASP.NET Core 11 <see cref="Circuit.RequestCircuitPauseAsync"/>) instead of dropping
/// the connection. The browser then resumes on the restarted server instead of showing a broken page.
/// </summary>
public sealed class CircuitShutdownPauser
{
	private static readonly TimeSpan _pauseTimeout = TimeSpan.FromSeconds(5);

	private readonly ConcurrentDictionary<string, Circuit> _circuits = new(StringComparer.Ordinal);
	private readonly ILogger<CircuitShutdownPauser> _logger;

	public CircuitShutdownPauser(IHostApplicationLifetime lifetime, ILogger<CircuitShutdownPauser> logger)
	{
		this._logger = logger;
		lifetime.ApplicationStopping.Register(this.PauseAll);
	}

	internal void Add(Circuit circuit) => this._circuits[circuit.Id] = circuit;

	internal void Remove(Circuit circuit) => this._circuits.TryRemove(circuit.Id, out _);

	private void PauseAll()
	{
		var circuits = this._circuits.Values.ToList();
		if (circuits.Count == 0)
		{
			return;
		}

		using var timeout = new CancellationTokenSource(_pauseTimeout);
		try
		{
			// Blocking briefly is fine here: this runs once, on the shutdown callback, before the server stops.
			var results = Task.WhenAll(circuits.Select(c => c.RequestCircuitPauseAsync(timeout.Token))).GetAwaiter().GetResult();
			this._logger.LogInformation("Asked {Count} Blazor circuit(s) to pause for shutdown; {Accepted} accepted.", circuits.Count, results.Count(r => r));
		}
		catch (Exception ex)
		{
			this._logger.LogWarning(ex, "Could not pause all Blazor circuits before shutdown.");
		}
	}
}

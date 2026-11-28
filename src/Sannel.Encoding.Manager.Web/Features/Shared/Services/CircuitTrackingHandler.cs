using Microsoft.AspNetCore.Components.Server.Circuits;

namespace Sannel.Encoding.Manager.Web.Features.Shared.Services;

/// <summary>Registers each Blazor circuit with <see cref="CircuitShutdownPauser"/> while it is open.</summary>
public sealed class CircuitTrackingHandler : CircuitHandler
{
	private readonly CircuitShutdownPauser _pauser;

	public CircuitTrackingHandler(CircuitShutdownPauser pauser) => this._pauser = pauser;

	public override Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
	{
		this._pauser.Add(circuit);
		return Task.CompletedTask;
	}

	public override Task OnCircuitClosedAsync(Circuit circuit, CancellationToken cancellationToken)
	{
		this._pauser.Remove(circuit);
		return Task.CompletedTask;
	}
}

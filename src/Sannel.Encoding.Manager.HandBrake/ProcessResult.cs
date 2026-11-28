using System.Runtime.InteropServices;

namespace Sannel.Encoding.Manager.HandBrake;

/// <summary>
/// Result of running a process to completion.
/// </summary>
public class ProcessResult
{
	public required int ExitCode { get; init; }
	public required string StandardOutput { get; init; }
	public required string StandardError { get; init; }

	/// <summary>The signal that terminated the process (Unix), or null when it exited normally.</summary>
	public PosixSignal? Signal { get; init; }

	/// <summary>"exited with code N" or "was stopped by SIGNAL", for error messages.</summary>
	public string ExitDescription => this.Signal is { } signal
		? $"was stopped by {signal}"
		: $"exited with code {this.ExitCode}";
}

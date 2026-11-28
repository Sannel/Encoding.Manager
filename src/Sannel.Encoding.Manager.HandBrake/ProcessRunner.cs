using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Sannel.Encoding.Manager.HandBrake;

/// <summary>
/// Default implementation of <see cref="IProcessRunner"/>, built on the .NET 11 <see cref="Process"/> helpers
/// (<c>RunAndCaptureTextAsync</c>, <c>ReadAllLinesAsync</c>, <c>WaitForExitStatusAsync</c>, <c>Signal</c>).
/// </summary>
public class ProcessRunner : IProcessRunner
{
	/// <summary>How long a streaming process gets to stop after SIGINT before its process tree is killed.</summary>
	private static readonly TimeSpan _gracefulStopTimeout = TimeSpan.FromSeconds(10);

	public async Task<ProcessResult> RunAsync(
		string fileName,
		IEnumerable<string> arguments,
		CancellationToken ct = default)
	{
		// Captures both streams; on cancellation the process is killed and OperationCanceledException is thrown.
		var output = await Process.RunAndCaptureTextAsync(CreateStartInfo(fileName, arguments), ct).ConfigureAwait(false);
		return new ProcessResult
		{
			ExitCode = output.ExitStatus.ExitCode,
			Signal = output.ExitStatus.Signal,
			StandardOutput = output.StandardOutput,
			StandardError = output.StandardError,
		};
	}

	public async Task<ProcessResult> RunAsync(
		string fileName,
		IEnumerable<string> arguments,
		IReadOnlyDictionary<string, string?> environment,
		CancellationToken ct = default)
	{
		var psi = CreateStartInfo(fileName, arguments);
		foreach (var (key, value) in environment)
		{
			if (value is null)
			{
				psi.Environment.Remove(key);
			}
			else
			{
				psi.Environment[key] = value;
			}
		}

		using var process = Process.Start(psi)
			?? throw new InvalidOperationException($"Could not start '{fileName}'.");

		// Read with CancellationToken.None so the pipes drain even after a kill.
		var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
		var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

		ProcessExitStatus status;
		try
		{
			status = await process.WaitForExitStatusAsync(ct).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			// Callers of this overload (the disc menu probe) start child processes of their own: kill the whole tree.
			KillTree(process);
			throw;
		}

		return new ProcessResult
		{
			ExitCode = status.ExitCode,
			Signal = status.Signal,
			StandardOutput = await stdoutTask.ConfigureAwait(false),
			StandardError = await stderrTask.ConfigureAwait(false),
		};
	}

	public async Task<ProcessResult> RunWithLineCallbackAsync(
		string fileName,
		IEnumerable<string> arguments,
		Action<string> onOutputLine,
		CancellationToken ct = default)
	{
		using var process = Process.Start(CreateStartInfo(fileName, arguments))
			?? throw new InvalidOperationException($"Could not start '{fileName}'.");

		var stdout = new StringBuilder();
		var stderr = new StringBuilder();
		try
		{
			// One ordered stream of stdout and stderr lines, each tagged with where it came from.
			await foreach (var line in process.ReadAllLinesAsync(ct).ConfigureAwait(false))
			{
				if (line.StandardError)
				{
					stderr.AppendLine(line.Content);
				}
				else
				{
					stdout.AppendLine(line.Content);
					onOutputLine(line.Content);
				}
			}

			var status = await process.WaitForExitStatusAsync(ct).ConfigureAwait(false);
			return new ProcessResult
			{
				ExitCode = status.ExitCode,
				Signal = status.Signal,
				StandardOutput = stdout.ToString(),
				StandardError = stderr.ToString(),
			};
		}
		catch (OperationCanceledException)
		{
			await StopGracefullyAsync(process).ConfigureAwait(false);
			throw;
		}
	}

	/// <summary>
	/// Asks the process to stop (SIGINT, like Ctrl+C, so HandBrake can close its output) and kills the process tree if it
	/// is still running after <see cref="_gracefulStopTimeout"/>. Windows has no SIGINT for a non-console child, so it
	/// is killed straight away there.
	/// </summary>
	private static async Task StopGracefullyAsync(Process process)
	{
		if (process.HasExited)
		{
			return;
		}

		if (!OperatingSystem.IsWindows() && process.Signal(PosixSignal.SIGINT))
		{
			using var grace = new CancellationTokenSource(_gracefulStopTimeout);
			try
			{
				await process.WaitForExitStatusAsync(grace.Token).ConfigureAwait(false);
				return;
			}
			catch (OperationCanceledException)
			{
				// Did not stop in time.
			}
		}

		KillTree(process);
	}

	private static void KillTree(Process process)
	{
		try
		{
			process.Kill(entireProcessTree: true);
		}
		catch (InvalidOperationException)
		{
			// Already exited.
		}
	}

	private static ProcessStartInfo CreateStartInfo(string fileName, IEnumerable<string> arguments)
	{
		var psi = new ProcessStartInfo(fileName)
		{
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			CreateNoWindow = true,
		};

		foreach (var arg in arguments)
		{
			psi.ArgumentList.Add(arg);
		}

		return psi;
	}
}

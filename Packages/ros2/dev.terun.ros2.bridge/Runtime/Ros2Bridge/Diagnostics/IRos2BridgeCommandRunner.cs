// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge/Diagnostics
// Purpose: Command runner abstraction for ROS2 Bridge health diagnostics.

using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Unity2Foxglove.Ros2Bridge
{
    /// <summary>Runs ROS2 CLI commands for health diagnostics without coupling callers to Process.</summary>
    public interface IRos2BridgeCommandRunner
    {
        Ros2BridgeCommandResult Run(string executable, string arguments, int timeoutMs);
        Ros2BridgeCommandResult Run(string executable, string arguments, int timeoutMs, CancellationToken cancellationToken);
    }

    /// <summary>Result of one ROS2 CLI command, including timeout and launch-error state.</summary>
    public sealed class Ros2BridgeCommandResult
    {
        public Ros2BridgeCommandResult(
            int exitCode,
            string stdout,
            string stderr,
            bool timedOut,
            string error,
            long durationMs)
        {
            ExitCode = exitCode;
            Stdout = stdout ?? string.Empty;
            Stderr = stderr ?? string.Empty;
            TimedOut = timedOut;
            Error = error ?? string.Empty;
            DurationMs = durationMs < 0 ? 0 : durationMs;
        }

        public int ExitCode { get; }
        public string Stdout { get; }
        public string Stderr { get; }
        public bool TimedOut { get; }
        public string Error { get; }
        public long DurationMs { get; }
        public bool Succeeded => !TimedOut && ExitCode == 0 && string.IsNullOrEmpty(Error);
        public string FailureMessage => TimedOut && string.IsNullOrEmpty(Error)
            ? "Command timed out."
            : !string.IsNullOrEmpty(Error)
                ? Error
                : !string.IsNullOrWhiteSpace(Stderr)
                    ? Stderr.Trim()
                    : $"Command exited with code {ExitCode}.";
    }

    /// <summary>Process-based command runner used by the Inspector health check.</summary>
    public sealed class ProcessRos2BridgeCommandRunner : IRos2BridgeCommandRunner
    {
        private const int MaxOutputChars = 1_000_000;
        private readonly Action<Process> _terminate;

        public ProcessRos2BridgeCommandRunner() : this(process => process.Kill()) { }

        internal ProcessRos2BridgeCommandRunner(Action<Process> terminate) => _terminate = terminate;
        public Ros2BridgeCommandResult Run(string executable, string arguments, int timeoutMs)
            => Run(executable, arguments, timeoutMs, CancellationToken.None);

        public Ros2BridgeCommandResult Run(
            string executable,
            string arguments,
            int timeoutMs,
            CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            if (string.IsNullOrWhiteSpace(executable))
            {
                return new Ros2BridgeCommandResult(
                    -1,
                    string.Empty,
                    string.Empty,
                    timedOut: false,
                    error: "ros2 executable path is empty.",
                    durationMs: 0);
            }

            var stdout = new StringBuilder();
            var stderr = new StringBuilder();
            if (!ProcessLaunchSupported)
            {
                return new Ros2BridgeCommandResult(
                    -1,
                    string.Empty,
                    string.Empty,
                    timedOut: false,
                    error: "Process-based ROS2 bridge diagnostics are only supported in the Unity Editor or desktop standalone players.",
                    durationMs: stopwatch.ElapsedMilliseconds);
            }

            using var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                Arguments = arguments ?? string.Empty,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            var stdoutEof = new TaskCompletionSource<bool>();
            var stderrEof = new TaskCompletionSource<bool>();
            var outputComplete = Task.WhenAll(stdoutEof.Task, stderrEof.Task);
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null)
                    stdoutEof.TrySetResult(true);
                else
                    AppendBounded(stdout, e.Data);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data == null)
                    stderrEof.TrySetResult(true);
                else
                    AppendBounded(stderr, e.Data);
            };

            try
            {
                if (cancellationToken.IsCancellationRequested)
                    return new Ros2BridgeCommandResult(-1, string.Empty, string.Empty, false,
                        "Command was cancelled.", stopwatch.ElapsedMilliseconds);
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                timeoutMs = Math.Max(1, timeoutMs);
                bool exited = WaitForExitOrCancellation(process, stopwatch, timeoutMs, cancellationToken);
                bool drained = false;
                if (exited && !cancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        drained = outputComplete.Wait(RemainingMs(stopwatch, timeoutMs), cancellationToken);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                    }
                }
                if (!drained || cancellationToken.IsCancellationRequested)
                {
                    bool cancelled = cancellationToken.IsCancellationRequested;
                    var error = cancelled ? "Command was cancelled."
                        : exited ? "Command timed out waiting for complete output." : string.Empty;
                    if (!exited)
                    {
                        try { _terminate(process); }
                        catch (InvalidOperationException) when (process.HasExited) { }
                        catch (Exception ex) when (!(ex is OutOfMemoryException)
                                                   && !(ex is StackOverflowException)
                                                   && !(ex is AccessViolationException))
                        {
                            if (error.Length == 0)
                                error = "Command timed out.";
                            error += " Process termination failed: " + ex.Message;
                        }
                    }
                    return new Ros2BridgeCommandResult(
                        -1, Snapshot(stdout), Snapshot(stderr), timedOut: !cancelled, error: error,
                        durationMs: stopwatch.ElapsedMilliseconds);
                }

                stopwatch.Stop();
                return new Ros2BridgeCommandResult(
                    process.ExitCode,
                    Snapshot(stdout),
                    Snapshot(stderr),
                    timedOut: false,
                    error: string.Empty,
                    durationMs: stopwatch.ElapsedMilliseconds);
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                return new Ros2BridgeCommandResult(
                    -1,
                    Snapshot(stdout),
                    Snapshot(stderr),
                    timedOut: false,
                    error: ex.Message,
                    durationMs: stopwatch.ElapsedMilliseconds);
            }
        }

        private static void AppendBounded(StringBuilder builder, string line)
        {
            lock (builder)
            {
                if (builder.Length >= MaxOutputChars)
                    return;
                var remaining = MaxOutputChars - builder.Length;
                if (line.Length + Environment.NewLine.Length <= remaining)
                {
                    builder.AppendLine(line);
                    return;
                }
                var newlineChars = Math.Min(Environment.NewLine.Length, remaining);
                builder.Append(line, 0, remaining - newlineChars);
                builder.Append(Environment.NewLine, 0, newlineChars);
            }
        }

        private static string Snapshot(StringBuilder output)
        {
            lock (output)
                return output.ToString();
        }

        private static int RemainingMs(Stopwatch elapsed, int timeoutMs)
            => (int)Math.Max(0, timeoutMs - elapsed.ElapsedMilliseconds);

        private static bool WaitForExitOrCancellation(
            Process process,
            Stopwatch elapsed,
            int timeoutMs,
            CancellationToken cancellationToken)
        {
            int remaining;
            while ((remaining = RemainingMs(elapsed, timeoutMs)) > 0)
            {
                if (cancellationToken.IsCancellationRequested)
                    return process.HasExited;
                // Bound the poll interval by the remaining budget so sub-50ms
                // timeoutMs values are not silently rounded up to 50ms.
                if (process.WaitForExit(Math.Min(50, remaining)))
                    return true;
            }

            return process.HasExited;
        }

#if UNITY_EDITOR || UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || !UNITY_5_3_OR_NEWER
        private static bool ProcessLaunchSupported => true;
#else
        private static bool ProcessLaunchSupported => false;
#endif
    }
}

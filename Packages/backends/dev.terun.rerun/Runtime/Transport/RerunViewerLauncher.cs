// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Transport
// Purpose: Starts one local Rerun Viewer and finds it again for later recordings.

#nullable enable

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using Unity.RerunSDK.Transport.Grpc;

namespace Unity.RerunSDK.Transport
{
    /// <summary>
    /// Describes which Viewer a live output or the Inspector button wants to use.
    /// </summary>
    internal sealed class RerunViewerRequest
    {
        internal RerunGrpcEndpoint Endpoint;
        internal string? ExecutablePath;
        internal bool AutoLaunch;
        internal bool AllowAttach;
        internal string? ExpectedServerCertSha256 = null;
        internal int TimeoutMilliseconds = 30000;
    }

    /// <summary>
    /// Starts the Rerun Viewer outside the Unity main thread. A started Viewer stays open and is reused.
    /// </summary>
    internal sealed class RerunViewerLauncher
    {
        /// <summary>Remembers "process id;start time;port;address" across Unity script reloads.</summary>
        internal const string ProcessVariable = "UNITY2RERUN_VIEWER_PROCESS";

        private const int ProbeTimeoutMs = 500;
        private const int PortCheckTimeoutMs = 200;
        private const int PythonCheckTimeoutMs = 10000;
        private static readonly object LaunchGate = new object();
        private static readonly bool IsWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        private readonly Func<ProcessStartInfo, Process?> _start;
        private readonly Func<RerunGrpcEndpoint, int, string?, bool> _probe;
        private readonly Func<string?> _searchPath;

        internal RerunViewerLauncher(
            Func<ProcessStartInfo, Process?>? start = null,
            Func<RerunGrpcEndpoint, int, string?, bool>? probe = null,
            Func<string?>? searchPath = null)
        {
            _start = start ?? Process.Start;
            _probe = probe ?? ((endpoint, timeoutMs, pin) =>
                RerunGrpcViewerProbe.IsViewerListening(endpoint.GrpcAddress, timeoutMs, pin));
            _searchPath = searchPath ?? (() => Environment.GetEnvironmentVariable("PATH"));
        }

        /// <summary>
        /// Tells whether this package can start a Viewer for the endpoint, and why not.
        /// </summary>
        internal static bool CanLaunch(RerunGrpcEndpoint endpoint, out string reason)
        {
            reason = !endpoint.IsLoopback
                ? "The endpoint is on another computer. Start the Viewer there."
                : endpoint.IsSecure
                    ? "The Viewer cannot be started with rerun+https. Start it yourself."
                    : string.Empty;
            return reason.Length == 0;
        }

        /// <summary>
        /// Returns the endpoint to connect to. Call it from a background thread.
        /// </summary>
        /// <exception cref="InvalidOperationException">No Viewer is available; the message is meant for the user.</exception>
        internal RerunGrpcEndpoint EnsureReady(RerunViewerRequest request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!request.AutoLaunch || !CanLaunch(request.Endpoint, out _))
                return request.Endpoint;

            while (!Monitor.TryEnter(LaunchGate, 50))
                token.ThrowIfCancellationRequested();
            try
            {
                return request.AllowAttach
                    ? AttachOrLaunch(request, token)
                    : ReuseOrLaunch(request, token);
            }
            finally
            {
                Monitor.Exit(LaunchGate);
            }
        }

        private RerunGrpcEndpoint AttachOrLaunch(RerunViewerRequest request, CancellationToken token)
        {
            if (_probe(request.Endpoint, ProbeTimeoutMs, request.ExpectedServerCertSha256))
                return request.Endpoint;
            if (IsTaken(request.Endpoint))
                throw new InvalidOperationException(
                    $"Port {request.Endpoint.Port} is used by another program. Close it or change the endpoint port.");
            return Launch(request, request.Endpoint, token);
        }

        private RerunGrpcEndpoint ReuseOrLaunch(RerunViewerRequest request, CancellationToken token)
        {
            if (TryReadLastViewer(out var viewer, out var port, out var host))
            {
                using (viewer)
                {
                    // The endpoint may have changed since; the Viewer still listens where it was started.
                    if (viewer != null)
                        return WaitUntilReady(request, request.Endpoint.WithAddress(host, port), viewer, token);
                }
                var last = request.Endpoint.WithPort(port);
                // Without its process nobody knows which program holds the port, so only AllowAttach may use it.
                if (!IsTaken(last))
                    return Launch(request, last, token);
            }
            var freePort = RerunGrpcViewerProbe.FindAvailableLoopbackPort(LoopbackAddress(request.Endpoint));
            return Launch(request, request.Endpoint.WithPort(freePort), token);
        }

        private RerunGrpcEndpoint Launch(
            RerunViewerRequest request, RerunGrpcEndpoint endpoint, CancellationToken token)
        {
            var address = LoopbackAddress(endpoint);
            var command = ResolveCommand(request.ExecutablePath, token, out var prefix);
            var info = new ProcessStartInfo(
                command, $"{prefix}--port {endpoint.Port} --bind {address} --expect-data-soon")
            {
                // A directly started child would inherit and hold the ports Unity is listening on.
                UseShellExecute = IsWindows,
                CreateNoWindow = !IsWindows,
                WindowStyle = IsWindows ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal
            };

            token.ThrowIfCancellationRequested();
            using var viewer = Start(info);
            RememberViewer(viewer, endpoint.Port, address);
            return WaitUntilReady(request, endpoint, viewer, token);
        }

        private Process? Start(ProcessStartInfo info)
        {
            try
            {
                return _start(info);
            }
            catch (NotSupportedException)
            {
                throw new InvalidOperationException(
                    "This Player cannot start the Rerun Viewer. Start it yourself and turn off Auto Launch Viewer.");
            }
            catch (Win32Exception error)
            {
                throw new InvalidOperationException($"Could not start {info.FileName}: {error.Message}");
            }
        }

        private RerunGrpcEndpoint WaitUntilReady(
            RerunViewerRequest request, RerunGrpcEndpoint endpoint, Process? viewer, CancellationToken token)
        {
            // A launcher script may end with code 0 while the Viewer it started keeps running.
            bool Failed() => viewer != null && viewer.HasExited && viewer.ExitCode != 0;

            var ready = RerunGrpcViewerProbe.WaitForViewerReady(
                timeoutMs => _probe(endpoint, timeoutMs, request.ExpectedServerCertSha256),
                request.TimeoutMilliseconds,
                () => token.IsCancellationRequested || Failed(),
                ProbeTimeoutMs);
            token.ThrowIfCancellationRequested();
            if (ready)
                return endpoint;
            throw new InvalidOperationException(Failed()
                ? $"The Rerun Viewer closed right after it started (exit code {viewer!.ExitCode})."
                : $"The Rerun Viewer did not answer on port {endpoint.Port} within "
                    + $"{request.TimeoutMilliseconds / 1000} seconds.");
        }

        private static bool IsTaken(RerunGrpcEndpoint endpoint)
            => RerunGrpcViewerProbe.IsLocalPortOpen(LoopbackAddress(endpoint), endpoint.Port, PortCheckTimeoutMs);

        /// <summary>The endpoints this class handles are "localhost" or a loopback address.</summary>
        private static IPAddress LoopbackAddress(RerunGrpcEndpoint endpoint)
            => IPAddress.TryParse(endpoint.Host.Trim('[', ']'), out var address) ? address : IPAddress.Loopback;

        private static void RememberViewer(Process? viewer, int port, IPAddress address)
        {
            string? value = null;
            try
            {
                if (viewer != null)
                    value = string.Format(CultureInfo.InvariantCulture, "{0};{1};{2};{3}",
                        viewer.Id, viewer.StartTime.ToUniversalTime().Ticks, port, address);
            }
            catch (Exception error) when (error is InvalidOperationException || error is Win32Exception)
            {
                // The process has already ended; its port can still be used again.
                value = string.Format(CultureInfo.InvariantCulture, "0;0;{0};{1}", port, address);
            }
            Environment.SetEnvironmentVariable(ProcessVariable, value);
        }

        /// <summary>
        /// Reads the last Viewer. <paramref name="viewer"/> is null when that process has ended.
        /// </summary>
        private static bool TryReadLastViewer(out Process? viewer, out int port, out string host)
        {
            viewer = null;
            port = 0;
            host = string.Empty;
            var parts = (Environment.GetEnvironmentVariable(ProcessVariable) ?? string.Empty).Split(';');
            if (parts.Length != 4
                || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var started)
                || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out port)
                || port <= 0 || port > 65535
                || !IPAddress.TryParse(parts[3], out var address) || !IPAddress.IsLoopback(address))
                return false;
            host = address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString();

            Process? candidate = null;
            try
            {
                candidate = id > 0 ? Process.GetProcessById(id) : null;
                if (candidate != null && !candidate.HasExited
                    && Math.Abs(candidate.StartTime.ToUniversalTime().Ticks - started) < TimeSpan.TicksPerSecond)
                {
                    viewer = candidate;
                    candidate = null;
                }
            }
            catch (Exception error) when (error is ArgumentException || error is InvalidOperationException
                || error is Win32Exception || error is NotSupportedException)
            {
                // Another program now uses the process id, or the process is gone.
            }
            finally
            {
                candidate?.Dispose();
            }
            return true;
        }

        private string ResolveCommand(string? executablePath, CancellationToken token, out string prefix)
        {
            prefix = string.Empty;
            if (!string.IsNullOrWhiteSpace(executablePath))
            {
                var path = executablePath!.Trim().Trim('"');
                if (Path.GetFileName(path) != path && !File.Exists(path))
                    throw new InvalidOperationException($"The Viewer path does not exist: {path}");
                return path;
            }

            var command = Find(IsWindows ? "rerun.exe" : "rerun");
            if (command != null)
                return command;

            foreach (var name in IsWindows ? new[] { "python.exe", "py.exe" } : new[] { "python3", "python" })
            {
                token.ThrowIfCancellationRequested();
                var python = Find(name);
                if (python == null || !HasRerunModule(python, token))
                    continue;
                prefix = "-m rerun_cli ";
                return python;
            }
            throw new InvalidOperationException(
                "The rerun command was not found. Install Rerun as described in the manual (Prerequisites) "
                + "or set the Viewer path, then restart Unity Hub and Unity.");
        }

        private static bool HasRerunModule(string python, CancellationToken token)
        {
            try
            {
                using var check = Process.Start(new ProcessStartInfo(python, "-m rerun_cli --version")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                if (check == null)
                    return false;
                var clock = Stopwatch.StartNew();
                while (!check.WaitForExit(50))
                {
                    if (!token.IsCancellationRequested && clock.ElapsedMilliseconds < PythonCheckTimeoutMs)
                        continue;
                    check.Kill();
                    return false;
                }
                return check.ExitCode == 0;
            }
            catch (Exception error) when (error is Win32Exception || error is InvalidOperationException
                || error is NotSupportedException)
            {
                return false;
            }
        }

        private string? Find(string name)
        {
            foreach (var entry in (_searchPath() ?? string.Empty).Split(Path.PathSeparator))
            {
                var directory = entry.Trim().Trim('"');
                if (directory.Length == 0)
                    continue;
                var candidate = Path.Combine(directory, name);
                if (File.Exists(candidate))
                    return candidate;
            }
            return null;
        }
    }
}

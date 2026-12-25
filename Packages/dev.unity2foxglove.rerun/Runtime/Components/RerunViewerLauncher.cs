// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components
// Purpose: Integrates managed Rerun logging with Unity runtime components.

#nullable enable

using System;
using System.Diagnostics;
using System.Threading;
using Unity.RerunSDK.Transport.Grpc;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Unity.RerunSDK.Unity
{
    /// <summary>
    /// Provides Rerun Viewer Launcher support for Unity2Rerun.
    /// </summary>
    internal class RerunViewerLauncher
    {
        private Process? _ownedProcess;

        /// Attempt to ensure a Rerun Viewer is listening on the target endpoint.
        /// By default when auto-launch is enabled on loopback, launches an owned Viewer on an ephemeral port
        /// rather than trusting an unowned process on a predictable port.
        public bool EnsureViewerRunning(
            RerunGrpcEndpoint endpoint,
            string viewerExecutablePath,
            bool autoLaunch,
            int launchTimeoutMs = 10000)
        {
            return EnsureViewerRunning(
                endpoint,
                viewerExecutablePath,
                autoLaunch,
                allowAttachToExistingViewer: !autoLaunch,
                expectedServerCertSha256: null,
                launchTimeoutMs: launchTimeoutMs,
                resolvedEndpoint: out _);
        }

        /// <summary>
        /// Ensures a verified HTTP/2 Rerun Viewer endpoint is ready, preferring an owned ephemeral local process when auto-launching.
        /// </summary>
        public bool EnsureViewerRunning(
            RerunGrpcEndpoint endpoint,
            string viewerExecutablePath,
            bool autoLaunch,
            bool allowAttachToExistingViewer,
            string? expectedServerCertSha256,
            int launchTimeoutMs,
            out RerunGrpcEndpoint resolvedEndpoint)
        {
            resolvedEndpoint = endpoint;

            if (allowAttachToExistingViewer || !endpoint.IsLoopback)
            {
                if (RerunGrpcViewerProbe.IsViewerListening(
                        endpoint.GrpcAddress,
                        timeoutMs: 500,
                        expectedServerCertSha256: expectedServerCertSha256))
                {
                    Debug.Log($"[Rerun] Verified HTTP/2 Rerun Viewer on {endpoint.GrpcAddress}");
                    return true;
                }

                if (!autoLaunch || !endpoint.IsLoopback)
                {
                    Debug.LogWarning($"[Rerun] No verified HTTP/2 Viewer on {endpoint.GrpcAddress} and auto-launch is unavailable.");
                    return false;
                }
            }
            else if (!autoLaunch)
            {
                Debug.LogWarning($"[Rerun] Auto-launch and attach-to-existing-viewer are both disabled for {endpoint.GrpcAddress}.");
                return false;
            }
            else if (endpoint.IsLoopback && !endpoint.IsSecure)
            {
                // Avoid predictable port pre-binding hijacks by launching our own Viewer on a fresh ephemeral port.
                var ephemeralPort = RerunGrpcViewerProbe.FindAvailableLoopbackPort();
                resolvedEndpoint = endpoint.WithPort(ephemeralPort);
            }

            return LaunchViewer(resolvedEndpoint, viewerExecutablePath, expectedServerCertSha256, launchTimeoutMs);
        }

        private bool LaunchViewer(
            RerunGrpcEndpoint endpoint,
            string executablePath,
            string? expectedServerCertSha256,
            int launchTimeoutMs)
        {
            try
            {
                var (cmd, args) = ResolveCommand(executablePath, endpoint);
                if (cmd == null)
                {
                    Debug.LogError("[Rerun] Cannot find rerun executable. Set ViewerExecutablePath or ensure rerun is in PATH.");
                    return false;
                }

                _ownedProcess = new Process
                {
                    StartInfo = new ProcessStartInfo(cmd, args)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = false,
                        RedirectStandardError = false
                    }
                };
                _ownedProcess.Start();
                Debug.Log($"[Rerun] Launched Viewer: {cmd} {args} (pid={_ownedProcess.Id})");

                var processExitedCleanly = false;
                var ready = RerunGrpcViewerProbe.WaitForViewerReady(
                    probeTimeoutMs => RerunGrpcViewerProbe.IsViewerListening(
                        endpoint.GrpcAddress,
                        timeoutMs: probeTimeoutMs,
                        expectedServerCertSha256: expectedServerCertSha256),
                    totalTimeoutMs: Math.Max(50, launchTimeoutMs),
                    shouldAbort: () =>
                    {
                        if (_ownedProcess == null || !_ownedProcess.HasExited)
                            return false;

                        if (_ownedProcess.ExitCode != 0)
                        {
                            Debug.LogWarning($"[Rerun] Viewer process exited before HTTP/2 Grpc opened (exit={_ownedProcess.ExitCode})");
                            return true;
                        }

                        if (!processExitedCleanly)
                        {
                            Debug.Log("[Rerun] Viewer launcher process exited cleanly; continuing HTTP/2 probe.");
                            processExitedCleanly = true;
                        }
                        return false;
                    },
                    maxProbeTimeoutMs: 500,
                    pollIntervalMs: 50);

                if (ready)
                {
                    Debug.Log($"[Rerun] Verified HTTP/2 Viewer ready on {endpoint.GrpcAddress}");
                    return true;
                }

                Debug.LogWarning($"[Rerun] Viewer process started but HTTP/2 Grpc did not open within {launchTimeoutMs}ms deadline");
                return false;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Rerun] Failed to launch Viewer: {ex.Message}");
                return false;
            }
        }

        private static (string? cmd, string args) ResolveCommand(string executablePath, RerunGrpcEndpoint endpoint)
        {
            var portArg = $"--port {endpoint.Port} --expect-data-soon";

            if (!string.IsNullOrEmpty(executablePath))
                return (executablePath, portArg);

            // Try PATH
            foreach (var name in new[] { "rerun", "rerun.exe" })
            {
                var full = FindInPath(name);
                if (full != null) return (full, portArg);
            }

            // Try Python fallback
            foreach (var pyName in new[] { "python", "python3", "py" })
            {
                var py = FindInPath(pyName);
                if (py != null)
                {
                    foreach (var mod in new[] { "rerun_cli", "rerun" })
                    {
                        try
                        {
                            var p = Process.Start(new ProcessStartInfo(py, $"-m {mod} --help")
                            {
                                UseShellExecute = false,
                                RedirectStandardOutput = true,
                                CreateNoWindow = true
                            });
                            p.WaitForExit(3000);
                            if (p.ExitCode == 0) return (py, $"-m {mod} {portArg}");
                        }
                        catch { }
                    }
                }
            }

            return (null, portArg);
        }

        private static string? FindInPath(string name)
        {
            var path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in path.Split(';'))
            {
                var full = System.IO.Path.Combine(dir.Trim(), name);
                if (System.IO.File.Exists(full)) return full;
            }
            return null;
        }
        /// <summary>
        /// Handles the StopOwnedProcess workflow for this component.
        /// </summary>
        public void StopOwnedProcess()
        {
            if (_ownedProcess != null && !_ownedProcess.HasExited)
            {
                try { _ownedProcess.Kill(); }
                catch { /* already exited */ }
                _ownedProcess.Dispose();
                _ownedProcess = null;
            }
        }
    }
}

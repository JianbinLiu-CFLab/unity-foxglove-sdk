// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using UnityEngine;

namespace Unity.FoxgloveSDK.Rerun.Editor
{
    internal static class RerunViewerCommand
    {
        private const int FileNotFound = 2;

        internal static bool TryCreate(string endpoint, out ProcessStartInfo startInfo, out string reason)
        {
            startInfo = null;
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
                || uri.Scheme != "rerun+http" && uri.Scheme != "rerun+https"
                || uri.Port <= 0)
            {
                reason = "Enter an endpoint such as rerun+http://127.0.0.1:9876/proxy.";
                return false;
            }
            if (uri.Scheme != "rerun+http")
            {
                reason = "Open Rerun Viewer supports rerun+http endpoints only.";
                return false;
            }
            var address = uri.Host == "localhost" ? IPAddress.Loopback
                : IPAddress.TryParse(uri.Host.Trim('[', ']'), out var parsed) ? parsed : null;
            if (address == null || !IPAddress.IsLoopback(address))
            {
                reason = "Open Rerun Viewer works on this computer only. Remote endpoints require rerun+https.";
                return false;
            }
            reason = string.Empty;
            startInfo = new ProcessStartInfo("rerun", $"--port {uri.Port} --bind {address}")
            {
                // On Windows a directly created child inherits the Manager's listening socket and keeps its port open.
                UseShellExecute = Application.platform == RuntimePlatform.WindowsEditor
            };
            return true;
        }

        internal static bool TryStart(ProcessStartInfo startInfo, out string error)
        {
            try
            {
                using (Process.Start(startInfo))
                {
                }
                error = string.Empty;
                return true;
            }
            catch (Win32Exception exception)
            {
                error = exception.NativeErrorCode == FileNotFound
                    ? "The rerun command was not found. Install the Rerun version named in the package manual, then restart Unity Hub and Unity."
                    : exception.Message;
                return false;
            }
        }
    }
}

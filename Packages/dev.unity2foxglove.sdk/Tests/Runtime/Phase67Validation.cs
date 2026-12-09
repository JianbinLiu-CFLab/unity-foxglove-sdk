// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 67 validation for official Foxglove WebSocket status
// and removeStatus server messages.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates official Foxglove status message wire shape and the
    /// session/runtime/manager APIs that publish status messages.
    /// </summary>
    public static class Phase67Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 67: Official WebSocket Status Messages ===");
            _passed = 0;

            ManagerStatusFacadeSourceShape();
            UnityLoggerDoesNotAutoForwardToStatus();

            Console.WriteLine($"Phase 67: {_passed} checks passed.");
        }

        private static void ManagerStatusFacadeSourceShape()
        {
            var sourcePath = RepoPath("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Status.cs");
            Check(File.Exists(sourcePath),
                "67F-1: FoxgloveManager status partial exists in Components/Manager");

            var source = File.ReadAllText(sourcePath);

            Check(source.Contains("Module: Runtime/Components/Manager"),
                "67F-2: manager status partial uses standard module header");
            Check(source.Contains("public void PublishStatus(FoxgloveStatusLevel level, string message, string id = null)"),
                "67F-3: manager exposes generic PublishStatus facade");
            Check(source.Contains("public void PublishInfoStatus(string message, string id = null)"),
                "67F-4: manager exposes info status convenience facade");
            Check(source.Contains("public void PublishWarningStatus(string message, string id = null)"),
                "67F-5: manager exposes warning status convenience facade");
            Check(source.Contains("public void PublishErrorStatus(string message, string id = null)"),
                "67F-6: manager exposes error status convenience facade");
            Check(source.Contains("public void RemoveStatus(params string[] ids)"),
                "67F-7: manager exposes RemoveStatus params facade");
            Check(source.Contains("_runtime.PublishStatus(level, message, id)") && source.Contains("_runtime.RemoveStatus(ids)"),
                "67F-8: manager delegates status calls to runtime");
            Check(source.Contains("PublishStatus called but server is not running")
                    && source.Contains("RemoveStatus called but server is not running")
                    && source.Contains("_warningDebounceState.WarnedNotRunning"),
                "67F-9: manager uses existing not-running warning-once pattern");
        }

        private static void UnityLoggerDoesNotAutoForwardToStatus()
        {
            var loggerSource = File.ReadAllText(RepoPath("Packages/dev.unity2foxglove.sdk/Runtime/Components/Logging/FoxgloveLogger.cs"));

            Check(!loggerSource.Contains("PublishStatus") && !loggerSource.Contains("RemoveStatus"),
                "67G-1: UnityLogger does not automatically forward logs to status messages");
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }

        private static string RepoPath(string relativePath)
        {
            var root = FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not find repository root.");

            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string FindRepoRoot()
        {
            var dir = Directory.GetCurrentDirectory();
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }

            return null;
        }
    }
}

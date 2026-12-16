// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase164-2 optimization regression coverage for runtime lifecycle hot paths.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase164_2Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-2 Tests ---");
            _passed = 0;

            VerifyNativeBridgeSceneGateIsSharedAndCached();
            VerifyNativeBridgeEditorWarmupStopsPollingTime();
            VerifyManagerAvoidsDisabledDiagnosticsWrites();
            VerifyManagerCachesRemoteReplayPath();
            VerifyRemoteMcapTokenAndCleanupAreCached();
            VerifyRegistryAndCompileEntry();

            Console.WriteLine("Phase 164-2: " + _passed + " checks passed.\n");
        }

        private static void VerifyNativeBridgeSceneGateIsSharedAndCached()
        {
            var gate = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityNativeBridgeLifecycleGate.cs");

            Check(gate.Contains("internal static class Ros2ForUnityNativeBridgeLifecycleGate", StringComparison.Ordinal)
                  && gate.Contains("_lastRefreshedActiveSceneHandle", StringComparison.Ordinal)
                  && gate.Contains("_unsafeSceneHandles", StringComparison.Ordinal)
                  && gate.Contains("IsActiveSceneCacheCurrent", StringComparison.Ordinal)
                  && gate.Contains("BuildUnsafeSceneHandles", StringComparison.Ordinal)
                  && gate.Contains("ResetForSubsystemRegistration()", StringComparison.Ordinal),
                "164-2A-1: R2FU native bridges share a cached lifecycle scene shutdown gate");
        }

        private static void VerifyNativeBridgeEditorWarmupStopsPollingTime()
        {
            var gate = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityNativeBridgeLifecycleGate.cs");
            Check(!gate.Contains("EditorPlayModeStableDelaySeconds", StringComparison.Ordinal)
                  && !gate.Contains("_editorEnteredPlayModeAt", StringComparison.Ordinal)
                  && gate.Contains("EditorApplication.update += OnEditorUpdateUntilPlayModeStable", StringComparison.Ordinal)
                  && gate.Contains("EditorApplication.update -= OnEditorUpdateUntilPlayModeStable", StringComparison.Ordinal)
                  && gate.Contains("RefreshSceneStateIfNeeded();", StringComparison.Ordinal)
                  && gate.Contains("if (!_isStablePlayModeScene || IsHardEditorShutdownWindow)", StringComparison.Ordinal),
                "164-2B-1: shared lifecycle gate waits for event-driven scene readiness");
        }

        private static void VerifyManagerAvoidsDisabledDiagnosticsWrites()
        {
            var diagnostics = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Diagnostics.cs");
            var method = SourceMethod(diagnostics, "private void RecordFrameStallDiagnosticsIfNeeded()");

            Check(method.Contains("if (_statisticsState.FrameStallDiagnosticsWasEnabled)", StringComparison.Ordinal)
                  && method.Contains("_statisticsState.ResetFrameStallDiagnostics();", StringComparison.Ordinal)
                  && method.Contains("_statisticsState.FrameStallDiagnosticsWasEnabled = false;", StringComparison.Ordinal)
                  && method.IndexOf("if (_statisticsState.FrameStallDiagnosticsWasEnabled)", StringComparison.Ordinal)
                     < method.IndexOf("_statisticsState.ResetFrameStallDiagnostics();", StringComparison.Ordinal),
                "164-2C: disabled frame-stall diagnostics reset state once on transition");
        }

        private static void VerifyManagerCachesRemoteReplayPath()
        {
            var manager = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            var replayState = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/ReplayRuntimeState.cs");

            Check(replayState.Contains("internal string CachedResolvedReplayFilePath;", StringComparison.Ordinal)
                  && replayState.Contains("internal string CachedReplayFilePathInput;", StringComparison.Ordinal)
                  && manager.Contains("private readonly ReplayRuntimeState _replayState = new ReplayRuntimeState();", StringComparison.Ordinal)
                  && manager.Contains("InvalidateResolvedReplayFilePathCache();", StringComparison.Ordinal),
                "164-2D-1: FoxgloveManager owns a replay-file resolution cache invalidated from validation");
        }

        private static void VerifyRemoteMcapTokenAndCleanupAreCached()
        {
            var manager = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            var serverLifecycle = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var editor = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var mcapEditor = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            var stopServer = SourceMethod(serverLifecycle, "private void StopServer(bool restoreLivePublishers)");

            Check(manager.Contains("public const string RemoteMcapFileServerTokenEnvironmentVariable = \"FOXGLOVE_REMOTE_MCAP_TOKEN\";", StringComparison.Ordinal)
                  && manager.Contains("[SerializeField, HideInInspector] private string _remoteMcapFileServerToken = \"\";", StringComparison.Ordinal)
                  && editor.Contains("_remoteMcapFileServerTokenProperty", StringComparison.Ordinal)
                  && mcapEditor.Contains("DrawPasswordProperty(\"_remoteMcapFileServerToken\", \"Bearer Token\")", StringComparison.Ordinal),
                "164-2D2-1: Remote MCAP bearer token is env-first and drawn as a password field");
            Check(stopServer.Contains("DetachRuntimeForwarders(_runtime?.Session);", StringComparison.Ordinal)
                  && stopServer.IndexOf("DetachRuntimeForwarders(_runtime?.Session);", StringComparison.Ordinal)
                     < stopServer.IndexOf("if (_runtime?.Session == null)", StringComparison.Ordinal),
                "164-2D2-3: StopServer detaches runtime forwarders before the not-running early return");
        }

        private static void VerifyRegistryAndCompileEntry()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var project = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");

            Check(registry.Contains("Ci(\"--phase164-2\", \"Phase 164-2: phase164-2 optimization regression coverage for runtime lifecycle hot paths\", Phase164_2Validation.Validate", StringComparison.Ordinal),
                "164-2E-1: validation registry exposes Phase164-2");
            Check(project.Contains("<Compile Include=\"Phase164_2Validation.cs\" />", StringComparison.Ordinal),
                "164-2E-2: runtime validation project compiles Phase164-2");
        }

        private static string SourceMethod(string source, string signature)
        {
            var method = PhaseValidationSourceHelpers.SourceMethod(source, signature);
            if (string.IsNullOrEmpty(method))
                throw new InvalidOperationException("Missing method: " + signature);
            return method;
        }

        private static string ReadRepoText(string relativePath)
            => File.ReadAllText(RepoPath(relativePath));

        private static string RepoPath(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not locate repository root.");
            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);
            Console.WriteLine("[PASS] " + label);
            _passed++;
        }
    }
}

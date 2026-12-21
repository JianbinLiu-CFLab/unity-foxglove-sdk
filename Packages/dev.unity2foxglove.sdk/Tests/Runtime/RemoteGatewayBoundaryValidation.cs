// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 171 public validation for the optional Remote Gateway package boundary.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class RemoteGatewayBoundaryValidation
    {
        private const string PackageRoot = "Packages/dev.unity2foxglove.remotegateway.win64";
        private static int _passCount;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 171 Tests ---");
            _passCount = 0;

            VerifyPackageShape();
            VerifyNativeArtifactManifestAndBuildScript();
            VerifyCoreDependencyBoundary();
            VerifyMirrorSinkBoundary();
            VerifyControllerTokenAndLifecyclePolicy();
            VerifyInboundCapabilityPolicy();
            VerifyCompileAndRegistrySurface();

            Console.WriteLine("Phase 171: " + _passCount + " checks passed.\n");
        }

        private static void VerifyPackageShape()
        {
            var packageJson = ReadRepoText(PackageRoot + "/package.json");
            var readme = ReadRepoText(PackageRoot + "/README.md");
            var notices = ReadRepoText(PackageRoot + "/THIRD_PARTY_NOTICES.md");

            Check(packageJson.Contains("\"name\": \"dev.unity2foxglove.remotegateway.win64\"", StringComparison.Ordinal)
                  && packageJson.Contains("\"dev.unity2foxglove.sdk\"", StringComparison.Ordinal)
                  && packageJson.Contains("Windows x64", StringComparison.Ordinal),
                "171-1: optional remote gateway package declares Win64 package metadata and core SDK dependency");

            Check(readme.Contains("disabled by default", StringComparison.OrdinalIgnoreCase)
                  && readme.Contains("Foxglove Cloud", StringComparison.Ordinal)
                  && readme.Contains("Windows x64", StringComparison.Ordinal),
                "171-3: README states default-off Foxglove Cloud Win64 scope");

            Check(notices.Contains("foxglove-sdk", StringComparison.OrdinalIgnoreCase)
                  && notices.Contains("LiveKit", StringComparison.OrdinalIgnoreCase),
                "171-4: third-party notices mention foxglove-sdk and LiveKit dependency closure");

            Check(HasValidGuid(PackageRoot + "/Runtime/FoxgloveRemoteGatewayController.cs.meta")
                  && HasValidGuid(PackageRoot + "/Runtime/RemoteGatewayChannelRegistry.cs.meta")
                  && HasValidGuid(PackageRoot + "/Runtime/Native/RemoteGatewayNativeMethods.cs.meta"),
                "171-5: new Unity script metas have valid 32-hex GUIDs");
        }

        private static void VerifyNativeArtifactManifestAndBuildScript()
        {
            Check(!File.Exists(RepoPath(PackageRoot + "/Runtime/Plugins/Windows/x86_64/foxglove.dll")),
                "171-8: public repository does not commit the generated native DLL");
        }

        private static void VerifyCoreDependencyBoundary()
        {
            var coreAsmdef = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Unity.FoxgloveSDK.asmdef");
            var runtime = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/FoxgloveRuntime.cs");
            var session = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.cs");
            var managerPublishing = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");

            Check(!coreAsmdef.Contains("RemoteGateway", StringComparison.Ordinal)
                  && !runtime.Contains("RemoteGateway", StringComparison.Ordinal)
                  && !session.Contains("RemoteGateway", StringComparison.Ordinal)
                  && !managerPublishing.Contains("RemoteGateway", StringComparison.Ordinal),
                "171-9: core SDK has no compile-time dependency on the remote gateway package");
        }

        private static void VerifyMirrorSinkBoundary()
        {
            var mirror = ReadRepoText(PackageRoot + "/Runtime/RemoteGatewayMirrorSink.cs");
            var handle = ReadRepoText(PackageRoot + "/Runtime/Native/RemoteGatewayHandle.cs");
            var eventQueue = ReadRepoText(PackageRoot + "/Runtime/RemoteGatewayEventQueue.cs");

            Check(!mirror.Contains("IFoxgloveTransport", StringComparison.Ordinal),
                "171-11: optional mirror sink excludes the transport interface");

            Check(!handle.Contains("internal FoxgloveConnectionStatus ConnectionStatus", StringComparison.Ordinal)
                  && !eventQueue.Contains("internal static RemoteGatewayEvent ConnectionStatus(", StringComparison.Ordinal),
                "171-13: native handle and event queue omit legacy ConnectionStatus members");
        }

        private static void VerifyControllerTokenAndLifecyclePolicy()
        {
            var controller = ReadRepoText(PackageRoot + "/Runtime/FoxgloveRemoteGatewayController.cs");

            Check(!controller.Contains("[SerializeField] private string _deviceToken", StringComparison.Ordinal),
                "171-14: controller keeps device tokens out of serialized scene fields");

            var logLines = controller.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line.Contains("Debug.Log", StringComparison.Ordinal));
            Check(logLines.All(line => !line.Contains("_deviceToken", StringComparison.Ordinal)
                                       && !line.Contains("deviceToken", StringComparison.Ordinal)),
                "171-15: controller never logs the device token variable");

            Check(!controller.Contains("ThreadPool.QueueUserWorkItem", StringComparison.Ordinal),
                "171-16: controller does not queue stop work on the thread pool");
        }

        private static void VerifyInboundCapabilityPolicy()
        {
            var policy = ReadRepoText(PackageRoot + "/Runtime/RemoteGatewayCapabilityPolicy.cs");
            var callbacks = ReadRepoText(PackageRoot + "/Runtime/Native/RemoteGatewayCallbacks.cs");

            Check(!policy.Contains("FOXGLOVE_GATEWAY_CAPABILITY_CLIENT_PUBLISH", StringComparison.Ordinal),
                "171-17: v1 remote gateway policy excludes the client publish capability");

            Check(!callbacks.Contains("UnityEngine.", StringComparison.Ordinal),
                "171-18: native callbacks do not touch Unity APIs");
        }

        private static void VerifyCompileAndRegistrySurface()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("Ci(\"--phase171\", \"Phase 171: optional Remote Access Gateway package boundary\", RemoteGatewayBoundaryValidation.Validate, includeInDefault: false", StringComparison.Ordinal)
                  && PhaseValidationRegistry.All.Any(item => item.Flag == "--phase171"),
                "171-20: validation registry exposes --phase171 outside default CI");
        }

        private static bool HasValidGuid(string relativePath)
        {
            var source = ReadRepoText(relativePath);
            var match = Regex.Match(source, @"(?m)^guid:\s*([0-9a-fA-F]{32})\s*$");
            return match.Success;
        }

        private static string ReadRepoText(string relativePath)
        {
            var path = RepoPath(relativePath);
            if (!File.Exists(path))
                throw new InvalidOperationException("[FAIL] 171-file: required repository file not found: " + relativePath);

            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
        }

        private static string RepoPath(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not find repository root.");

            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            Console.WriteLine("[PASS] " + label);
            _passCount++;
        }
    }
}

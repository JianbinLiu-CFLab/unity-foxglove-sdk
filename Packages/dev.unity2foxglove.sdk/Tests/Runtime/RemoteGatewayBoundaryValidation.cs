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
            // 171-1, 171-3, and 171-4 migrated to RuntimePhase94To95LyricalAndRemoteGatewayContractsTests.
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
            // 171-9 migrated to RuntimePhase94To95LyricalAndRemoteGatewayContractsTests.
        }

        private static void VerifyMirrorSinkBoundary()
        {
            // 171-11 and 171-13 migrated to RuntimePhase94To95LyricalAndRemoteGatewayContractsTests.
        }

        private static void VerifyControllerTokenAndLifecyclePolicy()
        {
            var controller = ReadRepoText(PackageRoot + "/Runtime/FoxgloveRemoteGatewayController.cs");

            // 171-14 and 171-16 migrated to RuntimePhase94To95LyricalAndRemoteGatewayContractsTests.
            var logLines = controller.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line.Contains("Debug.Log", StringComparison.Ordinal));
            Check(logLines.All(line => !line.Contains("_deviceToken", StringComparison.Ordinal)
                                       && !line.Contains("deviceToken", StringComparison.Ordinal)),
                "171-15: controller never logs the device token variable");
        }

        private static void VerifyInboundCapabilityPolicy()
        {
            // 171-17 and 171-18 migrated to RuntimePhase94To95LyricalAndRemoteGatewayContractsTests.
        }

        private static void VerifyCompileAndRegistrySurface()
        {
            // Source-text wiring in 171-20 migrated to RuntimePhase94To95LyricalAndRemoteGatewayContractsTests.
            Check(PhaseValidationRegistry.All.Any(item => item.Flag == "--phase171"),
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

// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-26 validation for editor native helper, certificate,
// settings, and installer boundaries.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_26Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-26: Editor Native Helpers and Installers ===");
            _passed = 0;

            CertificateGeneratorKeepsKeysInIgnoredUserSettings();
            OpenH264InstallerVerifiesPinnedArtifacts();
            OpenH264PathsHaveSingleInstallAuthority();
            ZenohPlaySetupIsExplicitCommandLineOnly();
            Ros2ForUnitySettingsAvoidMachineLocalPaths();
            EditorProcessesHaveTimeoutCleanup();
            PackageValidatorsAreWiredIntoCi();
            DiagnosticsInspectorUsesTypedStatsOnly();
            Phase162ZenohSetupRestoresSessionState();
            ManagerInspectorLabelsTokenAndSecretSerialization();
            UnityBuildRestoresPlayerSettings();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-26: {_passed} checks passed.");
        }

        private static void CertificateGeneratorKeepsKeysInIgnoredUserSettings()
        {
            var generator = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs");
            var gitignore = ReadRepoText(".gitignore");

            Check(generator.Contains("RelativeCertificateDirectory = \"UserSettings/Unity2Foxglove/Certificates\"", StringComparison.Ordinal)
                  && generator.Contains("Path.Combine(ProjectRoot, RelativeCertificateDirectory)", StringComparison.Ordinal),
                "163-26A-1: local certificate generator writes under project UserSettings, not Assets or StreamingAssets");
            var gitignoreLines = gitignore.Replace('\\', '/').Replace("\r\n", "\n").Split('\n')
                .Select(line => line.Trim())
                .ToArray();
            Check(gitignoreLines.Any(line => line.EndsWith("UserSettings/", StringComparison.Ordinal)),
                "163-26A-2: generated local certificate material is covered by repository gitignore");
            Check(generator.Contains("TryDelete(keyPath);", StringComparison.Ordinal)
                  && generator.Contains("TryDelete(configPath);", StringComparison.Ordinal),
                "163-26A-3: OpenSSL backend deletes temporary private key and config files");
        }

        private static void OpenH264InstallerVerifiesPinnedArtifacts()
        {
            var manifest = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264OfficialBinaryManifest.cs");
            var installer = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264OfficialBinaryInstaller.cs");
            var verifier = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Shared/OpenH264/OpenH264ArtifactHashVerifier.cs");

            Check(manifest.Contains("DownloadUrl = \"https://ciscobinary.openh264.org/", StringComparison.Ordinal)
                  && manifest.Contains("CompressedAssetSha256", StringComparison.Ordinal)
                  && manifest.Contains("DllSha256", StringComparison.Ordinal),
                "163-26B-1: OpenH264 manifest pins HTTPS source and SHA256 digests");
            Check(installer.Contains("TryVerifySha256", StringComparison.Ordinal)
                  && CheckOrdered(installer, "OpenH264OfficialBinaryManifest.DownloadUrl", "OpenH264OfficialBinaryManifest.CompressedAssetSha256")
                  && CheckOrdered(installer, "TryDecompressBZip2(safeCompressedDownload, safeTempDll", "OpenH264OfficialBinaryManifest.DllSha256"),
                "163-26B-2: installer verifies archive before final move and DLL after decompression");
            Check(installer.Contains("CancellationTokenSource(DownloadBodyTimeoutMs)", StringComparison.Ordinal)
                  && installer.Contains("destination.WriteFromStream(", StringComparison.Ordinal),
                "163-26B-4: installer bounds response-body copy after receiving OpenH264 headers");
            Check(installer.Contains("CombineDecompressErrors", StringComparison.Ordinal)
                  && installer.Contains("bzip2 failed: ", StringComparison.Ordinal)
                  && installer.Contains("Python bz2 failed: ", StringComparison.Ordinal),
                "163-26B-5: installer preserves both decompressor failure diagnostics");
            Check(verifier.Contains("expectedSha256", StringComparison.Ordinal)
                  && verifier.Contains("IsSha256Hex", StringComparison.Ordinal)
                  && verifier.Contains("StringComparison.OrdinalIgnoreCase", StringComparison.Ordinal),
                "163-26B-3: OpenH264 hash verifier validates SHA256 shape and compares digest exactly");
        }

        private static void OpenH264PathsHaveSingleInstallAuthority()
        {
            var location = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264InstallLocation.cs");
            var installer = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264OfficialBinaryInstaller.cs");

            Check(location.Contains("GetFinalDllPath", StringComparison.Ordinal)
                  && location.Contains("GetFinalHelperPath", StringComparison.Ordinal)
                  && location.Contains("IsAllowedInstallRoot", StringComparison.Ordinal),
                "163-26C-1: OpenH264 install location is centralized in OpenH264InstallLocation");
            Check(installer.Contains("OpenH264InstallLocation.GetFinalDllPath", StringComparison.Ordinal)
                  && installer.Contains("OpenH264InstallLocation.GetFinalHelperPath", StringComparison.Ordinal)
                  && installer.Contains("OpenH264InstallLocation.IsAllowedInstallRoot", StringComparison.Ordinal),
                "163-26C-2: OpenH264 installer delegates final paths and root policy to the shared location helper");
        }

        private static void ZenohPlaySetupIsExplicitCommandLineOnly()
        {
            var setup = ReadRepoText("Unity2Foxglove/Assets/Editor/Phase162LocalZenohPlaySetup.cs");

            Check(setup.Contains("[InitializeOnLoadMethod]", StringComparison.Ordinal)
                  && setup.Contains("Environment.GetCommandLineArgs()", StringComparison.Ordinal)
                  && setup.Contains("Phase162LocalZenohPlaySetup.ConfigureAndPlay", StringComparison.Ordinal)
                  && setup.Contains("return;", StringComparison.Ordinal),
                "163-26D-1: Phase162 Zenoh play setup auto-runs only with explicit command-line token");
            Check(setup.Contains("SessionState.GetBool(PlayRequestedKey, false)", StringComparison.Ordinal)
                  && setup.Contains("SessionState.SetBool(PlayRequestedKey, true)", StringComparison.Ordinal),
                "163-26D-2: Phase162 Zenoh play setup is bounded by editor-session state");
            Check(setup.Contains("GetComponent<FoxRunRos2TransportProvider>()", StringComparison.Ordinal)
                  && setup.Contains("AddComponent<FoxRunRos2TransportProvider>()", StringComparison.Ordinal)
                  && setup.Contains("ConfigureFoxRunTransports(", StringComparison.Ordinal)
                  && setup.Contains("FoxRunRos2TransportProvider.IdValue", StringComparison.Ordinal)
                  && !setup.Contains("\"_ros2NativeEnabled\"", StringComparison.Ordinal),
                "163-26D-3: Phase162 Zenoh play setup enables R2FU through the Provider boundary");
        }

        private static void Ros2ForUnitySettingsAvoidMachineLocalPaths()
        {
            var settings = ReadRepoText("Unity2Foxglove/ProjectSettings/Unity2FoxgloveRos2ForUnitySettings.json");

            Check(settings.Contains("\"activeRuntimePackage\"", StringComparison.Ordinal)
                  && !settings.Contains("C:\\", StringComparison.OrdinalIgnoreCase)
                  && !settings.Contains("D:\\", StringComparison.OrdinalIgnoreCase)
                  && !settings.Contains("/Users/", StringComparison.Ordinal)
                  && !settings.Contains("/home/", StringComparison.Ordinal),
                "163-26E-1: committed R2FU project settings contain package identity, not machine-local paths");
        }

        private static void EditorProcessesHaveTimeoutCleanup()
        {
            var runner = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Shared/Process/FoxgloveEditorProcessRunner.cs");
            var openH264Check = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264ExecutableCheck.cs");

            Check(runner.Contains("if (!process.WaitForExit(Math.Max(1, timeoutMs)))", StringComparison.Ordinal)
                  && runner.Contains("TryKill(process);", StringComparison.Ordinal)
                  && runner.Contains("using (var process = new Process())", StringComparison.Ordinal),
                "163-26F-1: shared editor process runner bounds subprocess lifetime and disposes process handles");
            Check(openH264Check.Contains("if (!process.WaitForExit(Math.Max(500, timeoutMs)))", StringComparison.Ordinal)
                  && openH264Check.Contains("TryKill(process);", StringComparison.Ordinal)
                  && openH264Check.Contains("using (var process = new Process())", StringComparison.Ordinal),
                "163-26F-2: OpenH264 executable probe bounds helper lifetime and disposes process handles");
        }

        private static void PackageValidatorsAreWiredIntoCi()
        {
            var packageWorkflow = ReadRepoText(".github/workflows/package-check.yml");
            var dotnetWorkflow = ReadRepoText(".github/workflows/dotnet-tests.yml");
            var runCi = ReadRepoText("Scripts/release/run_ci.py");

            Check(packageWorkflow.Contains("Scripts/package/validate_unity_package.py", StringComparison.Ordinal)
                  && packageWorkflow.Contains("Scripts/package/validate_local_entrypoints.py", StringComparison.Ordinal),
                "163-26G-1: package workflow runs release package and local entrypoint validators");
            Check(dotnetWorkflow.Contains("Scripts/package/validate_source_generator_dll.py", StringComparison.Ordinal),
                "163-26G-2: dotnet workflow directly runs the source generator DLL freshness validator");
            Check(runCi.Contains("Scripts/package/validate_unity_package.py", StringComparison.Ordinal)
                  && runCi.Contains("Scripts/package/validate_local_entrypoints.py", StringComparison.Ordinal)
                  && runCi.Contains("Scripts/package/validate_source_generator_dll.py", StringComparison.Ordinal),
                "163-26G-3: local run_ci mirrors package and analyzer validator coverage");
        }

        private static void DiagnosticsInspectorUsesTypedStatsOnly()
        {
            var diagnostics = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs");
            var editor = PhaseValidationSourceHelpers.ReadFoxgloveManagerEditorSources();

            var editorRoot = CSharpSyntaxTree.ParseText(editor).GetRoot();
            var hasStatsSnapshotCall = editorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("manager.GetTransportStatsSnapshot()")));

            Check(diagnostics.Contains("GetTransportStatsForRepaint()", StringComparison.Ordinal)
                  && hasStatsSnapshotCall
                  && diagnostics.Contains("EditorGUILayout.LongField(\"Queued Bytes\"", StringComparison.Ordinal)
                  && diagnostics.Contains("EditorGUILayout.LabelField(", StringComparison.Ordinal)
                  && !diagnostics.Contains("string.Format", StringComparison.Ordinal),
                "163-26H-1: manager diagnostics inspector renders typed transport stats without string-format log injection");
        }

        private static void Phase162ZenohSetupRestoresSessionState()
        {
            var setup = ReadRepoText("Unity2Foxglove/Assets/Editor/Phase162LocalZenohPlaySetup.cs");
            var configureAndPlay = PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(
                setup,
                "private static void TryConfigureAndPlay()",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                "UNITY_EDITOR_WIN");

            Check(setup.Contains("CaptureEnvironmentBeforeOverride", StringComparison.Ordinal)
                  && setup.Contains("RestoreEnvironmentAfterOverride", StringComparison.Ordinal)
                  && setup.Contains("RestoreEnvironmentVariable(\"ROS_DOMAIN_ID\"", StringComparison.Ordinal)
                  && setup.Contains("RestoreEnvironmentVariable(\"RMW_IMPLEMENTATION\"", StringComparison.Ordinal)
                  && setup.Contains("EditorUserSettings.SetConfigValue(", StringComparison.Ordinal)
                  && setup.Contains("PreviousCommunicationModeKey", StringComparison.Ordinal),
                "163-26I-1: Phase162 Zenoh acceptance helper restores ROS2 env and communication mode after Play Mode");
            Check(setup.Contains("while trying to \" + context + \" for Phase162 Lyrical Zenoh acceptance", StringComparison.Ordinal)
                  && setup.Contains("configure PointCloud2 Native output", StringComparison.Ordinal)
                  && setup.Contains("configure FoxgloveManager output mode", StringComparison.Ordinal),
                "163-26I-2: Phase162 reflection setup failures include acceptance-step context");
            Check(configureAndPlay.Contains("catch", StringComparison.Ordinal)
                  && configureAndPlay.Contains("RestoreEnvironmentAfterOverride();", StringComparison.Ordinal)
                  && configureAndPlay.Contains("throw;", StringComparison.Ordinal),
                "163-26I-3: Phase162 setup rolls back its process-wide environment if configuration fails before Play Mode");
        }

        private static void ManagerInspectorLabelsTokenAndSecretSerialization()
        {
            var inspector = PhaseValidationSourceHelpers.ReadFoxgloveManagerEditorSources();

            var inspectorLiterals = CSharpSyntaxTree.ParseText(inspector).GetRoot()
                .DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();

            Check(inspectorLiterals.Any(s => s.IndexOf("Copy Web URL (with token)", StringComparison.Ordinal) >= 0)
                  && inspectorLiterals.Any(s => s.IndexOf("shared token query parameter", StringComparison.Ordinal) >= 0),
                "163-26J-1: manager Inspector labels clipboard URL copies that include the shared token");
            Check(inspectorLiterals.Any(s => s.IndexOf("Certificate passwords and shared tokens entered here are serialized", StringComparison.Ordinal) >= 0)
                  && inspectorLiterals.Any(s => s.IndexOf("credentials that must not be committed", StringComparison.Ordinal) >= 0),
                "163-26J-2: manager Inspector warns that certificate passwords and shared tokens serialize into assets");
        }

        private static void UnityBuildRestoresPlayerSettings()
        {
            var build = ReadRepoText("Unity2Foxglove/Assets/Editor/FoxgloveBuild.cs");

            Check(build.Contains("previousScriptingBackend = PlayerSettings.GetScriptingBackend", StringComparison.Ordinal)
                  && build.Contains("previousManagedStrippingLevel = PlayerSettings.GetManagedStrippingLevel", StringComparison.Ordinal)
                  && build.Contains("finally", StringComparison.Ordinal)
                  && build.Contains("PlayerSettings.SetScriptingBackend(namedTarget, previousScriptingBackend)", StringComparison.Ordinal)
                  && build.Contains("PlayerSettings.SetManagedStrippingLevel(namedTarget, previousManagedStrippingLevel)", StringComparison.Ordinal),
                "163-26K-1: Unity IL2CPP build helper restores PlayerSettings after the build attempt");
        }

        private static void PhaseWiringIsPresent()
        {
            var project = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(project.Contains("Phase163_26Validation.cs", StringComparison.Ordinal),
                "163-26L-1: runtime test project compiles Phase163_26Validation");
            Check(registry.Contains("--phase163-26", StringComparison.Ordinal)
                  && registry.Contains("Phase163_26Validation.Validate", StringComparison.Ordinal),
                "163-26L-2: validation registry exposes --phase163-26");
        }

        private static bool CheckOrdered(string text, string first, string second)
        {
            var firstIndex = text.IndexOf(first, StringComparison.Ordinal);
            var secondIndex = text.IndexOf(second, StringComparison.Ordinal);
            return firstIndex >= 0 && secondIndex > firstIndex;
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static string RepoPath(string relativePath)
        {
            var root = AppContext.BaseDirectory;
            for (var i = 0; i < 8; i++)
            {
                var candidate = Path.GetFullPath(Path.Combine(root, relativePath));
                if (File.Exists(candidate))
                    return candidate;
                var parent = Directory.GetParent(root);
                if (parent == null)
                    break;
                root = parent.FullName;
            }

            throw new FileNotFoundException("Could not locate repository file: " + relativePath);
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException(label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}

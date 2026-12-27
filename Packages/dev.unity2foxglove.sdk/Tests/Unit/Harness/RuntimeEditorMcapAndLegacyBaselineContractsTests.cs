// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row Roslyn AST, Python probe, Markdown, and registry contracts for Plan 233-B3 (Phases 138M, 163-23/33/38, 54, 56, 70).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies Plan 233-B3 contracts covering Phase138M camera/maze ROS-free boundaries,
    /// Phase163-23/33/38 release ledger/RViz QoS/cursor bridge boundaries,
    /// Phase54/56 Chinese documentation contracts, and Phase70 Manager Inspector workflow contracts.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class RuntimeEditorMcapAndLegacyBaselineContractsTests
    {
        /// <summary>
        /// Verifies Phase138M camera/publisher ROS-free boundaries, Maze Demo code and README, and registry wiring.
        /// </summary>
        [Fact]
        public void Phase138MCameraMazeBoundariesDocsAndRegistryContractsHold()
        {
            var resolverRoots = B3R2ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraSensorProfileResolver.cs");
            B3R2AssertNoSymbolOrLiteralContaining(resolverRoots, "Ros2Cdr", StringComparison.Ordinal);
            B3R2AssertNoSymbolOrLiteralContaining(resolverRoots, "sensor_msgs", StringComparison.Ordinal);
            B3R2AssertNoSymbolOrLiteralContaining(resolverRoots, "tf2_msgs", StringComparison.Ordinal);

            var cameraEditorRoots = B3R2ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs",
                B3R2CameraPublisherEditorSiblings);
            B3R2AssertNoStringLiteralContaining(cameraEditorRoots, "ROS2 Outputs", StringComparison.Ordinal);
            B3R2AssertNoStringLiteralContaining(cameraEditorRoots, "Publish CompressedImage DDS", StringComparison.Ordinal);

            var cameraInfoRoots = B3R2ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraInfoPublisher.cs");
            B3R2AssertNoSymbolOrLiteralContaining(cameraInfoRoots, "Ros2Cdr", StringComparison.Ordinal);
            B3R2AssertNoSymbolOrLiteralContaining(cameraInfoRoots, "Ros2PublisherSchemaNames", StringComparison.Ordinal);
            B3R2AssertNoSymbolOrLiteralContaining(cameraInfoRoots, "sensor_msgs", StringComparison.Ordinal);
            B3R2AssertNoSymbolOrLiteralContaining(cameraInfoRoots, "tf2_msgs", StringComparison.Ordinal);

            var publisherBaseRoots = B3R2ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs",
                B3R2PublisherBaseSiblings);
            foreach (var root in publisherBaseRoots)
            {
                var ros2EncodingAccess = root.DescendantNodes()
                    .OfType<MemberAccessExpressionSyntax>()
                    .Where(ma => string.Equals(ma.Expression.ToString(), "PublisherEffectiveEncoding", StringComparison.Ordinal)
                                 && string.Equals(ma.Name.Identifier.ValueText, "Ros2", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(ros2EncodingAccess);
            }

            var outputPolicyRoots = B3R2ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2NativeOutputPolicy.cs");
            B3R2AssertNoSymbolOrLiteralContaining(outputPolicyRoots, "_ros2NativeEnabled", StringComparison.Ordinal);

            var sdkSamplesBase = Path.Combine(
                RoslynNegativeContractAssert.LocateRepositoryRoot(),
                "Unity2Foxglove", "Assets", "Samples", "Unity2Foxglove SDK");
            var sampleVersionDirs = Directory.GetDirectories(sdkSamplesBase)
                .Where(d => Directory.Exists(Path.Combine(d, "Virtual LiDAR Maze Demo")))
                .ToArray();
            Assert.Single(sampleVersionDirs);
            var importedDemoRoot = "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/"
                + Path.GetFileName(sampleVersionDirs[0])
                + "/Virtual LiDAR Maze Demo";

            var mazeCodePaths = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138MazeDemoBootstrap.cs",
                "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Editor/Phase138MazeDemoSceneBuilder.cs",
                importedDemoRoot + "/Phase138MazeDemoBootstrap.cs",
                importedDemoRoot + "/Editor/Phase138MazeDemoSceneBuilder.cs",
            };
            foreach (var path in mazeCodePaths)
            {
                var roots = B3R2ParseRequiredSourceSet(path);
                B3R2AssertNoSymbolOrLiteralContaining(roots, "_publishStandardRos2", StringComparison.Ordinal);
            }

            foreach (var builderPath in new[]
            {
                "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Editor/Phase138MazeDemoSceneBuilder.cs",
                importedDemoRoot + "/Editor/Phase138MazeDemoSceneBuilder.cs",
            })
            {
                var roots = B3R2ParseRequiredSourceSet(builderPath);
                B3R2AssertNoSymbolOrLiteralContaining(roots, "Phase138VirtualLidarPointCloud2Smoke", StringComparison.Ordinal);
            }

            var mazeReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/README.md");
            var mazeReadmeLines = B3R2AllDocLines(mazeReadme);
            B3R2AssertContainsLine(mazeReadmeLines, "/unity/sensor/camera/image/compressed", StringComparison.Ordinal);
            B3R2AssertContainsLine(mazeReadmeLines, "/unity/sensor/camera/camera_info", StringComparison.Ordinal);
            B3R2AssertContainsLine(mazeReadmeLines, "companion transport packages", StringComparison.Ordinal);
            Assert.DoesNotContain(mazeReadmeLines, l => l.IndexOf("ROS2 Native (R2FU)", StringComparison.Ordinal) >= 0);
            Assert.DoesNotContain(mazeReadmeLines, l => l.IndexOf("PointCloud2 Native", StringComparison.Ordinal) >= 0);

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            var p138m = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase138m");
            Assert.Equal("Ci", p138m.Kind);
            Assert.Equal("Phase138MValidation.Validate", p138m.TargetMethodExpression);
        }

        /// <summary>
        /// Verifies Phase163-23 golden/ledger, Phase163-33 RViz QoS/README, and Phase163-38 cursor/tick contracts.
        /// </summary>
        [Fact]
        public void Phase163ReleaseLedgerRvizQosAndCursorBridgeContractsHold()
        {
            var goldenRoot = RoslynNegativeContractAssert.ParseRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Fixtures/FoxRunGenerationModelFixture_FoxRun.golden.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(new[] { goldenRoot }, "__AppendFoxRunJsonString",
                call => call.ArgumentList.Arguments.Count >= 2
                        && call.ArgumentList.Arguments[1].Expression.ToString()
                            .IndexOf("__foxRunCapture_3_0", StringComparison.Ordinal) >= 0);

            var shippedRows = B3R2LoadAnalyzerReleaseRows(
                "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/AnalyzerReleases.Shipped.md");
            var unshippedRows = B3R2LoadAnalyzerReleaseRows(
                "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/AnalyzerReleases.Unshipped.md");
            foreach (var id in new[] { "FOXRUN006", "FOXRUN014", "FOXRUN018" })
            {
                Assert.Contains(shippedRows, r =>
                    string.Equals(r.RuleId, id, StringComparison.Ordinal)
                    && string.Equals(r.Category, "FoxRun", StringComparison.Ordinal));
                Assert.DoesNotContain(unshippedRows, r =>
                    string.Equals(r.RuleId, id, StringComparison.Ordinal)
                    && string.Equals(r.Category, "FoxRun", StringComparison.Ordinal));
            }
            Assert.Contains(shippedRows, r =>
                string.Equals(r.RuleId, "FOXRUN028", StringComparison.Ordinal)
                && string.Equals(r.Category, "FoxRun", StringComparison.Ordinal));
            Assert.Contains(unshippedRows, r =>
                string.Equals(r.RuleId, "FOXRUN203", StringComparison.Ordinal)
                && string.Equals(r.Category, "FoxRun", StringComparison.Ordinal));
            Assert.Contains(unshippedRows, r =>
                string.Equals(r.RuleId, "FOXRUN028", StringComparison.Ordinal)
                && string.Equals(r.Category, "FoxRun", StringComparison.Ordinal)
                && string.Equals(r.Severity, "Error", StringComparison.Ordinal)
                && string.Equals(r.Notes, "Retired; renumbered as FOXRUN203 and permanently reserved.", StringComparison.Ordinal));

            var pyReport = RuntimeR2fuLidarAndCameraContractsTests.B3RunPythonReport(
                "import ast, importlib.util, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "pkg_dir = root / 'Scripts/smoke/ros2'\n"
                + "sys.path.insert(0, str(pkg_dir))\n"
                + "import phase160_humble_lidar_deskew_acceptance as p160\n"
                + "yaml_frag = p160.pointcloud_display('Lidar', '/points', '255;255;255', 3)\n"
                + "print(json.dumps({\n"
                + "    'non_empty': bool(yaml_frag),\n"
                + "    'has_best_effort': 'Reliability Policy: Best Effort' in yaml_frag,\n"
                + "    'no_reliable': 'Reliability Policy: Reliable' not in yaml_frag,\n"
                + "}))\n");
            Assert.Contains("\"non_empty\": true", pyReport, StringComparison.Ordinal);
            Assert.Contains("\"has_best_effort\": true", pyReport, StringComparison.Ordinal);
            Assert.Contains("\"no_reliable\": true", pyReport, StringComparison.Ordinal);

            var importedPhase132Readme = MarkdownContractDocument.LoadRepositoryFile(
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/ROS2 Standard Message Expansion/README.md");
            var importedPhase132Lines = B3R2AllDocLines(importedPhase132Readme);
            B3R2AssertContainsLine(importedPhase132Lines, "This sample does not publish `/tf`", StringComparison.Ordinal);
            B3R2AssertContainsLine(importedPhase132Lines, "not the pass/fail gate", StringComparison.Ordinal);
            B3R2AssertContainsLine(importedPhase132Lines, "No transform", StringComparison.Ordinal);

            var cursorEndpointRoots = B3R2ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            foreach (var root in cursorEndpointRoots)
            {
                var charArrayAllocs = root.DescendantNodes()
                    .OfType<ArrayCreationExpressionSyntax>()
                    .Where(arr => string.Equals(arr.Type.ElementType.ToString(), "char", StringComparison.Ordinal)
                                  && arr.Type.RankSpecifiers.Any(r =>
                                      r.ToString().IndexOf("maxBodyBytes", StringComparison.Ordinal) >= 0))
                    .ToArray();
                Assert.Empty(charArrayAllocs);
            }

            var tickRoots = B3R2ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/TickCoordinator.cs");
            foreach (var root in tickRoots)
            {
                var legacyWallClockOverloads = root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Where(m => string.Equals(m.Identifier.ValueText, "TryConsumeReplaySceneSnapshot", StringComparison.Ordinal)
                                && m.ParameterList.Parameters.Count == 2
                                && string.Equals(m.ParameterList.Parameters[1].Type?.ToString(), "IFoxgloveClock", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(legacyWallClockOverloads);
            }

            var cursorReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Tools/foxglove-extensions/unity-cursor-bridge/README.md");
            var cursorReadmeLines = B3R2AllDocLines(cursorReadme);
            B3R2AssertContainsLine(cursorReadmeLines, "npm run typecheck", StringComparison.Ordinal);
            B3R2AssertContainsLine(cursorReadmeLines, "Bearer-token authentication", StringComparison.Ordinal);
            B3R2AssertContainsLine(cursorReadmeLines, "Foxglove Desktop", StringComparison.Ordinal);
            B3R2AssertContainsLine(cursorReadmeLines, "actual cursor request", StringComparison.Ordinal);

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            var p16323 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase163-23");
            Assert.Equal("Ci", p16323.Kind);
            Assert.Equal("Phase163_23Validation.Validate", p16323.TargetMethodExpression);
            Assert.True(p16323.IncludeInDefault);

            var p16333 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase163-33");
            Assert.Equal("Ci", p16333.Kind);
            Assert.Equal("Phase 163-33: validation for R2FU sample and RViz acceptance hardening", p16333.Description);
            Assert.Equal("Phase163_33Validation.Validate", p16333.TargetMethodExpression);

            var p16338 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase163-38");
            Assert.Equal("Ci", p16338.Kind);
            Assert.Equal("Phase163_38Validation.Validate", p16338.TargetMethodExpression);
            Assert.False(p16338.IncludeInDefault);
        }

        /// <summary>
        /// Verifies Phase54/56 Chinese docs contracts and Phase70 Manager Inspector workflow AST and docs contracts.
        /// </summary>
        [Fact]
        public void Phase54To70DocsAndManagerInspectorWorkflowContractsHold()
        {
            var zhArch = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Documentation~/zh/10_架构说明.md");
            var zhArchLines = B3R2AllDocLines(zhArch);
            Assert.DoesNotContain(zhArchLines, l => l.IndexOf("Push broadcast deferred to Phase 7", StringComparison.Ordinal) >= 0);
            Assert.DoesNotContain(zhArchLines, l => l.IndexOf("No `time` capability declared", StringComparison.Ordinal) >= 0);
            B3R2AssertContainsLine(zhArchLines, "parametersSubscribe", StringComparison.Ordinal);
            B3R2AssertContainsLine(zhArchLines, "connectionGraph", StringComparison.Ordinal);
            B3R2AssertContainsLine(zhArchLines, "clientPublish", StringComparison.Ordinal);

            var zhFoxRun = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Documentation~/zh/07_FoxRun自动发布.md");
            var zhFoxRunLines = B3R2AllDocLines(zhFoxRun);
            Assert.DoesNotContain(zhFoxRunLines, l => l.IndexOf("RateHz =", StringComparison.Ordinal) >= 0);
            B3R2AssertContainsLine(zhFoxRunLines, "省略 `Hz`", StringComparison.Ordinal);
            B3R2AssertContainsLine(zhFoxRunLines, "Default Subscribe Rate Hz", StringComparison.Ordinal);
            foreach (var token in new[] { "Policy", "Trigger", "Tolerance", "OnlyIf", "FOXRUN005" })
                B3R2AssertContainsLine(zhFoxRunLines, token, StringComparison.Ordinal);

            var editorRoots = B3R2ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs",
                B3R2ManagerEditorSiblings);
            var forbiddenSections = new HashSet<string>(StringComparer.Ordinal)
            {
                "Publish Data",
                "Subscribe Data",
                "Server",
                "Publisher Encoding",
                "ROS2 Bridge",
                "Coordinate System",
                "Assets",
                "Playback Control",
                "MCAP Recording",
                "MCAP Replay",
                "Security",
                "Transport Health",
            };
            var forbiddenSubheaders = new HashSet<string>(StringComparer.Ordinal)
            {
                "Coordinates",
                "Recording",
                "Replay",
                "Replay Preflight",
            };
            RoslynNegativeContractAssert.AssertNoInvocation(editorRoots, "DrawSection",
                call => call.ArgumentList.Arguments.Count > 0
                        && call.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                        && lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && forbiddenSections.Contains(lit.Token.ValueText));
            RoslynNegativeContractAssert.AssertNoInvocation(editorRoots, "Subheader",
                call => call.ArgumentList.Arguments.Count > 0
                        && call.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                        && lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && forbiddenSubheaders.Contains(lit.Token.ValueText));

            var publishDataRoots = B3R2ParseSingleAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            var drawPublishMethods = publishDataRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "DrawPublishDataSection", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(drawPublishMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(drawPublishMethods, "Subheader",
                call => call.ArgumentList.Arguments.Count > 0
                        && call.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                        && lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && (string.Equals(lit.Token.ValueText, "Rate", StringComparison.Ordinal)
                            || string.Equals(lit.Token.ValueText, "Encoding", StringComparison.Ordinal)));

            var mainEditorRoots = B3R2ParseSingleAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var connSecMethods = mainEditorRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "DrawConnectionSecuritySection", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(connSecMethods);
            foreach (var method in connSecMethods)
            {
                var disabledTransportMode = method.DescendantNodes()
                    .OfType<UsingStatementSyntax>()
                    .Where(u => u.Expression is ObjectCreationExpressionSyntax creation
                                && creation.Type.ToString().EndsWith("DisabledScope", StringComparison.Ordinal)
                                && creation.ArgumentList != null
                                && creation.ArgumentList.Arguments.Count == 1
                                && creation.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.TrueLiteralExpression)
                                && u.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                                    inv.Expression.ToString().EndsWith("DrawProperty", StringComparison.Ordinal)
                                    && inv.ArgumentList.Arguments.Any(a =>
                                        a.Expression is LiteralExpressionSyntax lit
                                        && lit.IsKind(SyntaxKind.StringLiteralExpression)
                                        && string.Equals(lit.Token.ValueText, "_transportMode", StringComparison.Ordinal))))
                    .ToArray();
                Assert.Empty(disabledTransportMode);
            }

            var transportDrawerMethods = mainEditorRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "DrawTransportModeProperty", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(transportDrawerMethods);
            foreach (var method in transportDrawerMethods)
            {
                var noneLiterals = method.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                && string.Equals(l.Token.ValueText, "None", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(noneLiterals);
            }

            var inspectorDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/12_Inspector_Reference.md");
            B3R2AssertContainsLine(B3R2AllDocLines(inspectorDoc),
                "Zero, negative, non-finite, or overflowing values disable playback control with a warning.",
                StringComparison.Ordinal);

            var mcapEditorRoots = B3R2ParseSingleAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            foreach (var root in mcapEditorRoots)
            {
                var forbiddenPreflightMethods = root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Where(m => string.Equals(m.Identifier.ValueText, "AnalyzeReplayMcap", StringComparison.Ordinal)
                                || string.Equals(m.Identifier.ValueText, "FindLatestReadableRecording", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(forbiddenPreflightMethods);
            }
        }

        /// <summary>
        /// Verifies that Phase138M negative guards catch reflection strings, preprocessor directives,
        /// and missing or unlisted partial files in fail-closed partial source sets.
        /// </summary>
        [Fact]
        public void Phase138MNegativeGuardsCatchReflectionStringPreprocessorAndPartialDriftMutations()
        {
            var cleanPolicy = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "internal static class Ros2NativeOutputPolicy { public static bool IsEnabled() => true; }",
                "SyntheticCleanOutputPolicy.cs");
            B3R2AssertNoSymbolOrLiteralContaining(cleanPolicy, "_ros2NativeEnabled", StringComparison.Ordinal);

            foreach (var badPolicy in new[]
            {
                "internal static class Ros2NativeOutputPolicy { private static bool _ros2NativeEnabled; }",
                "internal static class Ros2NativeOutputPolicy { public static object Get() => typeof(Ros2NativeOutputPolicy).GetField(\"_ros2NativeEnabled\"); }",
                "internal static class Ros2NativeOutputPolicy { public static string Name() => $\"_ros2NativeEnabled\"; }",
                "#if _ros2NativeEnabled\ninternal static class Ros2NativeOutputPolicy {}\n#else\ninternal static class Ros2NativeOutputPolicy {}\n#endif\n",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badPolicy, "SyntheticBadOutputPolicy.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    B3R2AssertNoSymbolOrLiteralContaining(roots, "_ros2NativeEnabled", StringComparison.Ordinal));
            }

            var badDirective = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "#if UNITY2FOXGLOVE_ROS2_FOR_UNITY\nclass A {}\n#else\nclass A {}\n#endif\n",
                "SyntheticBadRos2Directive.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                B3R2AssertNoSymbolOrLiteralContaining(badDirective, "ROS2", StringComparison.Ordinal));

            var tempRoot = Path.Combine(Path.GetTempPath(), "b3r2_partial_guard_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                var edDir = Path.Combine(tempRoot, "Editor");
                Directory.CreateDirectory(edDir);
                File.WriteAllText(Path.Combine(edDir, "CamEd.cs"), "namespace Unity.FoxgloveSDK.Editor { public partial class CamEd {} }");
                File.WriteAllText(Path.Combine(edDir, "CamEd.Paths.cs"), "namespace Unity.FoxgloveSDK.Editor { public partial class CamEd {} }");
                File.WriteAllText(Path.Combine(edDir, "CamEd.Sections.cs"), "namespace Unity.FoxgloveSDK.Editor { public partial class CamEd {} }");
                Assert.Throws<InvalidDataException>(() =>
                    B3R2ParseRequiredSourceSetFromRoot(tempRoot, "Editor/CamEd.cs",
                        new[] { "CamEd.Paths.cs", "CamEd.Sections.cs", "CamEd.Windows.cs" }));

                File.WriteAllText(Path.Combine(edDir, "CamEd.Windows.cs"), "namespace Unity.FoxgloveSDK.Editor { public partial class CamEd {} }");
                var ok = B3R2ParseRequiredSourceSetFromRoot(tempRoot, "Editor/CamEd.cs",
                    new[] { "CamEd.Paths.cs", "CamEd.Sections.cs", "CamEd.Windows.cs" });
                Assert.NotEmpty(ok);

                File.WriteAllText(Path.Combine(edDir, "UnlistedPartial.cs"), "namespace Unity.FoxgloveSDK.Editor { public partial class CamEd {} }");
                Assert.Throws<InvalidDataException>(() =>
                    B3R2ParseRequiredSourceSetFromRoot(tempRoot, "Editor/CamEd.cs",
                        new[] { "CamEd.Paths.cs", "CamEd.Sections.cs", "CamEd.Windows.cs" }));
                File.Delete(Path.Combine(edDir, "UnlistedPartial.cs"));

                File.WriteAllText(Path.Combine(edDir, "CamEdLegacy.cs"),
                    "#if UNITY_EDITOR\nnamespace Unity.FoxgloveSDK.Editor { public partial class CamEd { private string L => \"ROS2 Outputs\"; } }\n#endif\n");
                Assert.Throws<InvalidDataException>(() =>
                    B3R2ParseRequiredSourceSetFromRoot(tempRoot, "Editor/CamEd.cs",
                        new[] { "CamEd.Paths.cs", "CamEd.Sections.cs", "CamEd.Windows.cs" }));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        }

        private static readonly string[] B3R2CameraPublisherEditorSiblings =
        {
            "FoxgloveCameraPublisherEditor.Paths.cs",
            "FoxgloveCameraPublisherEditor.Sections.cs",
            "FoxgloveCameraPublisherEditor.Windows.cs",
        };

        private static readonly string[] B3R2PublisherBaseSiblings =
        {
            "FoxglovePublisherBase.Configuration.cs",
        };

        private static readonly string[] B3R2ManagerEditorSiblings =
        {
            "FoxgloveManagerEditor.DataTransport.cs",
            "FoxgloveManagerEditor.Diagnostics.cs",
            "FoxgloveManagerEditor.FoxServices.cs",
            "FoxgloveManagerEditor.Helpers.cs",
            "FoxgloveManagerEditor.Mcap.cs",
            "FoxgloveManagerEditor.PublishData.cs",
            "FoxgloveManagerEditor.Security.cs",
            "FoxgloveManagerEditor.SubscribeData.cs",
        };

        private static IReadOnlyList<CompilationUnitSyntax> B3R2ParseSingleAcrossProfiles(string relativePath)
        {
            return RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(relativePath);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B3R2ParseRequiredSourceSet(
            string primaryRelativePath,
            IReadOnlyList<string> expectedSiblingFileNames = null)
        {
            return B3R2ParseRequiredSourceSetFromRoot(
                RoslynNegativeContractAssert.LocateRepositoryRoot(),
                primaryRelativePath,
                expectedSiblingFileNames);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B3R2ParseRequiredSourceSetFromRoot(
            string rootDir,
            string primaryRelativePath,
            IReadOnlyList<string> expectedSiblingFileNames)
        {
            var primaryFull = Path.Combine(rootDir, primaryRelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(primaryFull))
                throw new FileNotFoundException("Expected source file was not found: " + primaryRelativePath, primaryFull);

            var dir = Path.GetDirectoryName(primaryFull)
                      ?? throw new DirectoryNotFoundException("Missing directory for: " + primaryRelativePath);
            var primaryName = Path.GetFileName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            var expectedNames = new HashSet<string>(StringComparer.Ordinal) { primaryName };
            if (expectedSiblingFileNames != null)
            {
                foreach (var sibling in expectedSiblingFileNames)
                    expectedNames.Add(sibling);
            }

            var missingExpected = expectedNames
                .Where(n => !File.Exists(Path.Combine(dir, n)))
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            var actualStemSiblings = Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                .Select(p => Path.GetFileName(p))
                .Append(primaryName)
                .ToHashSet(StringComparer.Ordinal);
            var unexpectedStemSiblings = actualStemSiblings
                .Except(expectedNames)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            if (missingExpected.Length > 0 || unexpectedStemSiblings.Length > 0)
            {
                throw new InvalidDataException(
                    "Partial source set mismatch for " + primaryRelativePath
                    + ". Missing: " + string.Join(", ", missingExpected)
                    + "; unexpected: " + string.Join(", ", unexpectedStemSiblings));
            }

            var roots = new List<CompilationUnitSyntax>();
            var primaryRoots = RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(rootDir, primaryRelativePath);
            roots.AddRange(primaryRoots);

            var primaryPartialTypes = primaryRoots
                .SelectMany(r => r.DescendantNodes().OfType<TypeDeclarationSyntax>())
                .Where(t => t.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword)))
                .Select(t => B3R2GetQualifiedTypeKey(t))
                .ToHashSet(StringComparer.Ordinal);

            var dirRel = Path.GetRelativePath(rootDir, dir).Replace('\\', '/');
            foreach (var siblingName in expectedNames.Where(n => !string.Equals(n, primaryName, StringComparison.Ordinal))
                         .OrderBy(n => n, StringComparer.Ordinal))
            {
                var siblingRel = string.IsNullOrEmpty(dirRel) || dirRel == "."
                    ? siblingName
                    : dirRel + "/" + siblingName;
                roots.AddRange(RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(rootDir, siblingRel));
            }

            if (primaryPartialTypes.Count > 0)
            {
                foreach (var otherFile in Directory.GetFiles(dir, "*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var fileName = Path.GetFileName(otherFile);
                    if (expectedNames.Contains(fileName))
                        continue;

                    var otherRoots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(File.ReadAllText(otherFile), fileName);
                    var unexpectedPartial = otherRoots
                        .SelectMany(r => r.DescendantNodes().OfType<TypeDeclarationSyntax>())
                        .FirstOrDefault(t => t.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword))
                                             && primaryPartialTypes.Contains(B3R2GetQualifiedTypeKey(t)));
                    if (unexpectedPartial != null)
                    {
                        throw new InvalidDataException(
                            "Unexpected partial declaration of '" + B3R2GetQualifiedTypeKey(unexpectedPartial)
                            + "' found in unlisted file '" + fileName + "' alongside " + primaryRelativePath + ".");
                    }
                }
            }

            return roots;
        }

        private static string B3R2GetQualifiedTypeKey(TypeDeclarationSyntax typeDecl)
        {
            var typeParts = typeDecl.AncestorsAndSelf()
                .OfType<TypeDeclarationSyntax>()
                .Reverse()
                .Select(t => t.Identifier.ValueText + (t.Arity > 0 ? "`" + t.Arity : string.Empty));
            var nsParts = typeDecl.Ancestors()
                .OfType<BaseNamespaceDeclarationSyntax>()
                .Reverse()
                .Select(ns => ns.Name.ToString());
            var nsPrefix = string.Join(".", nsParts);
            var typeChain = string.Join("+", typeParts);
            return string.IsNullOrEmpty(nsPrefix) ? typeChain : nsPrefix + "." + typeChain;
        }

        private static void B3R2AssertNoStringLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var hit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(hit);

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(interpHit);
            }
        }

        private static void B3R2AssertNoSymbolOrLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var identHit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(identHit == default,
                    "Forbidden identifier containing '" + fragment + "' found: " + identHit.ValueText);

                var directiveTokenHit = root.DescendantNodes(descendIntoTrivia: true)
                    .OfType<DirectiveTriviaSyntax>()
                    .SelectMany(d => d.DescendantTokens())
                    .FirstOrDefault(t => (t.IsKind(SyntaxKind.IdentifierToken) || t.IsKind(SyntaxKind.StringLiteralToken))
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(directiveTokenHit == default,
                    "Forbidden preprocessor directive token containing '" + fragment + "' found: " + directiveTokenHit.ValueText);

                var literalHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(literalHit);

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(interpHit);
            }
        }

        private static IReadOnlyList<string> B3R2AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void B3R2AssertContainsLine(
            IReadOnlyList<string> lines,
            string expectedFragment,
            StringComparison comparison)
        {
            Assert.Contains(lines, l => l.IndexOf(expectedFragment, comparison) >= 0);
        }

        private static IReadOnlyList<(string RuleId, string Category, string Severity, string Notes)> B3R2LoadAnalyzerReleaseRows(
            string relativePath)
        {
            var doc = MarkdownContractDocument.LoadRepositoryFile(relativePath);
            var rows = new List<(string RuleId, string Category, string Severity, string Notes)>();
            foreach (var line in doc.ProseLines)
            {
                var parts = line.Split('|');
                if (parts.Length < 4)
                    continue;
                var ruleId = parts[0].Trim();
                var category = parts[1].Trim();
                var severity = parts[2].Trim();
                var notes = parts[3].Trim();
                if (string.IsNullOrEmpty(ruleId)
                    || string.Equals(ruleId, "Rule ID", StringComparison.OrdinalIgnoreCase)
                    || ruleId.All(ch => ch == '-' || ch == ' '))
                {
                    continue;
                }
                rows.Add((ruleId, category, severity, notes));
            }
            return rows;
        }
    }
}

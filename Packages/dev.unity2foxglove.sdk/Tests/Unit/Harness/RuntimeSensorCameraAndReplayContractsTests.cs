// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-B1a structured Roslyn, YAML, JSON, Markdown, Python AST, and registry contracts for Phase 138I/S/T/U and 139/B/C.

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
    /// Structured Roslyn AST, Unity YAML, JSON asmdef, Markdown, Python AST, and registry contracts
    /// replacing raw source-text assertions in <c>Phase138IValidation</c>, <c>Phase138SValidation</c>,
    /// <c>Phase138TValidation</c>, <c>Phase138UValidation</c>, <c>Phase139Validation</c>,
    /// <c>Phase139BValidation</c>, and <c>Phase139CValidation</c>.
    /// </summary>
    [Trait("Phase", "233-B1a")]
    [Trait("Domain", "Harness")]
    public sealed class RuntimeSensorCameraAndReplayContractsTests
    {
        private const string Phase139SmokeAstScript =
            "import ast, json, pathlib, sys\n"
            + "root = pathlib.Path(sys.argv[1])\n"
            + "p = root / 'Scripts/smoke/replay/phase139_e2e_integration_smoke.py'\n"
            + "files = [p] + sorted((p.parent / p.stem).rglob('*.py'))\n"
            + "forbidden_topics = {'/scan', '/points', '/markers'}\n"
            + "has_legacy_topic = False\n"
            + "has_phase102 = False\n"
            + "for f in files:\n"
            + "    tree = ast.parse(f.read_text(encoding='utf-8'), filename=str(f))\n"
            + "    for n in ast.walk(tree):\n"
            + "        if isinstance(n, ast.Constant) and isinstance(n.value, str):\n"
            + "            if n.value in forbidden_topics:\n"
            + "                has_legacy_topic = True\n"
            + "            if 'Phase 102' in n.value or 'Phase102' in n.value:\n"
            + "                has_phase102 = True\n"
            + "print(json.dumps({'has_legacy_topic': has_legacy_topic, 'has_phase102': has_phase102}))\n";

        /// <summary>
        /// Verifies Phase 138I VirtualLidar async raycast, main-thread isolation, diagnostic namespace
        /// hygiene, Draco UI/README terminology, and smoke scene YAML contracts.
        /// </summary>
        [Fact]
        public void Phase138ILidarThroughputAndDracoContractsHold()
        {
            var lidarRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                lidarRoots,
                "SetField",
                inv => inv.ArgumentList.Arguments.Any(a =>
                    a.Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && string.Equals(lit.Token.ValueText, "_logPerformanceDiagnostics", StringComparison.Ordinal)));
            B1aS138AssertNoNamespaceUsing(lidarRoots, "System.Diagnostics");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(lidarRoots, "ComputeProtectedScanPeriodSeconds");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(lidarRoots, "_protectMainThreadFrameRate");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(lidarRoots, "_protectedScanRateHz");

            var schedulerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                schedulerRoots,
                "Complete",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Expression is InvocationExpressionSyntax inner
                    && inner.Expression is MemberAccessExpressionSyntax innerMa
                    && (string.Equals(innerMa.Name.Identifier.ValueText, "ScheduleBatch", StringComparison.Ordinal)
                        || string.Equals(innerMa.Name.Identifier.ValueText, "Schedule", StringComparison.Ordinal)));
            RoslynNegativeContractAssert.AssertNoInvocation(
                schedulerRoots,
                "CopyTo",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "_pointData", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(a =>
                        string.Equals(a.Expression.ToString(), "_pointDataManaged", StringComparison.Ordinal)));
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(schedulerRoots, "_rayHits");
            foreach (var root in schedulerRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(bin =>
                        bin.IsKind(SyntaxKind.EqualsExpression)
                        && SyntaxFactory.AreEquivalent(bin.Left, SyntaxFactory.ParseExpression("hit.collider"))
                        && bin.Right.IsKind(SyntaxKind.NullLiteralExpression)),
                    "VirtualLidarScanScheduler must not inspect hit.collider == null on the main thread.");
            }

            var buildJobRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarBuildPointsJob.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(buildJobRoots, "VirtualLidarHitData");

            foreach (var diagPath in new[]
                     {
                         "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/LidarScanDiagnostics.cs",
                         "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudPublishDiagnostics.cs",
                         "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudWorkerEncoders.cs",
                     })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(diagPath);
                B1aS138AssertNoNamespaceUsing(roots, "System.Diagnostics");
            }

            var transformRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs");
            foreach (var root in transformRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                        string.Equals(v.Identifier.ValueText, "unixNs", StringComparison.Ordinal)
                        && v.Initializer != null
                        && string.Equals(v.Initializer.Value.ToString(), "CurrentLogTimeNs", StringComparison.Ordinal)),
                    "FoxgloveTransformPublisher must use shared sensor clock rather than var unixNs = CurrentLogTimeNs.");
            }

            var dracoEncoderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/PointCloud/DracoPointCloudNativeEncoder.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(dracoEncoderRoots, "Unity.FoxgloveSDK.Sensors.Lidar");

            var pcEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            var pcEditorLiterals = pcEditorRoots
                .SelectMany(r => r.DescendantNodes().OfType<LiteralExpressionSyntax>()
                    .Where(lit => lit.IsKind(SyntaxKind.StringLiteralExpression))
                    .Select(lit => lit.Token.ValueText)
                    .Concat(r.DescendantNodes().OfType<InterpolatedStringTextSyntax>()
                        .Select(text => text.TextToken.ValueText)))
                .ToArray();
            var demoReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/README.md");
            var combinedDocs = pcEditorLiterals.Concat(demoReadme.ProseLines).ToArray();
            Assert.False(
                combinedDocs.Any(s =>
                    s.IndexOf("synchronous on the main thread", StringComparison.OrdinalIgnoreCase) >= 0
                    || s.IndexOf("native encode is synchronous", StringComparison.OrdinalIgnoreCase) >= 0),
                "PointCloud editor and Maze README must not claim Draco native encode is synchronous on the main thread.");
            Assert.True(combinedDocs.Any(s => s.IndexOf("worker thread", StringComparison.OrdinalIgnoreCase) >= 0));
            Assert.True(combinedDocs.Any(s => s.IndexOf("Packed Provider Frame", StringComparison.Ordinal) >= 0));
            Assert.True(combinedDocs.Any(s => s.IndexOf("Optional ROS2", StringComparison.Ordinal) >= 0));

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

            foreach (var demoScriptPath in new[]
                     {
                         "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Editor/Phase138MazeDemoSceneBuilder.cs",
                         "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138MazeDemoBootstrap.cs",
                         importedDemoRoot + "/Editor/Phase138MazeDemoSceneBuilder.cs",
                         importedDemoRoot + "/Phase138MazeDemoBootstrap.cs",
                     })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(demoScriptPath);
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(roots, "_nativeDracoPublishRateHz");
                B1aS138AssertNoStringOrInterpolatedFragment(
                    roots,
                    new[] { "_nativeDracoPublishRateHz" },
                    demoScriptPath + " must not reference legacy _nativeDracoPublishRateHz.");
            }

            var smokeSceneDocs = StructuredYamlContract.LoadUnityYamlDocuments(
                "Unity2Foxglove/Assets/Scenes/Phase138_Foxglove_MCAP_Smoke.unity");
            Assert.NotEmpty(smokeSceneDocs);
            foreach (var doc in smokeSceneDocs)
            {
                var mono = doc.Root.GetMapping("MonoBehaviour");
                if (mono != null)
                {
                    Assert.False(mono.TryGetNode("_nativeDracoPublishRateHz", out _),
                        "Phase138_Foxglove_MCAP_Smoke.unity must not serialize legacy _nativeDracoPublishRateHz.");
                }
            }
        }

        /// <summary>
        /// Verifies Phase 138S IMU and Phase 138T Camera/Transform native DDS boundary contracts.
        /// </summary>
        [Fact]
        public void Phase138SAnd138TImuAndCameraDdsContractsHold()
        {
            var imuEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Sensors/VirtualImuEditor.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                imuEditorRoots,
                "LabelField",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "EditorGUI", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Count > 0
                    && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "labelRect", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(
                imuEditorRoots,
                "PrefixLabel",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "EditorGUILayout", StringComparison.Ordinal));
            B1aS138AssertNoStringOrInterpolatedFragment(
                imuEditorRoots,
                new[] { "Publish On Start", "Enable Noise", "Noise (future)" },
                "VirtualImuEditor must not render legacy Publish On Start or Noise controls.");

            var imuRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");
            var imuUpdates = imuRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "Update"))
                .ToArray();
            Assert.NotEmpty(imuUpdates);
            RoslynNegativeContractAssert.AssertNoInvocation(
                imuUpdates,
                "Dequeue",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "_queue", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(imuUpdates, "_publishImuNative");
            foreach (var update in imuUpdates)
            {
                Assert.False(
                    update.DescendantNodes().OfType<ReturnStatementSyntax>().Any(ret =>
                        ret.GetTrailingTrivia().Any(tr => tr.IsKind(SyntaxKind.SingleLineCommentTrivia))),
                    "VirtualImu.Update must not contain commented-out early return bypasses.");
            }

            var imuBuilderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityImuMessageBuilder.cs");
            var forbiddenCovProps = new HashSet<string>(StringComparer.Ordinal)
            {
                "Orientation_covariance", "Angular_velocity_covariance", "Linear_acceleration_covariance",
            };
            foreach (var root in imuBuilderRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(assign =>
                        assign.IsKind(SyntaxKind.SimpleAssignmentExpression)
                        && ((assign.Left is IdentifierNameSyntax id && forbiddenCovProps.Contains(id.Identifier.ValueText))
                            || (assign.Left is MemberAccessExpressionSyntax ma && forbiddenCovProps.Contains(ma.Name.Identifier.ValueText)))),
                    "Ros2ForUnityImuMessageBuilder must not assign read-only generated covariance arrays.");
            }

            var camEditorPaths = B1aS138CollectCameraEditorPartials();
            var camEditorRoots = camEditorPaths
                .SelectMany(p => RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(p))
                .ToArray();
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(camEditorRoots, "publishStandardRos2RawImage");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(camEditorRoots, "DrawRos2OutputsSection");
            B1aS138AssertNoStringOrInterpolatedFragment(
                camEditorRoots,
                new[] { "ROS2", "DDS" },
                "FoxgloveCameraPublisherEditor must not expose ROS2 or DDS Inspector wording.");

            using (var nativeAsmdef = StructuredConfigContract.LoadJsonDocument(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Unity2Foxglove.Ros2ForUnity.Native.asmdef"))
            {
                var references = nativeAsmdef.RootElement.GetProperty("references")
                    .EnumerateArray()
                    .Select(e => e.GetString() ?? string.Empty)
                    .ToArray();
                Assert.DoesNotContain("Unity.FoxgloveSDK.Runtime", references);
            }

            var transformRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(transformRoots, "tf2_msgs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(transformRoots, "ROS2");
        }

        /// <summary>
        /// Verifies Phase 139/139B/139C Manager MCAP editor boundaries, Python smoke script AST hygiene,
        /// and PhaseValidationRegistry wiring for Phase 138I/S/T/U and Phase 139/B/C.
        /// </summary>
        [Fact]
        public void Phase139RemoteMcapSmokeAndRegistryContractsHold()
        {
            var mcapEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(mcapEditorRoots, "FindFoxgloveCliExecutable");
            var forbiddenMcapUi = new[]
            {
                "Use Foxglove as Replay Timeline", "Open Local MCAP", "Copy Manifest URL",
            };
            B1aS138AssertNoStringOrInterpolatedFragment(
                mcapEditorRoots,
                forbiddenMcapUi,
                "FoxgloveManagerEditor.Mcap must not expose retired local-file, manifest, or timeline button labels.");

            using (var smokeDoc = RuntimeCiWorkflowAndCoreTimelineContractsTests.B1aCiRunPythonReport(Phase139SmokeAstScript))
            {
                Assert.False(smokeDoc.RootElement.GetProperty("has_legacy_topic").GetBoolean(),
                    "phase139_e2e_integration_smoke must not default to legacy /scan, /points, or /markers topics.");
                Assert.False(smokeDoc.RootElement.GetProperty("has_phase102").GetBoolean(),
                    "phase139_e2e_integration_smoke must not reference obsolete Phase 102 backend.");
            }

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            var entry138i = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase138i");
            Assert.Equal("Ci", entry138i.Kind);
            Assert.Equal("Phase138IValidation.Validate", entry138i.TargetMethodExpression);
            var entry138s = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase138s");
            Assert.Equal("Ci", entry138s.Kind);
            Assert.Equal("Phase138SValidation.Validate", entry138s.TargetMethodExpression);
            Assert.False(entry138s.IncludeInDefault);
            var entry138t = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase138t");
            Assert.Equal("Ci", entry138t.Kind);
            Assert.Equal("Phase138TValidation.Validate", entry138t.TargetMethodExpression);
            Assert.False(entry138t.IncludeInDefault);
            var entry138u = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase138u");
            Assert.Equal("Ci", entry138u.Kind);
            Assert.Equal("Phase138UValidation.Validate", entry138u.TargetMethodExpression);
            var entry139 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase139");
            Assert.Equal("Ci", entry139.Kind);
            Assert.Equal("Phase139Validation.Validate", entry139.TargetMethodExpression);
            var entry139b = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase139b");
            Assert.Equal("Ci", entry139b.Kind);
            Assert.Equal("Phase139BValidation.Validate", entry139b.TargetMethodExpression);
            var entry139c = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase139c");
            Assert.Equal("Ci", entry139c.Kind);
            Assert.Equal("Phase139CValidation.Validate", entry139c.TargetMethodExpression);
        }

        /// <summary>
        /// Self-verifies that unreferenced field/method declarations and interpolated Inspector wording
        /// are rejected by the structured contract helpers.
        /// </summary>
        [Fact]
        public void DeclarationAndInterpolatedWordingGuardsDetectRegressions()
        {
            var fieldDecl = CSharpSyntaxTree.ParseText(
                "class L { [SerializeField] private bool _protectMainThreadFrameRate; }")
                .GetCompilationUnitRoot();
            Assert.ThrowsAny<Exception>(() =>
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(new[] { fieldDecl }, "_protectMainThreadFrameRate"));

            var methodDecl = CSharpSyntaxTree.ParseText(
                "class L { private float ComputeProtectedScanPeriodSeconds() => 0f; }")
                .GetCompilationUnitRoot();
            Assert.ThrowsAny<Exception>(() =>
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(new[] { methodDecl }, "ComputeProtectedScanPeriodSeconds"));

            var interpUi = CSharpSyntaxTree.ParseText(
                "class E { void Draw() { EditorGUILayout.LabelField($\"ROS2 Output {1}\"); } }")
                .GetCompilationUnitRoot();
            Assert.ThrowsAny<Exception>(() =>
                B1aS138AssertNoStringOrInterpolatedFragment(new[] { interpUi }, new[] { "ROS2", "DDS" }, "forbidden"));

            var interpImuUi = CSharpSyntaxTree.ParseText(
                "class E { void Draw() { EditorGUILayout.LabelField($\"Publish On Start {1}\"); } }")
                .GetCompilationUnitRoot();
            Assert.ThrowsAny<Exception>(() =>
                B1aS138AssertNoStringOrInterpolatedFragment(
                    new[] { interpImuUi },
                    new[] { "Publish On Start", "Enable Noise", "Noise (future)" },
                    "forbidden"));
        }

        private static void B1aS138AssertNoStringOrInterpolatedFragment(
            IEnumerable<CompilationUnitSyntax> roots,
            IReadOnlyList<string> forbiddenFragments,
            string message)
        {
            foreach (var root in roots)
            {
                foreach (var lit in root.DescendantNodes().OfType<LiteralExpressionSyntax>())
                {
                    if (!lit.IsKind(SyntaxKind.StringLiteralExpression))
                        continue;
                    Assert.False(
                        forbiddenFragments.Any(f => lit.Token.ValueText.IndexOf(f, StringComparison.Ordinal) >= 0),
                        message);
                }
                foreach (var text in root.DescendantNodes().OfType<InterpolatedStringTextSyntax>())
                {
                    Assert.False(
                        forbiddenFragments.Any(f => text.TextToken.ValueText.IndexOf(f, StringComparison.Ordinal) >= 0),
                        message);
                }
            }
        }

        private static void B1aS138AssertNoNamespaceUsing(
            IEnumerable<CompilationUnitSyntax> roots,
            string namespaceName)
        {
            foreach (var root in roots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<UsingDirectiveSyntax>().Any(d =>
                        d.Alias == null
                        && string.Equals(d.Name?.ToString(), namespaceName, StringComparison.Ordinal)),
                    "Namespace import 'using " + namespaceName + ";' is forbidden; use explicit type aliases instead.");
            }
        }

        private static IReadOnlyList<string> B1aS138CollectCameraEditorPartials()
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var dir = Path.Combine(
                repoRoot,
                "Packages", "dev.unity2foxglove.sdk", "Editor", "Publishers");
            return Directory.GetFiles(dir, "FoxgloveCameraPublisherEditor*.cs")
                .OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => Path.GetRelativePath(repoRoot, p).Replace('\\', '/'))
                .ToArray();
        }
    }
}

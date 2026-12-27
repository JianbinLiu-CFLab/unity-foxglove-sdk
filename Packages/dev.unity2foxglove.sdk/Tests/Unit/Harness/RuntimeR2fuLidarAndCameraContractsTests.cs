// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row Roslyn AST, Python AST, Markdown, and registry contracts for Plan 233-B3 (Phases 132, 134-1/2/18/20/21, 138L).

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    /// Verifies Plan 233-B3 contracts covering Phase132 ROS2 standard message expansion,
    /// Phase134 hardening boundaries and docs/ledgers, and Phase138L PointCloud2 native bridge boundaries.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class RuntimeR2fuLidarAndCameraContractsTests
    {
        /// <summary>
        /// Verifies Phase132 Python acceptance helper AST, sample README guidance, and registry wiring.
        /// </summary>
        [Fact]
        public void Phase132StandardMessagesScriptDocsAndRegistryContractsHold()
        {
            var pyReport = B3RunPythonReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "files = [root / 'Scripts/smoke/ros2/phase132_standard_messages_acceptance.py'] + sorted((root / 'Scripts/smoke/ros2/phase132_standard_messages_acceptance').rglob('*.py'))\n"
                + "bad_calls = []\n"
                + "for p in files:\n"
                + "    tree = ast.parse(p.read_text(encoding='utf-8'), filename=str(p))\n"
                + "    for node in ast.walk(tree):\n"
                + "        if isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute) and node.func.attr == 'run':\n"
                + "            if isinstance(node.func.value, ast.Name) and node.func.value.id == 'subprocess' and node.args:\n"
                + "                arg0 = node.args[0]\n"
                + "                if isinstance(arg0, (ast.List, ast.Tuple)) and arg0.elts:\n"
                + "                    first = arg0.elts[0]\n"
                + "                    if isinstance(first, ast.Constant) and first.value == 'ros2':\n"
                + "                        bad_calls.append(str(p))\n"
                + "print(json.dumps({'files_checked': len(files), 'no_bare_subprocess_ros2': len(bad_calls) == 0}))\n");
            Assert.Contains("\"no_bare_subprocess_ros2\": true", pyReport, StringComparison.Ordinal);

            var readme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/ROS2 Standard Message Expansion/README.md");
            var readmeLines = B3R1AllDocLines(readme);
            foreach (var expected in new[]
            {
                "python Scripts\\smoke\\ros2\\phase132_standard_messages_acceptance.py",
                "--ros2-root ros2-windows\\ros2_jazzy",
                "ros2-script.py",
                "launches RViz2 by default",
                "--no-launch-rviz",
                "python Scripts\\smoke\\ros2\\launch_phase132_rviz2.py",
                "Use bare ROS2 commands only after",
                "R2FU default QoS",
                "does not claim ROS2 `sensor_data` QoS profile parity",
                "best-effort sensor subscribers",
                "RViz2 Image displays",
                "does not publish `/tf`",
                "Fixed Frame to the message frame",
                "external TF tree",
                "No transform",
                "can collide with Nav2, real drivers, or other samples",
                "Production projects should namespace",
                "/unity/odom",
                "/unity/camera/image_raw",
                "synthetic constant WGS84",
                "not real geolocation",
                "does not convert Unity world coordinates",
                "width = 32",
                "height = 24",
                "step = width * 3",
                "data.Length = height * step",
            })
            {
                B3R1AssertContainsLine(readmeLines, expected, StringComparison.Ordinal);
            }

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            var p132 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase132");
            Assert.Equal("Ci", p132.Kind);
            Assert.Equal("Phase132Validation.Validate", p132.TargetMethodExpression);
        }

        /// <summary>
        /// Verifies Phase134-1, Phase134-2, Phase134-18, Phase134-20, and Phase134-21 code boundaries,
        /// release ledgers, provenance hashes, and documentation contracts.
        /// </summary>
        [Fact]
        public void Phase134HardeningBoundariesLedgerAndDocsContractsHold()
        {
            var shippedRows = B3R1LoadAnalyzerReleaseRows(
                "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/AnalyzerReleases.Shipped.md");
            Assert.Contains(shippedRows, row =>
                string.Equals(row.RuleId, "FOXRUN008", StringComparison.Ordinal)
                && string.Equals(row.Category, "FoxRun", StringComparison.Ordinal)
                && string.Equals(row.Severity, "Error", StringComparison.Ordinal));

            var schemaInfoWriterRoots = B3R1ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxRunSchemaInfoWriter.cs");
            foreach (var root in schemaInfoWriterRoots)
            {
                var zeroLiteralReturns = root.DescendantNodes()
                    .OfType<ReturnStatementSyntax>()
                    .Where(r => r.Expression is LiteralExpressionSyntax lit
                                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                                && string.Equals(lit.Token.ValueText, "0f", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(zeroLiteralReturns);
            }

            var managerRoots = B3R1ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs",
                B3R1FoxgloveManagerSiblings);
            foreach (var root in managerRoots)
            {
                var unboundedQueues = root.DescendantNodes()
                    .OfType<GenericNameSyntax>()
                    .Where(g => string.Equals(g.Identifier.ValueText, "ConcurrentQueue", StringComparison.Ordinal)
                                && g.TypeArgumentList.Arguments.Count == 1
                                && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "ClientEvent", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(unboundedQueues);
            }

            var warningStateRoots = B3R1ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/WarningDebounceState.cs");
            B3R1AssertNoSymbolOrLiteralContaining(warningStateRoots, "Ros2Bridge", StringComparison.Ordinal);
            B3R1AssertNoSymbolOrLiteralContaining(warningStateRoots, "ROS2", StringComparison.Ordinal);

            var runtimeRoots = B3R1ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/FoxgloveRuntime.cs",
                B3R1FoxgloveRuntimeSiblings);
            RoslynNegativeContractAssert.AssertNoUsingDirective(runtimeRoots, "System.Linq");

            var changelog = MarkdownContractDocument.LoadRepositoryFile("CHANGELOG.md");
            var changelogLines = B3R1AllDocLines(changelog);
            B3R1AssertContainsLine(changelogLines, "yyyyMMdd_HHmmss_fffffffZ", StringComparison.Ordinal);
            B3R1AssertContainsLine(changelogLines, "yyyyMMdd_HHmmss.mcap", StringComparison.Ordinal);
            B3R1AssertContainsLine(changelogLines, "[Foxglove][Warning]", StringComparison.Ordinal);

            var certGenRoots = B3R1ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.sdk/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs");
            B3R1AssertNoSyncProcessStreamReadToEnd(certGenRoots);

            var openH264Readme = MarkdownContractDocument.LoadRepositoryFile("Scripts/native/openh264_probe/README.md");
            var openH264ReadmeLines = B3R1AllDocLines(openH264Readme);
            B3R1AssertContainsLine(openH264ReadmeLines,
                @"Packages\dev.unity2foxglove.sdk\Editor\Native\OpenH264\v2.6.0\include\wels",
                StringComparison.Ordinal);
            B3R1AssertContainsLine(openH264ReadmeLines, "non-Windows", StringComparison.Ordinal);
            B3R1AssertContainsLine(openH264ReadmeLines, "OpenH264 2.6.0", StringComparison.Ordinal);

            var provenanceDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Editor/Native/OpenH264/v2.6.0/HEADER_PROVENANCE.md");
            var provenanceLines = B3R1AllDocLines(provenanceDoc);
            B3R1AssertContainsLine(provenanceLines,
                "21f29b20c24f7c7946f2e243d0bc2532fb3542f6c28af338209477e70d9036c9",
                StringComparison.Ordinal);
            B3R1AssertContainsLine(provenanceLines,
                "9a241e20b7c9221a5786cccd9eae3afed91afba3525b5b9b16c2101976516f94",
                StringComparison.Ordinal);

            var schemaSettingsRoots = B3R1ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.sdk/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidenceSettings.cs");
            B3R1AssertNoApplyModifiedPropertiesWithoutUndo(schemaSettingsRoots);

            var r2fuReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/README.md");
            var r2fuReadmeLines = B3R1AllDocLines(r2fuReadme);
            B3R1AssertContainsLine(r2fuReadmeLines, "manifest.json", StringComparison.Ordinal);
            B3R1AssertContainsLine(r2fuReadmeLines, "Standalone build target", StringComparison.Ordinal);
            B3R1AssertContainsLine(r2fuReadmeLines, "external source-only adapter samples", StringComparison.Ordinal);
            B3R1AssertContainsLine(r2fuReadmeLines, "Per-distro runtime symbols are not compile gates", StringComparison.Ordinal);

            var assetRegistryRoots = B3R1ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Assets/FoxgloveAssetRegistry.cs");
            RoslynNegativeContractAssert.AssertNoMemberAccess(assetRegistryRoots, "ReadAllBytes",
                node => node is MemberAccessExpressionSyntax ma
                        && string.Equals(B3R1ExtractTerminalIdentifier(ma.Expression), "File", StringComparison.Ordinal));

            var serviceRegistryRoots = B3R1ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Services/FoxgloveServiceRegistry.cs");
            foreach (var root in serviceRegistryRoots)
            {
                var splitRegisterCalls = root.DescendantNodes()
                    .OfType<VariableDeclaratorSyntax>()
                    .Where(v => string.Equals(v.Identifier.ValueText, "id", StringComparison.Ordinal)
                                && v.Initializer != null
                                && v.Initializer.Value is InvocationExpressionSyntax inv
                                && string.Equals(inv.Expression.ToString(), "Register", StringComparison.Ordinal)
                                && inv.ArgumentList.Arguments.Count == 1
                                && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "descriptor", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(splitRegisterCalls);
            }

            var architectureDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/10_Architecture.md");
            var architectureLines = B3R1AllDocLines(architectureDoc);
            B3R1AssertContainsLine(architectureLines, "all-or-nothing", StringComparison.OrdinalIgnoreCase);
            B3R1AssertContainsLine(architectureLines, "subscribe", StringComparison.OrdinalIgnoreCase);
            B3R1AssertContainsLine(architectureLines, "client advertise", StringComparison.OrdinalIgnoreCase);
            B3R1AssertContainsLine(architectureLines, "budget", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Verifies Phase138L PointCloud2 bridge/publisher AST boundaries, README documentation, and registry wiring.
        /// </summary>
        [Fact]
        public void Phase138LPointCloudBridgeDocsAndRegistryContractsHold()
        {
            var bridgeRoots = B3R1ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs",
                B3R1PackedPointCloudBridgeSiblings);
            B3R1AssertNoSymbolOrLiteralContaining(bridgeRoots, "Phase138VirtualLidarPointCloud2Smoke", StringComparison.Ordinal);

            var publisherRoots = B3R1ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs",
                B3R1PointCloudPublisherSiblings);
            B3R1AssertNoSymbolOrLiteralContaining(publisherRoots, "tf2_msgs", StringComparison.Ordinal);
            B3R1AssertNoSymbolOrLiteralContaining(publisherRoots, "EnsurePackedPointCloudTfAnchorInitialized", StringComparison.Ordinal);

            var builderRoots = B3R1ParseRequiredSourceSet(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPointCloud2MessageBuilder.cs");
            foreach (var root in builderRoots)
            {
                var frameBuildOverloads = root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Where(m => string.Equals(m.Identifier.ValueText, "Build", StringComparison.Ordinal)
                                && m.ParameterList.Parameters.Count > 0
                                && string.Equals(m.ParameterList.Parameters[0].Type?.ToString(), "PointCloudFrame", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(frameBuildOverloads);
            }

            var r2fuReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/README.md");
            var r2fuLines = B3R1AllDocLines(r2fuReadme);
            foreach (var token in new[]
            {
                "No extra smoke component is required",
                "Publish PointCloud2 TF Anchor",
                "Enable it only as an RViz fallback",
                "/tf",
                "ros2 topic info /points",
                "ros2 topic hz /points",
                "ros2 topic bw /points",
                "ros2 topic echo /points --once",
            })
            {
                B3R1AssertContainsLine(r2fuLines, token, StringComparison.Ordinal);
            }

            var sampleReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/Virtual LiDAR PointCloud2 Digital Twin/README.md");
            var sampleLines = B3R1AllDocLines(sampleReadme);
            foreach (var token in new[]
            {
                "not required for the product path",
                "FoxgloveManager",
                "PointCloud2 Native",
                "Publish PointCloud2 TF Anchor",
                "Enable it only as an RViz fallback",
                "/points",
            })
            {
                B3R1AssertContainsLine(sampleLines, token, StringComparison.Ordinal);
            }

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            var p138l = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase138l");
            Assert.Equal("Ci", p138l.Kind);
            Assert.Equal("Phase138LValidation.Validate", p138l.TargetMethodExpression);
        }

        /// <summary>
        /// Verifies that preprocessor-directive checks, method-group API bans, and fail-closed partial
        /// source-set validation reject regressions while allowing clean code.
        /// </summary>
        [Fact]
        public void Phase134And138NegativeGuardsCatchPreprocessorMethodGroupAndPartialDriftMutations()
        {
            var cleanWarningState = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "internal sealed class WarningDebounceState { internal bool WarnedNotRunning; }",
                "SyntheticCleanWarningState.cs");
            B3R1AssertNoSymbolOrLiteralContaining(cleanWarningState, "ROS2", StringComparison.Ordinal);

            var ros2DirectiveWarningState = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "#if UNITY2FOXGLOVE_ROS2_FOR_UNITY\ninternal sealed class WarningDebounceState { internal bool WarnedNotRunning = true; }\n#else\ninternal sealed class WarningDebounceState { internal bool WarnedNotRunning; }\n#endif\n",
                "SyntheticRos2DirectiveWarningState.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                B3R1AssertNoSymbolOrLiteralContaining(ros2DirectiveWarningState, "ROS2", StringComparison.Ordinal));

            var cleanCertGen = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class G { void Run() { FoxgloveEditorProcessRunner.Run(null, 1000); } }",
                "SyntheticCleanCertGen.cs");
            B3R1AssertNoSyncProcessStreamReadToEnd(cleanCertGen);

            foreach (var badReadToEnd in new[]
            {
                "class G { string Run(System.Diagnostics.Process process) => process.StandardOutput.ReadToEnd(); }",
                "class G { string Run(System.Diagnostics.Process process) { System.Func<string> read = process.StandardOutput.ReadToEnd; return read(); } }",
                "class G { string Run(System.Diagnostics.Process process) { System.Func<string> read = process.StandardError.ReadToEnd; return read(); } }",
                "class G { string Run(System.Diagnostics.Process process) => process.StandardOutput?.ReadToEnd(); }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badReadToEnd, "SyntheticBadReadToEnd.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => B3R1AssertNoSyncProcessStreamReadToEnd(roots));
            }

            var cleanSchemaSettings = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class S { void Sync(dynamic serialized) { serialized.ApplyModifiedProperties(); } }",
                "SyntheticCleanSchemaSettings.cs");
            B3R1AssertNoApplyModifiedPropertiesWithoutUndo(cleanSchemaSettings);

            foreach (var badUndoBypass in new[]
            {
                "class S { void Sync(dynamic serialized) { serialized.ApplyModifiedPropertiesWithoutUndo(); } }",
                "class S { bool Sync(dynamic serialized) { System.Func<bool> apply = serialized.ApplyModifiedPropertiesWithoutUndo; return apply(); } }",
                "class S { void Sync(dynamic serialized) { serialized?.ApplyModifiedPropertiesWithoutUndo(); } }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badUndoBypass, "SyntheticBadUndoBypass.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => B3R1AssertNoApplyModifiedPropertiesWithoutUndo(roots));
            }

            var tempRoot = Path.Combine(Path.GetTempPath(), "b3r1_partial_guard_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                var sampleDir = Path.Combine(tempRoot, "Sub");
                Directory.CreateDirectory(sampleDir);
                File.WriteAllText(Path.Combine(sampleDir, "Sample.cs"),
                    "namespace Demo { public partial class Sample { private sealed partial class Binding {} } }");
                File.WriteAllText(Path.Combine(sampleDir, "Sample.PartA.cs"),
                    "namespace Demo { public partial class Sample {} }");
                File.WriteAllText(Path.Combine(sampleDir, "OtherBridge.cs"),
                    "namespace Demo { public partial class OtherBridge { private sealed partial class Binding {} } }");

                var okRoots = B3R1ParseRequiredSourceSetFromRoot(tempRoot, "Sub/Sample.cs", new[] { "Sample.PartA.cs" });
                Assert.NotEmpty(okRoots);

                Assert.Throws<InvalidDataException>(() =>
                    B3R1ParseRequiredSourceSetFromRoot(tempRoot, "Sub/Sample.cs", new[] { "Sample.PartA.cs", "Sample.PartB.cs" }));

                Assert.Throws<InvalidDataException>(() =>
                    B3R1ParseRequiredSourceSetFromRoot(tempRoot, "Sub/Sample.cs", Array.Empty<string>()));

                File.WriteAllText(Path.Combine(sampleDir, "HiddenPartial.cs"),
                    "namespace Demo { public partial class Sample {} }");
                Assert.Throws<InvalidDataException>(() =>
                    B3R1ParseRequiredSourceSetFromRoot(tempRoot, "Sub/Sample.cs", new[] { "Sample.PartA.cs" }));
                File.Delete(Path.Combine(sampleDir, "HiddenPartial.cs"));

                File.WriteAllText(Path.Combine(sampleDir, "SampleLegacy.cs"),
                    "#if UNITY_EDITOR\nnamespace Demo { public partial class Sample {} }\n#endif\n");
                Assert.Throws<InvalidDataException>(() =>
                    B3R1ParseRequiredSourceSetFromRoot(tempRoot, "Sub/Sample.cs", new[] { "Sample.PartA.cs" }));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        }

        private static readonly string[] B3R1FoxgloveManagerSiblings =
        {
            "FoxgloveManager.Certificate.cs",
            "FoxgloveManager.Channels.cs",
            "FoxgloveManager.ClientEvents.cs",
            "FoxgloveManager.ComponentPublishContracts.cs",
            "FoxgloveManager.ComponentSessionWiring.cs",
            "FoxgloveManager.Diagnostics.cs",
            "FoxgloveManager.FoxRunPolicyMigration.cs",
            "FoxgloveManager.FoxRunPublishing.cs",
            "FoxgloveManager.FoxRunSubscriptionCatalog.cs",
            "FoxgloveManager.FoxRunSubscriptionSession.cs",
            "FoxgloveManager.FoxRunTransportProviders.cs",
            "FoxgloveManager.Inbound.cs",
            "FoxgloveManager.Publishing.MessagePack.cs",
            "FoxgloveManager.Publishing.cs",
            "FoxgloveManager.ReplayForwarders.cs",
            "FoxgloveManager.RuntimeForwarders.cs",
            "FoxgloveManager.Server.RemoteMcap.cs",
            "FoxgloveManager.Server.ReplayCursor.cs",
            "FoxgloveManager.Server.Secrets.cs",
            "FoxgloveManager.Server.cs",
            "FoxgloveManager.Services.cs",
            "FoxgloveManager.Setup.cs",
            "FoxgloveManager.Status.cs",
        };

        private static readonly string[] B3R1FoxgloveRuntimeSiblings =
        {
            "FoxgloveRuntime.Lifecycle.cs",
            "FoxgloveRuntime.Publishing.cs",
            "FoxgloveRuntime.RecordingAndReplay.cs",
            "FoxgloveRuntime.ReplaySuppression.cs",
            "FoxgloveRuntime.RuntimeAndSchema.cs",
            "FoxgloveRuntime.SchemaRegistration.cs",
        };

        private static readonly string[] B3R1PackedPointCloudBridgeSiblings =
        {
            "Ros2ForUnityPackedPointCloudBridge.Publishing.cs",
            "Ros2ForUnityPackedPointCloudBridge.TfAnchor.cs",
        };

        private static readonly string[] B3R1PointCloudPublisherSiblings =
        {
            "ComponentMessagePackPointCloudPublishing.cs",
            "FoxglovePointCloudPublisher.Diagnostics.cs",
            "FoxglovePointCloudPublisher.Draco.cs",
            "FoxglovePointCloudPublisher.MotionCompensation.cs",
            "FoxglovePointCloudPublisher.PackedPointCloud.cs",
            "FoxglovePointCloudPublisher.Raw.cs",
        };

        private static void B3R1AssertNoSyncProcessStreamReadToEnd(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoMemberAccess(roots, "ReadToEnd",
                node =>
                {
                    if (node is MemberAccessExpressionSyntax ma)
                    {
                        var recv = B3R1ExtractTerminalIdentifier(ma.Expression);
                        return string.Equals(recv, "StandardOutput", StringComparison.Ordinal)
                               || string.Equals(recv, "StandardError", StringComparison.Ordinal);
                    }

                    if (node is MemberBindingExpressionSyntax
                        && node.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault() is ConditionalAccessExpressionSyntax ca)
                    {
                        var recv = B3R1ExtractTerminalIdentifier(ca.Expression);
                        return string.Equals(recv, "StandardOutput", StringComparison.Ordinal)
                               || string.Equals(recv, "StandardError", StringComparison.Ordinal);
                    }

                    return false;
                });
        }

        private static void B3R1AssertNoApplyModifiedPropertiesWithoutUndo(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(roots, "ApplyModifiedPropertiesWithoutUndo");
            B3R1AssertNoSymbolOrLiteralContaining(roots, "ApplyModifiedPropertiesWithoutUndo", StringComparison.Ordinal);
        }

        private static string B3R1ExtractTerminalIdentifier(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;

            if (expr is IdentifierNameSyntax id)
                return id.Identifier.ValueText;
            if (expr is GenericNameSyntax gen)
                return gen.Identifier.ValueText;
            if (expr is MemberAccessExpressionSyntax ma)
                return ma.Name.Identifier.ValueText;
            if (expr is AliasQualifiedNameSyntax aq)
                return aq.Name.Identifier.ValueText;
            if (expr is QualifiedNameSyntax qn)
                return qn.Right.Identifier.ValueText;
            return null;
        }

        private static IReadOnlyList<CompilationUnitSyntax> B3R1ParseRequiredSourceSet(
            string primaryRelativePath,
            IReadOnlyList<string> expectedSiblingFileNames = null)
        {
            return B3R1ParseRequiredSourceSetFromRoot(
                RoslynNegativeContractAssert.LocateRepositoryRoot(),
                primaryRelativePath,
                expectedSiblingFileNames);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B3R1ParseRequiredSourceSetFromRoot(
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
                .Select(t => B3R1GetQualifiedTypeKey(t))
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
                                             && primaryPartialTypes.Contains(B3R1GetQualifiedTypeKey(t)));
                    if (unexpectedPartial != null)
                    {
                        throw new InvalidDataException(
                            "Unexpected partial declaration of '" + B3R1GetQualifiedTypeKey(unexpectedPartial)
                            + "' found in unlisted file '" + fileName + "' alongside " + primaryRelativePath + ".");
                    }
                }
            }

            return roots;
        }

        private static string B3R1GetQualifiedTypeKey(TypeDeclarationSyntax typeDecl)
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

        private static void B3R1AssertNoSymbolOrLiteralContaining(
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

        private static IReadOnlyList<string> B3R1AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void B3R1AssertContainsLine(
            IReadOnlyList<string> lines,
            string expectedFragment,
            StringComparison comparison)
        {
            Assert.Contains(lines, l => l.IndexOf(expectedFragment, comparison) >= 0);
        }

        private static IReadOnlyList<(string RuleId, string Category, string Severity, string Notes)> B3R1LoadAnalyzerReleaseRows(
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

        internal static string B3RunPythonReport(string script, int timeoutMs = 30000)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var pythonExe = B3LocatePythonExecutable();
            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(repoRoot);
            using (var proc = Process.Start(psi))
            {
                if (proc == null)
                    throw new InvalidOperationException("Failed to start Python interpreter for probe.");
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(timeoutMs))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Python probe timed out after " + timeoutMs + " ms.");
                }
                var stdout = stdoutTask.GetAwaiter().GetResult();
                var stderr = stderrTask.GetAwaiter().GetResult();
                if (proc.ExitCode != 0)
                    throw new InvalidOperationException("Python probe failed (exit " + proc.ExitCode + "): " + stderr + "\n" + stdout);
                return stdout;
            }
        }

        private static string B3LocatePythonExecutable()
        {
            var candidates = OperatingSystem.IsWindows()
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            foreach (var exe in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = exe,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("--version");
                    using (var proc = Process.Start(psi))
                    {
                        if (proc == null)
                            continue;
                        var outTask = proc.StandardOutput.ReadToEndAsync();
                        var errTask = proc.StandardError.ReadToEndAsync();
                        if (!proc.WaitForExit(5000))
                        {
                            try { proc.Kill(entireProcessTree: true); } catch { }
                            continue;
                        }
                        _ = outTask.GetAwaiter().GetResult();
                        _ = errTask.GetAwaiter().GetResult();
                        if (proc.ExitCode == 0)
                            return exe;
                    }
                }
                catch
                {
                }
            }
            throw new InvalidOperationException("No usable python interpreter found.");
        }
    }
}

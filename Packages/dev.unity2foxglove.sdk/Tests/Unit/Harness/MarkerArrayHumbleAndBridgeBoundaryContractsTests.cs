// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row structured contracts for Plan 233-R1 (Phase 130 MarkerArray, Phase 92 ROS2 Bridge neutrality, and Phase 160 Humble Win64 runtime package).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Enforces Roslyn AST, Python AST, JSON, Markdown, and Phase Registry contracts replacing
    /// source-text assertions in Phase130Validation, Phase92Validation, and
    /// R2fuHumbleRuntimePackageValidation (Wave 233-R1).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class MarkerArrayHumbleAndBridgeBoundaryContractsTests
    {
        private const string OptionalPackage = "Packages/dev.unity2foxglove.ros2forunity";

        /// <summary>
        /// Verifies Phase130 MarkerArray smoke script, Python acceptance helper, README/evidence docs,
        /// and validation registry wiring.
        /// </summary>
        [Fact]
        public void Phase130MarkerArrayScriptDocsAndRegistryContractsHold()
        {
            var smokeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                OptionalPackage + "/Samples~/RViz2 MarkerArray Acceptance/Phase130Rviz2MarkerArraySmoke.cs");
            foreach (var root in smokeRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)),
                    l => string.Equals(l.Token.ValueText, "/clock", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<GenericNameSyntax>(),
                    g => string.Equals(g.Identifier.ValueText, "CreatePublisher", StringComparison.Ordinal)
                         && g.TypeArgumentList.Arguments.Any(a => a.ToString().StartsWith("sensor_msgs.msg", StringComparison.Ordinal)));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<CastExpressionSyntax>(),
                    c => string.Equals(c.Type.ToString(), "uint", StringComparison.Ordinal)
                         && string.Equals(c.Expression.ToString(), "sec", StringComparison.Ordinal));
            }
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(smokeRoots, "QualityOfServiceProfile");
            R1P130AssertNoTokenOrLiteral(smokeRoots, "QualityOfServiceProfile", StringComparison.Ordinal);

            var acceptModules = R1P130InspectPythonScriptOrPackage("Scripts/smoke/ros2/phase130_markerarray_acceptance.py");
            Assert.NotEmpty(acceptModules);
            R1P130AssertPhase130PythonHelperAvoidsForcedSubnetAndRos2RunRviz2(
                "Scripts/smoke/ros2/phase130_markerarray_acceptance.py");

            var optionalReadme = MarkdownContractDocument.LoadRepositoryFile(OptionalPackage + "/README.md");
            var optionalLines = R1P130AllDocLines(optionalReadme);
            foreach (var token in new[] { "RViz2 MarkerArray Acceptance", "/markers", "visualization_msgs/msg/MarkerArray" })
                Assert.Contains(optionalLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);

            var sampleReadme = MarkdownContractDocument.LoadRepositoryFile(
                OptionalPackage + "/Samples~/RViz2 MarkerArray Acceptance/README.md");
            var sampleLines = R1P130AllDocLines(sampleReadme);
            foreach (var token in new[]
            {
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                "python Scripts\\smoke\\ros2\\phase130_markerarray_acceptance.py",
                "--ros2-root ros2-windows\\ros2_jazzy",
                "--rviz-config",
                "ROS_AUTOMATIC_DISCOVERY_RANGE",
                "ros2-script.py",
                "/markers",
                "/tf",
                "frame_id = map",
                "FNV-1a",
                "DELETE",
                "DELETEALL",
            })
            {
                Assert.Contains(sampleLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }
            foreach (var tokenIgnoreCase in new[] { "external ROS2 For Unity", "lifetime is zero", "leave RViz2 clean" })
                Assert.Contains(sampleLines, l => l.IndexOf(tokenIgnoreCase, StringComparison.OrdinalIgnoreCase) >= 0);

            Assert.DoesNotContain(sampleLines, l => l.StartsWith("ros2 topic", StringComparison.Ordinal));

            var evidenceDoc = MarkdownContractDocument.LoadRepositoryFile(
                OptionalPackage + "/Samples~/RViz2 MarkerArray Acceptance/phase130_markerarray_evidence_template.md");
            var evidenceLines = R1P130AllDocLines(evidenceDoc);
            foreach (var tokenIgnoreCase in new[]
            {
                "OS", "Unity version", "ROS2 distro", "RMW implementation", "runtime root",
                "topic info -v /markers", "topic info -v /tf", "/markers echo", "/tf echo",
                "RViz2 MarkerArray observation", "screenshot", "verdict",
            })
            {
                Assert.Contains(evidenceLines, l => l.IndexOf(tokenIgnoreCase, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            var p130 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase130");
            Assert.Equal("Ci", p130.Kind);
            Assert.Equal("Phase130Validation.Validate", p130.TargetMethodExpression);
        }

        /// <summary>
        /// Verifies Phase92 ROS2 Bridge Provider payload strictness, core Manager/Editor Provider
        /// neutrality, Bridge package manifest, and sensor/README documentation contracts.
        /// </summary>
        [Fact]
        public void Phase92BridgeNeutralityManifestAndDocsContractsHold()
        {
            var providerRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeTransportProvider.cs");
            Assert.NotEmpty(providerRoots);
            foreach (var root in providerRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.CoalesceAssignmentExpression)
                         && string.Equals(a.Left.ToString(), "payload", StringComparison.Ordinal));
            }

            var managerServerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            foreach (var root in managerServerRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)),
                    l => string.Equals(l.Token.ValueText, "cdr", StringComparison.Ordinal));
            }
            R1P130AssertNoTokenOrLiteral(managerServerRoots, "Ros2Bridge", StringComparison.Ordinal);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(managerServerRoots, "RegisterRos2InteractivePublishTargetChannels");

            var managerProviderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs");
            R1P130AssertNoTokenOrLiteral(managerProviderRoots, "Ros2Bridge", StringComparison.Ordinal);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(managerProviderRoots, "Ros2InteractivePublishSchemas");

            var labelsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/PublisherEncodingEditorLabels.cs");
            foreach (var root in labelsRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)),
                    l => string.Equals(l.Token.ValueText, "ROS2", StringComparison.Ordinal)
                         || string.Equals(l.Token.ValueText, "CDR", StringComparison.Ordinal));
            }

            var cameraEditorRoots = R1P130ParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            R1P130AssertNoTokenOrLiteral(cameraEditorRoots, "ROS2", StringComparison.Ordinal);
            R1P130AssertNoTokenOrLiteral(cameraEditorRoots, "cdr", StringComparison.Ordinal);

            var pointCloudEditorRoots = R1P130ParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            R1P130AssertNoTokenOrLiteral(pointCloudEditorRoots, "ROS2", StringComparison.Ordinal);

            using (var bridgePkg = StructuredConfigContract.LoadJsonDocument(
                       "Packages/dev.unity2foxglove.ros2bridge/package.json"))
            {
                var raw = bridgePkg.RootElement.GetRawText();
                Assert.Contains("CDR codecs", raw, StringComparison.Ordinal);
                Assert.Contains("ROS schema adapters", raw, StringComparison.Ordinal);
            }

            var sensorDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/14_Typed_Sensor_Publishers.md");
            var sensorLines = R1P130AllDocLines(sensorDoc);
            Assert.Contains(sensorLines, l => l.IndexOf("companion Providers", StringComparison.Ordinal) >= 0);
            Assert.Contains(sensorLines, l => l.IndexOf("CompressedPointCloud", StringComparison.Ordinal) >= 0);

            var rootReadme = MarkdownContractDocument.LoadRepositoryFile("README.md");
            var rootLines = R1P130AllDocLines(rootReadme);
            Assert.Contains(rootLines, l =>
                l.IndexOf("ROS2", StringComparison.Ordinal) >= 0
                || l.IndexOf("ROS 2", StringComparison.Ordinal) >= 0);
        }

        /// <summary>
        /// Verifies Phase160 Humble Win64 deterministic disposal (no finalizer), platform-only asmdef
        /// constraints, Python smoke decoupling, README docs, runtime selector convention, and registry wiring.
        /// </summary>
        [Fact]
        public void Phase160HumbleRuntimePackageDocsAndRegistryContractsHold()
        {
            var humbleRoots = R1P130ParseWithPartials(
                "Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            Assert.NotEmpty(humbleRoots);
            foreach (var root in humbleRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<DestructorDeclarationSyntax>(),
                    d => string.Equals(d.Identifier.ValueText, "ROS2ForUnity", StringComparison.Ordinal));
            }

            using (var humbleAsmdef = StructuredConfigContract.LoadJsonDocument(
                       "Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/Unity2Foxglove.Ros2ForUnity.Runtime.HumbleWin64.asmdef"))
            {
                var raw = humbleAsmdef.RootElement.GetRawText();
                Assert.DoesNotContain("UNITY2FOXGLOVE_ROS2_FOR_UNITY", raw, StringComparison.Ordinal);
                var constraints = humbleAsmdef.RootElement.GetProperty("defineConstraints")
                    .EnumerateArray()
                    .Select(e => e.GetString())
                    .ToArray();
                Assert.Equal(new[] { "UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN" }, constraints);
            }

            var humbleSmokeModules = R1P130InspectPythonScriptOrPackage(
                "Scripts/smoke/ros2/phase160_humble_lidar_deskew_acceptance.py");
            Assert.NotEmpty(humbleSmokeModules);
            foreach (var mod in humbleSmokeModules)
            {
                Assert.DoesNotContain(mod.Imports, imp =>
                    imp.IndexOf("phase138u_lidar_deskew_rviz2_acceptance", StringComparison.Ordinal) >= 0);
                Assert.DoesNotContain(mod.AllStringLiterals, lit =>
                    lit.IndexOf("phase138u_lidar_deskew_rviz2_acceptance", StringComparison.Ordinal) >= 0);
            }

            var adapterReadme = MarkdownContractDocument.LoadRepositoryFile(OptionalPackage + "/README.md");
            var adapterLines = R1P130AllDocLines(adapterReadme);
            foreach (var token in new[]
            {
                "dev.unity2foxglove.ros2forunity.runtime.humble.win64",
                "ros2-windows/ros2_humble",
                "Humble, Jazzy, and Lyrical",
            })
            {
                Assert.Contains(adapterLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }

            var extSampleReadme = MarkdownContractDocument.LoadRepositoryFile(
                OptionalPackage + "/Samples~/ROS2 For Unity External Adapter/README.md");
            var extSampleLines = R1P130AllDocLines(extSampleReadme);
            Assert.Contains(extSampleLines, l => l.IndexOf("dev.unity2foxglove.ros2forunity.runtime.humble.win64", StringComparison.Ordinal) >= 0);
            Assert.Contains(extSampleLines, l => l.IndexOf("active runtime dropdown", StringComparison.Ordinal) >= 0);

            var selectorRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                OptionalPackage + "/Editor/Ros2ForUnityRuntimeSelection.cs");
            foreach (var root in selectorRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)),
                    l => string.Equals(l.Token.ValueText, "Humble Win64", StringComparison.Ordinal));
            }

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            var p160 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase160");
            Assert.Equal("Ci", p160.Kind);
            Assert.Equal("R2fuHumbleRuntimePackageValidation.Validate", p160.TargetMethodExpression);
        }

        private static IReadOnlyList<CompilationUnitSyntax> R1P130ParseWithPartials(string primaryRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, part).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            return roots;
        }

        private static void R1P130AssertNoTokenOrLiteral(
            IEnumerable<SyntaxNode> nodes,
            string fragment,
            StringComparison comparison)
        {
            foreach (var node in nodes)
            {
                foreach (var token in node.DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken)
                        || token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        Assert.False(
                            token.ValueText.IndexOf(fragment, comparison) >= 0,
                            "Forbidden AST token/literal containing '" + fragment + "': " + token.ValueText);
                    }
                }
            }
        }

        private static IReadOnlyList<string> R1P130AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static IReadOnlyList<PythonModuleAstSummary> R1P130InspectPythonScriptOrPackage(string facadeRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var facadeFull = RoslynNegativeContractAssert.ResolveRepositoryFile(facadeRelativePath);
            var results = new List<PythonModuleAstSummary>
            {
                StructuredConfigContract.InspectPythonModule(facadeRelativePath),
            };
            var dir = Path.GetDirectoryName(facadeFull);
            var stem = Path.GetFileNameWithoutExtension(facadeFull);
            var pkgDir = Path.Combine(dir, stem);
            if (Directory.Exists(pkgDir))
            {
                foreach (var child in Directory.GetFiles(pkgDir, "*.py", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, child).Replace('\\', '/');
                    results.Add(StructuredConfigContract.InspectPythonModule(rel));
                }
            }
            return results;
        }

        private static void R1P130AssertPhase130PythonHelperAvoidsForcedSubnetAndRos2RunRviz2(string relativeScriptPath)
        {
            const string script =
                "import ast, pathlib, sys\n"
                + "tree = ast.parse(pathlib.Path(sys.argv[1]).read_text(encoding='utf-8'), filename=sys.argv[1])\n"
                + "consts = {}\n"
                + "for n in tree.body:\n"
                + "    if isinstance(n, ast.Assign) and isinstance(n.value, ast.Constant) and isinstance(n.value.value, str):\n"
                + "        for t in n.targets:\n"
                + "            if isinstance(t, ast.Name): consts[t.id] = n.value.value\n"
                + "def resolve_str(node):\n"
                + "    if isinstance(node, ast.Constant) and isinstance(node.value, str): return node.value\n"
                + "    if isinstance(node, ast.Name): return consts.get(node.id)\n"
                + "    return None\n"
                + "for n in ast.walk(tree):\n"
                + "    if isinstance(n, (ast.List, ast.Tuple)):\n"
                + "        vals = [resolve_str(e) for e in n.elts]\n"
                + "        for i in range(len(vals) - 1):\n"
                + "            if vals[i] == 'run' and vals[i + 1] == 'rviz2':\n"
                + "                sys.exit('FORBIDDEN_ROS2_RUN_RVIZ2')\n"
                + "    elif isinstance(n, ast.Call):\n"
                + "        vals = [resolve_str(a) for a in n.args]\n"
                + "        for i in range(len(vals) - 1):\n"
                + "            if vals[i] == 'run' and vals[i + 1] == 'rviz2':\n"
                + "                sys.exit('FORBIDDEN_ROS2_RUN_RVIZ2')\n"
                + "        if isinstance(n.func, ast.Attribute) and n.func.attr in ('setdefault', 'update'):\n"
                + "            if len(n.args) >= 2 and resolve_str(n.args[0]) == 'ROS_AUTOMATIC_DISCOVERY_RANGE' and resolve_str(n.args[1]) == 'SUBNET':\n"
                + "                sys.exit('FORBIDDEN_FORCED_SUBNET')\n"
                + "            for kw in n.keywords:\n"
                + "                if kw.arg == 'ROS_AUTOMATIC_DISCOVERY_RANGE' and resolve_str(kw.value) == 'SUBNET':\n"
                + "                    sys.exit('FORBIDDEN_FORCED_SUBNET')\n"
                + "    elif isinstance(n, ast.Assign):\n"
                + "        if resolve_str(n.value) == 'SUBNET':\n"
                + "            for t in n.targets:\n"
                + "                if isinstance(t, ast.Subscript) and resolve_str(t.slice) == 'ROS_AUTOMATIC_DISCOVERY_RANGE':\n"
                + "                    sys.exit('FORBIDDEN_FORCED_SUBNET')\n"
                + "    elif isinstance(n, ast.Dict):\n"
                + "        for k, v in zip(n.keys, n.values):\n"
                + "            if resolve_str(k) == 'ROS_AUTOMATIC_DISCOVERY_RANGE' and resolve_str(v) == 'SUBNET':\n"
                + "                sys.exit('FORBIDDEN_FORCED_SUBNET')\n";

            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativeScriptPath);
            string pythonExe = null;
            foreach (var candidate in new[] { "python3", "python" })
            {
                try
                {
                    var probe = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    probe.ArgumentList.Add("--version");
                    using (var p = Process.Start(probe))
                    {
                        if (p != null && p.WaitForExit(5000) && p.ExitCode == 0)
                        {
                            pythonExe = candidate;
                            break;
                        }
                    }
                }
                catch
                {
                }
            }
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for AST probe.");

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
            psi.ArgumentList.Add(fullPath);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdout = proc.StandardOutput.ReadToEnd();
                var stderr = proc.StandardError.ReadToEnd();
                Assert.True(proc.WaitForExit(30000), "Python AST probe timed out.");
                Assert.True(proc.ExitCode == 0, "Phase130 acceptance helper violated AST guard: " + stderr + stdout);
            }
        }
    }
}

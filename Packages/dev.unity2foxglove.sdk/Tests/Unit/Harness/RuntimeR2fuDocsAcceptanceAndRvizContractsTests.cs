// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row Roslyn AST, Python AST, Markdown, and registry contracts for Plan 233-B2 (R2FU Phases 106-109, 128, 131).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies Plan 233-B2 contracts covering ROS2 For Unity facade/sample code boundaries,
    /// documentation/notice contracts, Python RViz2 acceptance helpers, and registry wiring
    /// for Phases 106, 107, 108, 109, 128, and 131.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class RuntimeR2fuDocsAcceptanceAndRvizContractsTests
    {
        /// <summary>
        /// Verifies Phase106, Phase108, Phase109, and Phase128 C# Roslyn AST isolation and R2FU sample boundaries.
        /// </summary>
        [Fact]
        public void Phase106To128R2fuCodeAndSampleBoundariesHold()
        {
            var phase106Roots = B2R2ParseAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase106Ros2ForUnityAcceptance.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(phase106Roots, "Ok",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "ROS2UnityComponent", StringComparison.Ordinal));
            B2R2AssertNoIdentifierNamed(phase106Roots, "QualityOfServiceProfile");
            B2R2AssertNoIdentifierNamed(phase106Roots, "SpinOnce");

            var phase107Root = RoslynNegativeContractAssert.ParseRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase107Validation.cs");
            var negatedRuntimeDirChecks = phase107Root.DescendantNodes()
                .OfType<PrefixUnaryExpressionSyntax>()
                .Where(u => u.IsKind(SyntaxKind.LogicalNotExpression)
                            && u.Operand is InvocationExpressionSyntax inv
                            && inv.Expression.ToString().IndexOf("RepoDirectoryExists", StringComparison.Ordinal) >= 0
                            && inv.ArgumentList.Arguments.Any(a =>
                                a.Expression.DescendantNodesAndSelf()
                                    .OfType<LiteralExpressionSyntax>()
                                    .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                              && string.Equals(l.Token.ValueText, "/Runtime", StringComparison.Ordinal))))
                .ToArray();
            Assert.Empty(negatedRuntimeDirChecks);

            var factoryRoots = B2R2ParseAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Unity2FoxgloveRos2ContextFactory.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(factoryRoots, "UnityEngine");
            B2R2AssertNoIdentifierNamed(factoryRoots, "UnityEngine");
            B2R2AssertNoIdentifierNamed(factoryRoots, "GameObject");

            var manualAdapterRoots = B2R2ParseAcrossProfiles(
                    "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityContextFactory.cs")
                .Concat(B2R2ParseAcrossProfiles(
                    "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityContext.cs"))
                .ToArray();
            B2R2AssertNoIdentifierNamed(manualAdapterRoots, "SpinOnce");
            B2R2AssertNoIdentifierNamed(manualAdapterRoots, "QualityOfServiceProfile");

            var phase128SampleRoots = B2R2ParseAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 Standard Visualization Acceptance/Phase128Rviz2TfLaserScanSmoke.cs");
            B2R2AssertNoIdentifierNamed(phase128SampleRoots, "QualityOfServiceProfile");
            B2R2AssertNoExactStringLiteral(phase128SampleRoots, "/clock");
        }

        /// <summary>
        /// Verifies Phase106, Phase107, Phase108, and Phase109 README, ROADMAP, and third-party notice contracts.
        /// </summary>
        [Fact]
        public void Phase106To109DocsRoadmapAndNoticesBoundariesHold()
        {
            var readme = MarkdownContractDocument.LoadRepositoryFile("README.md");
            var roadmap = MarkdownContractDocument.LoadRepositoryFile("ROADMAP.md");
            var optionalReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/README.md");
            var optionalNotices = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/THIRD_PARTY_NOTICES.md");

            var readmeLines = B2R2AllDocLines(readme);
            var roadmapLines = B2R2AllDocLines(roadmap);
            var optionalReadmeLines = B2R2AllDocLines(optionalReadme);
            var optionalNoticeLines = B2R2AllDocLines(optionalNotices);
            var readmeAndRoadmap = readmeLines.Concat(roadmapLines).ToArray();
            var allFourDocs = readmeAndRoadmap.Concat(optionalReadmeLines).Concat(optionalNoticeLines).ToArray();

            B2R2AssertContainsLine(readmeLines,
                "does not require ROS for its core WebSocket, MCAP, Replay, or FoxRun workflows",
                StringComparison.Ordinal);
            B2R2AssertContainsLine(readmeLines, "dev.unity2foxglove.ros2forunity", StringComparison.Ordinal);
            B2R2AssertContainsLine(readmeLines, "optional", StringComparison.OrdinalIgnoreCase);
            B2R2AssertContainsLine(readmeLines, "Packages/dev.unity2foxglove.sdk", StringComparison.Ordinal);
            B2R2AssertContainsLine(readmeLines, "Packages/dev.unity2foxglove.ros2forunity", StringComparison.Ordinal);
            B2R2AssertContainsLine(readmeLines, "Unity2Foxglove demo project", StringComparison.Ordinal);

            var quickStartHeading = readme.Headings.Single(h =>
                string.Equals(h.Text, "Quick Start", StringComparison.Ordinal));
            var packageCombosHeading = readme.Headings.Single(h =>
                string.Equals(h.Text, "Package Combinations", StringComparison.Ordinal));
            Assert.True(quickStartHeading.LineNumber < packageCombosHeading.LineNumber);

            B2R2AssertContainsLine(readmeAndRoadmap, "RobotecAI ROS2 For Unity", StringComparison.Ordinal);
            B2R2AssertContainsLine(readmeAndRoadmap, "Apache-2.0", StringComparison.Ordinal);
            B2R2AssertContainsLine(roadmapLines, "supersedes the embedded rclcpp spike route", StringComparison.Ordinal);
            B2R2AssertContainsLine(roadmapLines, "Jazzy", StringComparison.Ordinal);
            B2R2AssertContainsLine(roadmapLines, "Humble", StringComparison.Ordinal);
            B2R2AssertContainsLine(roadmapLines, "one-repo, multi-package", StringComparison.Ordinal);
            B2R2AssertContainsLine(roadmapLines, "ROS2 For Unity adapter/runtime package line", StringComparison.Ordinal);
            B2R2AssertContainsLine(roadmapLines, "deferred", StringComparison.Ordinal);

            B2R2AssertContainsLine(allFourDocs, "Windows Firewall", StringComparison.Ordinal);
            B2R2AssertContainsLine(allFourDocs, "Fast DDS", StringComparison.Ordinal);
            B2R2AssertContainsLine(allFourDocs, "WSL2", StringComparison.Ordinal);

            B2R2AssertContainsLine(optionalReadmeLines, "runtime binaries are not bundled", StringComparison.OrdinalIgnoreCase);
            Assert.True(
                optionalReadmeLines.Any(l => l.IndexOf("future adapter", StringComparison.OrdinalIgnoreCase) >= 0)
                || optionalReadmeLines.Any(l => l.IndexOf("external adapter", StringComparison.OrdinalIgnoreCase) >= 0));

            B2R2AssertContainsLine(optionalNoticeLines, "RobotecAI ROS2 For Unity", StringComparison.Ordinal);
            B2R2AssertContainsLine(optionalNoticeLines, "ros2cs", StringComparison.Ordinal);
            B2R2AssertContainsLine(optionalNoticeLines, "not bundle", StringComparison.OrdinalIgnoreCase);
            B2R2AssertContainsLine(optionalNoticeLines, "complete transitive inventory", StringComparison.OrdinalIgnoreCase);

            B2R2AssertContainsLine(optionalReadmeLines, "The facade is an API boundary only", StringComparison.Ordinal);
            B2R2AssertContainsLine(optionalReadmeLines, "not end-user ready for ROS2 publishing", StringComparison.OrdinalIgnoreCase);
            B2R2AssertContainsLine(optionalReadmeLines, "backing implementation", StringComparison.Ordinal);

            Assert.True(optionalReadme.HasHeading("External Adapter Sample", level: 2));
            Assert.True(optionalReadme.HasInlineCodeToken("std_msgs/msg/String"));
            B2R2AssertContainsLine(optionalReadmeLines, "not bundled", StringComparison.OrdinalIgnoreCase);
            B2R2AssertContainsLine(optionalReadmeLines, "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64", StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies Phase128 and Phase131 Python RViz2 acceptance helper AST boundaries,
        /// sample documentation, and evidence template contracts.
        /// </summary>
        [Fact]
        public void Phase128And131RvizAcceptanceScriptsDocsAndEvidenceContractsHold()
        {
            var pyReport = B2R2RunPythonReport(
                "import ast, json, pathlib, sys\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "def has_run_rviz2_seq(path):\n"
                + "    tree = ast.parse(path.read_text(encoding='utf-8'), filename=str(path))\n"
                + "    for node in ast.walk(tree):\n"
                + "        if isinstance(node, (ast.List, ast.Tuple)):\n"
                + "            vals = [e.value if isinstance(e, ast.Constant) and isinstance(e.value, str) else None for e in node.elts]\n"
                + "            for i in range(len(vals) - 1):\n"
                + "                if vals[i] == 'run' and vals[i + 1] == 'rviz2':\n"
                + "                    return True\n"
                + "    return False\n"
                + "def has_forced_subnet_env(path):\n"
                + "    tree = ast.parse(path.read_text(encoding='utf-8'), filename=str(path))\n"
                + "    for node in ast.walk(tree):\n"
                + "        if isinstance(node, ast.Assign) and isinstance(node.value, ast.Constant) and node.value.value == 'SUBNET':\n"
                + "            for tgt in node.targets:\n"
                + "                if isinstance(tgt, ast.Subscript) and isinstance(tgt.value, ast.Name) and tgt.value.id == 'env':\n"
                + "                    sl = tgt.slice\n"
                + "                    if isinstance(sl, ast.Constant) and sl.value == 'ROS_AUTOMATIC_DISCOVERY_RANGE':\n"
                + "                        return True\n"
                + "    return False\n"
                + "p128 = root / 'Scripts/smoke/ros2/phase128_rviz2_acceptance.py'\n"
                + "p131 = root / 'Scripts/smoke/ros2/phase131_standard_visualization_acceptance.py'\n"
                + "print(json.dumps({\n"
                + "    'p128_no_run_rviz2': not has_run_rviz2_seq(p128),\n"
                + "    'p128_no_forced_subnet': not has_forced_subnet_env(p128),\n"
                + "    'p131_no_run_rviz2': not has_run_rviz2_seq(p131),\n"
                + "}))\n");
            Assert.Contains("\"p128_no_run_rviz2\": true", pyReport, StringComparison.Ordinal);
            Assert.Contains("\"p128_no_forced_subnet\": true", pyReport, StringComparison.Ordinal);
            Assert.Contains("\"p131_no_run_rviz2\": true", pyReport, StringComparison.Ordinal);

            var optionalReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/README.md");
            var optionalLines = B2R2AllDocLines(optionalReadme);
            Assert.True(optionalReadme.HasHeading("RViz2 Standard Visualization Acceptance", level: 2));
            B2R2AssertContainsLine(optionalLines, "/tf", StringComparison.Ordinal);
            B2R2AssertContainsLine(optionalLines, "/scan", StringComparison.Ordinal);

            var p128Readme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 Standard Visualization Acceptance/README.md");
            var p128ReadmeLines = B2R2AllDocLines(p128Readme);
            Assert.True(p128Readme.HasInlineCodeToken("UNITY2FOXGLOVE_ROS2_FOR_UNITY"));
            B2R2AssertContainsLine(p128ReadmeLines, "external ROS2 For Unity", StringComparison.OrdinalIgnoreCase);
            Assert.True(p128Readme.HasCodeBlockLine(null, l =>
                l.IndexOf("python Scripts\\smoke\\ros2\\phase128_rviz2_acceptance.py", StringComparison.Ordinal) >= 0));
            Assert.True(p128Readme.HasCodeBlockLine(null, l =>
                l.IndexOf("--ros2-root ros2-windows\\ros2_jazzy", StringComparison.Ordinal) >= 0));
            Assert.True(p128Readme.HasCodeBlockLine(null, l =>
                l.IndexOf("--rviz-config", StringComparison.Ordinal) >= 0));
            Assert.True(p128Readme.HasInlineCodeToken("ROS_AUTOMATIC_DISCOVERY_RANGE"));
            Assert.True(p128Readme.HasCodeBlockLine(null, l =>
                l.IndexOf("launch_phase128_rviz2.py", StringComparison.Ordinal) >= 0));
            Assert.True(p128Readme.HasCodeBlockLine(null, l =>
                l.IndexOf("ros2-script.py", StringComparison.Ordinal) >= 0));
            Assert.DoesNotContain(p128ReadmeLines, l =>
                l.StartsWith("ros2 topic", StringComparison.Ordinal));

            var p128Evidence = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 Standard Visualization Acceptance/phase128_rviz2_evidence_template.md");
            var p128EvidenceLines = B2R2AllDocLines(p128Evidence);
            foreach (var field in new[]
            {
                "OS",
                "Unity version",
                "ROS2 distro",
                "RMW implementation",
                "ROS2 For Unity version/source",
                "runtime mode",
                "runtime root",
                "Assets/Ros2ForUnity",
                "node list",
                "topic info -v /tf",
                "topic info -v /scan",
                "/tf echo",
                "/scan echo",
                "RViz2 TF observation",
                "RViz2 LaserScan observation",
                "screenshot",
                "verdict",
            })
            {
                B2R2AssertContainsLine(p128EvidenceLines, field, StringComparison.OrdinalIgnoreCase);
            }

            var p131Readme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 Standard Visualization v1/README.md");
            var p131ReadmeLines = B2R2AllDocLines(p131Readme);
            foreach (var token in new[]
            {
                "not a publisher sample by itself",
                "Import the three publisher samples",
                "RViz2 Standard Visualization Acceptance",
                "RViz2 PointCloud2 Acceptance",
                "RViz2 MarkerArray Acceptance",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                "python Scripts\\smoke\\ros2\\phase131_standard_visualization_acceptance.py",
                "--ros2-root ros2-windows\\ros2_jazzy",
                "--no-launch-rviz",
                "timestamped RViz2 startup diagnostics",
                "ros2-script.py",
                "rviz2.exe",
                "single owner",
                "map -> base_link",
                "Publish Shared Base Tf",
                "This kit does not bump the package version",
                "release tag",
            })
            {
                B2R2AssertContainsLine(p131ReadmeLines, token, StringComparison.Ordinal);
            }
            B2R2AssertContainsLine(p131ReadmeLines, "external ROS2 For Unity", StringComparison.OrdinalIgnoreCase);

            var pc2Readme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 PointCloud2 Acceptance/README.md");
            Assert.True(pc2Readme.HasInlineCodeToken("Publish Shared Base Tf"));

            var p131Evidence = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 Standard Visualization v1/phase131_standard_visualization_evidence_template.md");
            var p131EvidenceLines = B2R2AllDocLines(p131Evidence);
            Assert.DoesNotContain(p131EvidenceLines, l =>
                l.IndexOf("SKIPPED LIVE", StringComparison.Ordinal) >= 0);
        }

        /// <summary>
        /// Verifies PhaseValidationRegistry wiring for Phase107, Phase108, Phase109, and Phase128.
        /// </summary>
        [Fact]
        public void Phase107To128R2fuRegistryWiringContractsHold()
        {
            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();

            var p107 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase107");
            Assert.Equal("Ci", p107.Kind);
            Assert.Equal("Phase107Validation.Validate", p107.TargetMethodExpression);

            var p108 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase108");
            Assert.Equal("Ci", p108.Kind);
            Assert.Equal("Phase108Validation.Validate", p108.TargetMethodExpression);

            var p109 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase109");
            Assert.Equal("Ci", p109.Kind);
            Assert.Equal("Phase109Validation.Validate", p109.TargetMethodExpression);

            var p128 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase128");
            Assert.Equal("Ci", p128.Kind);
            Assert.Equal("Phase128Validation.Validate", p128.TargetMethodExpression);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B2R2ParseAcrossProfiles(string relativePath)
        {
            return RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(relativePath);
        }

        private static void B2R2AssertNoIdentifierNamed(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string exactIdentifier)
        {
            foreach (var root in roots)
            {
                var hit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && string.Equals(t.ValueText, exactIdentifier, StringComparison.Ordinal));
                Assert.True(hit == default, "Forbidden identifier '" + exactIdentifier + "' found in AST.");
            }
        }

        private static void B2R2AssertNoExactStringLiteral(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string exactValue)
        {
            foreach (var root in roots)
            {
                var hit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && string.Equals(l.Token.ValueText, exactValue, StringComparison.Ordinal));
                Assert.Null(hit);
            }
        }

        private static IReadOnlyList<string> B2R2AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void B2R2AssertContainsLine(
            IReadOnlyList<string> lines,
            string expectedFragment,
            StringComparison comparison)
        {
            Assert.Contains(lines, l => l.IndexOf(expectedFragment, comparison) >= 0);
        }

        private static string B2R2RunPythonReport(string script, int timeoutMs = 30000)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var pythonExe = B2R2LocatePythonExecutable();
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

        private static string B2R2LocatePythonExecutable()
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

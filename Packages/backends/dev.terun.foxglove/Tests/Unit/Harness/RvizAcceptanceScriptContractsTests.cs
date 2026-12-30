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
        public sealed class RvizAcceptanceScriptContractsTests
    {
        /// <summary>
        /// Verifies Phase128 and Phase131 Python RViz2 acceptance helper AST boundaries,
        /// sample documentation, and evidence template contracts.
        /// </summary>
        [Fact]
        public void RvizAcceptanceScriptsDocsAndEvidenceContractsHold()
        {
            var pyReport = B2R2RunPythonReport(B2R2BuildRvizPythonProbeScript(useStdin: false));
            Assert.Contains("\"p128_no_run_rviz2\": true", pyReport, StringComparison.Ordinal);
            Assert.Contains("\"p128_no_forced_subnet\": true", pyReport, StringComparison.Ordinal);
            Assert.Contains("\"p131_no_run_rviz2\": true", pyReport, StringComparison.Ordinal);

            var optionalReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/ros2/dev.terun.ros2.native/README.md");
            var optionalLines = B2R2AllDocLines(optionalReadme);
            Assert.True(optionalReadme.HasHeading("RViz2 Standard Visualization Acceptance", level: 2));
            B2R2AssertContainsLine(optionalLines, "/tf", StringComparison.Ordinal);
            B2R2AssertContainsLine(optionalLines, "/scan", StringComparison.Ordinal);

            var p128Readme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/ros2/dev.terun.ros2.native/Samples~/RViz2 Standard Visualization Acceptance/README.md");
            var p128ReadmeLines = B2R2AllDocLines(p128Readme);
            Assert.True(p128Readme.HasInlineCodeToken("UNITY2FOXGLOVE_ROS2_FOR_UNITY"));
            B2R2AssertContainsLine(p128ReadmeLines, "external ROS2 For Unity", StringComparison.OrdinalIgnoreCase);
            Assert.True(p128Readme.HasInlineCodeToken("ROS_AUTOMATIC_DISCOVERY_RANGE"));
            B2R2AssertContainsLine(p128ReadmeLines, "ros2-script.py", StringComparison.Ordinal);
            Assert.DoesNotContain(p128ReadmeLines, l =>
                l.StartsWith("ros2 topic", StringComparison.Ordinal));

            var scriptsReadme = MarkdownContractDocument.LoadRepositoryFile("Scripts/README.md");
            var scriptsReadmeLines = B2R2AllDocLines(scriptsReadme);
            Assert.True(scriptsReadme.HasCodeBlockLine(null, l =>
                l.IndexOf("python Scripts\\smoke\\ros2\\phase128_rviz2_acceptance.py", StringComparison.Ordinal) >= 0));
            Assert.True(scriptsReadme.HasCodeBlockLine(null, l =>
                l.IndexOf("--ros2-root ros2-windows\\ros2_jazzy", StringComparison.Ordinal) >= 0));
            Assert.True(scriptsReadme.HasCodeBlockLine(null, l =>
                l.IndexOf("--rviz-config", StringComparison.Ordinal) >= 0));
            Assert.True(scriptsReadme.HasCodeBlockLine(null, l =>
                l.IndexOf("launch_phase128_rviz2.py", StringComparison.Ordinal) >= 0));
            B2R2AssertContainsLine(scriptsReadmeLines, "ros2-script.py", StringComparison.Ordinal);

            var p128Evidence = MarkdownContractDocument.LoadRepositoryFile(
                "Scripts/smoke/ros2/evidence_templates/rviz2_tf_laserscan_evidence_template.md");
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
                "Packages/ros2/dev.terun.ros2.native/Samples~/RViz2 Standard Visualization v1/README.md");
            var p131ReadmeLines = B2R2AllDocLines(p131Readme);
            foreach (var token in new[]
            {
                "not a publisher sample by itself",
                "Import the three publisher samples",
                "RViz2 Standard Visualization Acceptance",
                "RViz2 PointCloud2 Acceptance",
                "RViz2 MarkerArray Acceptance",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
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
            foreach (var token in new[]
            {
                "python Scripts\\smoke\\ros2\\phase131_standard_visualization_acceptance.py",
                "--ros2-root ros2-windows\\ros2_jazzy",
                "--no-launch-rviz",
                "timestamped RViz2 startup diagnostics",
            })
            {
                B2R2AssertContainsLine(scriptsReadmeLines, token, StringComparison.Ordinal);
            }

            var pc2Readme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/ros2/dev.terun.ros2.native/Samples~/RViz2 PointCloud2 Acceptance/README.md");
            Assert.True(pc2Readme.HasInlineCodeToken("Publish Shared Base Tf"));

            var p131Evidence = MarkdownContractDocument.LoadRepositoryFile(
                "Scripts/smoke/ros2/evidence_templates/rviz2_standard_visualization_evidence_template.md");
            var p131EvidenceLines = B2R2AllDocLines(p131Evidence);
            Assert.DoesNotContain(p131EvidenceLines, l =>
                l.IndexOf("SKIPPED LIVE", StringComparison.Ordinal) >= 0);
        }

        /// <summary>
        /// Verifies the RViz Python AST probe catches call-argument and non-'env' env-assignment mutations,
        /// and that Phase107 multi-profile Roslyn analysis catches conditional-compilation regressions.
        /// </summary>
        [Fact]
        public void RvizPythonAstAndMultiProfileContractsCatchMutations()
        {
            var cleanPy = "def run_ok(env):\n    launch_via_ros2(pixi, script, '--version', env=env)\n    env['ROS_DOMAIN_ID'] = '0'\n";
            var cleanPyReport = B2R2RunPythonReport(B2R2BuildRvizPythonProbeScript(useStdin: true), stdinText: cleanPy);
            Assert.Contains("\"no_run_rviz2\": true", cleanPyReport, StringComparison.Ordinal);
            Assert.Contains("\"no_forced_subnet\": true", cleanPyReport, StringComparison.Ordinal);

            var callArgsRunRviz = "launch_via_ros2(pixi_python, ros2_script, 'run', 'rviz2', env=env)\n";
            var callArgsReport = B2R2RunPythonReport(B2R2BuildRvizPythonProbeScript(useStdin: true), stdinText: callArgsRunRviz);
            Assert.Contains("\"no_run_rviz2\": false", callArgsReport, StringComparison.Ordinal);

            var launchEnvSubnet = "launch_env['ROS_AUTOMATIC_DISCOVERY_RANGE'] = 'SUBNET'\n";
            var launchEnvReport = B2R2RunPythonReport(B2R2BuildRvizPythonProbeScript(useStdin: true), stdinText: launchEnvSubnet);
            Assert.Contains("\"no_forced_subnet\": false", launchEnvReport, StringComparison.Ordinal);

            var dictUpdateSubnet = "launch_env.update({'ROS_AUTOMATIC_DISCOVERY_RANGE': 'SUBNET'})\n";
            var dictUpdateReport = B2R2RunPythonReport(B2R2BuildRvizPythonProbeScript(useStdin: true), stdinText: dictUpdateSubnet);
            Assert.Contains("\"no_forced_subnet\": false", dictUpdateReport, StringComparison.Ordinal);

            var setdefaultSubnet = "launch_env.setdefault('ROS_AUTOMATIC_DISCOVERY_RANGE', 'SUBNET')\n";
            var setdefaultReport = B2R2RunPythonReport(B2R2BuildRvizPythonProbeScript(useStdin: true), stdinText: setdefaultSubnet);
            Assert.Contains("\"no_forced_subnet\": false", setdefaultReport, StringComparison.Ordinal);

            var kwUpdateSubnet = "launch_env.update(ROS_AUTOMATIC_DISCOVERY_RANGE='SUBNET')\n";
            var kwUpdateReport = B2R2RunPythonReport(B2R2BuildRvizPythonProbeScript(useStdin: true), stdinText: kwUpdateSubnet);
            Assert.Contains("\"no_forced_subnet\": false", kwUpdateReport, StringComparison.Ordinal);

            var cleanPhase107 = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class V { void Check(string root) { if (RepoDirectoryExists(root + \"/Runtime\")) { } } bool RepoDirectoryExists(string p) => true; }",
                "SyntheticCleanPhase107.cs");
            B2R2AssertNoNegatedRuntimeDirCheck(cleanPhase107);

            var conditionalRegression = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class V { void Check(string root) {\n#if UNITY2FOXGLOVE_R2FU_VALIDATION\n if (!RepoDirectoryExists(root + \"/Runtime\")) { }\n#endif\n } bool RepoDirectoryExists(string p) => true; }",
                "SyntheticConditionalPhase107.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                B2R2AssertNoNegatedRuntimeDirCheck(conditionalRegression));

            var interpolatedConditionalRegression = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class V { void Check(string root) {\n#if UNITY2FOXGLOVE_R2FU_VALIDATION\n if (!RepoDirectoryExists($\"{root}/Runtime\")) { }\n#endif\n } bool RepoDirectoryExists(string p) => true; }",
                "SyntheticInterpolatedPhase107.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                B2R2AssertNoNegatedRuntimeDirCheck(interpolatedConditionalRegression));
        }

        private static void B2R2AssertNoStaticRos2UnityComponentOk(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            foreach (var root in roots)
            {
                var staticUsingHit = root.DescendantNodes()
                    .OfType<UsingDirectiveSyntax>()
                    .FirstOrDefault(u => u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword)
                                         && string.Equals(B2R2ExtractTerminalIdentifier(u.Name), "ROS2UnityComponent", StringComparison.Ordinal));
                Assert.True(staticUsingHit == null,
                    "Forbidden 'using static ...ROS2UnityComponent' found at "
                    + (staticUsingHit == null ? string.Empty : B2R2FormatSpan(staticUsingHit.GetLocation().GetLineSpan())));
            }

            RoslynNegativeContractAssert.AssertNoInvocation(roots, "Ok",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(B2R2ExtractTerminalIdentifier(ma.Expression), "ROS2UnityComponent", StringComparison.Ordinal));
        }

        private static string B2R2ExtractTerminalIdentifier(ExpressionSyntax expr)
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

        private static void B2R2AssertNoIdentifierOrStringReference(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string target)
        {
            B2R2AssertNoIdentifierNamed(roots, target);
            foreach (var root in roots)
            {
                var litHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(target, StringComparison.Ordinal) >= 0);
                Assert.True(litHit == null,
                    "Forbidden string literal referencing '" + target + "' found at "
                    + (litHit == null ? string.Empty : B2R2FormatSpan(litHit.GetLocation().GetLineSpan()) + ": " + litHit));

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(target, StringComparison.Ordinal) >= 0);
                Assert.True(interpHit == null,
                    "Forbidden interpolated string referencing '" + target + "' found at "
                    + (interpHit == null ? string.Empty : B2R2FormatSpan(interpHit.GetLocation().GetLineSpan()) + ": " + interpHit.TextToken.ValueText));

                var concatHit = root.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .FirstOrDefault(b => b.IsKind(SyntaxKind.AddExpression)
                                         && B2R2TryEvalConstantString(b, out var combined)
                                         && combined.IndexOf(target, StringComparison.Ordinal) >= 0);
                Assert.True(concatHit == null,
                    "Forbidden constant-concatenated string referencing '" + target + "' found at "
                    + (concatHit == null ? string.Empty : B2R2FormatSpan(concatHit.GetLocation().GetLineSpan()) + ": " + concatHit));
            }
        }

        private static bool B2R2TryEvalConstantString(ExpressionSyntax expr, out string value)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;

            if (expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
            {
                value = lit.Token.ValueText;
                return true;
            }

            if (expr is BinaryExpressionSyntax bin && bin.IsKind(SyntaxKind.AddExpression)
                && B2R2TryEvalConstantString(bin.Left, out var left)
                && B2R2TryEvalConstantString(bin.Right, out var right))
            {
                value = left + right;
                return true;
            }

            value = null;
            return false;
        }

        private static void B2R2AssertNoNegatedRuntimeDirCheck(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            foreach (var root in roots)
            {
                var hit = root.DescendantNodes()
                    .OfType<PrefixUnaryExpressionSyntax>()
                    .FirstOrDefault(u => u.IsKind(SyntaxKind.LogicalNotExpression)
                                         && u.Operand is InvocationExpressionSyntax inv
                                         && inv.Expression.ToString().IndexOf("RepoDirectoryExists", StringComparison.Ordinal) >= 0
                                         && inv.ArgumentList.Arguments.Any(a =>
                                             a.Expression.DescendantNodesAndSelf()
                                                 .OfType<LiteralExpressionSyntax>()
                                                 .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                                           && l.Token.ValueText.IndexOf("/Runtime", StringComparison.Ordinal) >= 0)
                                             || a.Expression.DescendantNodesAndSelf()
                                                 .OfType<InterpolatedStringTextSyntax>()
                                                 .Any(t => t.TextToken.ValueText.IndexOf("/Runtime", StringComparison.Ordinal) >= 0)));
                Assert.True(hit == null,
                    "Forbidden negated RepoDirectoryExists('/Runtime') check found at "
                    + (hit == null ? string.Empty : B2R2FormatSpan(hit.GetLocation().GetLineSpan()) + ": " + hit));
            }
        }

        private static string B2R2BuildRvizPythonProbeScript(bool useStdin)
        {
            var body = "import ast, json, pathlib, sys\n"
                + "def _str_const(node):\n"
                + "    return node.value if isinstance(node, ast.Constant) and isinstance(node.value, str) else None\n"
                + "def _has_adjacent_run_rviz2(nodes):\n"
                + "    vals = [_str_const(e) for e in nodes]\n"
                + "    return any(vals[i] == 'run' and vals[i + 1] == 'rviz2' for i in range(len(vals) - 1))\n"
                + "def has_run_rviz2_seq(tree):\n"
                + "    for node in ast.walk(tree):\n"
                + "        if isinstance(node, (ast.List, ast.Tuple)) and _has_adjacent_run_rviz2(node.elts):\n"
                + "            return True\n"
                + "        if isinstance(node, ast.Call) and _has_adjacent_run_rviz2(node.args):\n"
                + "            return True\n"
                + "    return False\n"
                + "def _is_discovery_range_subscript(tgt):\n"
                + "    return isinstance(tgt, ast.Subscript) and _str_const(tgt.slice) == 'ROS_AUTOMATIC_DISCOVERY_RANGE'\n"
                + "def has_forced_subnet_env(tree):\n"
                + "    for node in ast.walk(tree):\n"
                + "        if isinstance(node, ast.Assign) and _str_const(node.value) == 'SUBNET':\n"
                + "            if any(_is_discovery_range_subscript(tgt) for tgt in node.targets):\n"
                + "                return True\n"
                + "        if isinstance(node, ast.AnnAssign) and _str_const(node.value) == 'SUBNET':\n"
                + "            if _is_discovery_range_subscript(node.target):\n"
                + "                return True\n"
                + "        if isinstance(node, ast.Dict):\n"
                + "            for k, v in zip(node.keys, node.values):\n"
                + "                if _str_const(k) == 'ROS_AUTOMATIC_DISCOVERY_RANGE' and _str_const(v) == 'SUBNET':\n"
                + "                    return True\n"
                + "        if isinstance(node, ast.Call):\n"
                + "            callee = node.func.attr if isinstance(node.func, ast.Attribute) else (node.func.id if isinstance(node.func, ast.Name) else '')\n"
                + "            if callee in ('setdefault', 'putenv') and len(node.args) >= 2 and _str_const(node.args[0]) == 'ROS_AUTOMATIC_DISCOVERY_RANGE' and _str_const(node.args[1]) == 'SUBNET':\n"
                + "                return True\n"
                + "            if callee == 'update' and any(kw.arg == 'ROS_AUTOMATIC_DISCOVERY_RANGE' and _str_const(kw.value) == 'SUBNET' for kw in node.keywords):\n"
                + "                return True\n"
                + "    return False\n";
            if (useStdin)
            {
                return body
                    + "tree = ast.parse(sys.stdin.read(), filename='<stdin>')\n"
                    + "print(json.dumps({'no_run_rviz2': not has_run_rviz2_seq(tree), 'no_forced_subnet': not has_forced_subnet_env(tree)}))\n";
            }

            return body
                + "root = pathlib.Path(sys.argv[1])\n"
                + "p128 = ast.parse((root / 'Scripts/smoke/ros2/phase128_rviz2_acceptance.py').read_text(encoding='utf-8'), filename='phase128_rviz2_acceptance.py')\n"
                + "p131 = ast.parse((root / 'Scripts/smoke/ros2/phase131_standard_visualization_acceptance.py').read_text(encoding='utf-8'), filename='phase131_standard_visualization_acceptance.py')\n"
                + "print(json.dumps({\n"
                + "    'p128_no_run_rviz2': not has_run_rviz2_seq(p128),\n"
                + "    'p128_no_forced_subnet': not has_forced_subnet_env(p128),\n"
                + "    'p131_no_run_rviz2': not has_run_rviz2_seq(p131),\n"
                + "}))\n";
        }

        private static string B2R2FormatSpan(FileLinePositionSpan span)
        {
            var path = string.IsNullOrEmpty(span.Path) ? "<memory>" : span.Path;
            return path + ":" + (span.StartLinePosition.Line + 1);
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
                Assert.True(hit == default,
                    "Forbidden identifier '" + exactIdentifier + "' found at " + B2R2FormatSpan(hit.GetLocation().GetLineSpan()) + ".");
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
                Assert.True(hit == null,
                    "Forbidden string literal '" + exactValue + "' found at "
                    + (hit == null ? string.Empty : B2R2FormatSpan(hit.GetLocation().GetLineSpan()) + ": " + hit));

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => string.Equals(t.TextToken.ValueText, exactValue, StringComparison.Ordinal));
                Assert.True(interpHit == null,
                    "Forbidden interpolated string text '" + exactValue + "' found at "
                    + (interpHit == null ? string.Empty : B2R2FormatSpan(interpHit.GetLocation().GetLineSpan()) + ": " + interpHit.TextToken.ValueText));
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

        private static string B2R2RunPythonReport(string script, int timeoutMs = 30000, string stdinText = null)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var pythonExe = B2R2LocatePythonExecutable();
            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardInput = stdinText != null,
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
                if (stdinText != null)
                {
                    proc.StandardInput.Write(stdinText);
                    proc.StandardInput.Close();
                }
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

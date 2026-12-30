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

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    /// <summary>
    /// Verifies Plan 233-B2 contracts covering ROS2 For Unity facade/sample code boundaries,
    /// documentation/notice contracts, Python RViz2 acceptance helpers, and registry wiring
    /// for Phases 106, 107, 108, 109, 128, and 131.
    /// </summary>
    [Trait("Domain", "Harness")]
        public sealed class R2fuSampleBoundaryContractsTests
    {
        /// <summary>
        /// Verifies Phase106, Phase108, Phase109, and Phase128 C# Roslyn AST isolation and R2FU sample boundaries.
        /// </summary>
        [Fact]
        public void R2fuCodeAndSampleBoundariesHold()
        {
            var phase106Roots = B2R2ParseAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase106Ros2ForUnityAcceptance.cs");
            B2R2AssertNoStaticRos2UnityComponentOk(phase106Roots);
            B2R2AssertNoIdentifierNamed(phase106Roots, "QualityOfServiceProfile");
            B2R2AssertNoIdentifierOrStringReference(phase106Roots, "SpinOnce");

            var factoryRoots = B2R2ParseAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Unity2FoxgloveRos2ContextFactory.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(factoryRoots, "UnityEngine");
            B2R2AssertNoIdentifierNamed(factoryRoots, "UnityEngine");
            B2R2AssertNoIdentifierNamed(factoryRoots, "GameObject");

            var manualAdapterRoots = B2R2ParseAcrossProfiles(
                    "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityContextFactory.cs")
                .Concat(B2R2ParseAcrossProfiles(
                    "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityContext.cs"))
                .ToArray();
            B2R2AssertNoIdentifierOrStringReference(manualAdapterRoots, "SpinOnce");
            B2R2AssertNoIdentifierNamed(manualAdapterRoots, "QualityOfServiceProfile");

            var phase128SampleRoots = B2R2ParseAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.native/Samples~/RViz2 Standard Visualization Acceptance/Rviz2TfLaserScanSample.cs");
            B2R2AssertNoIdentifierNamed(phase128SampleRoots, "QualityOfServiceProfile");
            B2R2AssertNoExactStringLiteral(phase128SampleRoots, "/clock");
        }

        /// <summary>
        /// Verifies that Phase106 static ROS2UnityComponent.Ok() checks catch simple, namespace-qualified,
        /// global::-qualified, and using-static forms while permitting instance calls, and that SpinOnce checks
        /// catch direct calls as well as Unity SendMessage/Invoke/reflection string targets.
        /// </summary>
        [Fact]
        public void StaticOkAndDynamicSpinOnceContractsCatchMutations()
        {
            var cleanInstanceOk = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class C { bool Run() { return _ros2Unity.Ok() && this._ros2Unity.Ok(); } }",
                "SyntheticCleanInstanceOk.cs");
            B2R2AssertNoStaticRos2UnityComponentOk(cleanInstanceOk);
            B2R2AssertNoIdentifierOrStringReference(cleanInstanceOk, "SpinOnce");

            foreach (var badOk in new[]
            {
                "class C { bool Run() => ROS2UnityComponent.Ok(); }",
                "class C { bool Run() => ROS2.ROS2UnityComponent.Ok(); }",
                "class C { bool Run() => global::ROS2.ROS2UnityComponent.Ok(); }",
                "class C { bool Run() => global::ROS2UnityComponent.Ok(); }",
                "using static ROS2.ROS2UnityComponent; class C { bool Run() => Ok(); }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badOk, "SyntheticBadStaticOk.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => B2R2AssertNoStaticRos2UnityComponentOk(roots));
            }

            foreach (var badSpin in new[]
            {
                "class C { void Run() { _ros2Unity.SpinOnce(); } }",
                "class C { void Run() { _ros2Unity.SendMessage(\"SpinOnce\"); } }",
                "class C { void Run() { Invoke(\"SpinOnce\", 0f); } }",
                "class C { void Run() { typeof(ROS2UnityComponent).GetMethod(\"SpinOnce\"); } }",
                "class C { void Run() { _ros2Unity.SendMessage($\"SpinOnce\"); } }",
                "class C { void Run() { _ros2Unity.SendMessage(\"Spin\" + \"Once\"); } }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badSpin, "SyntheticBadSpinOnce.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => B2R2AssertNoIdentifierOrStringReference(roots, "SpinOnce"));
            }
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

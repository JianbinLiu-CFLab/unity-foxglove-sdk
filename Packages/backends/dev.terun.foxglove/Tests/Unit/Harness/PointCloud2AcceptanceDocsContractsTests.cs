// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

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
    [Trait("Domain", "Harness")]
    public sealed class PointCloud2AcceptanceDocsContractsTests
    {
        private const string OptionalPackage = "Packages/ros2/dev.terun.ros2.native";

        /// <summary>
        /// Verifies Phase129 PointCloud2 smoke/builder scripts, Python acceptance helper,
        /// README/evidence docs, and validation registry wiring.
        /// </summary>
        [Fact]
        public void PointCloud2AcceptanceScriptDocsAndRegistryContractsHold()
        {
            const string sampleRoot = OptionalPackage + "/Samples~/RViz2 PointCloud2 Acceptance";
            var smokeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                sampleRoot + "/Rviz2PointCloud2Sample.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(smokeRoots, "QualityOfServiceProfile");
            R2ExtAssertNoTokenOrLiteral(smokeRoots, "QualityOfServiceProfile", StringComparison.Ordinal);
            foreach (var root in smokeRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<CastExpressionSyntax>(),
                    c => string.Equals(c.Type.ToString(), "uint", StringComparison.Ordinal)
                         && string.Equals(c.Expression.ToString(), "sec", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)),
                    l => string.Equals(l.Token.ValueText, "/clock", StringComparison.Ordinal));
            }

            var builderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                sampleRoot + "/Rviz2PointCloud2MessageBuilder.cs");
            foreach (var root in builderRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<CastExpressionSyntax>(),
                    c => (string.Equals(c.Type.ToString(), "byte", StringComparison.Ordinal)
                          || string.Equals(c.Type.ToString(), "int", StringComparison.Ordinal))
                         && string.Equals(c.Expression.ToString(), "field.Type", StringComparison.Ordinal));
            }

            R2ExtAssertPhase129PythonHelperAvoidsForcedSubnetAndRos2RunRviz2(
                "Scripts/smoke/ros2/phase129_pointcloud2_acceptance.py");

            var optionalLines = R2ExtAllDocLines(MarkdownContractDocument.LoadRepositoryFile(OptionalPackage + "/README.md"));
            foreach (var token in new[] { "RViz2 PointCloud2 Acceptance", "/points", "sensor_msgs/msg/PointCloud2" })
                Assert.Contains(optionalLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);

            var sampleLines = R2ExtAllDocLines(MarkdownContractDocument.LoadRepositoryFile(sampleRoot + "/README.md"));
            foreach (var token in new[]
            {
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                "ROS_AUTOMATIC_DISCOVERY_RANGE",
                "ros2-script.py",
                "/tf",
                "map -> base_link -> point_cloud_sensor",
                "height = 1",
                "width = 1000",
            })
            {
                Assert.Contains(sampleLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }
            foreach (var tokenIgnoreCase in new[] { "external ROS2 For Unity", "generic", "not vendor-specific", "unorganized" })
                Assert.Contains(sampleLines, l => l.IndexOf(tokenIgnoreCase, StringComparison.OrdinalIgnoreCase) >= 0);

            Assert.DoesNotContain(sampleLines, l => l.StartsWith("ros2 topic", StringComparison.Ordinal));

            var scriptsReadmeLines = R2ExtAllDocLines(MarkdownContractDocument.LoadRepositoryFile("Scripts/README.md"));
            foreach (var token in new[]
            {
                "python Scripts\\smoke\\ros2\\phase129_pointcloud2_acceptance.py",
                "--ros2-root ros2-windows\\ros2_jazzy",
                "--rviz-config",
            })
            {
                Assert.Contains(scriptsReadmeLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }

            var evidenceLines = R2ExtAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                "Scripts/smoke/ros2/evidence_templates/rviz2_pointcloud2_evidence_template.md"));
            foreach (var tokenIgnoreCase in new[]
            {
                "OS", "Unity version", "ROS2 distro", "RMW implementation", "runtime root",
                "topic info -v /tf", "topic info -v /points", "/tf echo", "/points echo",
                "RViz2 TF observation", "RViz2 PointCloud2 observation", "screenshot", "verdict",
            })
            {
                Assert.Contains(evidenceLines, l => l.IndexOf(tokenIgnoreCase, StringComparison.OrdinalIgnoreCase) >= 0);
            }
        }

        private static void R2ExtAssertPhase129PythonHelperAvoidsForcedSubnetAndRos2RunRviz2(string relativeScriptPath)
        {
            const string script =
                "import ast, pathlib, sys\n"
                + "tree = ast.parse(pathlib.Path(sys.argv[1]).read_text(encoding='utf-8'), filename=sys.argv[1])\n"
                + "consts = {}\n"
                + "for n in tree.body:\n"
                + "    if isinstance(n, ast.Assign) and isinstance(n.value, ast.Constant) and isinstance(n.value.value, str):\n"
                + "        for t in n.targets:\n"
                + "            if isinstance(t, ast.Name): consts[t.id] = n.value.value\n"
                + "def rstr(node):\n"
                + "    if isinstance(node, ast.Constant) and isinstance(node.value, str): return node.value\n"
                + "    if isinstance(node, ast.Name): return consts.get(node.id)\n"
                + "    return None\n"
                + "for n in ast.walk(tree):\n"
                + "    if isinstance(n, (ast.List, ast.Tuple)):\n"
                + "        vals = [rstr(e) for e in n.elts]\n"
                + "        for i in range(len(vals) - 1):\n"
                + "            if vals[i] == 'run' and vals[i + 1] == 'rviz2': sys.exit('FORBIDDEN_ROS2_RUN_RVIZ2')\n"
                + "    elif isinstance(n, ast.Call):\n"
                + "        vals = [rstr(a) for a in n.args]\n"
                + "        for i in range(len(vals) - 1):\n"
                + "            if vals[i] == 'run' and vals[i + 1] == 'rviz2': sys.exit('FORBIDDEN_ROS2_RUN_RVIZ2')\n"
                + "        if isinstance(n.func, ast.Attribute) and n.func.attr in ('setdefault', 'update'):\n"
                + "            if len(n.args) >= 2 and rstr(n.args[0]) == 'ROS_AUTOMATIC_DISCOVERY_RANGE' and rstr(n.args[1]) == 'SUBNET':\n"
                + "                sys.exit('FORBIDDEN_FORCED_SUBNET')\n"
                + "            for kw in n.keywords:\n"
                + "                if kw.arg == 'ROS_AUTOMATIC_DISCOVERY_RANGE' and rstr(kw.value) == 'SUBNET':\n"
                + "                    sys.exit('FORBIDDEN_FORCED_SUBNET')\n"
                + "    elif isinstance(n, ast.Assign):\n"
                + "        if rstr(n.value) == 'SUBNET':\n"
                + "            for t in n.targets:\n"
                + "                if isinstance(t, ast.Subscript) and rstr(t.slice) == 'ROS_AUTOMATIC_DISCOVERY_RANGE':\n"
                + "                    sys.exit('FORBIDDEN_FORCED_SUBNET')\n"
                + "    elif isinstance(n, ast.Dict):\n"
                + "        for k, v in zip(n.keys, n.values):\n"
                + "            if rstr(k) == 'ROS_AUTOMATIC_DISCOVERY_RANGE' and rstr(v) == 'SUBNET':\n"
                + "                sys.exit('FORBIDDEN_FORCED_SUBNET')\n";

            R2ExtRunPythonProbe(script, RoslynNegativeContractAssert.ResolveRepositoryFile(relativeScriptPath));
        }

        private static IReadOnlyList<CompilationUnitSyntax> R2ExtParseWithPartials(string primaryRelativePath)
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

        private static void R2ExtAssertNoTokenOrLiteral(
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

        private static IReadOnlyList<string> R2ExtAllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void R2ExtRunPythonProbe(string script, params string[] args)
        {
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
            foreach (var a in args)
                psi.ArgumentList.Add(a);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdout = proc.StandardOutput.ReadToEnd();
                var stderr = proc.StandardError.ReadToEnd();
                Assert.True(proc.WaitForExit(30000), "Python AST probe timed out.");
                Assert.True(proc.ExitCode == 0, "Python AST probe failed: " + stderr + stdout);
            }
        }
    }
}

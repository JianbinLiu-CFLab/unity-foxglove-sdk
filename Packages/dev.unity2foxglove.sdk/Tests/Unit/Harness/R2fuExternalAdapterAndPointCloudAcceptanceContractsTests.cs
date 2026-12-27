// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row structured contracts for Plan 233-R2 (Phase 110 external adapter and Phase 129 PointCloud2 acceptance kits).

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
    /// Enforces Roslyn AST, Python AST, Markdown, and Phase Registry contracts replacing
    /// source-text assertions in Phase110Validation and Phase129Validation (Wave 233-R2).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class R2fuExternalAdapterAndPointCloudAcceptanceContractsTests
    {
        private const string OptionalPackage = "Packages/dev.unity2foxglove.ros2forunity";
        private const string RuntimePackageName = "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64";
        private const string Phase110OutTopic = "/unity2foxglove/ros2forunity/string/out";
        private const string Phase110InTopic = "/unity2foxglove/ros2forunity/string/in";

        /// <summary>
        /// Verifies Phase110 external adapter sample isolation, runtime define installer neutrality,
        /// host-agnostic runtime factory, Python helper CLI args, README docs, and registry wiring.
        /// </summary>
        [Fact]
        public void ExternalAdapterStringSmokeDocsAndRegistryContractsHold()
        {
            const string sampleRoot = OptionalPackage + "/Samples~/ROS2 For Unity External Adapter";
            var sampleRoots = new[]
                {
                    sampleRoot + "/Phase110Ros2ForUnityContextFactory.cs",
                    sampleRoot + "/Phase110Ros2ForUnityContext.cs",
                    sampleRoot + "/Phase110Ros2ForUnityStringSmoke.cs",
                }
                .SelectMany(p => RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(p))
                .ToArray();
            Assert.NotEmpty(sampleRoots);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(sampleRoots, "SpinOnce");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(sampleRoots, "QualityOfServiceProfile");
            R2ExtAssertNoTokenOrLiteral(sampleRoots, "SpinOnce", StringComparison.Ordinal);
            R2ExtAssertNoTokenOrLiteral(sampleRoots, "QualityOfServiceProfile", StringComparison.Ordinal);

            var runtimeSelectionRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                OptionalPackage + "/Editor/Ros2ForUnityRuntimeSelection.cs");
            R2ExtAssertNoTokenOrLiteral(runtimeSelectionRoots, RuntimePackageName, StringComparison.Ordinal);

            var defineInstallerRoots = R2ExtParseWithPartials(
                OptionalPackage + "/Editor/Ros2ForUnityRuntimeDefineInstaller.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(defineInstallerRoots, "RuntimeCompileSymbols");
            RoslynNegativeContractAssert.AssertNoUsingDirective(defineInstallerRoots, "ROS2");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(defineInstallerRoots, "ROS2UnityComponent");
            R2ExtAssertNoTokenOrLiteral(defineInstallerRoots, "RuntimeCompileSymbols", StringComparison.Ordinal);
            R2ExtAssertNoTokenOrLiteral(defineInstallerRoots, "ROS2UnityComponent", StringComparison.Ordinal);

            var factoryRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                OptionalPackage + "/Runtime/Unity2FoxgloveRos2ContextFactory.cs");
            RoslynNegativeContractAssert.AssertNoUsingDirective(factoryRoots, "UnityEngine");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(factoryRoots, "GameObject");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(factoryRoots, "UnityEngine");
            R2ExtAssertNoTokenOrLiteral(factoryRoots, "GameObject", StringComparison.Ordinal);
            R2ExtAssertNoTokenOrLiteral(factoryRoots, "UnityEngine", StringComparison.Ordinal);

            R2ExtAssertPythonNoAdjacentArgs(
                "Scripts/smoke/ros2/phase110_string_smoke_acceptance.py",
                "--no-daemon",
                "--times");

            var optionalReadmeLines = R2ExtAllDocLines(MarkdownContractDocument.LoadRepositoryFile(OptionalPackage + "/README.md"));
            Assert.Contains(optionalReadmeLines, l => l.IndexOf("external ROS2 For Unity", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.Contains(optionalReadmeLines, l => l.IndexOf("ROS2 For Unity External Adapter", StringComparison.Ordinal) >= 0);
            Assert.Contains(optionalReadmeLines, l => l.IndexOf("not_bundled", StringComparison.Ordinal) >= 0);

            var sampleReadmeLines = R2ExtAllDocLines(MarkdownContractDocument.LoadRepositoryFile(sampleRoot + "/README.md"));
            foreach (var token in new[]
            {
                RuntimePackageName,
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                "Windows ROS2 Jazzy",
                "topic echo --once " + Phase110OutTopic,
                "topic pub --once " + Phase110InTopic,
            })
            {
                Assert.Contains(sampleReadmeLines, l => l.IndexOf(token, StringComparison.Ordinal) >= 0);
            }

            var combinedLines = optionalReadmeLines.Concat(sampleReadmeLines).ToArray();
            Assert.Contains(combinedLines, l => l.IndexOf("Windows Firewall", StringComparison.Ordinal) >= 0);
            Assert.Contains(combinedLines, l => l.IndexOf("WSL2", StringComparison.Ordinal) >= 0);
            Assert.Contains(combinedLines, l => l.IndexOf("standard ROS2 visualization", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.Contains(combinedLines, l => l.IndexOf("external R2FU path is stable", StringComparison.Ordinal) >= 0);

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            var p110 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase110");
            Assert.Equal("Phase110Validation.Validate", p110.TargetMethodExpression);
        }

        /// <summary>
        /// Verifies Phase129 PointCloud2 smoke/builder scripts, Python acceptance helper,
        /// README/evidence docs, and validation registry wiring.
        /// </summary>
        [Fact]
        public void PointCloud2AcceptanceScriptDocsAndRegistryContractsHold()
        {
            const string sampleRoot = OptionalPackage + "/Samples~/RViz2 PointCloud2 Acceptance";
            var smokeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                sampleRoot + "/Phase129Rviz2PointCloud2Smoke.cs");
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
                sampleRoot + "/Phase129PointCloud2MessageBuilder.cs");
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
                "python Scripts\\smoke\\ros2\\phase129_pointcloud2_acceptance.py",
                "--ros2-root ros2-windows\\ros2_jazzy",
                "--rviz-config",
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

            var evidenceLines = R2ExtAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                sampleRoot + "/phase129_pointcloud2_evidence_template.md"));
            foreach (var tokenIgnoreCase in new[]
            {
                "OS", "Unity version", "ROS2 distro", "RMW implementation", "runtime root",
                "topic info -v /tf", "topic info -v /points", "/tf echo", "/points echo",
                "RViz2 TF observation", "RViz2 PointCloud2 observation", "screenshot", "verdict",
            })
            {
                Assert.Contains(evidenceLines, l => l.IndexOf(tokenIgnoreCase, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            var p129 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase129");
            Assert.Equal("Ci", p129.Kind);
            Assert.Equal("Phase129Validation.Validate", p129.TargetMethodExpression);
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

        private static void R2ExtAssertPythonNoAdjacentArgs(string relativeScriptPath, string firstArg, string secondArg)
        {
            const string script =
                "import ast, pathlib, sys\n"
                + "fp, first_a, second_a = sys.argv[1], sys.argv[2], sys.argv[3]\n"
                + "tree = ast.parse(pathlib.Path(fp).read_text(encoding='utf-8'), filename=fp)\n"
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
                + "    seq = None\n"
                + "    if isinstance(n, (ast.List, ast.Tuple)): seq = [rstr(e) for e in n.elts]\n"
                + "    elif isinstance(n, ast.Call): seq = [rstr(a) for a in n.args]\n"
                + "    if seq:\n"
                + "        for i in range(len(seq) - 1):\n"
                + "            if seq[i] == first_a and seq[i + 1] == second_a:\n"
                + "                sys.exit('FORBIDDEN_ADJACENT_ARGS')\n";

            R2ExtRunPythonProbe(script, RoslynNegativeContractAssert.ResolveRepositoryFile(relativeScriptPath), firstArg, secondArg);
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

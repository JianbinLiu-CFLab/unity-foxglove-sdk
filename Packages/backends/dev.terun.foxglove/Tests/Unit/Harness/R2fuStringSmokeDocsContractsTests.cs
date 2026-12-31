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
    public sealed class R2fuStringSmokeDocsContractsTests
    {
        private const string OptionalPackage = "Packages/ros2/dev.terun.ros2.native";
        private const string RuntimePackageName = "dev.terun.ros2.runtime.jazzy.win64";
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
                    sampleRoot + "/Ros2ForUnityExternalContextFactory.cs",
                    sampleRoot + "/Ros2ForUnityExternalContext.cs",
                    sampleRoot + "/Ros2ForUnityStringPublishSample.cs",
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

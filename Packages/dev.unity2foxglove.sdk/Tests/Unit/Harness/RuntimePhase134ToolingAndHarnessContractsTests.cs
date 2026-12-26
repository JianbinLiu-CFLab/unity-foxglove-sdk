// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-B1a structured Python AST, YAML, C++ lexical, registry, and Roslyn contracts for Phase 134-28/31/32/33.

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
    /// Structured Python AST, GitHub workflow YAML, C++ lexical, PhaseValidationRegistry, and
    /// Roslyn AST contracts replacing raw source-text assertions in <c>Phase134_28Validation</c>,
    /// <c>Phase134_31Validation</c>, <c>Phase134_32Validation</c>, and <c>Phase134_33Validation</c>.
    /// </summary>
    [Trait("Phase", "233-B1a")]
    [Trait("Domain", "Harness")]
    public sealed class RuntimePhase134ToolingAndHarnessContractsTests
    {
        private const string Phase134PythonAstScript =
            "import ast, json, pathlib, sys\n"
            + "root = pathlib.Path(sys.argv[1])\n"
            + "def qname(node):\n"
            + "    if isinstance(node, ast.Name): return node.id\n"
            + "    if isinstance(node, ast.Attribute):\n"
            + "        p = qname(node.value)\n"
            + "        return (p + '.' + node.attr) if p else node.attr\n"
            + "    return ''\n"
            + "def parse_group(rel):\n"
            + "    p = root / rel\n"
            + "    files = [p]\n"
            + "    pkg = p.parent / p.stem\n"
            + "    if pkg.is_dir(): files.extend(sorted(pkg.rglob('*.py')))\n"
            + "    dec = p.parent / 'Decomposed' / p.stem\n"
            + "    if dec.is_dir(): files.extend(sorted(dec.rglob('*.py')))\n"
            + "    return [ast.parse(f.read_text(encoding='utf-8'), filename=str(f)) for f in files]\n"
            + "res = {}\n"
            + "val_trees = parse_group('Scripts/ros2forunity/windows/jazzy/validate_ros2forunity_package.py')\n"
            + "has_unguarded_manifest_read = False\n"
            + "for t in val_trees:\n"
            + "    for n in ast.walk(t):\n"
            + "        if isinstance(n, ast.Call) and isinstance(n.func, ast.Attribute) and n.func.attr == 'read_text':\n"
            + "            if any(isinstance(c, ast.Constant) and c.value == 'ros2-for-unity-adoption-manifest.json' for c in ast.walk(n.func.value)):\n"
            + "                has_unguarded_manifest_read = True\n"
            + "res['has_unguarded_manifest_read'] = has_unguarded_manifest_read\n"
            + "bld_trees = parse_group('Scripts/ros2forunity/windows/jazzy/build_r2fu_runtime_package.py')\n"
            + "has_direct_write_text_replace = False\n"
            + "for t in bld_trees:\n"
            + "    for n in ast.walk(t):\n"
            + "        if isinstance(n, ast.Call) and qname(n.func) == 'source.write_text' and n.args:\n"
            + "            arg0 = n.args[0]\n"
            + "            if isinstance(arg0, ast.Call) and qname(arg0.func) == 'text.replace' and len(arg0.args) >= 2 and qname(arg0.args[0]) == 'UPSTREAM_PATH_BLOCK' and qname(arg0.args[1]) == 'PACKAGE_PATH_BLOCK':\n"
            + "                has_direct_write_text_replace = True\n"
            + "res['has_direct_write_text_replace'] = has_direct_write_text_replace\n"
            + "conf_trees = parse_group('Scripts/mcap/conformance/run_phase121_conformance.py')\n"
            + "res['has_hardcoded_net10_path'] = any(isinstance(n, ast.Constant) and isinstance(n.value, str) and 'build/McapConformance/Release/net10.0' in n.value for t in conf_trees for n in ast.walk(t))\n"
            + "coup_trees = parse_group('Scripts/architecture/analyze_coupling.py')\n"
            + "res['has_phase126_report_title'] = any(isinstance(n, ast.Constant) and isinstance(n.value, str) and 'Unity2Foxglove Phase126 Architecture Coupling Report' in n.value for t in coup_trees for n in ast.walk(t))\n"
            + "sync_trees = parse_group('Scripts/samples/sync_full_demo.py')\n"
            + "has_chained_rstrip = False\n"
            + "for t in sync_trees:\n"
            + "    for n in ast.walk(t):\n"
            + "        if isinstance(n, ast.Call) and isinstance(n.func, ast.Attribute) and n.func.attr == 'rstrip' and not n.args:\n"
            + "            inner = n.func.value\n"
            + "            if isinstance(inner, ast.Call) and isinstance(inner.func, ast.Attribute) and inner.func.attr == 'rstrip' and len(inner.args) == 1 and isinstance(inner.args[0], ast.Constant) and inner.args[0].value == '\\r\\n':\n"
            + "                has_chained_rstrip = True\n"
            + "res['has_chained_rstrip'] = has_chained_rstrip\n"
            + "ci_trees = parse_group('Scripts/release/run_ci.py')\n"
            + "has_sync_cmd = False\n"
            + "has_sync_result = False\n"
            + "for t in ci_trees:\n"
            + "    for n in ast.walk(t):\n"
            + "        if isinstance(n, ast.List):\n"
            + "            strs = [e.value for e in n.elts if isinstance(e, ast.Constant) and isinstance(e.value, str)]\n"
            + "            if 'Scripts/samples/sync_full_demo.py' in strs and '--mode' in strs and 'validate' in strs:\n"
            + "                has_sync_cmd = True\n"
            + "        if isinstance(n, ast.Constant) and n.value == 'validate-full-demo-sync':\n"
            + "            has_sync_result = True\n"
            + "res['has_sync_cmd'] = has_sync_cmd\n"
            + "res['has_sync_result'] = has_sync_result\n"
            + "print(json.dumps(res))\n";

        /// <summary>
        /// Verifies Phase 134-28 and Phase 134-31 Python release scripts, GitHub workflow package checks,
        /// and C++ native helper probe contracts.
        /// </summary>
        [Fact]
        public void Phase13428And31ReleaseToolingContractsHold()
        {
            using (var doc = RuntimeCiWorkflowAndPhase100To118ContractsTests.B1aCiRunPythonReport(Phase134PythonAstScript))
            {
                var root = doc.RootElement;
                Assert.False(root.GetProperty("has_unguarded_manifest_read").GetBoolean(),
                    "validate_ros2forunity_package must guard missing adoption manifest reads.");
                Assert.False(root.GetProperty("has_direct_write_text_replace").GetBoolean(),
                    "build_r2fu_runtime_package must write patched ROS2ForUnity sources through the stable LF helper.");
                Assert.False(root.GetProperty("has_hardcoded_net10_path").GetBoolean(),
                    "run_phase121_conformance must resolve its DLL path from the C# target framework.");
                Assert.False(root.GetProperty("has_phase126_report_title").GetBoolean(),
                    "analyze_coupling must use a phase-neutral report title.");
                Assert.False(root.GetProperty("has_chained_rstrip").GetBoolean(),
                    "sync_full_demo must preserve trailing spaces on untouched lines.");
                Assert.True(root.GetProperty("has_sync_cmd").GetBoolean(),
                    "run_ci must invoke Scripts/samples/sync_full_demo.py --mode validate.");
                Assert.True(root.GetProperty("has_sync_result").GetBoolean(),
                    "run_ci must record validate-full-demo-sync results.");
            }

            var pkgWorkflow = StructuredYamlContract.LoadGitHubWorkflow(".github/workflows/package-check.yml");
            var runLines = pkgWorkflow.Jobs.Values
                .SelectMany(job => job.Steps)
                .SelectMany(step => (step.Run ?? string.Empty).Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
                .Select(line => line.Trim())
                .ToArray();
            Assert.Contains("python3 Scripts/ros2forunity/windows/jazzy/validate_r2fu_runtime_package.py", runLines);
            Assert.Contains("python3 Scripts/ros2forunity/windows/jazzy/validate_ros2forunity_package.py", runLines);

            var dracoLex = B1aP134LexCppAll("Scripts/native/draco_probe/draco_probe_encoder.cpp");
            Assert.False(
                dracoLex.CommentsAndStrings.Any(s => s.IndexOf("Spike-only", StringComparison.Ordinal) >= 0),
                "draco_probe_encoder.cpp must not retain 'Spike-only' wording in comments or literals.");

            var openH264Lex = B1aP134LexCppAll("Scripts/native/openh264_probe/openh264_probe_encoder.cpp");
            Assert.False(
                B1aP134ContainsTokenSequence(
                    openH264Lex.CodeTokens, new[] { "std", "::", "exit", "(", "3", ")" }),
                "openh264_probe_encoder.cpp must return through normal cleanup instead of std::exit(3).");
        }

        /// <summary>
        /// Verifies Phase 134-32 and Phase 134-33 runtime test harness isolation, Program dispatch,
        /// descriptor reader enum mapping, registry duplicate guard, and early baseline hardening.
        /// </summary>
        [Fact]
        public void Phase13432And33HarnessIsolationContractsHold()
        {
            foreach (var facadeTestPath in new[]
                     {
                         "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase108Validation.cs",
                         "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase134_21Validation.cs",
                     })
            {
                var roots = RuntimeCiWorkflowAndPhase100To118ContractsTests.B1aCiParseDecomposedAcrossProfiles(facadeTestPath);
                RoslynNegativeContractAssert.AssertNoUsingDirective(roots, "Unity2Foxglove.Ros2ForUnity");
                RoslynNegativeContractAssert.AssertNoInvocation(
                    roots,
                    "Create",
                    inv => inv.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Unity2FoxgloveRos2ContextFactory", StringComparison.Ordinal));
            }

            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            var entry13432 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase134-32");
            Assert.Equal("Phase134_32Validation.Validate", entry13432.TargetMethodExpression);
            Assert.Equal("Phase 134-32: regression coverage for optional R2FU adapter test harness isolation", entry13432.Description);

            var entry13433 = PhaseRegistryReflectionContract.RequireFlagEntry(entries, "--phase134-33");
            Assert.Equal("Phase134_33Validation.Validate", entry13433.TargetMethodExpression);
            Assert.Equal("Phase 134-33: regression coverage for early baseline validation hardening", entry13433.Description);

            var registryRoots = RuntimeCiWorkflowAndPhase100To118ContractsTests.B1aCiParseDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Assert.True(
                registryRoots.SelectMany(r => r.DescendantNodes().OfType<LiteralExpressionSyntax>())
                    .Any(lit => lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && lit.Token.ValueText.IndexOf("Duplicate validation flag registered", StringComparison.Ordinal) >= 0),
                "PhaseValidationRegistry must reject duplicate validation flags.");
            Assert.True(
                registryRoots.SelectMany(r => r.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
                    .Any(ma => SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("StringComparer.Ordinal"))),
                "PhaseValidationRegistry must compare flags using StringComparer.Ordinal.");

            var programRoots = RuntimeCiWorkflowAndPhase100To118ContractsTests.B1aCiParseDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Program.cs");
            foreach (var legacyWrapper in new[] { "RunPhase50Only", "RunPhase136Only", "RunPhase82NativeSmoke" })
            {
                RoslynNegativeContractAssert.AssertNoTypeReference(programRoots, legacyWrapper);
                foreach (var root in programRoots)
                    Assert.Empty(RoslynNegativeContractAssert.FindMethodsByName(root, legacyWrapper));
            }
            var duplicateFlags = new HashSet<string>(StringComparer.Ordinal) { "--phase50", "--phase136", "--phase13" };
            RoslynNegativeContractAssert.AssertNoInvocation(
                programRoots,
                "Contains",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "argList", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(a =>
                        a.Expression is LiteralExpressionSyntax lit
                        && lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && duplicateFlags.Contains(lit.Token.ValueText)));

            var readerRoots = RuntimeCiWorkflowAndPhase100To118ContractsTests.B1aCiParseDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxRunGenerationDescriptorJsonReader.cs");
            foreach (var root in readerRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<SwitchSectionSyntax>().Any(section =>
                        section.Labels.OfType<CaseSwitchLabelSyntax>().Any(label =>
                            label.Value is LiteralExpressionSyntax lit
                            && lit.IsKind(SyntaxKind.StringLiteralExpression)
                            && string.Equals(lit.Token.ValueText, "Change", StringComparison.Ordinal))
                        && section.Statements.OfType<ReturnStatementSyntax>().Any(ret =>
                            ret.Expression is LiteralExpressionSyntax rlit
                            && rlit.IsKind(SyntaxKind.NumericLiteralExpression)
                            && string.Equals(rlit.Token.ValueText, "1", StringComparison.Ordinal))),
                    "FoxRunGenerationDescriptorJsonReader must map publish modes through the runtime enum rather than literal 'case \"Change\": return 1;'.");
            }

            var categoryRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/ValidationCategory.cs");
            RoslynNegativeContractAssert.AssertNoTypeReference(categoryRoots, "OptionalTooling");
            foreach (var root in categoryRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<EnumMemberDeclarationSyntax>()
                        .Any(m => string.Equals(m.Identifier.ValueText, "OptionalTooling", StringComparison.Ordinal)),
                    "ValidationCategory must not declare unused OptionalTooling.");
            }

            var skeletonRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/SkeletonValidation.cs");
            foreach (var root in skeletonRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(field =>
                        field.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                        && field.Declaration.Variables.Any(v =>
                            string.Equals(v.Identifier.ValueText, "_passCount", StringComparison.Ordinal))),
                    "SkeletonValidation must keep pass state local per run instead of static _passCount.");
            }

            var phase13Roots = RuntimeCiWorkflowAndPhase100To118ContractsTests.B1aCiParseDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase13Validation.cs");
            foreach (var root in phase13Roots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<ElementAccessExpressionSyntax>().Any(ea =>
                        SyntaxFactory.AreEquivalent(ea, SyntaxFactory.ParseExpression("SentBinaryFrames(7)[0][14]"))),
                    "Phase13Validation must decode PlaybackState instead of indexing raw SentBinaryFrames(7)[0][14].");
            }
            RoslynNegativeContractAssert.AssertNoInvocation(
                phase13Roots,
                "ReadAllText",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "File", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Any(a =>
                        a.Expression is LiteralExpressionSyntax lit
                        && lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && lit.Token.ValueText.StartsWith("Packages/dev.unity2foxglove.sdk", StringComparison.Ordinal)));

            var phase16Roots = RuntimeCiWorkflowAndPhase100To118ContractsTests.B1aCiParseDecomposedAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase16Validation.cs");
            foreach (var root in phase16Roots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                        lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && lit.Token.ValueText.IndexOf(
                            "git unavailable; skipping tracked private workspace boundary checks",
                            StringComparison.Ordinal) >= 0),
                    "Phase16Validation must fail closed when git is unavailable.");
            }
        }

        private static bool B1aP134ContainsTokenSequence(IReadOnlyList<string> tokens, IReadOnlyList<string> sequence)
        {
            if (sequence.Count == 0 || tokens.Count < sequence.Count)
                return false;
            for (var i = 0; i <= tokens.Count - sequence.Count; i++)
            {
                var matched = true;
                for (var j = 0; j < sequence.Count; j++)
                {
                    if (!string.Equals(tokens[i + j], sequence[j], StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched)
                    return true;
            }
            return false;
        }

        private static (List<string> CodeTokens, List<string> CommentsAndStrings) B1aP134LexCppAll(string relativePath)
        {
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var source = File.ReadAllText(fullPath);
            var code = new List<string>();
            var textItems = new List<string>();
            var i = 0;
            while (i < source.Length)
            {
                var ch = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';
                if (char.IsWhiteSpace(ch)) { i++; continue; }
                if (ch == '/' && next == '/')
                {
                    var start = i;
                    i += 2;
                    while (i < source.Length && source[i] != '\n') i++;
                    textItems.Add(source.Substring(start, i - start));
                    continue;
                }
                if (ch == '/' && next == '*')
                {
                    var start = i;
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                    i = Math.Min(i + 2, source.Length);
                    textItems.Add(source.Substring(start, i - start));
                    continue;
                }
                if (ch == '"' || ch == '\'')
                {
                    var quote = ch;
                    var start = i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '\\') { i += 2; continue; }
                        if (source[i] == quote) { i++; break; }
                        i++;
                    }
                    var lit = source.Substring(start, i - start);
                    code.Add(lit);
                    textItems.Add(lit);
                    continue;
                }
                if (char.IsLetterOrDigit(ch) || ch == '_')
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_')) i++;
                    code.Add(source.Substring(start, i - start));
                    continue;
                }
                if (ch == ':' && next == ':')
                {
                    code.Add("::");
                    i += 2;
                    continue;
                }
                code.Add(ch.ToString());
                i++;
            }
            return (code, textItems);
        }
    }
}

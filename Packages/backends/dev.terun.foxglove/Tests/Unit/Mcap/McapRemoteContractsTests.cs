// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Consolidated Mcap contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapRemoteContractsTests
    {
        /// <summary>
        /// Verifies Phase 139/139B/139C Manager MCAP editor boundaries, Python smoke script AST hygiene,
        /// and legacy runtime validation wiring for Phase 138I/S/T/U and Phase 139/B/C.
        /// </summary>
        [Fact]
        public void RemoteMcapSmokeAndRegistryContractsHold()
        {
            var mcapEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(mcapEditorRoots, "FindFoxgloveCliExecutable");
            var forbiddenMcapUi = new[]
            {
                "Use Foxglove as Replay Timeline", "Open Local MCAP", "Copy Manifest URL",
            };
            B1aS138AssertNoStringOrInterpolatedFragment(
                mcapEditorRoots,
                forbiddenMcapUi,
                "FoxgloveManagerEditor.Mcap must not expose retired local-file, manifest, or timeline button labels.");

            using (var smokeDoc = PythonAstProbeHelpers.B1aCiRunPythonReport(Phase139SmokeAstScript))
            {
                Assert.False(smokeDoc.RootElement.GetProperty("has_legacy_topic").GetBoolean(),
                    "phase139_e2e_integration_smoke must not default to legacy /scan, /points, or /markers topics.");
                Assert.False(smokeDoc.RootElement.GetProperty("has_phase102").GetBoolean(),
                    "phase139_e2e_integration_smoke must not reference obsolete Phase 102 backend.");
            }
        }

        /// <summary>
        /// Verifies identical-write skipping in schema generators, MCAP read options and conformance
        /// runners, CDR deserializer generator and primitive readers, and isolated analyzer output paths.
        /// </summary>
        [Fact]
        public void SchemaGeneratorsMcapConformanceAndFreshnessContractsHold()
        {
            const string pySchemaProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])

cdr_io = ast.parse((repo / 'Scripts/schema/generate_ros2_cdr_serializers/io.py').read_text(encoding='utf-8'))
io_fns = {n.name: n for n in cdr_io.body if isinstance(n, ast.FunctionDef)}
wt_stmts = [ast.unparse(s) for s in ast.walk(io_fns['write_text']) if isinstance(s, ast.stmt)]
assert any(s == ""encoded = text.encode('utf-8')"" for s in wt_stmts)
assert any(isinstance(n, ast.If) and ast.unparse(n.test) == 'path.is_file() and path.read_bytes() == encoded'
           and any(isinstance(b, ast.Return) for b in n.body) for n in ast.walk(io_fns['write_text']))
assert any(s == 'path.write_bytes(encoded)' for s in wt_stmts)

cdr_des = ast.parse((repo / 'Scripts/schema/generate_ros2_cdr_serializers/deserialization.py').read_text(encoding='utf-8'))
assert any(isinstance(n, ast.FunctionDef) and n.name == 'generate_deserializers' for n in cdr_des.body)
cdr_reg = ast.parse((repo / 'Scripts/schema/generate_ros2_cdr_serializers/registry.py').read_text(encoding='utf-8'))
assert any(isinstance(n, ast.FunctionDef) and n.name == 'generate_deserializer_registry' for n in cdr_reg.body)

cat = ast.parse((repo / 'Scripts/schema/generate_ros2_msg_schema_catalog.py').read_text(encoding='utf-8'))
cat_fns = {n.name: n for n in cat.body if isinstance(n, ast.FunctionDef)}
wtic = cat_fns['write_text_if_changed']
assert [a.arg for a in wtic.args.args] == ['path', 'text']
assert ast.unparse(wtic.args.args[0].annotation) == 'Path'
assert ast.unparse(wtic.args.args[1].annotation) == 'str'
assert ast.unparse(wtic.returns) == 'None'
wtic_stmts = [ast.unparse(s) for s in ast.walk(wtic) if isinstance(s, ast.stmt)]
assert any(s == ""encoded = text.encode('utf-8')"" for s in wtic_stmts)
assert any(isinstance(n, ast.If) and ast.unparse(n.test) == 'path.is_file() and path.read_bytes() == encoded'
           for n in ast.walk(wtic))
assert any(isinstance(n, ast.Call) and ast.unparse(n) == 'write_text_if_changed(output, text)'
           for n in ast.walk(cat_fns['generate']))

schema_tests = ast.parse((repo / 'Scripts/schema/regression_checks/test_schema_tooling/schema_tests.py').read_text(encoding='utf-8'))
assert any(isinstance(n, ast.FunctionDef) and n.name == 'test_generators_skip_identical_text_writes'
           for n in ast.walk(schema_tests))

sg_cli = ast.parse((repo / 'Scripts/package/validate_source_generator_dll/cli.py').read_text(encoding='utf-8'))
cli_strs = {n.value for n in ast.walk(sg_cli) if isinstance(n, ast.Constant) and isinstance(n.value, str)}
assert '--build-output-dir' in cli_strs
assert any(isinstance(n, ast.Attribute) and ast.unparse(n) == 'args.build_output_dir' for n in ast.walk(sg_cli))
assert any(isinstance(n, ast.BinOp) and isinstance(n.op, ast.Div) and ast.unparse(n) == 'build_output_dir / name'
           for n in ast.walk(sg_cli))
assert any(isinstance(n, ast.arg) and n.arg == 'build_output_dir' and n.annotation is not None
           and ast.unparse(n.annotation) == 'Path' for n in ast.walk(sg_cli))

conf = ast.parse((repo / 'Scripts/mcap/conformance/run_phase121_conformance/configuration.py').read_text(encoding='utf-8'))
commit_vals = [
    n.value.value for n in conf.body
    if isinstance(n, ast.Assign) and len(n.targets) == 1 and isinstance(n.targets[0], ast.Name)
    and n.targets[0].id == 'EXPECTED_OBSERVED_COMMIT'
    and isinstance(n.value, ast.Constant) and isinstance(n.value.value, str)
]
assert len(commit_vals) == 1 and len(commit_vals[0]) == 40 and all(c in '0123456789abcdef' for c in commit_vals[0])
print('OK')
";
            P47ScAssertPythonProbe(pySchemaProbe, "schema generator, freshness, and conformance AST contracts");

            var readOpts = P47ScParseSingle("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapReadOptions.cs");
            var readOptIds = readOpts.DescendantNodes().OfType<SyntaxNode>()
                .Select(n => n switch
                {
                    EnumDeclarationSyntax e => e.Identifier.ValueText,
                    EnumMemberDeclarationSyntax em => em.Identifier.ValueText,
                    VariableDeclaratorSyntax v => v.Identifier.ValueText,
                    PropertyDeclarationSyntax p => p.Identifier.ValueText,
                    _ => null,
                })
                .Where(n => n != null)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var name in new[] { "McapReadOrder", "FileOrder", "LogTimeDescending", "UseOfficialEndTimeSemantics", "AllowLinearFallback", "ValidateCrcs" })
                Assert.Contains(name, readOptIds);

            var confReader = P47ScParseSingle("Packages/backends/dev.terun.foxglove/Tests/McapConformance/McapConformanceReader.cs");
            Assert.Contains(confReader.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "McapStreamingReader");
            Assert.Contains(confReader.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "NonSeekableReadStream");
            Assert.Contains(confReader.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("AllowLinearFallback = false")));

            var indexedReader = P47ScParseSingle("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapIndexedReader.cs");
            Assert.Contains(indexedReader.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "McapStreamingReader");

            var indexedTsTokens = P47ScLexTs("Scripts/mcap/conformance/csharp-runners/CsharpIndexedReaderTestRunner.ts");
            Assert.True(P47ScHasSeq(indexedTsTokens, "TestFeatures", ".", "UseChunkIndex"));
            Assert.True(P47ScHasSeq(indexedTsTokens, "TestFeatures", ".", "UseMessageIndex"));
            Assert.True(P47ScHasSeq(indexedTsTokens, "TestFeatures", ".", "UseRepeatedChannelInfos"));

            var writerTsTokens = P47ScLexTs("Scripts/mcap/conformance/csharp-runners/CsharpWriterTestRunner.ts");
            var supportsIdx = P47ScSeqIndex(writerTsTokens, "supportsVariant", "(");
            var runWriteIdx = P47ScSeqIndex(writerTsTokens, "async", "runWriteTest", "(");
            Assert.True(supportsIdx >= 0 && runWriteIdx > supportsIdx);
            var supportsSlice = writerTsTokens.Skip(supportsIdx).Take(runWriteIdx - supportsIdx).ToList();
            Assert.False(P47ScHasSeq(supportsSlice, "TestFeatures", ".", "UseChunks"));

            var codecs = P47ScParseSingle("Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeMcapCodecs.cs");

            var cdrReader = P47ScParseSingle("Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Cdr/Ros2CdrReader.cs");
            Assert.Contains(cdrReader.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("BinaryPrimitives.ReadInt64LittleEndian")));
        }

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

        private static bool P47ScHasSeq(IReadOnlyList<string> tokens, params string[] seq)
            => P47ScSeqIndex(tokens, seq) >= 0;

        private static int P47ScSeqIndex(IReadOnlyList<string> tokens, params string[] seq)
        {
            for (var i = 0; i <= tokens.Count - seq.Length; i++)
            {
                var ok = true;
                for (var j = 0; j < seq.Length; j++)
                {
                    if (!string.Equals(tokens[i + j], seq[j], StringComparison.Ordinal))
                    {
                        ok = false;
                        break;
                    }
                }
                if (ok)
                    return i;
            }
            return -1;
        }

        private static List<string> P47ScLexTs(string relativePath)
        {
            var source = File.ReadAllText(P47ScResolveFile(relativePath));
            var tokens = new List<string>();
            var i = 0;
            while (i < source.Length)
            {
                var ch = source[i];
                if (char.IsWhiteSpace(ch)) { i++; continue; }
                if (ch == '/' && i + 1 < source.Length && source[i + 1] == '/')
                {
                    i += 2;
                    while (i < source.Length && source[i] != '\n') i++;
                    continue;
                }
                if (ch == '/' && i + 1 < source.Length && source[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                    i = Math.Min(i + 2, source.Length);
                    continue;
                }
                if (ch == '"' || ch == '\'' || ch == '`')
                {
                    var q = ch;
                    i++;
                    var sb = new StringBuilder();
                    while (i < source.Length && source[i] != q)
                    {
                        if (source[i] == '\\' && i + 1 < source.Length) { sb.Append(source[i + 1]); i += 2; }
                        else { sb.Append(source[i++]); }
                    }
                    if (i < source.Length) i++;
                    tokens.Add("\"" + sb + "\"");
                    continue;
                }
                if (char.IsLetter(ch) || ch == '_' || ch == '$')
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_' || source[i] == '$')) i++;
                    tokens.Add(source.Substring(start, i - start));
                    continue;
                }
                tokens.Add(ch.ToString());
                i++;
            }
            return tokens;
        }

        private static CompilationUnitSyntax P47ScParseSingle(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P47ScResolveFile(relativePath))).GetCompilationUnitRoot();

        private static void P47ScAssertPythonProbe(string script, string label)
        {
            var repoRoot = Path.GetDirectoryName(P47ScResolveFile("README.md"));
            var python = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "python" : "python3";
            var psi = new ProcessStartInfo(python)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(repoRoot);
            using var proc = Process.Start(psi);
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            Assert.True(proc.ExitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"{label} failed (exit={proc.ExitCode}): stdout={stdout} stderr={stderr}");
        }

        private static string P47ScResolveFile(string relativePath)
        {
            var explicitRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
            var dir = !string.IsNullOrWhiteSpace(explicitRoot)
                ? new DirectoryInfo(Path.GetFullPath(explicitRoot))
                : new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                {
                    return Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root for " + relativePath);
        }
    }
}

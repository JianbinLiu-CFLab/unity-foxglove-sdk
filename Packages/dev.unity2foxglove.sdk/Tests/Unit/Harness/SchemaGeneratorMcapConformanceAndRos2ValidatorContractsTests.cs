// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Python AST, TypeScript token, XML, and Roslyn AST contracts for schema generators, MCAP conformance, and R2FU validators.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for ROS2 schema/CDR generators, MCAP conformance runners,
    /// analyzer freshness CLI options, R2FU package validators, and core smoke script helpers.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class SchemaGeneratorMcapConformanceAndRos2ValidatorContractsTests
    {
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

            var readOpts = P47ScParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Reader/McapReadOptions.cs");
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

            var confReader = P47ScParseSingle("Packages/dev.unity2foxglove.sdk/Tests/McapConformance/McapConformanceReader.cs");
            Assert.Contains(confReader.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "McapStreamingReader");
            Assert.Contains(confReader.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "NonSeekableReadStream");
            Assert.Contains(confReader.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("AllowLinearFallback = false")));

            var indexedReader = P47ScParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Reader/McapIndexedReader.cs");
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

            var codecs = P47ScParseSingle("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeMcapCodecs.cs");
            var codecComments = codecs.DescendantTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToFullString())
                .ToArray();
            Assert.Contains(codecComments, c => P47ScHasSub(c, "The SDK never discovers these factories through reflection."));

            var cdrReader = P47ScParseSingle("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Cdr/Ros2CdrReader.cs");
            Assert.Contains(cdrReader.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("BinaryPrimitives.ReadInt64LittleEndian")));

            var registryRoot = P47ScParseSingle("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Assert.Contains(registryRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.ArgumentList.Arguments.Any(a => a.Expression is LiteralExpressionSyntax l
                    && l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "--phase125")
                    && inv.ArgumentList.Arguments.Any(a => a.Expression.ToString() == "Phase125Validation.Validate"));

            P47ScAssertRuntimeCsprojCompiles("Phase164_43Validation.cs", "Phase125Validation.cs", "Phase163_58Validation.cs");
        }

        /// <summary>
        /// Verifies the R2FU package validators, Lyrical Zenoh mirror documentation/builder alignment,
        /// Phase107 optional runtime boundary method, and core smoke script helpers.
        /// </summary>
        [Fact]
        public void R2fuPackageValidatorsAndLyricalMirrorContractsHold()
        {
            const string pyR2fuProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])

core = ast.parse((repo / 'Scripts/ros2forunity/windows/jazzy/validate_ros2forunity_package/core.py').read_text(encoding='utf-8'))
core_names = {
    n.targets[0].id
    for n in core.body
    if isinstance(n, ast.Assign) and len(n.targets) == 1 and isinstance(n.targets[0], ast.Name)
}
for sym in ('RVIZ_POINTCLOUD2_SAMPLE', 'RVIZ_SAMPLE', 'RVIZ_MARKERARRAY_SAMPLE', 'FORBIDDEN_RUNTIME_TOKENS'):
    assert sym in core_names, sym
core_strs = {n.value for n in ast.walk(core) if isinstance(n, ast.Constant) and isinstance(n.value, str)}
assert any('RViz2 PointCloud2 Acceptance' in s for s in core_strs)
assert any('RViz2 MarkerArray Acceptance' in s for s in core_strs)
assert any('External Adapter' in s for s in core_strs)

bc = ast.parse((repo / 'Scripts/ros2forunity/windows/jazzy/validate_ros2forunity_package/boundary_checks.py').read_text(encoding='utf-8'))
bc_fns = {n.name: n for n in bc.body if isinstance(n, ast.FunctionDef)}
assert 'check_runtime_source_boundary' in bc_fns
assert any(isinstance(n, ast.Name) and n.id == 'FORBIDDEN_RUNTIME_TOKENS'
           for n in ast.walk(bc_fns['check_runtime_source_boundary']))

lyrical_pf = ast.parse((repo / 'Scripts/ros2forunity/windows/lyrical/Decomposed/build_r2fu_runtime_package/02_package_files.py').read_text(encoding='utf-8'))
lyrical_strs = [n.value for n in ast.walk(lyrical_pf) if isinstance(n, ast.Constant) and isinstance(n.value, str)]
assert any('byte-identical' in s for s in lyrical_strs)

smoke_f = ast.parse((repo / 'Scripts/smoke/test_core_smoke_scripts/foundation.py').read_text(encoding='utf-8'))
assert any(isinstance(n, ast.FunctionDef) and n.name == 'load_smoke_module' for n in smoke_f.body)
smoke_p110 = ast.parse((repo / 'Scripts/smoke/test_core_smoke_scripts/phase110_fetch_tests.py').read_text(encoding='utf-8'))
assert any(isinstance(n, ast.FunctionDef) and n.name == 'test_phase110_import_does_not_exit_when_ros2_env_helper_is_missing'
           for n in ast.walk(smoke_p110))
print('OK')
";
            P47ScAssertPythonProbe(pyR2fuProbe, "R2FU package validators and core smoke AST contracts");

            var lyricalReadmeLines = File.ReadLines(P47ScResolveFile(
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/README.md")).ToArray();
            Assert.Contains(lyricalReadmeLines, l => P47ScHasSub(l, "StreamingAssets/Ros2ForUnity/share"));
            Assert.Contains(lyricalReadmeLines, l => P47ScHasSub(l, "byte-identical"));

            var p107 = P47ScParseSingle("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase107Validation.cs");
            Assert.Contains(p107.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "VerifyOptionalRuntimeBoundary");

            P47ScAssertRuntimeCsprojCompiles("Phase129Validation.cs", "Phase130Validation.cs");
        }

        private static bool P47ScHasSub(string text, string needle)
            => text != null && text.IndexOf(needle, StringComparison.Ordinal) >= 0;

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

        private static void P47ScAssertRuntimeCsprojCompiles(params string[] fileNames)
        {
            var doc = XDocument.Load(P47ScResolveFile("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var includes = doc.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => e.Attribute("Include")?.Value?.Replace('\\', '/'))
                .Where(v => !string.IsNullOrEmpty(v))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var name in fileNames)
                Assert.Contains(name, includes);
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

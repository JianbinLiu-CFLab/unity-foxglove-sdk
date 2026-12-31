// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Consolidated Harness contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class ExtensionScriptContractsTests
    {
        /// <summary>
        /// Verifies the Terun Publish panel wire paths (JSON, Protobuf, MessagePack),
        /// independent Python probe wrapper, and Windows ROS2 vendor/Qt path caches.
        /// </summary>
        [Fact]
        public void TerunPublishPanelAndRos2EnvCacheContractsHold()
        {
            var panelPkg = P46ExtParseJson("Tools/foxglove-extensions/terun-publish-panel/package.json");
            Assert.Equal("terun-publish-panel", panelPkg["name"]?.Value<string>());

            var (panelTokens, _) = P46ExtLexTsBundle("Tools/foxglove-extensions/terun-publish-panel/src/index.ts");
            Assert.True(P46ExtHasSeq(panelTokens, "context", ".", "callService", "(", "CATALOG_SERVICE", ",", "{", "}", ")"));
            Assert.True(P46ExtHasSeq(panelTokens, "if", "(", "contract", ".", "encoding", "===", "\"json\"", ")"));
            Assert.True(P46ExtHasSeq(panelTokens, "function", "renderFieldForm"));
            Assert.True(P46ExtHasSeq(panelTokens, "function", "readFieldMessage"));
            Assert.True(P46ExtHasSeq(panelTokens, "await", "directClient", ".", "publish"));
            Assert.True(P46ExtHasSeq(panelTokens, "encodeMessagePackMessage", "(", "contract", ".", "fields", ",", "message", ")"));

            var (protoTokens, _) = P46ExtLexTsBundle("Tools/foxglove-extensions/terun-publish-panel/src/protocol.ts");
            Assert.True(P46ExtHasSeq(protoTokens, "type", "DirectTerunEncoding", "="));
            Assert.True(P46ExtHasSeq(protoTokens, "encoding", "!==", "\"protobuf\"", "&&", "encoding", "!==", "\"msgpack\""));
            Assert.True(P46ExtHasSeq(protoTokens, "MESSAGE_DATA_OPCODE", "=", "1"));

            var (pbTokens, _) = P46ExtLexTsBundle("Tools/foxglove-extensions/terun-publish-panel/src/protobuf.ts");
            Assert.True(P46ExtHasSeq(pbTokens, "export", "function", "encodeProtobufMessage"));

            var (mpTokens, _) = P46ExtLexTsBundle("Tools/foxglove-extensions/terun-publish-panel/src/msgpack.ts");
            Assert.True(P46ExtHasSeq(mpTokens, "export", "function", "encodeMessagePackMessage"));

            const string probeAndEnvAst = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])

probe_tree = ast.parse((repo / 'Scripts/smoke/websocket/phase176_terun_publish_panel_probe.py').read_text(encoding='utf-8'))
assert any(
    isinstance(n, ast.ImportFrom) and n.module == 'phase175_protobuf_inbound_publish'
    and any(a.name == 'main' and a.asname == 'phase175_main' for a in n.names)
    for n in probe_tree.body
)
probe_fns = {n.name: n for n in probe_tree.body if isinstance(n, ast.FunctionDef)}
assert any(
    isinstance(n, ast.Call) and isinstance(n.func, ast.Name) and n.func.id == 'phase175_main'
    for n in ast.walk(probe_fns['main'])
)

found_tree = ast.parse((repo / 'Scripts/smoke/ros2/_ros2_windows_env/foundation.py').read_text(encoding='utf-8'))
ann = {
    n.target.id: (ast.unparse(n.annotation), ast.unparse(n.value) if n.value is not None else None)
    for n in found_tree.body
    if isinstance(n, ast.AnnAssign) and isinstance(n.target, ast.Name)
}
assert ann['_ROS2_OPT_BIN_PATHS_CACHE'] == ('dict[pathlib.Path, tuple[pathlib.Path, ...]]', '{}')
assert '_QT_PLUGIN_PATH_CACHE' in ann

found_fns = {n.name: n for n in found_tree.body if isinstance(n, ast.FunctionDef)}
resolver = found_fns['ros2_opt_bin_paths']
resolver_stmts = [ast.unparse(s) for s in ast.walk(resolver) if isinstance(s, ast.stmt)]
assert any('cached = _ROS2_OPT_BIN_PATHS_CACHE.get(key)' == s for s in resolver_stmts)
assert any(isinstance(s, ast.If) and ast.unparse(s.test) == 'cached is not None'
           and any(isinstance(b, ast.Return) and ast.unparse(b.value) == 'list(cached)' for b in s.body)
           for s in ast.walk(resolver))
assert any('_ROS2_OPT_BIN_PATHS_CACHE[key] = ()' == s for s in resolver_stmts)
assert any('_ROS2_OPT_BIN_PATHS_CACHE[key] = tuple(result)' == s for s in resolver_stmts)

rviz_tree = ast.parse((repo / 'Scripts/smoke/ros2/_ros2_windows_env/rviz.py').read_text(encoding='utf-8'))
rviz_fns = {n.name: n for n in rviz_tree.body if isinstance(n, ast.FunctionDef)}
assert 'cached_qt_plugin_path' in rviz_fns
assert any(isinstance(n, ast.Name) and n.id == '_QT_PLUGIN_PATH_CACHE' for n in ast.walk(rviz_fns['cached_qt_plugin_path']))
print('OK')
";
            P46ExtAssertPythonProbe(probeAndEnvAst, "phase176 probe and _ros2_windows_env AST contracts");

        }

        /// <summary>
        /// Verifies Phase139D cursor-bridge extension scaffold/TypeScript/smoke/Inspector/registry
        /// and Phase140_3 replay cursor status, CORS wildcard, JSON Escape, and session publish lock guards.
        /// </summary>
        [Fact]
        public void ReplayCursorBridgeExtensionAndSessionLockContractsHold()
        {
            using (var pkg = StructuredConfigContract.LoadJsonDocument(
                       "Tools/foxglove-extensions/unity-cursor-bridge/package.json"))
            {
                Assert.Equal("unity-cursor-bridge", pkg.RootElement.GetProperty("name").GetString());
                Assert.Equal("Unity Replay Sync", pkg.RootElement.GetProperty("displayName").GetString());
                Assert.Contains("foxglove-extension build", pkg.RootElement.GetProperty("scripts").GetRawText(), StringComparison.Ordinal);
            }

            var extReadmeLines = R2RcbAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                "Tools/foxglove-extensions/unity-cursor-bridge/README.md"));
            Assert.Contains(extReadmeLines, l => l.IndexOf("sync switch is enabled by default", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.Contains(extReadmeLines, l => l.IndexOf("/v1/data", StringComparison.Ordinal) >= 0);
            Assert.Contains(extReadmeLines, l => l.IndexOf("playhead signal", StringComparison.OrdinalIgnoreCase) >= 0);

            R2RcbAssertCursorBridgeSourcesForbiddenTokens(
                Path.Combine(RoslynNegativeContractAssert.LocateRepositoryRoot(), "Tools", "foxglove-extensions", "unity-cursor-bridge", "src"),
                new[] { "/v1/data", "Current time", "Sent sequence", "Unity rejected sequence" },
                new[] { "fetchUnityState", "suppressForwardUntilMs" });

            var smokeMod = StructuredConfigContract.InspectPythonModule(
                "Scripts/smoke/replay/phase139d_unity_cursor_bridge_acceptance.py");
            foreach (var forbidden in new[] { "supports_unity_to_foxglove_follow", "polls_unity_state_without_echo" })
            {
                Assert.DoesNotContain(smokeMod.Functions, f => string.Equals(f.Name, forbidden, StringComparison.Ordinal));
                Assert.DoesNotContain(smokeMod.AllStringLiterals, s => s.IndexOf(forbidden, StringComparison.Ordinal) >= 0);
                Assert.DoesNotContain(smokeMod.Calls, c => c.Callee.IndexOf(forbidden, StringComparison.Ordinal) >= 0);
            }

            var mcapEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            R2RcbAssertNoTokenOrLiteral(mcapEditorRoots, "Cursor Bridge (Advanced)", StringComparison.Ordinal);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(mcapEditorRoots, "_enableReplayCursorBridge");
            R2RcbAssertNoTokenOrLiteral(mcapEditorRoots, "_enableReplayCursorBridge", StringComparison.Ordinal);

            var cursorReqRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Replay/ReplayCursorRequest.cs");
            foreach (var root in cursorReqRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.EqualsExpression)
                         && string.Equals(b.Left.ToString(), "snapshot.Status", StringComparison.Ordinal)
                         && b.Right is LiteralExpressionSyntax lit
                         && lit.IsKind(SyntaxKind.NumericLiteralExpression)
                         && (string.Equals(lit.Token.ValueText, "0", StringComparison.Ordinal)
                             || string.Equals(lit.Token.ValueText, "3", StringComparison.Ordinal)));
            }

            var endpointRoots = R2RcbParseWithPartials(
                CoreRoot + "/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            foreach (var root in endpointRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left is ElementAccessExpressionSyntax ea
                         && ea.ArgumentList.Arguments.Any(arg =>
                             arg.Expression is LiteralExpressionSyntax keyLit
                             && keyLit.IsKind(SyntaxKind.StringLiteralExpression)
                             && string.Equals(keyLit.Token.ValueText, "Access-Control-Allow-Origin", StringComparison.Ordinal))
                         && a.Right is LiteralExpressionSyntax valLit
                         && valLit.IsKind(SyntaxKind.StringLiteralExpression)
                         && string.Equals(valLit.Token.ValueText, "*", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => string.Equals(m.Identifier.ValueText, "Escape", StringComparison.Ordinal)
                         && m.ExpressionBody != null
                         && m.ExpressionBody.DescendantNodes().OfType<InvocationExpressionSyntax>()
                             .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                                         && string.Equals(ma.Name.Identifier.ValueText, "Replace", StringComparison.Ordinal)));
            }

            var sessionPubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Session/Decomposed/FoxgloveSession/FoxgloveSession.Publishing.cs");
            var copySubs = sessionPubRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "CopySubscribersForPublish"))
                .ToArray();
            Assert.NotEmpty(copySubs);
            R2RcbAssertCopySubscribersNoTransportSend(copySubs);
        }

        private static bool P46ExtHasSeq(IReadOnlyList<string> tokens, params string[] sequence)
        {
            for (var i = 0; i <= tokens.Count - sequence.Length; i++)
            {
                var ok = true;
                for (var j = 0; j < sequence.Length; j++)
                {
                    if (!string.Equals(tokens[i + j], sequence[j], StringComparison.Ordinal))
                    {
                        ok = false;
                        break;
                    }
                }
                if (ok)
                    return true;
            }
            return false;
        }

        private static (List<string> Tokens, List<string> Strings) P46ExtLexTsBundle(params string[] relativePaths)
        {
            var tokens = new List<string>();
            var strings = new List<string>();
            foreach (var rel in relativePaths)
            {
                var text = File.ReadAllText(P46ExtResolveFile(rel));
                P46ExtLexTsInto(text, tokens, strings);
            }
            return (tokens, strings);
        }

        private static void P46ExtLexTsInto(string source, List<string> tokens, List<string> strings)
        {
            var i = 0;
            var prevCanPrecedeRegex = true;
            while (i < source.Length)
            {
                var ch = source[i];
                if (char.IsWhiteSpace(ch))
                {
                    i++;
                    continue;
                }
                if (ch == '/' && i + 1 < source.Length && source[i + 1] == '/')
                {
                    i += 2;
                    while (i < source.Length && source[i] != '\n')
                        i++;
                    continue;
                }
                if (ch == '/' && i + 1 < source.Length && source[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/'))
                        i++;
                    i = Math.Min(i + 2, source.Length);
                    continue;
                }
                if (ch == '/' && prevCanPrecedeRegex)
                {
                    i++;
                    var inClass = false;
                    while (i < source.Length && source[i] != '\n')
                    {
                        if (source[i] == '\\' && i + 1 < source.Length)
                        {
                            i += 2;
                            continue;
                        }
                        if (source[i] == '[')
                            inClass = true;
                        else if (source[i] == ']')
                            inClass = false;
                        else if (source[i] == '/' && !inClass)
                        {
                            i++;
                            while (i < source.Length && char.IsLetter(source[i]))
                                i++;
                            break;
                        }
                        i++;
                    }
                    prevCanPrecedeRegex = false;
                    continue;
                }
                if (ch == '"' || ch == '\'')
                {
                    var quote = ch;
                    i++;
                    var sb = new StringBuilder();
                    while (i < source.Length && source[i] != quote)
                    {
                        if (source[i] == '\\' && i + 1 < source.Length)
                        {
                            sb.Append(source[i + 1]);
                            i += 2;
                        }
                        else
                        {
                            sb.Append(source[i++]);
                        }
                    }
                    if (i < source.Length)
                        i++;
                    var val = sb.ToString();
                    strings.Add(val);
                    tokens.Add("\"" + val + "\"");
                    prevCanPrecedeRegex = false;
                    continue;
                }
                if (ch == '`')
                {
                    i++;
                    var sb = new StringBuilder();
                    var interpDepth = 0;
                    while (i < source.Length)
                    {
                        if (source[i] == '\\' && i + 1 < source.Length)
                        {
                            sb.Append(source[i + 1]);
                            i += 2;
                            continue;
                        }
                        if (interpDepth == 0 && source[i] == '$' && i + 1 < source.Length && source[i + 1] == '{')
                        {
                            interpDepth = 1;
                            sb.Append("${");
                            i += 2;
                            continue;
                        }
                        if (interpDepth > 0)
                        {
                            if (source[i] == '{')
                                interpDepth++;
                            else if (source[i] == '}')
                                interpDepth--;
                            sb.Append(source[i++]);
                            continue;
                        }
                        if (source[i] == '`')
                        {
                            i++;
                            break;
                        }
                        sb.Append(source[i++]);
                    }
                    var val = sb.ToString();
                    strings.Add(val);
                    tokens.Add("\"" + val + "\"");
                    prevCanPrecedeRegex = false;
                    continue;
                }
                if (i + 2 < source.Length)
                {
                    var tri = source.Substring(i, 3);
                    if (tri == "===" || tri == "!==")
                    {
                        tokens.Add(tri);
                        i += 3;
                        prevCanPrecedeRegex = true;
                        continue;
                    }
                }
                if (i + 1 < source.Length)
                {
                    var bi = source.Substring(i, 2);
                    if (bi == "&&" || bi == "||" || bi == "==" || bi == "!=" || bi == "=>" || bi == "?." || bi == "??")
                    {
                        tokens.Add(bi);
                        i += 2;
                        prevCanPrecedeRegex = true;
                        continue;
                    }
                }
                if (char.IsLetter(ch) || ch == '_' || ch == '$')
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_' || source[i] == '$'))
                        i++;
                    var ident = source.Substring(start, i - start);
                    tokens.Add(ident);
                    prevCanPrecedeRegex = ident == "return" || ident == "case" || ident == "throw" || ident == "typeof" || ident == "in" || ident == "of";
                    continue;
                }
                if (char.IsDigit(ch))
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_'))
                        i++;
                    tokens.Add(source.Substring(start, i - start));
                    prevCanPrecedeRegex = false;
                    continue;
                }
                tokens.Add(ch.ToString());
                prevCanPrecedeRegex = ch == '(' || ch == ',' || ch == '=' || ch == ':' || ch == '?' || ch == '!' || ch == '[' || ch == '{' || ch == ';' || ch == '&' || ch == '|';
                i++;
            }
        }

        private static JObject P46ExtParseJson(string relativePath)
            => JObject.Parse(File.ReadAllText(P46ExtResolveFile(relativePath)));

        private static void P46ExtAssertPythonProbe(string script, string label)
        {
            var repoRoot = Path.GetDirectoryName(P46ExtResolveFile("README.md"));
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

        private static string P46ExtResolveFile(string relativePath)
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

        private const string CoreRoot = "Packages/backends/dev.terun.foxglove";

        private static IReadOnlyList<CompilationUnitSyntax> R2RcbParseWithPartials(string primaryRelativePath)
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

        private static void R2RcbAssertNoTokenOrLiteral(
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

        private static IReadOnlyList<string> R2RcbAllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void R2RcbAssertCopySubscribersNoTransportSend(IEnumerable<MethodDeclarationSyntax> copySubs)
        {
            var methods = copySubs.ToArray();
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(methods, "SendBinary");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(methods, "SendDataBinary");
        }

        private static void R2RcbAssertCursorBridgeSourcesForbiddenTokens(
            string srcDirectory,
            string[] forbiddenLiterals,
            string[] forbiddenIdentifiers)
        {
            if (!Directory.Exists(srcDirectory))
                throw new DirectoryNotFoundException("Cursor bridge src directory was not found: " + srcDirectory);

            var expectedSources = new[] { "helpers.ts", "index.ts", "panel.ts", "panel_dom.ts" };
            var knownTestFiles = new HashSet<string>(new[] { "index.test.ts" }, StringComparer.Ordinal);
            var actualAll = Directory.GetFiles(srcDirectory, "*.ts", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(srcDirectory, p).Replace('\\', '/'))
                .ToHashSet(StringComparer.Ordinal);
            var unexpectedTests = actualAll
                .Where(name => name.EndsWith(".test.ts", StringComparison.OrdinalIgnoreCase) && !knownTestFiles.Contains(name))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (unexpectedTests.Length > 0)
            {
                throw new InvalidDataException(
                    "Cursor bridge source set contains unknown test files: " + string.Join(", ", unexpectedTests));
            }

            var actualSources = actualAll
                .Except(knownTestFiles, StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (!expectedSources.SequenceEqual(actualSources, StringComparer.Ordinal))
            {
                throw new InvalidDataException(
                    "Cursor bridge source set mismatch. Expected: " + string.Join(", ", expectedSources)
                    + "; actual: " + string.Join(", ", actualSources));
            }

            var fullPaths = expectedSources.Select(name => Path.Combine(srcDirectory, name)).ToArray();
            R2RcbAssertTypeScriptFilesForbiddenTokens(fullPaths, forbiddenLiterals, forbiddenIdentifiers);
        }

        private static void R2RcbAssertTypeScriptFilesForbiddenTokens(
            string[] fullTsPaths,
            string[] forbiddenLiterals,
            string[] forbiddenIdentifiers)
        {
            const string script =
                "import json, pathlib, sys\n"
                + "forb_lits = json.loads(sys.argv[1])\n"
                + "forb_ids = set(json.loads(sys.argv[2]))\n"
                + "for fp in sys.argv[3:]:\n"
                + "    src = pathlib.Path(fp).read_text(encoding='utf-8')\n"
                + "    i, n = 0, len(src)\n"
                + "    lits, ids = [], []\n"
                + "    while i < n:\n"
                + "        c = src[i]\n"
                + "        if c == '/' and i + 1 < n and src[i + 1] == '/':\n"
                + "            j = src.find('\\n', i + 2)\n"
                + "            i = n if j < 0 else j + 1\n"
                + "        elif c == '/' and i + 1 < n and src[i + 1] == '*':\n"
                + "            j = src.find('*/', i + 2)\n"
                + "            i = n if j < 0 else j + 2\n"
                + "        elif c in ('\"', \"'\", '`'):\n"
                + "            q = c; i += 1; buf = []\n"
                + "            while i < n:\n"
                + "                ch = src[i]\n"
                + "                if ch == '\\\\' and i + 1 < n: buf.append(src[i + 1]); i += 2\n"
                + "                elif ch == q: i += 1; break\n"
                + "                else: buf.append(ch); i += 1\n"
                + "            lits.append(''.join(buf))\n"
                + "        elif c.isalpha() or c in ('_', '$'):\n"
                + "            j = i + 1\n"
                + "            while j < n and (src[j].isalnum() or src[j] in ('_', '$')): j += 1\n"
                + "            ids.append(src[i:j]); i = j\n"
                + "        else:\n"
                + "            i += 1\n"
                + "    for f in forb_lits:\n"
                + "        if any(f in lit for lit in lits): sys.exit('FORBIDDEN_TS_LITERAL:' + f + ':' + fp)\n"
                + "    for fid in forb_ids:\n"
                + "        if fid in ids or any(fid in lit for lit in lits): sys.exit('FORBIDDEN_TS_ID:' + fid + ':' + fp)\n";

            var args = new List<string>(fullTsPaths.Length + 2)
            {
                JsonSerializer.Serialize(forbiddenLiterals),
                JsonSerializer.Serialize(forbiddenIdentifiers),
            };
            args.AddRange(fullTsPaths);
            R2RcbRunPythonProbe(script, args.ToArray());
        }

        private static void R2RcbRunPythonProbe(string script, params string[] args)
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
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for structured probe.");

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
                Assert.True(proc.WaitForExit(30000), "Structured probe timed out.");
                Assert.True(proc.ExitCode == 0, "Structured probe failed: " + stderr + stdout);
            }
        }
    }
}

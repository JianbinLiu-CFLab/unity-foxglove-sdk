// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, JSON, XML, Python AST, and TypeScript token contracts for cursor bridge, publish panel, and ROS2 env caching.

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
using Newtonsoft.Json.Linq;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for the Unity replay cursor extension, cursor endpoint,
    /// FoxRun Publish panel wire paths, and Windows ROS2 environment path caching.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class CursorBridgeAndPublishPanelContractsTests
    {
        /// <summary>
        /// Verifies the unity-cursor-bridge TypeScript extension, Python acceptance smoke helper,
        /// runtime/manager/endpoint Roslyn AST contracts, tsconfig/package.json contracts, and test wiring.
        /// </summary>
        [Fact]
        public void ReplayCursorExtensionEndpointAndSmokeContractsHold()
        {
            var (extTokens, extStrings) = P46ExtLexTsBundle(
                "Tools/foxglove-extensions/unity-cursor-bridge/src/index.ts",
                "Tools/foxglove-extensions/unity-cursor-bridge/src/panel.ts",
                "Tools/foxglove-extensions/unity-cursor-bridge/src/panel_dom.ts",
                "Tools/foxglove-extensions/unity-cursor-bridge/src/helpers.ts");

            Assert.True(P46ExtHasSeq(extTokens, "context", ".", "watch", "(", "\"currentTime\"", ")"));
            Assert.True(P46ExtHasSeq(extTokens, "renderState", ".", "currentTime"));
            Assert.True(P46ExtHasSeq(extTokens, "context", ".", "watch", "(", "\"startTime\"", ")"));
            Assert.True(P46ExtHasSeq(extTokens, "context", ".", "watch", "(", "\"endTime\"", ")"));
            Assert.True(P46ExtHasSeq(extTokens, "context", ".", "watch", "(", "\"didSeek\"", ")"));
            Assert.True(P46ExtHasSeq(extTokens, "sec", ":", "currentTime", ".", "sec"));
            Assert.True(P46ExtHasSeq(extTokens, "nsec", ":", "currentTime", ".", "nsec"));
            Assert.True(P46ExtHasSeq(extTokens, "renderState", ".", "didSeek", "===", "true", "?", "\"seek\"", ":", "\"advance\""));
            Assert.True(P46ExtHasSeq(extTokens, "fetch", "(", "endpoint"));
            Assert.True(P46ExtHasSeq(extTokens, "enabled", ":", "true"));
            Assert.True(P46ExtHasSeq(extTokens, "name", ":", "\"Unity Replay Sync\""));
            Assert.True(P46ExtHasSeq(extTokens, "followUnity", ":", "false"));
            Assert.Contains("seekPlayback", extTokens);
            Assert.Contains(extStrings, s => P46ExtHasSubstring(s, "Replay time (UTC)"));
            Assert.Contains(extStrings, s => P46ExtHasSubstring(s, "Unity is following Foxglove"));
            Assert.Contains(extStrings, s => P46ExtHasSubstring(s, "Unity rejected replay time"));
            Assert.Contains(extStrings, s => P46ExtHasSubstring(s, "Sync Foxglove timeline to Unity"));
            Assert.Contains(extStrings, s => P46ExtHasSubstring(s, "Follow Unity replay"));

            const string smokeAstProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])
tree = ast.parse((repo / 'Scripts/smoke/replay/phase139d_unity_cursor_bridge_acceptance.py').read_text(encoding='utf-8'))
doc = ast.get_docstring(tree) or ''
assert '/v1/data' in doc and 'not playhead-control evidence' in doc
fns = {n.name: n for n in tree.body if isinstance(n, ast.FunctionDef)}
assert 'parse_args' in fns and 'validate_extension_metadata' in fns and 'build_cursor_payload' in fns
parse_strs = [n.value for n in ast.walk(fns['parse_args']) if isinstance(n, ast.Constant) and isinstance(n.value, str)]
assert 'extension-metadata' in parse_strs and 'endpoint-loopback' in parse_strs
meta_strs = [n.value for n in ast.walk(fns['validate_extension_metadata']) if isinstance(n, ast.Constant) and isinstance(n.value, str)]
assert 'context.watch(""currentTime"")' in meta_strs and 'renderState.currentTime' in meta_strs
payload_strs = [n.value for n in ast.walk(fns['build_cursor_payload']) if isinstance(n, ast.Constant) and isinstance(n.value, str)]
assert 'sec' in payload_strs and 'nsec' in payload_strs
print('OK')
";
            P46ExtAssertPythonProbe(smokeAstProbe, "phase139d_unity_cursor_bridge_acceptance.py AST contract");

            var runtimeRoots = P46ExtParseWithPartials("Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/FoxgloveRuntime.cs");
            Assert.Contains(runtimeRoots.SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>()),
                f => f.Declaration.Type.ToString() == "ExternalReplayCursorController");
            Assert.Contains(runtimeRoots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>()),
                m => m.Identifier.ValueText == "GetPlaybackState");

            var managerRoots = P46ExtParseWithPartials("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            var cursorField = managerRoots.SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>())
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_enableReplayCursorBridge"));
            Assert.Equal("bool", cursorField.Declaration.Type.ToString());
            var cursorVar = cursorField.Declaration.Variables.Single(v => v.Identifier.ValueText == "_enableReplayCursorBridge");
            Assert.True(cursorVar.Initializer == null || cursorVar.Initializer.Value.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(managerRoots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>()),
                m => m.Identifier.ValueText == "RefreshReplayCursorEndpointIfNeeded");
            Assert.Contains(managerRoots.SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                i => i.Expression.ToString() == "RefreshReplayCursorEndpointIfNeeded");

            var endpointRoot = P46ExtParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var stopProp = endpointRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == "StopRequested");
            Assert.Equal("bool", stopProp.Type.ToString());
            Assert.Contains(stopProp.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.True(stopProp.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Any(b => SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("Volatile.Read(ref _stopRequested) != 0"))));
            Assert.Contains(endpointRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SyntaxFactory.AreEquivalent(i, SyntaxFactory.ParseExpression("Interlocked.Exchange(ref _stopRequested, 1)")));
            Assert.Contains(endpointRoot.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "Access-Control-Allow-Private-Network");
            Assert.Contains(endpointRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "maxBodyBytes"
                    && v.Initializer != null
                    && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("generation.Options.MaxBodyBytes")));
            Assert.Contains(endpointRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SyntaxFactory.AreEquivalent(i, SyntaxFactory.ParseExpression("ArrayPool<byte>.Shared.Rent(maxBodyBytes + 1)")));
            Assert.Contains(endpointRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SyntaxFactory.AreEquivalent(i, SyntaxFactory.ParseExpression("ArrayPool<byte>.Shared.Return(buffer)")));
            Assert.Contains(endpointRoot.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("total > maxBodyBytes")));

            var pkgJson = P46ExtParseJson("Tools/foxglove-extensions/unity-cursor-bridge/package.json");
            var typecheckScript = pkgJson["scripts"]?["typecheck"]?.Value<string>();
            Assert.True(P46ExtHasSubstring(typecheckScript, "tsc --noEmit -p tsconfig.json && tsc --noEmit -p tsconfig.test.json"));
            var mainTsConfig = P46ExtParseJson("Tools/foxglove-extensions/unity-cursor-bridge/tsconfig.json");
            Assert.Equal(
                "../../../build/foxglove-extensions/unity-cursor-bridge/tsconfig.tsbuildinfo",
                mainTsConfig["compilerOptions"]?["tsBuildInfoFile"]?.Value<string>());
            var testTsConfig = P46ExtParseJson("Tools/foxglove-extensions/unity-cursor-bridge/tsconfig.test.json");
            Assert.Equal(
                "../../../build/foxglove-extensions/unity-cursor-bridge/tsconfig.test.tsbuildinfo",
                testTsConfig["compilerOptions"]?["tsBuildInfoFile"]?.Value<string>());
            var testIncludes = ((JArray)testTsConfig["include"]).Values<string>().ToArray();
            Assert.Contains("src/**/*.ts", testIncludes);
            Assert.Contains("tests/**/*.ts", testIncludes);
            Assert.Empty((JArray)testTsConfig["exclude"]);

            P46ExtAssertRuntimeCsprojCompiles("Phase139DValidation.cs", "Phase163_38Validation.cs");
        }

        /// <summary>
        /// Verifies the FoxRun Publish panel wire paths (JSON, Protobuf, MessagePack),
        /// independent Python probe wrapper, and Windows ROS2 vendor/Qt path caches.
        /// </summary>
        [Fact]
        public void FoxRunPublishPanelAndRos2EnvCacheContractsHold()
        {
            var panelPkg = P46ExtParseJson("Tools/foxglove-extensions/foxrun-publish-panel/package.json");
            Assert.Equal("foxrun-publish-panel", panelPkg["name"]?.Value<string>());

            var (panelTokens, _) = P46ExtLexTsBundle("Tools/foxglove-extensions/foxrun-publish-panel/src/index.ts");
            Assert.True(P46ExtHasSeq(panelTokens, "context", ".", "callService", "(", "CATALOG_SERVICE", ",", "{", "}", ")"));
            Assert.True(P46ExtHasSeq(panelTokens, "if", "(", "contract", ".", "encoding", "===", "\"json\"", ")"));
            Assert.True(P46ExtHasSeq(panelTokens, "function", "renderFieldForm"));
            Assert.True(P46ExtHasSeq(panelTokens, "function", "readFieldMessage"));
            Assert.True(P46ExtHasSeq(panelTokens, "await", "directClient", ".", "publish"));
            Assert.True(P46ExtHasSeq(panelTokens, "encodeMessagePackMessage", "(", "contract", ".", "fields", ",", "message", ")"));

            var (protoTokens, _) = P46ExtLexTsBundle("Tools/foxglove-extensions/foxrun-publish-panel/src/protocol.ts");
            Assert.True(P46ExtHasSeq(protoTokens, "type", "DirectFoxRunEncoding", "="));
            Assert.True(P46ExtHasSeq(protoTokens, "encoding", "!==", "\"protobuf\"", "&&", "encoding", "!==", "\"msgpack\""));
            Assert.True(P46ExtHasSeq(protoTokens, "MESSAGE_DATA_OPCODE", "=", "1"));

            var (pbTokens, _) = P46ExtLexTsBundle("Tools/foxglove-extensions/foxrun-publish-panel/src/protobuf.ts");
            Assert.True(P46ExtHasSeq(pbTokens, "export", "function", "encodeProtobufMessage"));

            var (mpTokens, _) = P46ExtLexTsBundle("Tools/foxglove-extensions/foxrun-publish-panel/src/msgpack.ts");
            Assert.True(P46ExtHasSeq(mpTokens, "export", "function", "encodeMessagePackMessage"));

            const string probeAndEnvAst = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])

probe_tree = ast.parse((repo / 'Scripts/smoke/websocket/phase176_foxrun_publish_panel_probe.py').read_text(encoding='utf-8'))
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

            P46ExtAssertRuntimeCsprojCompiles("Phase164_42Validation.cs");
        }

        private static bool P46ExtHasSubstring(string text, string needle)
            => text != null && text.IndexOf(needle, StringComparison.Ordinal) >= 0;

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

        private static void P46ExtAssertRuntimeCsprojCompiles(params string[] fileNames)
        {
            var doc = XDocument.Load(P46ExtResolveFile("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var includes = doc.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => e.Attribute("Include")?.Value?.Replace('\\', '/'))
                .Where(v => !string.IsNullOrEmpty(v))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var name in fileNames)
                Assert.Contains(name, includes);
        }

        private static JObject P46ExtParseJson(string relativePath)
            => JObject.Parse(File.ReadAllText(P46ExtResolveFile(relativePath)));

        private static CompilationUnitSyntax P46ExtParseSingle(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P46ExtResolveFile(relativePath))).GetCompilationUnitRoot();

        private static List<CompilationUnitSyntax> P46ExtParseWithPartials(string relativePath)
        {
            var fullPath = P46ExtResolveFile(relativePath);
            var dir = Path.GetDirectoryName(fullPath);
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            var list = new List<CompilationUnitSyntax>
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath)).GetCompilationUnitRoot()
            };
            foreach (var partial in Directory.GetFiles(dir, stem + ".*.cs").OrderBy(p => p, StringComparer.Ordinal))
                list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(partial)).GetCompilationUnitRoot());
            var decompDir = Path.Combine(dir, "Decomposed", stem);
            if (Directory.Exists(decompDir))
            {
                foreach (var partial in Directory.GetFiles(decompDir, "*.cs").OrderBy(p => p, StringComparer.Ordinal))
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(partial)).GetCompilationUnitRoot());
            }
            return list;
        }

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
    }
}

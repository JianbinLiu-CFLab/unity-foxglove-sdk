// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Consolidated Terun contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunRegistryContractsTests
    {
        /// <summary>
        /// Verifies Terun schema-info writer invocation, Play Mode cancel-then-refresh ordering,
        /// build drift-gate ordering, subsystem-registration state reset, and csproj compilation.
        /// </summary>
        [Fact]
        public void TerunSchemaInfoGenerationAndDriftGateContractsHold()
        {
            var codegen = ParseSyntax(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs",
                EditorSymbols);
            Assert.Contains(codegen.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TerunSchemaInfoWriter.WriteGeneratedInfoFilesWithResult");
            Assert.NotNull(FindDeclaredMethod(codegen, "VerifyGeneratedSchemaInfoFiles"));
            Assert.NotNull(FindDeclaredMethod(codegen, "GenerateManifestAndSchemaInfoFilesOnly"));

            var playModeHook = ParseSyntax(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunManifestPlayModeHook.cs",
                EditorSymbols);
            var onPlayMode = FindDeclaredMethod(playModeHook, "OnPlayModeStateChanged");
            Assert.Contains(onPlayMode.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TerunCodeGenerator.GenerateManifestFilesOnlyWithResult");
            Assert.DoesNotContain(onPlayMode.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("GenerateSourceFiles", StringComparison.Ordinal));
            Assert.DoesNotContain(onPlayMode.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "AssetDatabase.Refresh");
            Assert.Contains(CollectStringLiterals(onPlayMode),
                s => s.IndexOf("TerunSchemaInfo.g.cs changed before Play Mode", StringComparison.Ordinal) >= 0);
            var cancelAssign = onPlayMode.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.Left.ToString() == "EditorApplication.isPlaying"
                    && a.Right.ToString() == "false"
                    && a.Ancestors().OfType<IfStatementSyntax>()
                        .Any(s => s.Condition.ToString() == "refresh.SchemaInfoChanged"));
            var queueCall = onPlayMode.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "QueueSchemaInfoRefreshAfterPlayCancellation");
            Assert.True(cancelAssign.SpanStart < queueCall.SpanStart);

            var queueMethod = FindDeclaredMethod(playModeHook, "QueueSchemaInfoRefreshAfterPlayCancellation");
            Assert.Contains(queueMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "EditorApplication.delayCall"
                    && a.Right.ToString() == "RefreshSchemaInfoAfterPlayCancellation");

            var refreshMethod = FindDeclaredMethod(playModeHook, "RefreshSchemaInfoAfterPlayCancellation");
            Assert.Contains(refreshMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "AssetDatabase.Refresh"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "ImportAssetOptions.ForceSynchronousImport");

            var preprocess = ParseSyntax(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunBuildPreprocess.cs",
                EditorSymbols);
            var onPreprocess = FindDeclaredMethod(preprocess, "OnPreprocessBuild");
            var generateCall = onPreprocess.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "TerunCodeGenerator.GenerateSourceFiles");
            var verifyCall = onPreprocess.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "TerunCodeGenerator.VerifyGeneratedSchemaInfoFiles");
            Assert.True(generateCall.SpanStart < verifyCall.SpanStart);

            var registry = ParseSyntax(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/TerunSchemaInfoRegistry.cs",
                R2fuSymbols);
            var resetMethod = FindDeclaredMethod(registry, "ResetForRuntimeLoad");
            Assert.Contains(resetMethod.AttributeLists.SelectMany(al => al.Attributes),
                attr => attr.Name.ToString().EndsWith("RuntimeInitializeOnLoadMethod", StringComparison.Ordinal)
                    && attr.ArgumentList != null
                    && attr.ArgumentList.Arguments.Any(a =>
                        a.Expression.ToString() == "UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration"
                        || a.Expression.ToString() == "RuntimeInitializeLoadType.SubsystemRegistration"));
            Assert.Contains(resetMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ResetState");
            Assert.NotNull(FindDeclaredMethod(registry, "ResetState"));

            AssertCsprojCompileInclude("$(MSBuildThisFileDirectory)../Runtime/Components/Terun/Terun*.cs");
            AssertCsprojCompileInclude("$(MSBuildThisFileDirectory)../Editor/Terun/TerunSchemaInfoWriter.cs");
        }

        [Fact]
        public void SchemaPathsAndPlayModePreprocessContracts()
        {
            var paths = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidencePaths.cs");
            Assert.Contains(paths.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "Application.dataPath");
            Assert.Contains(GetStringLiterals(paths),
                s => s == "Schema evidence root must stay inside Assets.");
            Assert.Contains(paths.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "IsSameOrChildPath"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "fullCandidate"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "assetsRoot");

            var preprocess = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunBuildPreprocess.cs");
            Assert.Contains(preprocess.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Unity2FoxgloveSchemaManifestGenerator.GenerateArtifacts");
            Assert.Contains(preprocess.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "AssetDatabase.Refresh"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "ImportAssetOptions.ForceSynchronousImport");

            var playMode = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunManifestPlayModeHook.cs");
            Assert.Contains(playMode.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Unity2FoxgloveSchemaManifestGenerator.GenerateArtifacts"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "refresh.Manifest");
            var callback = GetMethod(playMode, "OnPlayModeStateChanged");
            Assert.Contains(callback.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "QueueSchemaInfoRefreshAfterPlayCancellation");
            Assert.Contains(playMode.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "EditorApplication.delayCall");
            Assert.Contains(playMode.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "AssetDatabase.Refresh"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "ImportAssetOptions.ForceSynchronousImport");
        }

        /// <summary>
        /// Verifies Terun MessagePack generated artifacts, manifest writer constants, Editor asmdef,
        /// Full Demo sync script, static ROS2 interface lock/CMake, and publish/cursor panel TypeScript tokens.
        /// </summary>
        [Fact]
        public void TerunMessagePackArtifactsAndCustomInterfaceContractsHold()
        {
            var generatedRoot = P47FxParseSingle("Packages/backends/dev.terun.foxglove/Tests/Unit/Terun/Fixtures/PreExtractionMessagePack_Terun.g.cs.txt");
            Assert.Contains(generatedRoot.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "/phase185/messagepack/full-duplex");
            Assert.Contains(generatedRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText.StartsWith("__BuildTerunMessagePack_", StringComparison.Ordinal));
            Assert.Contains(generatedRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "FoxgloveInput_TryStageTransaction");
            Assert.Contains(generatedRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "__TerunFlushMessagePackTransactions");

            var manifestWriter = P47FxParseSingle("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunManifestWriter.cs");
            var manifestField = manifestWriter.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "ManifestJsonFileName");
            Assert.Equal("terun.manifest.json",
                Assert.IsType<LiteralExpressionSyntax>(manifestField.Initializer?.Value).Token.ValueText);

            var editorAsmdef = JObject.Parse(File.ReadAllText(P47FxResolveFile(
                "Packages/backends/dev.terun.foxglove/Editor/Unity.FoxgloveSDK.Editor.asmdef")));
            Assert.Equal("Unity.FoxgloveSDK.Editor", editorAsmdef["name"]?.Value<string>());

            const string syncProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])
tree = ast.parse((repo / 'Scripts/samples/sync_full_demo.py').read_text(encoding='utf-8'))
strs = {n.value for n in ast.walk(tree) if isinstance(n, ast.Constant) and isinstance(n.value, str)}
assert 'TestLog.MessagePack.cs' in strs
print('OK')
";
            P47FxAssertPythonProbe(syncProbe, "sync_full_demo.py AST contract");

            var r2fuDiag = P47FxParseSingle(
                "Packages/ros2/dev.terun.ros2.native/Editor/SourceGenerators/src/TerunR2fuDiagnostics.cs");
            var diagLiterals = r2fuDiag.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            var r2fuLedgerEntries = File.ReadLines(P47FxResolveFile(
                    "Packages/ros2/dev.terun.ros2.native/Editor/SourceGenerators/AnalyzerReleases.Unshipped.md"))
                .Select(line => line.Split('|'))
                .Where(parts => parts.Length >= 2)
                .Select(parts => (Id: parts[0].Trim(), Category: parts[1].Trim()))
                .ToList();
            foreach (var id in new[] { "FOXR2F008", "FOXR2F009", "FOXR2F010", "FOXR2F011", "FOXR2F012", "FOXR2F013" })
            {
                Assert.Contains(id, diagLiterals);
                Assert.Contains(r2fuLedgerEntries, e => e.Id == id && e.Category == "Terun.R2FU");
            }

            var staticPkg = JObject.Parse(File.ReadAllText(P47FxResolveFile(
                "Packages/ros2/dev.terun.ros2.interfaces/package.json")));
            Assert.Equal("dev.terun.ros2.interfaces", staticPkg["name"]?.Value<string>());

            var staticLock = JObject.Parse(File.ReadAllText(P47FxResolveFile(
                "Packages/ros2/dev.terun.ros2.interfaces/RuntimeSupport/terun-ros2-interface-lock.json")));
            Assert.Equal(1, staticLock["lockSchemaVersion"]?.Value<int>());
            var rosPkgName = staticLock["rosPackageName"]?.Value<string>();
            Assert.False(string.IsNullOrWhiteSpace(rosPkgName));
            Assert.False(string.IsNullOrWhiteSpace(staticLock["interfaceDigest"]?.Value<string>()));

            var staticCmakeTokens = P47FxLexCmake("Packages/ros2/dev.terun.ros2.interfaces/Ros2Package~/CMakeLists.txt");
            Assert.True(P47FxHasSeq(staticCmakeTokens, "project", "(", rosPkgName, ")"));
            Assert.True(P47FxHasSeq(staticCmakeTokens, "rosidl_generate_interfaces", "("));
            Assert.False(P47FxHasSeq(
                P47FxLexCmakeText("#[[\nrosidl_generate_interfaces(${PROJECT_NAME}\n  \"msg/Example.msg\"\n)\n]]"),
                "rosidl_generate_interfaces", "("));
            Assert.False(P47FxHasSeq(
                P47FxLexCmakeText("#[==[\nrosidl_generate_interfaces(${PROJECT_NAME} \"msg/Example.msg\")\n]]\n]==]"),
                "rosidl_generate_interfaces", "("));
            Assert.True(P47FxHasSeq(
                P47FxLexCmakeText("#[=[\nrosidl_generate_interfaces(ignored)\n]=]\nrosidl_generate_interfaces(${PROJECT_NAME})"),
                "rosidl_generate_interfaces", "("));

            var (panelTokens, panelStrings) = P47FxLexTs("Tools/foxglove-extensions/terun-publish-panel/src/index.ts");
            Assert.True(panelStrings.Any(s => s.IndexOf("msgpack", StringComparison.OrdinalIgnoreCase) >= 0)
                || panelTokens.Any(t => t.IndexOf("msgpack", StringComparison.OrdinalIgnoreCase) >= 0));
            var (protoTokens, _) = P47FxLexTs("Tools/foxglove-extensions/terun-publish-panel/src/protocol.ts");
            Assert.Contains("DirectTerunProtocolClient", protoTokens);
            var (mpTokens, _) = P47FxLexTs("Tools/foxglove-extensions/terun-publish-panel/src/msgpack.ts");
            Assert.Contains("encodeMessagePackMessage", mpTokens);
            Assert.Contains("BigInt", mpTokens);

            var (cursorHelpersTokens, _) = P47FxLexTs("Tools/foxglove-extensions/unity-cursor-bridge/src/helpers.ts");
            Assert.True(P47FxHasSeq(cursorHelpersTokens, "async", "function", "sendCursor"));
            Assert.True(P47FxHasSeq(cursorHelpersTokens, "function", "buildFollowPayload"));
            var (cursorPanelTokens, _) = P47FxLexTs("Tools/foxglove-extensions/unity-cursor-bridge/src/panel.ts");
            Assert.True(P47FxHasSeq(cursorPanelTokens, "context", ".", "onRender"));
        }

        private const string TestsCsprojRelPath =
            "Packages/backends/dev.terun.foxglove/Tests/FoxgloveSdk.TestSurface.props";

        private static readonly string[] EditorSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
        };

        private static readonly string[] R2fuSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
        };

        private static void AssertCsprojCompileInclude(string includePath)
        {
            var doc = XDocument.Load(ResolveRepoFile(TestsCsprojRelPath));
            var compiles = doc.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(s => s != null);
            Assert.Contains(includePath, compiles);
        }

        private static List<string> CollectStringLiterals(SyntaxNode root)
        {
            var result = root.DescendantNodes()
                .OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToList();
            result.AddRange(root.DescendantNodes()
                .OfType<InterpolatedStringTextSyntax>()
                .Select(t => t.TextToken.ValueText));
            return result;
        }

        private static MethodDeclarationSyntax FindDeclaredMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static CompilationUnitSyntax ParseSyntax(string relativePath, string[] preprocessorSymbols)
        {
            var options = CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(ResolveRepoFile(relativePath)).Replace("\r\n", "\n"), options).GetCompilationUnitRoot();
        }

        private static string ResolveRepoFile(string relativePath)
        {
            return Path.Combine(FindRepoRootDirectory(), relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string FindRepoRootDirectory()
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current != null)
            {
                if (File.Exists(Path.Combine(current.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return current.FullName;
                current = current.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == name);
            Assert.NotNull(method);
            return method;
        }

        private static IEnumerable<string> GetStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText);

        private static SyntaxNode ParseCSharp(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), path: fullPath).GetRoot();
        }

        private static List<string> P47FxLexCmake(string relativePath)
            => P47FxLexCmakeText(File.ReadAllText(P47FxResolveFile(relativePath)));

        private static List<string> P47FxLexCmakeText(string text)
        {
            var tokens = new List<string>();
            var i = 0;
            while (i < text.Length)
            {
                var ch = text[i];
                if (char.IsWhiteSpace(ch)) { i++; continue; }
                if (ch == '#')
                {
                    if (i + 1 < text.Length && text[i + 1] == '[')
                    {
                        var eq = 0;
                        while (i + 2 + eq < text.Length && text[i + 2 + eq] == '=')
                            eq++;
                        if (i + 2 + eq < text.Length && text[i + 2 + eq] == '[')
                        {
                            i += 3 + eq;
                            while (i < text.Length)
                            {
                                if (text[i] == ']' && i + 1 + eq < text.Length && text[i + 1 + eq] == ']')
                                {
                                    var matched = true;
                                    for (var k = 0; k < eq; k++)
                                    {
                                        if (text[i + 1 + k] != '=')
                                        {
                                            matched = false;
                                            break;
                                        }
                                    }
                                    if (matched)
                                    {
                                        i += 2 + eq;
                                        break;
                                    }
                                }
                                i++;
                            }
                            continue;
                        }
                    }
                    while (i < text.Length && text[i] != '\n') i++;
                    continue;
                }
                if (ch == '(' || ch == ')') { tokens.Add(ch.ToString()); i++; continue; }
                if (ch == '"')
                {
                    i++;
                    var sb = new StringBuilder();
                    while (i < text.Length && text[i] != '"')
                    {
                        if (text[i] == '\\' && i + 1 < text.Length) { sb.Append(text[i + 1]); i += 2; }
                        else { sb.Append(text[i++]); }
                    }
                    if (i < text.Length) i++;
                    tokens.Add(sb.ToString());
                    continue;
                }
                var start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] != '(' && text[i] != ')' && text[i] != '"' && text[i] != '#')
                    i++;
                tokens.Add(text.Substring(start, i - start));
            }
            return tokens;
        }

        private static (List<string> Tokens, List<string> Strings) P47FxLexTs(string relativePath)
        {
            var source = File.ReadAllText(P47FxResolveFile(relativePath));
            var tokens = new List<string>();
            var strings = new List<string>();
            var i = 0;
            var prevCanPrecedeRegex = true;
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
                if (ch == '/' && prevCanPrecedeRegex)
                {
                    i++;
                    var inClass = false;
                    while (i < source.Length && source[i] != '\n')
                    {
                        if (source[i] == '\\' && i + 1 < source.Length) { i += 2; continue; }
                        if (source[i] == '[') inClass = true;
                        else if (source[i] == ']') inClass = false;
                        else if (source[i] == '/' && !inClass)
                        {
                            i++;
                            while (i < source.Length && char.IsLetter(source[i])) i++;
                            break;
                        }
                        i++;
                    }
                    prevCanPrecedeRegex = false;
                    continue;
                }
                if (ch == '"' || ch == '\'')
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
                        if (source[i] == '\\' && i + 1 < source.Length) { sb.Append(source[i + 1]); i += 2; continue; }
                        if (interpDepth == 0 && source[i] == '$' && i + 1 < source.Length && source[i + 1] == '{')
                        {
                            interpDepth = 1; sb.Append("${"); i += 2; continue;
                        }
                        if (interpDepth > 0)
                        {
                            if (source[i] == '{') interpDepth++;
                            else if (source[i] == '}') interpDepth--;
                            sb.Append(source[i++]);
                            continue;
                        }
                        if (source[i] == '`') { i++; break; }
                        sb.Append(source[i++]);
                    }
                    var val = sb.ToString();
                    strings.Add(val);
                    tokens.Add("\"" + val + "\"");
                    prevCanPrecedeRegex = false;
                    continue;
                }
                if (char.IsLetter(ch) || ch == '_' || ch == '$')
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_' || source[i] == '$')) i++;
                    var ident = source.Substring(start, i - start);
                    tokens.Add(ident);
                    prevCanPrecedeRegex = ident == "return" || ident == "case" || ident == "throw" || ident == "typeof" || ident == "in" || ident == "of";
                    continue;
                }
                tokens.Add(ch.ToString());
                prevCanPrecedeRegex = ch == '(' || ch == ',' || ch == '=' || ch == ':' || ch == '?' || ch == '!' || ch == '[' || ch == '{' || ch == ';' || ch == '&' || ch == '|';
                i++;
            }
            return (tokens, strings);
        }

        private static bool P47FxHasSeq(IReadOnlyList<string> tokens, params string[] seq)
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
                    return true;
            }
            return false;
        }

        private static CompilationUnitSyntax P47FxParseSingle(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P47FxResolveFile(relativePath))).GetCompilationUnitRoot();

        private static void P47FxAssertPythonProbe(string script, string label)
        {
            var repoRoot = Path.GetDirectoryName(P47FxResolveFile("README.md"));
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

        private static string P47FxResolveFile(string relativePath)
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

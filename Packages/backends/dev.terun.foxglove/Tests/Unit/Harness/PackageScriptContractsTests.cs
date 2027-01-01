// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Consolidated Harness contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class PackageScriptContractsTests
    {
        [Fact]
        public void DemoRuntimeScriptHardeningContracts()
        {
            foreach (var symbols in new[] { EditorR2fuSymbols, PlayerR2fuSymbols })
            {
                var p109Ctx = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Ros2ForUnityLocalFacadeContext.cs", symbols);
                var createNode = GetMethod(p109Ctx, "CreateNode");
                Assert.Contains(createNode.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => v.Identifier.ValueText == "normalizedName"
                        && v.Initializer?.Value is InvocationExpressionSyntax inv
                        && inv.Expression.ToString() == "NormalizeName"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].Expression.ToString() == "nodeName");
                Assert.Contains(createNode.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "_ros2Unity.CreateNode"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].Expression.ToString() == "normalizedName");
                Assert.Contains(createNode.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                    oc => oc.Type.ToString() == "LocalFacadeRos2Node"
                        && oc.ArgumentList != null
                        && oc.ArgumentList.Arguments.Count == 3
                        && oc.ArgumentList.Arguments[0].Expression.ToString() == "_ros2Unity"
                        && oc.ArgumentList.Arguments[1].Expression.ToString() == "ros2Node"
                        && oc.ArgumentList.Arguments[2].Expression.ToString() == "normalizedName");

                var p109Smoke = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Ros2ForUnityBidirectionalStringSmoke.cs", symbols);
                AssertNullGuard(p109Smoke, "_subscription");
                AssertNullGuard(p109Smoke, "_publisher");
                Assert.Contains(GetStringLiterals(p109Smoke),
                    s => s.Contains("Bidirectional string smoke endpoint creation failed:", StringComparison.Ordinal));
                AssertRunInBackgroundLease(p109Smoke);

                var p110Smoke = ParseCSharp(
                    "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/ROS2 For Unity External Adapter/Ros2ForUnityStringPublishSample.cs",
                    symbols);
                Assert.Contains(p110Smoke.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => m.Modifiers.Any(SyntaxKind.PublicKeyword) && m.Identifier.ValueText == "ConfigureForBatch");
                AssertExpressionBodiedPublicProperty(p110Smoke, "PublishedCount", "int", "_publishedCount");
                AssertExpressionBodiedPublicProperty(p110Smoke, "LastError", "string", "_lastError");
            }

            var p110Batch = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Ros2StringSmokeBatchAcceptance.cs", EditorR2fuSymbols);
            Assert.Contains(p110Batch.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_smoke.ConfigureForBatch");
            Assert.Contains(p110Batch.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Declaration.Type.ToString() == "bool"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_executorsStarted"));
            Assert.Contains(p110Batch.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is IdentifierNameSyntax id && id.Identifier.ValueText == "_executorsStarted");
            AssertRunInBackgroundLease(p110Batch);

            var p125 = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Ros2CdrTypedDecodeAcceptance.cs", EditorSymbols);
            Assert.Contains(p125.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "DateTime.UtcNow.ToString"
                    && inv.ArgumentList.Arguments.Count == 1
                    && IsStringLiteral(inv.ArgumentList.Arguments[0].Expression, "yyyyMMdd_HHmmss_fffffff'Z'"));

            var p127 = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/R2fuRealProjectSmoke.cs", EditorR2fuSymbols);
            var snapshots = p127.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(m => m.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && m.ReturnType.ToString() == "int"
                    && m.Identifier.ValueText == "SnapshotReceivedCount")
                .ToList();
            Assert.Equal(2, snapshots.Count);
            Assert.Contains(snapshots, m => HasLockedReturnField(m, "_receiveGate", "_receivedCount"));
            Assert.Contains(snapshots, m => HasLockedReturnField(m, "_receiveGate", "_received"));
            Assert.Contains(GetStringLiterals(p127),
                s => s.Contains("nativeNodeDiagnostic=<unavailable:ROS2Node.node field missing>", StringComparison.Ordinal));
            AssertRunInBackgroundLease(p127);

            var demo = ParseCSharp("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            Assert.Contains(demo.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Modifiers.Any(SyntaxKind.ConstKeyword)
                    && f.Declaration.Type.ToString() == "int"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "ClientPayloadPreviewBytes"
                        && v.Initializer?.Value is LiteralExpressionSyntax lit
                        && lit.Token.Value is 160));
            Assert.Contains(demo.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.AttributeLists.SelectMany(al => al.Attributes).Any(a => a.Name.ToString() == "SerializeField")
                    && f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Declaration.Type.ToString() == "GameObject"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_cube"));
            var tryInit = GetMethod(demo, "TryInitializeDemo");
            Assert.Equal("bool", tryInit.ReturnType.ToString());
            Assert.True(tryInit.Modifiers.Any(SyntaxKind.PrivateKeyword));
            Assert.Contains(tryInit.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Kind() == SyntaxKind.AddAssignmentExpression
                    && a.Left.ToString() == "manager.OnClientMessage"
                    && a.Right.ToString() == "OnClientMessageReceived");
            Assert.Contains(tryInit.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ownership.Add"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression is ParenthesizedLambdaExpressionSyntax lam
                    && lam.Body is AssignmentExpressionSyntax unsub
                    && unsub.Kind() == SyntaxKind.SubtractAssignmentExpression
                    && unsub.Left.ToString() == "manager.OnClientMessage"
                    && unsub.Right.ToString() == "OnClientMessageReceived");

            var resetPose = GetMethod(demo, "ResetPose");
            Assert.True(resetPose.Modifiers.Any(SyntaxKind.PrivateKeyword));
            Assert.Equal("ResetPoseResponse", resetPose.ReturnType.ToString());
            Assert.Single(resetPose.ParameterList.Parameters);
            Assert.Equal("ResetPoseRequest", resetPose.ParameterList.Parameters[0].Type?.ToString());
            Assert.Contains(resetPose.AttributeLists.SelectMany(al => al.Attributes),
                a => a.Name.ToString() == "TerunService");

            Assert.Contains(demo.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FormatPayloadPreview"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "payload");
            Assert.Contains(demo.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "WarnInvalidScaleOnce");
        }

        /// <summary>
        /// Verifies build_foxglove_c_win64.py keeps PDB opt-in and records copied artifacts,
        /// and draco_probe_encoder.cpp includes cmath and rejects non-finite XYZ values in code.
        /// </summary>
        [Fact]
        public void RemoteGatewayPdbOptInAndDracoNonFiniteContractsHold()
        {
            const string pyProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])
tree = ast.parse((repo / 'Scripts/remotegateway/build_foxglove_c_win64.py').read_text(encoding='utf-8'))

def const_str(node):
    return node.value if isinstance(node, ast.Constant) and isinstance(node.value, str) else None

top = {
    n.targets[0].id: n.value
    for n in tree.body
    if isinstance(n, ast.Assign) and len(n.targets) == 1 and isinstance(n.targets[0], ast.Name)
}
approved = top['APPROVED_ARTIFACTS']
assert isinstance(approved, ast.Tuple) and tuple(const_str(e) for e in approved.elts) == ('foxglove.dll', 'foxglove.dll.lib')
assert const_str(top['PDB_ARTIFACT']) == 'foxglove.pdb'

fns = {n.name: n for n in tree.body if isinstance(n, ast.FunctionDef)}
sel = fns['selected_artifacts']
assert len(sel.args.args) == 1 and sel.args.args[0].arg == 'include_pdb'
assert sel.args.args[0].annotation is not None and ast.unparse(sel.args.args[0].annotation) == 'bool'

parse_args = fns['parse_args']
assert any(
    isinstance(n, ast.Call) and ast.unparse(n.func) == 'parser.add_argument'
    and n.args and const_str(n.args[0]) == '--include-pdb'
    for n in ast.walk(parse_args)
)

write_manifest = fns['write_manifest']
assert any(
    isinstance(d, ast.Dict)
    and any(const_str(k) == 'artifacts' and isinstance(v, ast.Name) and v.id == 'artifacts'
            for k, v in zip(d.keys, d.values))
    for d in ast.walk(write_manifest)
)
print('OK')
";
            var repoRoot = Path.GetDirectoryName(ResolveFile("README.md"));
            var (exitCode, stdout, stderr) = RunPythonProbe(pyProbe, repoRoot);
            Assert.True(exitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"RemoteGateway PDB opt-in probe failed (exit={exitCode}): stdout={stdout} stderr={stderr}");

            var cppSource = File.ReadAllText(ResolveFile("Scripts/native/draco_probe/draco_probe_encoder.cpp"));
            var (tokens, strings, directives) = LexCpp(cppSource);
            Assert.Contains(directives, d => d == "#include <cmath>");
            var expectedSequence = new[] { "std", "::", "isfinite", "(", "xyz", "[", "i", "]", ")" };
            Assert.True(ContainsTokenSequence(tokens, expectedSequence),
                "Missing std::isfinite(xyz[i]) token sequence in draco_probe_encoder.cpp");
            Assert.Contains(strings, s => s.Contains("non-finite XYZ value", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies the Humble runtime validation text cache, runtime csproj compilation entries,
        /// and the SHA-256 pin for the companion Python AST contract suite.
        /// </summary>
        [Fact]
        public void CacheCsprojEntriesAndPythonPinHold()
        {
            using var sha = SHA256.Create();
            foreach (var (relativePath, expectedHash) in PinnedScriptContractTests)
            {
                var scriptPath = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
                var normalizedBytes = Encoding.UTF8.GetBytes(File.ReadAllText(scriptPath, Encoding.UTF8).Replace("\r\n", "\n"));
                var actualHash = BitConverter.ToString(sha.ComputeHash(normalizedBytes)).Replace("-", string.Empty).ToLowerInvariant();
                Assert.Equal(expectedHash, actualHash);
            }
        }

        [Fact]
        public void CursorBridgeRenderLoopRateAndDomContractsHold()
        {
            var helperTokens = McapTimelineTokenizeTs(McapTimelineReadText("Tools/foxglove-extensions/unity-cursor-bridge/src/helpers.ts"));
            Assert.True(McapTimelineHasTokenSequence(helperTokens, "export", "const", "DEFAULT_MAX_HZ", "=", "60", ";"));

            var domTokens = McapTimelineTokenizeTs(McapTimelineReadText("Tools/foxglove-extensions/unity-cursor-bridge/src/panel_dom.ts"));
            Assert.True(McapTimelineHasTokenSequence(domTokens, "export", "function", "buildPanelDom"));

            var panelSource = McapTimelineReadText("Tools/foxglove-extensions/unity-cursor-bridge/src/panel.ts");
            var panelTokens = McapTimelineTokenizeTs(panelSource);
            Assert.True(McapTimelineHasTokenSequence(panelTokens, "let", "minIntervalMs", "=", "1000", "/", "state", ".", "maxHz", ";"));
            var maxHzHandlerTokens = McapTimelineSliceTsBlockTokens(
                panelTokens, "panel", ".", "maxHzInput", ".", "addEventListener", "(", "<str>", ",");
            Assert.True(McapTimelineHasNonDeclarationTokenSequence(
                maxHzHandlerTokens, "minIntervalMs", "=", "1000", "/", "state", ".", "maxHz", ";"));

            var renderTokens = McapTimelineSliceTsBlockTokens(panelTokens, "context", ".", "onRender", "=");
            Assert.True(McapTimelineHasTokenSequence(renderTokens, "panel", ".", "replayTime", ".", "textContent", "="));
            Assert.True(McapTimelineHasTokenSequence(
                renderTokens,
                "shouldSendCursor", "(",
                "state", ".", "enabled", ",",
                "currentTime", ",",
                "lastCursorSec", ",",
                "lastCursorNsec", ",",
                "lastSentAtMs", ",",
                "nowMs", ",",
                "minIntervalMs", ",",
                "renderState", ".", "didSeek", "===", "true",
                ")"));
        }

        [Fact]
        public void ProjectWiringContract()
        {
            AssertPythonRegressionPinnedAndRegistered(ScriptContractTestPath_S32, ScriptContractTestModule, ScriptContractTestSha256);
        }

        private static readonly string[] EditorR2fuSymbols = { "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };

        private static readonly string[] PlayerR2fuSymbols = { "UNITY_STANDALONE_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };

        private static readonly string[] EditorSymbols = { "UNITY_EDITOR", "UNITY_EDITOR_WIN" };

        private static void AssertNullGuard(SyntaxNode root, string fieldName)
        {
            Assert.Contains(root.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax b
                    && b.Kind() == SyntaxKind.EqualsExpression
                    && b.Left.ToString() == fieldName
                    && b.Right.Kind() == SyntaxKind.NullLiteralExpression);
        }

        private static void AssertRunInBackgroundLease(SyntaxNode root)
        {
            Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RunInBackgroundLease.Acquire");
            Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_runInBackgroundLease.Release"
                    && inv.ArgumentList.Arguments.Count == 0);
        }

        private static void AssertExpressionBodiedPublicProperty(SyntaxNode root, string propName, string typeName, string fieldName)
        {
            Assert.Contains(root.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && p.Type.ToString() == typeName
                    && p.Identifier.ValueText == propName
                    && p.ExpressionBody?.Expression.ToString() == fieldName);
        }

        private static bool HasLockedReturnField(MethodDeclarationSyntax method, string gateName, string fieldName)
            => method.DescendantNodes().OfType<LockStatementSyntax>()
                .Any(lk => lk.Expression.ToString() == gateName
                    && lk.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                        .Any(ret => ret.Expression?.ToString() == fieldName));

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == name);
            Assert.NotNull(method);
            return method!;
        }

        private static IEnumerable<string> GetStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText);

        private static bool IsStringLiteral(ExpressionSyntax expression, string expected)
            => expression is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == expected;

        private static SyntaxNode ParseCSharp(string relativePath, string[] preprocessorSymbols = null)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var options = preprocessorSymbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }

        private static bool ContainsTokenSequence(IReadOnlyList<string> tokens, IReadOnlyList<string> sequence)
        {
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

        private static (List<string> Tokens, List<string> Strings, List<string> Directives) LexCpp(string source)
        {
            var tokens = new List<string>();
            var strings = new List<string>();
            var directives = new List<string>();
            var i = 0;
            var atLineStart = true;
            while (i < source.Length)
            {
                var ch = source[i];
                if (ch == '\r' || ch == '\n')
                {
                    atLineStart = true;
                    i++;
                    continue;
                }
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
                if (atLineStart && ch == '#')
                {
                    var start = i;
                    while (i < source.Length && source[i] != '\r' && source[i] != '\n')
                        i++;
                    directives.Add(source.Substring(start, i - start).Trim());
                    atLineStart = false;
                    continue;
                }
                atLineStart = false;
                if (ch == '"')
                {
                    i++;
                    var sb = new StringBuilder();
                    while (i < source.Length && source[i] != '"')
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
                    strings.Add(sb.ToString());
                    continue;
                }
                if (ch == ':' && i + 1 < source.Length && source[i + 1] == ':')
                {
                    tokens.Add("::");
                    i += 2;
                    continue;
                }
                if (char.IsLetter(ch) || ch == '_')
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_'))
                        i++;
                    tokens.Add(source.Substring(start, i - start));
                    continue;
                }
                tokens.Add(ch.ToString());
                i++;
            }

            return (tokens, strings, directives);
        }

        private static (int ExitCode, string Stdout, string Stderr) RunPythonProbe(string script, string repoRoot)
        {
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
            return (proc.ExitCode, stdout, stderr);
        }

        private static string ResolveFile(string relativePath)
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

        private static readonly (string Path, string Sha256)[] PinnedScriptContractTests =
        {
            (
                "Scripts/smoke/ros2/regression_checks/test_r2fu_build_script_contracts.py",
                "2592732c5b58a3dd25338b2e23b8384b9fe1f8bc5d0f6f39b64d8af7c31e2887"
            ),
            (
                "Scripts/smoke/ros2/regression_checks/test_r2fu_smoke_script_contracts.py",
                "76ad34c786cf2827522e180f696f88942f38bca93af34bb192ac1bf6df1d237f"
            ),
        };

        private static string RepoRoot
        {
            get
            {
                var dir = AppContext.BaseDirectory;
                while (!string.IsNullOrEmpty(dir))
                {
                    if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                        return dir;
                    dir = Path.GetDirectoryName(dir);
                }
                throw new DirectoryNotFoundException("Could not locate repository root.");
            }
        }

        private static readonly string McapTimelineRepoRoot = McapTimelineFindRepoRoot();

        private static bool McapTimelineHasNonDeclarationTokenSequence(IReadOnlyList<string> tokens, params string[] expected)
        {
            for (var i = 0; i <= tokens.Count - expected.Length; i++)
            {
                if (i > 0 && (string.Equals(tokens[i - 1], "let", StringComparison.Ordinal)
                    || string.Equals(tokens[i - 1], "const", StringComparison.Ordinal)
                    || string.Equals(tokens[i - 1], "var", StringComparison.Ordinal)))
                    continue;
                var matched = true;
                for (var j = 0; j < expected.Length; j++)
                {
                    if (!string.Equals(tokens[i + j], expected[j], StringComparison.Ordinal))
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

        private static bool McapTimelineHasTokenSequence(IReadOnlyList<string> tokens, params string[] expected)
        {
            for (var i = 0; i <= tokens.Count - expected.Length; i++)
            {
                var matched = true;
                for (var j = 0; j < expected.Length; j++)
                {
                    if (!string.Equals(tokens[i + j], expected[j], StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched)
                    return true;
                if (expected.Length > 0 && expected[^1] == ")")
                {
                    var withTrailingComma = expected.Take(expected.Length - 1).Concat(new[] { ",", ")" }).ToArray();
                    if (i <= tokens.Count - withTrailingComma.Length)
                    {
                        var commaMatched = true;
                        for (var j = 0; j < withTrailingComma.Length; j++)
                        {
                            if (!string.Equals(tokens[i + j], withTrailingComma[j], StringComparison.Ordinal))
                            {
                                commaMatched = false;
                                break;
                            }
                        }
                        if (commaMatched)
                            return true;
                    }
                }
            }
            return false;
        }

        private static List<string> McapTimelineTokenizeTs(string source)
        {
            var tokens = new List<string>();
            var i = 0;
            while (i < source.Length)
            {
                var ch = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';
                if (char.IsWhiteSpace(ch)) { i++; continue; }
                if (ch == '/' && next == '/')
                {
                    while (i < source.Length && source[i] != '\n') i++;
                    continue;
                }
                if (ch == '/' && next == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                    i += 2;
                    continue;
                }
                if (ch == '"' || ch == '\'' || ch == '`')
                {
                    var quote = ch;
                    i++;
                    while (i < source.Length && source[i] != quote)
                    {
                        if (source[i] == '\\') i++;
                        i++;
                    }
                    i++;
                    tokens.Add("<str>");
                    continue;
                }
                if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '$')
                {
                    var start = i;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_' || source[i] == '$')) i++;
                    tokens.Add(source.Substring(start, i - start));
                    continue;
                }
                if (i + 2 < source.Length && source.Substring(i, 3) == "===")
                {
                    tokens.Add("===");
                    i += 3;
                    continue;
                }
                tokens.Add(ch.ToString());
                i++;
            }
            return tokens;
        }

        private static List<string> McapTimelineSliceTsBlockTokens(IReadOnlyList<string> tokens, params string[] marker)
        {
            var start = -1;
            for (var i = 0; i <= tokens.Count - marker.Length; i++)
            {
                var matched = true;
                for (var j = 0; j < marker.Length; j++)
                {
                    if (!string.Equals(tokens[i + j], marker[j], StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched) { start = i + marker.Length; break; }
            }
            Assert.True(start >= 0, "Missing TypeScript marker: " + string.Concat(marker));
            var open = -1;
            for (var i = start; i < tokens.Count; i++)
            {
                if (tokens[i] == "{") { open = i; break; }
            }
            Assert.True(open >= 0, "Missing opening brace after: " + string.Concat(marker));
            var depth = 0;
            for (var i = open; i < tokens.Count; i++)
            {
                if (tokens[i] == "{") depth++;
                else if (tokens[i] == "}")
                {
                    depth--;
                    if (depth == 0)
                        return tokens.Skip(open).Take(i - open + 1).ToList();
                }
            }
            throw new InvalidOperationException("Unclosed TypeScript block after: " + string.Concat(marker));
        }

        private static string McapTimelineReadText(string relativePath)
        {
            var full = Path.Combine(McapTimelineRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string McapTimelineFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || File.Exists(Path.Combine(dir.FullName, ".git"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private const string ScriptContractTestPath_S32 = "Scripts/smoke/ros2/regression_checks/test_rviz_and_r2fu_script_contracts.py";

        private const string ScriptContractTestModule = "Scripts.smoke.ros2.regression_checks.test_rviz_and_r2fu_script_contracts";

        private const string ScriptContractTestSha256 = "d73ebc8af8e933f14f7cc063b7224afc4a7de4bae3904aecfd4480ec6983c125";

        private static void AssertPythonRegressionPinnedAndRegistered(string relativePath, string moduleName, string expectedLfSha256)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing pinned Python regression test: " + relativePath);
            var raw = File.ReadAllBytes(fullPath);
            var normalized = new List<byte>(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '\r' && i + 1 < raw.Length && raw[i + 1] == '\n')
                    continue;
                normalized.Add(raw[i]);
            }
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized.ToArray())).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(expectedLfSha256, actual);

            var invPath = Path.Combine(TestSources.RepoRoot, "Scripts", "release", "regression_inventory.py");
            Assert.True(File.Exists(invPath), "Missing regression inventory file.");
            var inPortableLane = false;
            var registered = false;
            var expectedEntry = "\"" + moduleName + "\",";
            foreach (var rawLine in File.ReadAllLines(invPath))
            {
                var trimmed = rawLine.Trim();
                if (trimmed == "\"portable-regression-tooling\": (")
                {
                    inPortableLane = true;
                    continue;
                }
                if (!inPortableLane)
                    continue;
                if (trimmed == "),")
                    break;
                if (trimmed == expectedEntry)
                    registered = true;
            }
            Assert.True(registered, $"Module {moduleName} must remain registered in portable-regression-tooling lane.");
        }
    }
}

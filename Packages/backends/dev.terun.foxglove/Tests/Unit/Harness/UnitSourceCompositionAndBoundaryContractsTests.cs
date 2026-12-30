// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, Python AST, and TypeScript token contracts for source composition, Terun catalog, manager boundary stubs, and camera replay suppression.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for decomposed Python/C# source composition, Terun
    /// subscription catalog wiring, Manager boundary compile-stub parity, RemoteGateway
    /// channel publish shape, and FoxglovePublisherBase replay suppression.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class UnitSourceCompositionAndBoundaryContractsTests
    {
        /// <summary>
        /// Verifies split Python facades/sections, MessagePackInputDispatchEmitter composition,
        /// FoxgloveRuntime member order, and Ros2ForUnitySubscriptionHub split methods.
        /// </summary>
        [Fact]
        public void SplitPythonAndDecomposedCsharpSourceCompositionContractsHold()
        {
            const string pyProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])

def defs_in(paths):
    funcs, classes, assigns, strs = set(), set(), set(), set()
    for p in paths:
        tree = ast.parse(p.read_text(encoding='utf-8'))
        for n in ast.walk(tree):
            if isinstance(n, ast.FunctionDef):
                funcs.add(n.name)
            elif isinstance(n, ast.ClassDef):
                classes.add(n.name)
            elif isinstance(n, ast.Name):
                assigns.add(n.id)
            elif isinstance(n, ast.Constant) and isinstance(n.value, str):
                strs.add(n.value)
    return funcs, classes, assigns, strs

cdr_f, _, _, _ = defs_in(sorted((repo / 'Scripts/schema/generate_ros2_cdr_serializers').glob('*.py')))
for fn in ('capacity_hint_for_schema', 'writer_for_field', 'generate_serializers'):
    assert fn in cdr_f, f'Missing CDR function {fn}'

_, st_c, _, _ = defs_in([repo / 'Scripts/schema/regression_checks/test_schema_tooling/schema_tests.py'])
assert 'SchemaToolingTests' in st_c

_, _, conf_n, _ = defs_in([repo / 'Scripts/mcap/conformance/run_phase121_conformance.py'] + sorted((repo / 'Scripts/mcap/conformance/run_phase121_conformance').glob('*.py')) if (repo / 'Scripts/mcap/conformance/run_phase121_conformance').exists() else [repo / 'Scripts/mcap/conformance/run_phase121_conformance.py'])
assert 'OFFICIAL_REPOSITORY_URL' in conf_n

for stem in ('phase128_rviz2_acceptance', 'phase129_pointcloud2_acceptance', 'phase130_markerarray_acceptance'):
    d = repo / 'Scripts/smoke/ros2' / stem
    paths = [repo / 'Scripts/smoke/ros2' / f'{stem}.py'] + (sorted(d.glob('*.py')) if d.exists() else [])
    _, _, names, strs = defs_in(paths)
    assert 'pixi' in names or any('pixi' in s for s in strs), f'Missing pixi in {stem}'

d131 = repo / 'Scripts/smoke/ros2/phase131_standard_visualization_acceptance'
p131 = [repo / 'Scripts/smoke/ros2/phase131_standard_visualization_acceptance.py'] + (sorted(d131.glob('*.py')) if d131.exists() else [])
assert '_ros2_windows_env' in '\n'.join(p.read_text(encoding='utf-8') for p in p131)

d_env = repo / 'Scripts/smoke/ros2/_ros2_windows_env'
env_paths = [repo / 'Scripts/smoke/ros2/_ros2_windows_env.py'] + (sorted(d_env.glob('*.py')) if d_env.exists() else [])
env_f, _, _, _ = defs_in(env_paths)
assert 'ros2_opt_bin_paths' in env_f
print('OK')
";
            P49CmpAssertPythonProbe(pyProbe, "split Python facade/section AST contract");

            var sensorOpt = P49CmpParseSingle(
                "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/Harness/SensorRos2OptimizationTests.cs");
            var sensorLits = sensorOpt.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("Scripts/schema/generate_ros2_cdr_serializers/generation_helpers.py", sensorLits);
            Assert.Contains("Scripts/schema/generate_ros2_cdr_serializers/serialization.py", sensorLits);

            var mpEmitterFacade = P49CmpParseSingle(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/MessagePackInputDispatchEmitter.cs");
            var mpTrivia = string.Join("\n", mpEmitterFacade.DescendantTrivia().Select(t => t.ToFullString()));
            foreach (var section in new[]
                     {
                         "MessagePackInputDispatchEmitter.Core.cs",
                         "MessagePackInputDispatchEmitter.Readers.cs",
                         "MessagePackInputDispatchEmitter.Shapes.cs",
                     })
            {
                Assert.True(mpTrivia.IndexOf(section, StringComparison.Ordinal) >= 0, "Missing section reference: " + section);
                Assert.True(File.Exists(P49CmpResolveFile(
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/Decomposed/MessagePackInputDispatchEmitter/" + section)));
            }
            var mpSectionTrees = new[]
            {
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/MessagePackInputDispatchEmitter.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/Decomposed/MessagePackInputDispatchEmitter/MessagePackInputDispatchEmitter.Core.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/Decomposed/MessagePackInputDispatchEmitter/MessagePackInputDispatchEmitter.Readers.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/Decomposed/MessagePackInputDispatchEmitter/MessagePackInputDispatchEmitter.Shapes.cs",
            }.Select(p => P49CmpParseSingle(p)).ToList();
            var mpAllLits = mpSectionTrees
                .SelectMany(t => t.DescendantTokens())
                .Where(tok => tok.IsKind(SyntaxKind.StringLiteralToken) || tok.IsKind(SyntaxKind.InterpolatedStringTextToken))
                .Select(tok => tok.ValueText)
                .ToList();
            Assert.Contains(mpAllLits, s => s.IndexOf("IFoxgloveTransactionalInputSource", StringComparison.Ordinal) >= 0);
            Assert.Contains(mpAllLits, s => s.IndexOf("FoxgloveMsgPackReader", StringComparison.Ordinal) >= 0);

            var runtimeLifecycle = P49CmpParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.Lifecycle.cs");
            var runtimeCore = P49CmpParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.cs");
            Assert.Contains(runtimeLifecycle.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Modifiers.Any(SyntaxKind.PublicKeyword) && m.Identifier.ValueText == "Start");
            Assert.Contains(runtimeCore.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Modifiers.Any(SyntaxKind.InternalKeyword)
                     && c.Modifiers.Any(SyntaxKind.StaticKeyword)
                     && c.Identifier.ValueText == "ClientEventGenerationGate");

            var subHubScanning = P49CmpParseSingle(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/Decomposed/TerunRos2SubscriptionHub/TerunRos2SubscriptionHub.Scanning.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                "UNITY_EDITOR_WIN");
            Assert.Contains(subHubScanning.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && m.ReturnType.ToString() == "void"
                     && m.Identifier.ValueText == "ScanAndReconcile"
                     && m.ParameterList.Parameters.Count == 0);
        }

        /// <summary>
        /// Verifies Terun publish panel catalog field checks, Manager subscription catalog snapshot
        /// handling, Manager boundary ClientEvent/interface parity, RemoteGateway Publish shape, and
        /// FoxglovePublisherBase.IsReplaySuppressed.
        /// </summary>
        [Fact]
        public void TerunCatalogManagerBoundaryGatewayAndPublisherReplayContractsHold()
        {
            EnforceTerunPublishPanelCatalogFieldTypes();
            EnforceTerunManagerSubscriptionCatalogSnapshot();

            var prodEvents = P49CmpParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.ClientEvents.cs");
            var stubEvents = P49CmpParseSingle(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/Fixtures/ManagerProductionBoundaryCompileStubs.cs",
                "MANAGER_PRODUCTION_BOUNDARY");
            var expectedClientEventFields = new HashSet<string>(StringComparer.Ordinal)
            {
                "public readonly ulong Generation",
                "public readonly uint ClientId",
                "public readonly uint ChannelId",
                "public readonly string Topic",
                "public readonly string Encoding",
                "public readonly byte[] Payload",
                "public readonly bool IsConnect",
                "public readonly bool IsMessage",
            };
            var expectedClientEventCtor =
                "private ClientEvent(ulong generation, uint clientId, uint channelId, string topic, string encoding, byte[] payload, bool isConnect, bool isMessage)";
            var expectedClientEventFactories = new HashSet<string>(StringComparer.Ordinal)
            {
                "public static ClientEvent Connect(uint clientId)",
                "public static ClientEvent Connect(ulong generation, uint clientId)",
                "public static ClientEvent Disconnect(uint clientId)",
                "public static ClientEvent Disconnect(ulong generation, uint clientId)",
                "public static ClientEvent Message(uint clientId, uint channelId, string topic, string encoding, byte[] payload)",
                "public static ClientEvent Message(ulong generation, uint clientId, uint channelId, string topic, string encoding, byte[] payload)",
            };
            foreach (var root in new[] { prodEvents, stubEvents })
            {
                var st = root.DescendantNodes().OfType<StructDeclarationSyntax>()
                    .Single(s => s.Identifier.ValueText == "ClientEvent");
                Assert.Equal(
                    new[] { "internal", "readonly" },
                    st.Modifiers.Select(m => m.Text).ToArray());

                var actualFields = st.Members.OfType<FieldDeclarationSyntax>()
                    .SelectMany(f => f.Declaration.Variables.Select(v =>
                        string.Join(" ", f.Modifiers.Select(m => m.Text))
                        + " " + f.Declaration.Type.ToString()
                        + " " + v.Identifier.ValueText))
                    .ToHashSet(StringComparer.Ordinal);
                Assert.Equal(expectedClientEventFields, actualFields);

                var ctors = st.Members.OfType<ConstructorDeclarationSyntax>()
                    .Select(c =>
                        string.Join(" ", c.Modifiers.Select(m => m.Text))
                        + " " + c.Identifier.ValueText
                        + "(" + string.Join(", ", c.ParameterList.Parameters.Select(p =>
                            (p.Modifiers.Count > 0 ? string.Join(" ", p.Modifiers.Select(m => m.Text)) + " " : string.Empty)
                            + p.Type?.ToString() + " " + p.Identifier.ValueText)) + ")")
                    .ToList();
                Assert.Equal(new[] { expectedClientEventCtor }, ctors);

                var actualFactories = st.Members.OfType<MethodDeclarationSyntax>()
                    .Select(m =>
                        string.Join(" ", m.Modifiers.Select(mod => mod.Text))
                        + " " + m.ReturnType.ToString()
                        + " " + m.Identifier.ValueText
                        + "(" + string.Join(", ", m.ParameterList.Parameters.Select(p =>
                            (p.Modifiers.Count > 0 ? string.Join(" ", p.Modifiers.Select(mod => mod.Text)) + " " : string.Empty)
                            + p.Type?.ToString() + " " + p.Identifier.ValueText)) + ")")
                    .ToHashSet(StringComparer.Ordinal);
                Assert.Equal(expectedClientEventFactories, actualFactories);
            }

            var gatewayReg = P49CmpParseSingle(
                "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/RemoteGatewayChannelRegistry.cs");
            var gatewayPublish = gatewayReg.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Publish");
            Assert.DoesNotContain(gatewayPublish.DescendantNodes().OfType<ImplicitArrayCreationExpressionSyntax>(),
                arr => arr.Initializer.Expressions.Count == 1
                       && arr.Initializer.Expressions[0].ToString() == "logTimeNs");

            var pubBase = P49CmpParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var replayProp = pubBase.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == "IsReplaySuppressed");
            Assert.True(replayProp.Modifiers.Any(SyntaxKind.ProtectedKeyword));
            Assert.Equal("bool", replayProp.Type.ToString());
            Assert.Contains(replayProp.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "_replaySuppressed");
            Assert.Contains(replayProp.DescendantNodes().OfType<MemberBindingExpressionSyntax>(),
                m => m.Name.Identifier.ValueText == "SuppressLivePublishersForReplay");
        }

        internal static void EnforceTerunPublishPanelCatalogFieldTypes()
        {
            var panelTokens = P49CmpLexTs("Tools/foxglove-extensions/terun-publish-panel/src/index.ts");
            Assert.True(P49CmpHasSeq(panelTokens, "typeof", "contract", ".", "flow", "=", "=", "=", "\"string\""));
            Assert.True(P49CmpHasSeq(panelTokens, "typeof", "contract", ".", "hz", "=", "=", "=", "\"number\""));
            Assert.True(P49CmpHasSeq(panelTokens, "typeof", "contract", ".", "isStream", "=", "=", "=", "\"boolean\""));
        }

        internal static void EnforceTerunManagerSubscriptionCatalogSnapshot()
        {
            var catalogSource = P49CmpParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunSubscriptionCatalog.cs");
            var handler = catalogSource.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "HandleTerunSubscriptionCatalogRequest");
            Assert.Contains(handler.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "subscriptionPolicy"
                     && v.Initializer?.Value.ToString() == "ActiveTerunSubscriptionSessionPolicy");
            Assert.Contains(handler.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LogicalAndExpression)
                     && b.Left.ToString() == "subscriptionPolicy.SubscriptionsEnabled"
                     && b.Right.ToString() == "IsTerunInboundAuthorized");
            var memberAccesses = handler.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Select(m => m.ToString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("subscriptionPolicy.WebSocketEncoding", memberAccesses);
            Assert.Contains("subscriptionPolicy.DefaultProvider.Value", memberAccesses);
            Assert.Contains("subscriptionPolicy.TransportAdmissionRateLimitHz", memberAccesses);
        }

        private static List<string> P49CmpLexTs(string relativePath)
        {
            var source = File.ReadAllText(P49CmpResolveFile(relativePath));
            var tokens = new List<string>();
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
                    tokens.Add("\"" + sb + "\"");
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
                    tokens.Add("\"" + sb + "\"");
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
            return tokens;
        }

        private static bool P49CmpHasSeq(IReadOnlyList<string> tokens, params string[] seq)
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

        private static CompilationUnitSyntax P49CmpParseSingle(string relativePath, params string[] symbols)
        {
            var options = symbols != null && symbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(symbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(File.ReadAllText(P49CmpResolveFile(relativePath)), options)
                .GetCompilationUnitRoot();
        }

        private static void P49CmpAssertPythonProbe(string script, string label)
        {
            var repoRoot = Path.GetDirectoryName(P49CmpResolveFile("README.md"));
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

        private static string P49CmpResolveFile(string relativePath)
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

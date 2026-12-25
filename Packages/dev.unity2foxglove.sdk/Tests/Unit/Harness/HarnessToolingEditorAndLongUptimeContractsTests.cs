// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, XML, Bash/TypeScript token, and Python AST contracts for harness review tooling, editor emitters, MCAP reader ownership, and R2FU long-uptime timers.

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
    /// Verifies structural contracts for ROS2 bridge launch validation, conformance runner stderr
    /// handling, Roslyn package pinning, editor/sample review invariants, MCAP reader ownership,
    /// and R2FU native scan/cooldown timing.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class HarnessToolingEditorAndLongUptimeContractsTests
    {
        /// <summary>
        /// Verifies proto channel doc/allocation, bridge launch script argument validation,
        /// Roslyn 4.2.0 pin and test-surface props, TypeScript conformance stderr throwing,
        /// and Unity package validator FullDemo asset rules.
        /// </summary>
        [Fact]
        public void BridgeScriptConformanceRunnersAndPackageToolingContractsHold()
        {
            var protoChannel = P49HrnParseSingle(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Channels/FoxgloveProtoChannel.cs");
            var protoTrivia = string.Join("\n", protoChannel.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.True(protoTrivia.IndexOf("allocates once per call", StringComparison.Ordinal) >= 0);

            var bashTokens = P49HrnLexBash(
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/scripts/run_bridge_sample.sh");
            Assert.Contains(bashTokens, t => t.IndexOf("PORT must be a number between 1 and 65535.", StringComparison.Ordinal) >= 0);
            Assert.Contains(bashTokens, t => t.IndexOf("10#$PORT", StringComparison.Ordinal) >= 0);
            Assert.Contains(bashTokens, t => t.IndexOf("PAYLOAD_FORMAT must be one of", StringComparison.Ordinal) >= 0);
            Assert.Contains(bashTokens, t => t == "cdr-with-encapsulation|cdr-body-only)");

            var sgDoc = XDocument.Load(P49HrnResolveFile(
                "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/FoxgloveLogSourceGenerator.csproj"));
            Assert.Contains(sgDoc.Descendants(),
                e => e.Name.LocalName == "PackageReference"
                     && e.Attribute("Include")?.Value == "Microsoft.CodeAnalysis.CSharp"
                     && e.Attribute("Version")?.Value == "4.2.0");
            Assert.Contains(sgDoc.DescendantNodes().OfType<XComment>(),
                c => c.Value.IndexOf("4.2.0 is the tested package pin", StringComparison.Ordinal) >= 0);

            var testSurfaceDoc = XDocument.Load(P49HrnResolveFile(
                "Packages/dev.unity2foxglove.sdk/Tests/FoxgloveSdk.TestSurface.props"));
            Assert.Contains(testSurfaceDoc.Descendants().Attributes(),
                a => a.Value.Replace('\\', '/').EndsWith("Editor/SourceGenerators/src/**/*.cs", StringComparison.Ordinal));

            var streamedTs = P49HrnLexTs("Scripts/mcap/conformance/csharp-runners/CsharpStreamedReaderTestRunner.ts");
            Assert.True(P49HrnHasThrowErrorWithTemplate(streamedTs, "C# streamed reader runner wrote to stderr"));
            var writerTs = P49HrnLexTs("Scripts/mcap/conformance/csharp-runners/CsharpWriterTestRunner.ts");
            Assert.True(P49HrnHasThrowErrorWithTemplate(writerTs, "C# writer runner wrote to stderr"));

            var cursorPanelTs = P49HrnLexTs("Tools/foxglove-extensions/unity-cursor-bridge/src/panel.ts");
            Assert.True(P49HrnHasSeq(cursorPanelTs, "context", ".", "onRender", "="));

            const string pkgProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])
tree = ast.parse((repo / 'Scripts/package/validate_unity_package/asset_contracts.py').read_text(encoding='utf-8'))
required_full_elems = None
all_strs = set()
for n in ast.walk(tree):
    if isinstance(n, ast.Assign):
        for t in n.targets:
            if isinstance(t, ast.Name) and t.id == 'required_full' and isinstance(n.value, ast.List):
                required_full_elems = [ast.unparse(e) for e in n.value.elts]
    if isinstance(n, ast.Constant) and isinstance(n.value, str):
        all_strs.add(n.value)
assert required_full_elems is not None, 'Missing required_full list'
assert not any('InputSystem_Actions.inputactions' in e for e in required_full_elems)
assert 'FullDemo avoids project-level input action assets' in all_strs
print('OK')
";
            P49HrnAssertPythonProbe(pkgProbe, "validate_unity_package asset_contracts AST contract");
        }

        /// <summary>
        /// Verifies Manager inspector transport-none warning, camera health test anchor,
        /// service descriptor volatile publication, demo UTF-8 preview backoff, manifest retry,
        /// MCAP reader ownership, Lyrical shutdown scoping, and R2FU long-uptime scan/cooldown timing.
        /// </summary>
        [Fact]
        public void EditorReviewMcapOwnershipAndLongUptimeContractsHold()
        {
            var mgrEditor = P49HrnParseSingle(
                "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var drawTransport = mgrEditor.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "DrawTransportModeProperty");
            Assert.Contains(drawTransport.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "noneValue"
                     && v.Initializer?.Value.ToString() == "(int)FoxgloveTransportMode.None");
            var transportLits = drawTransport.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToList();
            Assert.Contains(transportLits,
                s => s.IndexOf("Transport mode is serialized as None while Foxglove WebSocket output is enabled.", StringComparison.Ordinal) >= 0
                     && s.IndexOf("Select Web Socket or Secure Web Socket.", StringComparison.Ordinal) >= 0);

            var camHealthTests = P49HrnParseSingle(
                "Packages/dev.unity2foxglove.sdk/Tests/Unit/Sensors/CameraPipelineHealthPolicyTests.cs");
            Assert.Contains(camHealthTests.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text"
                       && inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "relativePath");

            var svcEmitter = P49HrnParseSingle(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxServiceSourceEmitter/FoxServiceSourceEmitter.cs");
            Assert.Contains(svcEmitter.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                     && l.Token.ValueText.IndexOf(
                         "private volatile global::System.Collections.Generic.IReadOnlyList<global::Unity.FoxgloveSDK.Components.FoxgloveGeneratedServiceDescriptor> __foxgloveServices;",
                         StringComparison.Ordinal) >= 0);

            var demoSetup = P49HrnParseSingle(
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            Assert.Contains(demoSetup.DescendantNodes().OfType<WhileStatementSyntax>(),
                w => w.Condition.ToString() == "count > 0 && (payload[count] & 0xC0) == 0x80");

            var manifestWriter = P49HrnParseSingle(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestWriter.cs");
            var replaceFile = manifestWriter.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "ReplaceFile");
            var firstMove = replaceFile.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(inv => inv.Expression.ToString() == "File.Move");
            Assert.True(firstMove.Ancestors().Any(a => a is TryStatementSyntax));

            var mcapReader = P49HrnParseSingle(
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Reader/McapReader.cs");
            var mcapReaderCls = mcapReader.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "McapReader");
            Assert.True(mcapReaderCls.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.NotNull(mcapReaderCls.BaseList);
            Assert.Contains(mcapReaderCls.BaseList.Types, t => t.Type.ToString() == "IDisposable");
            var readerTrivia = string.Join("\n", mcapReader.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.True(readerTrivia.IndexOf("reader borrows the supplied stream", StringComparison.Ordinal) >= 0);

            var lyricalVal = P49HrnParseSingle(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase163_32Validation.cs");
            Assert.Contains(lyricalVal.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "completeShutdown"
                     && v.Initializer?.Value is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == "ExtractCSharpMethod"
                     && inv.ArgumentList.Arguments.Count == 2
                     && inv.ArgumentList.Arguments[0].Expression.ToString() == "runtime"
                     && inv.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax lit
                     && lit.Token.ValueText == "CompleteShutdownShared");
            Assert.Contains(lyricalVal.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "completeShutdown.Contains"
                       && inv.ArgumentList.Arguments.Count >= 1
                       && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                       && lit.Token.ValueText == "CompleteNativeShutdownLocked();");

            var imuBridge = P49HrnParseSingle(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityImuNativeBridge.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var imuUpdate = imuBridge.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Update");
            var imuCalls = imuUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            var imuScan = imuCalls.Single(c => c.Expression.ToString().EndsWith("TryAdvance", StringComparison.Ordinal));
            var imuRefresh = imuCalls.Single(c => c.Expression.ToString() == "RefreshBindings");
            Assert.True(imuCalls.Any(c =>
                c.Expression.ToString() == "EnsureRos2UnityReady"
                && c.SpanStart > imuScan.SpanStart
                && c.SpanStart < imuRefresh.SpanStart));

            Assert.True(File.Exists(P49HrnResolveFile("Unity2Foxglove/Assets/Scripts/Generated/TestLog_FoxRun.g.cs")));

            var pcBridge = P49HrnParseSingle(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            Assert.Contains(pcBridge.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Modifiers.Any(SyntaxKind.ConstKeyword)
                     && f.Declaration.Type.ToString() == "double"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "ZenohBackpressureCooldownSeconds"));
            Assert.Contains(pcBridge.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Declaration.Type.ToString() == "double"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_zenohBackpressureSuppressUntil"));
            Assert.Contains(pcBridge.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LessThanExpression)
                     && b.Left.ToString() == "Time.unscaledTimeAsDouble"
                     && b.Right.ToString() == "_zenohBackpressureSuppressUntil");
        }

        private static List<string> P49HrnLexBash(string relativePath)
        {
            var lines = File.ReadAllLines(P49HrnResolveFile(relativePath));
            var tokens = new List<string>();
            foreach (var raw in lines)
            {
                var i = 0;
                while (i < raw.Length && char.IsWhiteSpace(raw[i])) i++;
                if (i >= raw.Length || raw[i] == '#')
                    continue;
                while (i < raw.Length)
                {
                    if (char.IsWhiteSpace(raw[i])) { i++; continue; }
                    if (raw[i] == '#') break;
                    if (raw[i] == '"' || raw[i] == '\'')
                    {
                        var q = raw[i++];
                        var sb = new StringBuilder();
                        while (i < raw.Length && raw[i] != q)
                        {
                            if (q == '"' && raw[i] == '\\' && i + 1 < raw.Length) { sb.Append(raw[i + 1]); i += 2; }
                            else sb.Append(raw[i++]);
                        }
                        if (i < raw.Length) i++;
                        tokens.Add(sb.ToString());
                        continue;
                    }
                    var start = i;
                    while (i < raw.Length && !char.IsWhiteSpace(raw[i]) && raw[i] != '"' && raw[i] != '\'' && raw[i] != ';')
                        i++;
                    tokens.Add(raw.Substring(start, i - start));
                    if (i < raw.Length && raw[i] == ';') i++;
                }
            }
            return tokens;
        }

        private static List<string> P49HrnLexTs(string relativePath)
        {
            var source = File.ReadAllText(P49HrnResolveFile(relativePath));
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
                    tokens.Add("`" + sb + "`");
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

        private static bool P49HrnHasThrowErrorWithTemplate(IReadOnlyList<string> tokens, string prefix)
        {
            for (var i = 0; i <= tokens.Count - 5; i++)
            {
                if (tokens[i] == "throw"
                    && tokens[i + 1] == "new"
                    && tokens[i + 2] == "Error"
                    && tokens[i + 3] == "("
                    && tokens[i + 4].StartsWith("`" + prefix, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static bool P49HrnHasSeq(IReadOnlyList<string> tokens, params string[] seq)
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

        private static CompilationUnitSyntax P49HrnParseSingle(string relativePath, params string[] symbols)
        {
            var options = symbols != null && symbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(symbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(File.ReadAllText(P49HrnResolveFile(relativePath)), options)
                .GetCompilationUnitRoot();
        }

        private static void P49HrnAssertPythonProbe(string script, string label)
        {
            var repoRoot = Path.GetDirectoryName(P49HrnResolveFile("README.md"));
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

        private static string P49HrnResolveFile(string relativePath)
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

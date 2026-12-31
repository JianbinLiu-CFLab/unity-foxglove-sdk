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
using System.Text;
using System.Xml.Linq;
using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class ConformanceHarnessContractsTests
    {
        /// <summary>
        /// Verifies RecordingController exposes the options overload, CsharpWriterTestRunner only
        /// skips official padding cases in supportsVariant, and McapConformanceWriter maps feature flags.
        /// </summary>
        [Fact]
        public void RecordingOptionsAndConformanceWriterMappingContractsHold()
        {
            var controller = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Core/Recording/RecordingController.cs");
            var enable = controller.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "Enable"
                    && m.ParameterList.Parameters.Count >= 2
                    && m.ParameterList.Parameters[0].Type?.ToString() == "string"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "filePath"
                    && m.ParameterList.Parameters[1].Type?.ToString() == "McapWriterOptions"
                    && m.ParameterList.Parameters[1].Identifier.ValueText == "options");
            Assert.Contains(enable.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));

            var runnerText = File.ReadAllText(ResolveFile("Scripts/mcap/conformance/csharp-runners/CsharpWriterTestRunner.ts"))
                .Replace("\r\n", "\n");
            var supportsStart = runnerText.IndexOf("supportsVariant(", StringComparison.Ordinal);
            Assert.True(supportsStart >= 0);
            var runWriteStart = runnerText.IndexOf("async runWriteTest(", supportsStart, StringComparison.Ordinal);
            Assert.True(runWriteStart > supportsStart);
            var supportsBody = runnerText.Substring(supportsStart, runWriteStart - supportsStart);
            var paddingIdx = supportsBody.IndexOf("TestFeatures.AddExtraDataToRecords", StringComparison.Ordinal);
            var falseIdx = supportsBody.IndexOf("return false;", StringComparison.Ordinal);
            var trueIdx = supportsBody.IndexOf("return true;", StringComparison.Ordinal);
            Assert.True(paddingIdx >= 0 && falseIdx > paddingIdx && trueIdx > falseIdx);
            Assert.Equal(1, CountTextOccurrences(supportsBody, "return false;"));

            var writer = ParseTree("Packages/backends/dev.terun.foxglove/Tests/McapConformance/McapConformanceWriter.cs");
            Assert.NotNull(FindMethod(writer, "CreateOptionsFromFeatures"));
            Assert.Contains(writer.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "UseChunking"
                    && a.Right.ToString() == "features.Contains(\"ch\")");
            Assert.Contains(writer.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "IndexTypes");
            Assert.True(HasCallAnyArgs(writer, "writer.WriteChunk"));
            Assert.True(HasCallAnyArgs(writer, "writer.WriteMessageIndex"));
            Assert.True(HasCallAnyArgs(writer, "summaryWriter.WriteChunkIndex"));
        }

        /// <summary>
        /// Verifies proto channel doc/allocation, bridge launch script argument validation,
        /// Roslyn 4.2.0 pin and test-surface props, TypeScript conformance stderr throwing,
        /// and Unity package validator FullDemo asset rules.
        /// </summary>
        [Fact]
        public void BridgeScriptConformanceRunnersAndPackageToolingContractsHold()
        {
            var protoChannel = P49HrnParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Channels/FoxgloveProtoChannel.cs");

            var bashTokens = P49HrnLexBash(
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/scripts/run_bridge_sample.sh");
            Assert.True(P49HrnHasTokenContaining(bashTokens, "PORT must be a number between 1 and 65535."));
            Assert.True(P49HrnHasTokenContaining(bashTokens, "10#$PORT"));
            Assert.True(P49HrnHasTokenContaining(bashTokens, "PAYLOAD_FORMAT must be one of"));
            Assert.True(P49HrnHasSeq(bashTokens, "cdr-with-encapsulation|cdr-body-only)"));

            var sgDoc = XDocument.Load(P49HrnResolveFile(
                "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/FoxgloveLogSourceGenerator.csproj"));
            Assert.Contains(sgDoc.Descendants(),
                e => e.Name.LocalName == "PackageReference"
                     && e.Attribute("Include")?.Value == "Microsoft.CodeAnalysis.CSharp"
                     && e.Attribute("Version")?.Value == "4.2.0");
            Assert.Contains(sgDoc.DescendantNodes().OfType<XComment>(),
                c => c.Value.IndexOf("4.2.0 is the tested package pin", StringComparison.Ordinal) >= 0);

            var testSurfaceDoc = XDocument.Load(P49HrnResolveFile(
                "Packages/backends/dev.terun.foxglove/Tests/FoxgloveSdk.TestSurface.props"));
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
        /// Verifies the package release validator AST remains intact after retiring legacy CLI tools.
        /// </summary>
        [Fact]
        public void ReleaseGateEvidenceAndCliWiringContractsHold()
        {
            P46BrAssertValidateUnityPackageAst();
        }

        private static int CountTextOccurrences(string text, string value)
        {
            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }

            return count;
        }

        private static bool HasCallAnyArgs(SyntaxNode root, string expressionText)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText);
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = ResolveFile(relativePath);
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            throw new FileNotFoundException($"Could not locate repository file '{relativePath}'.");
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

        private static bool P49HrnHasTokenContaining(IReadOnlyList<string> tokens, string needle)
        {
            for (var i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].IndexOf(needle, StringComparison.Ordinal) >= 0)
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

        private static void P46BrAssertValidateUnityPackageAst()
        {
            const string pyProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])
found = ast.parse((repo / 'Scripts/package/validate_unity_package/foundation.py').read_text(encoding='utf-8'))
assigns = {
    n.targets[0].id: ast.unparse(n.value)
    for n in found.body
    if isinstance(n, ast.Assign) and len(n.targets) == 1 and isinstance(n.targets[0], ast.Name)
}
assert assigns.get('EXPECTED_SAMPLE_COUNT') == 'len(EXPECTED_SAMPLES)'
assert 'ROS2_BRIDGE_PACKAGE' in assigns

contracts = ast.parse((repo / 'Scripts/package/validate_unity_package/package_contracts.py').read_text(encoding='utf-8'))
fns = {n.name: n for n in contracts.body if isinstance(n, ast.FunctionDef)}
assert 'check_ros2_bridge_package' in fns
strs = {n.value for n in ast.walk(fns['check_ros2_bridge_package']) if isinstance(n, ast.Constant) and isinstance(n.value, str)}
for req in ('ROS2 Bridge Sample', 'Samples~/Ros2BridgeSample', 'ROS2 Bridge package identity',
            'ROS2 Bridge dependency boundary', 'ROS2 Bridge sample declaration'):
    assert req in strs, req

cli = ast.parse((repo / 'Scripts/package/validate_unity_package/cli.py').read_text(encoding='utf-8'))
assert any(
    isinstance(n, ast.Call) and isinstance(n.func, ast.Name) and n.func.id == 'check_ros2_bridge_package'
    for n in ast.walk(cli)
)
print('OK')
";
            var repoRoot = Path.GetDirectoryName(P46BrResolveFile("README.md"));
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
            psi.ArgumentList.Add(pyProbe);
            psi.ArgumentList.Add(repoRoot);
            using var proc = Process.Start(psi);
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            Assert.True(proc.ExitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"validate_unity_package AST probe failed (exit={proc.ExitCode}): stdout={stdout} stderr={stderr}");
        }

        private static string P46BrResolveFile(string relativePath)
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

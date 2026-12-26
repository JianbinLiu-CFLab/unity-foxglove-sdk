// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-89/90/91/92/94 runtime validation optimization checks.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Xunit;


namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class FoxgloveRuntimeSourceCompositionTests
        {
            [Theory]
            [InlineData("Phase164_35Validation.cs", "Scripts/smoke/test_core_smoke_scripts.py", "def load_smoke_module(")]
            [InlineData("Phase164_41Validation.cs", "Scripts/smoke/test_core_smoke_scripts.py", "def load_smoke_module(")]
            [InlineData("Phase164_30Validation.cs", "Scripts/smoke/ros2/phase160_humble_lidar_deskew_acceptance.py", "def write_probe_script(")]
            [InlineData("Phase163_33Validation.cs", "Scripts/smoke/ros2/phase160_humble_lidar_deskew_acceptance.py", "def pointcloud_display(")]
            [InlineData("R2fuHumbleRuntimePackageValidation.cs", "Scripts/smoke/ros2/phase160_humble_lidar_deskew_acceptance.py", "def write_probe_script(")]
            [InlineData("R2fuLyricalRuntimePackageValidation.cs", "Scripts/smoke/ros2/phase162_lyrical_zenoh_player_smoke.py", "def wait_for_marker(")]
            public void SplitPythonScannersUseDeclaredSourceSections(string validator, string facade, string signature)
            {
                var validatorRoot = CSharpSyntaxTree.ParseText(TestSources.Runtime(validator)).GetRoot();
                Assert.True(validatorRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Any(m => m.Expression is IdentifierNameSyntax id
                        && id.Identifier.ValueText == "PhaseValidationSourceHelpers"
                        && m.Name.Identifier.ValueText.StartsWith("ReadSplitPythonSource", StringComparison.Ordinal)));
                var sourceLines = PhaseValidationSourceHelpers.ReadSplitPythonSource(facade)
                    .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                Assert.True(sourceLines.Any(line => line.TrimStart().StartsWith(signature, StringComparison.Ordinal)));
            }

            [Fact]
            public void RequiredRepoTextReadsPythonFacadesWithTheirSections()
            {
                var cases = new[]
                {
                    ("Scripts/schema/generate_ros2_cdr_serializers.py", "def", "capacity_hint_for_schema"),
                    ("Scripts/schema/regression_checks/test_schema_tooling/schema_tests.py", "class", "SchemaToolingTests"),
                    ("Scripts/mcap/conformance/run_phase121_conformance.py", "name", "OFFICIAL_REPOSITORY_URL"),
                    ("Scripts/smoke/ros2/phase128_rviz2_acceptance.py", "str", "pixi"),
                    ("Scripts/smoke/ros2/phase129_pointcloud2_acceptance.py", "str", "pixi"),
                    ("Scripts/smoke/ros2/phase130_markerarray_acceptance.py", "str", "pixi"),
                    ("Scripts/smoke/ros2/phase131_standard_visualization_acceptance.py", "import", "_ros2_windows_env"),
                    ("Scripts/smoke/ros2/_ros2_windows_env.py", "def", "ros2_opt_bin_paths"),
                };

                var payload = Newtonsoft.Json.JsonConvert.SerializeObject(
                    cases.Select(item => new
                    {
                        facade = item.Item1,
                        kind = item.Item2,
                        symbol = item.Item3,
                        text = PhaseValidationSourceHelpers.ReadRequiredRepoText(item.Item1),
                    }).ToArray());

                const string script = @"
import ast, json, re, sys
items = json.loads(sys.stdin.read())
for item in items:
    src = re.sub(r'^[ \t]*from __future__ import [^\n]+', '', item['text'], flags=re.MULTILINE)
    tree = ast.parse(src, filename=item['facade'])
    kind = item['kind']
    sym = item['symbol']
    ok = False
    for node in ast.walk(tree):
        if kind == 'def' and isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)) and node.name == sym:
            ok = True
            break
        if kind == 'class' and isinstance(node, ast.ClassDef) and node.name == sym:
            ok = True
            break
        if kind == 'name' and isinstance(node, ast.Name) and node.id == sym:
            ok = True
            break
        if kind == 'import':
            if isinstance(node, ast.alias) and sym in (node.name, node.asname or ''):
                ok = True
                break
            if isinstance(node, ast.ImportFrom) and node.module and sym in node.module:
                ok = True
                break
        if kind == 'str' and isinstance(node, ast.Constant) and isinstance(node.value, str) and sym in node.value:
            ok = True
            break
    if not ok:
        raise AssertionError(f'Missing Python AST {kind} {sym!r} in {item[""facade""]}')
print('OK')
";
                var python = System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(
                    System.Runtime.InteropServices.OSPlatform.Windows) ? "python" : "python3";
                var psi = new System.Diagnostics.ProcessStartInfo(python)
                {
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                psi.ArgumentList.Add("-I");
                psi.ArgumentList.Add("-c");
                psi.ArgumentList.Add(script);
                using var proc = System.Diagnostics.Process.Start(psi);
                Assert.NotNull(proc);
                proc.StandardInput.Write(payload);
                proc.StandardInput.Close();
                var stdout = proc.StandardOutput.ReadToEnd();
                var stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                Assert.True(proc.ExitCode == 0 && stdout.Trim() == "OK",
                    $"Python AST verification failed (exit={proc.ExitCode}): stdout={stdout} stderr={stderr}");
            }

            [Fact]
            public void SchemaGeneratorFacadeDoesNotHideSectionMarkers()
            {
                var facadeLines = File.ReadAllText(Path.Combine(
                    PhaseValidationSourceHelpers.FindRequiredRepoRoot(),
                    "Scripts/schema/generate_ros2_cdr_serializers.py"))
                    .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                Assert.False(facadeLines.Any(l => l.TrimStart().StartsWith("_SOURCE_READER_MARKERS", StringComparison.Ordinal)));
                Assert.False(facadeLines.Any(l => l.TrimStart().StartsWith("def capacity_hint_for_schema", StringComparison.Ordinal)));
                Assert.False(facadeLines.Any(l => l.TrimStart().StartsWith("def writer_for_field", StringComparison.Ordinal)));
                Assert.False(facadeLines.Any(l => l.TrimStart().StartsWith("def generate_serializers", StringComparison.Ordinal)));

                var sourceLines = PhaseValidationSourceHelpers.ReadSplitPythonSource("Scripts/schema/generate_ros2_cdr_serializers.py")
                    .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                Assert.True(sourceLines.Any(l => l.TrimStart().StartsWith("def capacity_hint_for_schema", StringComparison.Ordinal)));
                Assert.True(sourceLines.Any(l => l.TrimStart().StartsWith("def writer_for_field", StringComparison.Ordinal)));
                Assert.True(sourceLines.Any(l => l.TrimStart().StartsWith("def generate_serializers", StringComparison.Ordinal)));

                var sensor = TestSources.Text("Packages/dev.unity2foxglove.ros2bridge/Tests/Unit/Harness/SensorRos2OptimizationTests.cs");
                var sensorLits = CSharpSyntaxTree.ParseText(sensor).GetRoot()
                    .DescendantNodes().OfType<LiteralExpressionSyntax>()
                    .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                    .Select(l => l.Token.ValueText)
                    .ToHashSet(StringComparer.Ordinal);
                Assert.True(sensorLits.Any(v => string.Equals(v, "Scripts/schema/generate_ros2_cdr_serializers/generation_helpers.py", StringComparison.Ordinal)));
                Assert.True(sensorLits.Any(v => string.Equals(v, "Scripts/schema/generate_ros2_cdr_serializers/serialization.py", StringComparison.Ordinal)));
                Assert.DoesNotContain("Scripts/schema/generate_ros2_cdr_serializers.py\")", sensor, StringComparison.Ordinal);
            }

            [Fact]
            public void MessagePackInputDispatchEmitterCompositionPreservesDeclaredSections()
            {
                const string facadePath = "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/MessagePackInputDispatchEmitter.cs";
                var facade = TestSources.Text(facadePath);
                var source = PhaseValidationSourceHelpers.ReadRequiredRepoText(facadePath);
                var facadeSections = ExtractDeclaredPhase192Sections(facade);
                var composedSections = ExtractDeclaredPhase192Sections(source);
                var expectedSections = new HashSet<string>(StringComparer.Ordinal)
                {
                    "MessagePackInputDispatchEmitter.Core.cs",
                    "MessagePackInputDispatchEmitter.Readers.cs",
                    "MessagePackInputDispatchEmitter.Shapes.cs",
                };
                Assert.True(expectedSections.IsSubsetOf(facadeSections), "Missing declared section in facade.");
                Assert.True(expectedSections.IsSubsetOf(composedSections), "Missing declared section in composed source.");

                var sourceLits = CSharpSyntaxTree.ParseText(source).GetRoot()
                    .DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken)
                                || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    .Select(t => t.ValueText)
                    .ToList();
                Assert.True(sourceLits.Any(l => Regex.IsMatch(l, @"\bIFoxgloveTransactionalInputSource\b")));
                Assert.True(sourceLits.Any(l => Regex.IsMatch(l, @"\bFoxgloveMsgPackReader\b")));
            }

            [Fact]
            public void RuntimePythonReadersUseTheSplitAwareSourceEntryPoint()
            {
                var root = Path.Combine(PhaseValidationSourceHelpers.FindRequiredRepoRoot(), "Packages");
                var violations = new List<string>();
                foreach (var path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                             .Where(path => !IsGeneratedSourcePath(root, path)))
                {
                    var source = File.ReadAllText(path);
                    var logicalSource = source;
                    var fragments = Path.Combine(
                        Path.GetDirectoryName(path)!,
                        "Decomposed",
                        Path.GetFileNameWithoutExtension(path));
                    if (Directory.Exists(fragments))
                    {
                        logicalSource += Environment.NewLine + string.Join(
                            Environment.NewLine,
                            Directory.EnumerateFiles(fragments, "*.cs", SearchOption.AllDirectories)
                                .Select(File.ReadAllText));
                    }

                    var splitAwareReaders = FindSplitAwareReaderMethods(logicalSource);
                    foreach (Match match in Regex.Matches(
                                 logicalSource,
                                 "(?<![\\w.])(?<reader>ReadRequiredRepoText|ReadSplitPythonSource|ReadRepoText|Read)\\(\\s*(?<argument>[^)]*?)\\s*\\)",
                                 RegexOptions.CultureInvariant))
                    {
                        var relativePath = ResolvePythonPath(logicalSource, match.Groups["argument"].Value);
                        if (string.IsNullOrEmpty(relativePath))
                            continue;
                        relativePath = relativePath.Replace('/', Path.DirectorySeparatorChar);
                        var facadePath = Path.Combine(root, "..", relativePath);
                        var packagePath = Path.Combine(
                            Path.GetDirectoryName(facadePath)!,
                            Path.GetFileNameWithoutExtension(facadePath));
                        var decomposedPath = Path.Combine(
                            Path.GetDirectoryName(facadePath)!,
                            "Decomposed",
                            Path.GetFileNameWithoutExtension(facadePath));
                        if (!Directory.Exists(packagePath) && !Directory.Exists(decomposedPath))
                            continue;

                        var reader = match.Groups["reader"].Value;
                        if (!IsSplitAwareReader(reader, splitAwareReaders))
                            violations.Add(path + ": Python reader " + reader + " bypasses the split-aware helper");
                    }
                }

                Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
            }

            private static HashSet<string> FindSplitAwareReaderMethods(string source)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                var root = CSharpSyntaxTree.ParseText(source).GetRoot();
                var splitHelperCalls = new[]
                {
                    SyntaxFactory.ParseExpression("PhaseValidationSourceHelpers.ReadRequiredRepoText"),
                    SyntaxFactory.ParseExpression("PhaseValidationSourceHelpers.ReadSplitPythonSource"),
                    SyntaxFactory.ParseExpression("PhaseValidationSourceHelpers.ReadSplitPythonSourcePath"),
                };
                foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    if (method.ReturnType.ToString() != "string")
                        continue;
                    var callsSplitHelper = method.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                        .Any(m => splitHelperCalls.Any(expected => SyntaxFactory.AreEquivalent(m, expected)));
                    if (callsSplitHelper)
                        names.Add(method.Identifier.ValueText);
                }

                var hasReadRepoText = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.ReturnType.ToString() == "string" && m.Identifier.ValueText == "ReadRepoText");
                var usesSplitPath = root.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Any(m => SyntaxFactory.AreEquivalent(m, splitHelperCalls[2]));
                if (hasReadRepoText && usesSplitPath)
                    names.Add("ReadRepoText");
                return names;
            }

            private static bool IsSplitAwareReader(string reader, HashSet<string> splitAwareReaders)
                => reader is "ReadRequiredRepoText" or "ReadSplitPythonSource"
                    || splitAwareReaders.Contains(reader);

            private static string ResolvePythonPath(string source, string expression)
            {
                var expressions = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (Match match in Regex.Matches(
                             source,
                             "(?m)(?:const\\s+string|string|var)\\s+(?<name>[A-Za-z_]\\w*)\\s*=\\s*(?<expression>[^;]+);",
                             RegexOptions.CultureInvariant))
                    expressions[match.Groups["name"].Value] = match.Groups["expression"].Value.Trim();

                foreach (Match match in Regex.Matches(
                             source,
                             "(?m)string\\s+(?<name>[A-Za-z_]\\w*)\\s*(?:\\([^)]*\\))?\\s*=>\\s*(?<expression>[^;]+);",
                             RegexOptions.CultureInvariant))
                    expressions[match.Groups["name"].Value] = match.Groups["expression"].Value.Trim();

                for (var pass = 0; pass < expressions.Count + 1; pass++)
                {
                    foreach (var name in expressions.Keys.ToArray())
                    {
                        var value = EvaluateStringExpression(expressions[name], expressions);
                        if (!string.IsNullOrEmpty(value))
                            expressions[name] = value;
                    }
                }

                var resolved = EvaluateStringExpression(expression, expressions);
                return resolved.StartsWith("Scripts/", StringComparison.Ordinal)
                       && resolved.EndsWith(".py", StringComparison.Ordinal)
                    ? resolved
                    : string.Empty;
            }

            private static string EvaluateStringExpression(
                string expression,
                IReadOnlyDictionary<string, string> values)
            {
                var text = expression.Trim();
                while (text.Length >= 2 && text[0] == '(' && text[^1] == ')')
                    text = text[1..^1].Trim();

                var parts = SplitTopLevelExpression(text, '+');
                if (parts.Count > 1)
                {
                    var evaluated = parts.Select(part => EvaluateStringExpression(part, values)).ToArray();
                    return evaluated.Any(string.IsNullOrEmpty) ? string.Empty : string.Concat(evaluated);
                }

                if (text.StartsWith("Path.Combine(", StringComparison.Ordinal)
                    && text.EndsWith(")", StringComparison.Ordinal))
                {
                    var arguments = SplitTopLevelExpression(text[13..^1], ',');
                    var evaluated = arguments.Select(part => EvaluateStringExpression(part, values)).ToArray();
                    return evaluated.Any(string.IsNullOrEmpty)
                        ? string.Empty
                        : string.Join("/", evaluated.Select(part => part.Trim('/')));
                }

                if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
                    return text[1..^1]
                        .Replace("\\\"", "\"")
                        .Replace("\\\\", "\\");
                return values.TryGetValue(text, out var value) ? value : string.Empty;
            }

            private static List<string> SplitTopLevelExpression(string expression, char separator)
            {
                var parts = new List<string>();
                var start = 0;
                var depth = 0;
                var quoted = false;
                for (var index = 0; index < expression.Length; index++)
                {
                    var character = expression[index];
                    if (character == '"' && (index == 0 || expression[index - 1] != '\\'))
                        quoted = !quoted;
                    else if (!quoted && character == '(')
                        depth++;
                    else if (!quoted && character == ')')
                        depth--;
                    else if (!quoted && depth == 0 && character == separator)
                    {
                        parts.Add(expression[start..index].Trim());
                        start = index + 1;
                    }
                }
                parts.Add(expression[start..].Trim());
                return parts;
            }

            private static bool IsGeneratedSourcePath(string root, string path)
            {
                var relative = Path.GetRelativePath(root, path);
                return relative
                    .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries)
                    .Any(segment => string.Equals(segment, "bin", StringComparison.OrdinalIgnoreCase)
                                    || string.Equals(segment, "obj", StringComparison.OrdinalIgnoreCase));
            }

            [Fact]
            public void GeneratedSourcePathFilterIsPlatformIndependent()
            {
                var root = Path.Combine(Path.GetTempPath(), "phase192-reader-scan");
                Assert.True(IsGeneratedSourcePath(root, Path.Combine(root, "bin", "Generated.cs")));
                Assert.True(IsGeneratedSourcePath(root, Path.Combine(root, "obj", "Generated.cs")));
                Assert.True(IsGeneratedSourcePath(root, Path.Combine(root, "Nested", "obj", "Generated.cs")));
                Assert.False(IsGeneratedSourcePath(root, Path.Combine(root, "Runtime", "Source.cs")));
            }

            [Fact]
            public void FoxgloveRuntimeCompositionFailsClosedAndPreservesTrailingGateOrder()
            {
                var helperMethod = CSharpSyntaxTree.ParseText(TestSources.Runtime("PhaseValidationSourceHelpers.cs"))
                    .GetRoot()
                    .DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Single(m => m.Identifier.ValueText == "ReadFoxgloveRuntimeSources" && m.ParameterList.Parameters.Count == 0);
                Assert.True(helperMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                    .Any(v => v.Identifier.ValueText == "fileNames"
                        && v.Initializer != null
                        && v.Initializer.Value.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                            .Any(id => id.Identifier.ValueText == "FoxgloveRuntimeSourceFileNames")));
                Assert.True(helperMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("expected.SetEquals(actual)"))));
                Assert.True(helperMethod.DescendantNodes().OfType<IdentifierNameSyntax>()
                    .Any(id => id.Identifier.ValueText == "fileNames"));

                var source = TestSources.Text(
                    "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/FoxgloveRuntime.cs");
                var runtimeTokens = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantTokens().ToArray();
                var startPos = -1;
                for (var i = 0; i <= runtimeTokens.Length - 4; i++)
                {
                    if (runtimeTokens[i].IsKind(SyntaxKind.PublicKeyword)
                        && runtimeTokens[i + 1].IsKind(SyntaxKind.VoidKeyword)
                        && runtimeTokens[i + 2].IsKind(SyntaxKind.IdentifierToken)
                        && runtimeTokens[i + 2].ValueText == "Start"
                        && runtimeTokens[i + 3].IsKind(SyntaxKind.OpenParenToken))
                    {
                        startPos = runtimeTokens[i].SpanStart;
                        break;
                    }
                }
                var gateToken = runtimeTokens.First(t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == "ClientEventGenerationGate");
                Assert.True(startPos >= 0 && gateToken.SpanStart > startPos, "ClientEventGenerationGate must remain after runtime methods.");
            }

            [Fact]
            public void Ros2ForUnitySubscriptionHubCompositionPreservesSplitMethods()
            {
                var source = TestSources.Text(
                    "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2SubscriptionHub.cs");

                var parseOptions = CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                    "UNITY_EDITOR_WIN");
                var tree = CSharpSyntaxTree.ParseText(source, parseOptions);
                var diagnostics = tree
                    .GetDiagnostics()
                    .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                    .ToArray();
                Assert.Empty(diagnostics);
                Assert.Equal(1, Count(source, "private void Update()"));
                Assert.Equal(1, Count(source, "private void BeginShutdown()"));
                Assert.True(tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Modifiers.Any(SyntaxKind.PrivateKeyword)
                              && m.ReturnType.ToString() == "void"
                              && m.Identifier.ValueText == "ScanAndReconcile"
                              && m.ParameterList.Parameters.Count == 0));
            }

            private static HashSet<string> ExtractDeclaredPhase192Sections(string csharpSource)
            {
                var root = CSharpSyntaxTree.ParseText(csharpSource).GetRoot();
                var result = new HashSet<string>(StringComparer.Ordinal);
                foreach (var trivia in root.DescendantTrivia())
                {
                    var match = Regex.Match(trivia.ToFullString(), @"Phase192 source sections:\s*([^<\r\n]+)");
                    if (!match.Success)
                        continue;
                    foreach (var part in match.Groups[1].Value.Split(','))
                    {
                        var trimmed = part.Trim();
                        if (trimmed.Length > 0)
                            result.Add(trimmed);
                    }
                }
                return result;
            }

            [Fact]
            public void Ros2ForUnitySubscriptionHubCompositionFallsBackToMonolithicFacade()
            {
                var root = CreateSourceFixture(
                    "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun",
                    "FoxRunRos2SubscriptionHub.cs");
                try
                {
                    var expected = File.ReadAllText(Path.Combine(
                        root,
                        "Packages",
                        "dev.unity2foxglove.ros2forunity",
                        "Runtime",
                        "Native",
                        "FoxRun",
                        "FoxRunRos2SubscriptionHub.cs"));
                    Assert.Equal(
                        expected,
                        Ros2ForUnitySubscriptionHubSourceComposer.Compose(root));
                }
                finally
                {
                    DeleteSourceFixture(root);
                }
            }

            [Fact]
            public void Ros2ForUnitySubscriptionHubCompositionRejectsMissingFragment()
            {
                var root = CreateSourceFixture(
                    "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun",
                    "FoxRunRos2SubscriptionHub.cs",
                    "Decomposed/FoxRunRos2SubscriptionHub/FoxRunRos2SubscriptionHub.Scanning.cs",
                    "Decomposed/FoxRunRos2SubscriptionHub/FoxRunRos2SubscriptionHub.Lifecycle.cs");
                try
                {
                    Assert.Throws<InvalidDataException>(
                        () => Ros2ForUnitySubscriptionHubSourceComposer.Compose(root));
                }
                finally
                {
                    DeleteSourceFixture(root);
                }
            }

            [Fact]
            public void Ros2ForUnitySubscriptionHubCompositionRejectsUnexpectedFragment()
            {
                var root = CreateSourceFixture(
                    "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun",
                    "FoxRunRos2SubscriptionHub.cs",
                    "Decomposed/FoxRunRos2SubscriptionHub/FoxRunRos2SubscriptionHub.Scanning.cs",
                    "Decomposed/FoxRunRos2SubscriptionHub/FoxRunRos2SubscriptionHub.Lifecycle.cs",
                    "Decomposed/FoxRunRos2SubscriptionHub/FoxRunRos2SubscriptionHub.Bindings.cs");
                var fragmentDirectory = Path.Combine(
                    root,
                    "Packages",
                    "dev.unity2foxglove.ros2forunity",
                    "Runtime",
                    "Native",
                    "FoxRun",
                    "Decomposed",
                    "FoxRunRos2SubscriptionHub");
                try
                {
                    File.WriteAllText(
                        Path.Combine(fragmentDirectory, "FoxRunRos2SubscriptionHub.Legacy.cs"),
                        "internal sealed partial class FoxRunRos2SubscriptionHub { }");
                    Assert.Throws<InvalidDataException>(
                        () => Ros2ForUnitySubscriptionHubSourceComposer.Compose(root));
                }
                finally
                {
                    DeleteSourceFixture(root);
                }
            }

            [Fact]
            public void Ros2ForUnitySubscriptionHubCompositionRejectsMalformedFragmentWrapper()
            {
                var root = CreateSourceFixture(
                    "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun",
                    "FoxRunRos2SubscriptionHub.cs",
                    "Decomposed/FoxRunRos2SubscriptionHub/FoxRunRos2SubscriptionHub.Scanning.cs",
                    "Decomposed/FoxRunRos2SubscriptionHub/FoxRunRos2SubscriptionHub.Lifecycle.cs",
                    "Decomposed/FoxRunRos2SubscriptionHub/FoxRunRos2SubscriptionHub.Bindings.cs");
                var fragment = Path.Combine(
                    root,
                    "Packages",
                    "dev.unity2foxglove.ros2forunity",
                    "Runtime",
                    "Native",
                    "FoxRun",
                    "Decomposed",
                    "FoxRunRos2SubscriptionHub",
                    "FoxRunRos2SubscriptionHub.Bindings.cs");
                try
                {
                    File.WriteAllText(fragment, "internal sealed partial class NotTheSubscriptionHub { }");
                    Assert.Throws<InvalidDataException>(
                        () => Ros2ForUnitySubscriptionHubSourceComposer.Compose(root));
                }
                finally
                {
                    DeleteSourceFixture(root);
                }
            }

            [Fact]
            public void Ros2ForUnitySubscriptionBindingReaderRejectsUnexpectedFragment()
            {
                var root = CreateSourceFixture(
                    "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun",
                    "FoxRunRos2SubscriptionBinding.cs");
                var fragmentDirectory = Path.Combine(
                    root,
                    "Packages",
                    "dev.unity2foxglove.ros2forunity",
                    "Runtime",
                    "Native",
                    "FoxRun",
                    "Decomposed",
                    "FoxRunRos2SubscriptionBinding");
                try
                {
                    Directory.CreateDirectory(fragmentDirectory);
                    File.WriteAllText(
                        Path.Combine(fragmentDirectory, "Unregistered.cs"),
                        "internal sealed partial class FoxRunRos2SubscriptionBinding<T> { }");
                    Assert.Throws<InvalidDataException>(
                        () => PhaseValidationSourceHelpers.ReadFoxRunRos2SubscriptionBindingSources(root));
                }
                finally
                {
                    DeleteSourceFixture(root);
                }
            }

            [Fact]
            public void SharedRos2ForUnitySubscriptionHubHelperReadsMonolithicFacade()
            {
                var helperRoot = CSharpSyntaxTree.ParseText(TestSources.Runtime("Ros2ForUnitySubscriptionHubSourceComposer.cs")).GetRoot();
                Assert.True(helperRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                    .Any(v => v.Identifier.ValueText == "SourceFileNames"));
                Assert.True(helperRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Identifier.ValueText == "TrimWrapperEnd"));
                Assert.True(helperRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Identifier.ValueText == "TrimFragment"));
                Assert.True(helperRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                    .Any(lit => lit.IsKind(SyntaxKind.StringLiteralExpression) && lit.Token.ValueText == "Decomposed"));

                var validationRoot = CSharpSyntaxTree.ParseText(TestSources.Runtime("R2fuNativeBridgeHotPathLifecycleValidation.cs")).GetRoot();
                var preprocessorCall = validationRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .FirstOrDefault(c => c.Expression is MemberAccessExpressionSyntax m && m.Name.Identifier.ValueText == "WithPreprocessorSymbols");
                Assert.NotNull(preprocessorCall);
                var symbols = preprocessorCall.ArgumentList.Arguments
                    .Select(a => a.Expression)
                    .OfType<LiteralExpressionSyntax>()
                    .Where(lit => lit.IsKind(SyntaxKind.StringLiteralExpression))
                    .Select(lit => lit.Token.ValueText)
                    .ToArray();
                Assert.True(symbols.Any(s => s == "UNITY2FOXGLOVE_ROS2_FOR_UNITY"));
                Assert.True(symbols.Any(s => s == "UNITY_EDITOR_WIN"));
            }

            [Fact]
            public void Ros2CustomCdrEmitterCompositionIgnoresTrailingBlankLines()
            {
                var helperRoot = CSharpSyntaxTree.ParseText(TestSources.Runtime("PhaseValidationSourceHelpers.cs")).GetRoot();
                var method = helperRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Single(m => m.Identifier.ValueText == "FindRos2CustomCdrEmitterBodyEnd");

                Assert.True(method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("string.IsNullOrWhiteSpace(lines[end - 1])"))));
                Assert.True(method.DescendantNodes().OfType<ForStatementSyntax>()
                    .Any(f => f.Declaration != null
                        && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "brace")
                        && f.Condition != null
                        && SyntaxFactory.AreEquivalent(f.Condition, SyntaxFactory.ParseExpression("brace < 2"))));
                Assert.True(helperRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Identifier.ValueText == "ReadRos2CustomCdrEmitterFacadeBody"));
                Assert.True(helperRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Identifier.ValueText == "ReadRos2CustomCdrEmitterFragmentBody"));
                Assert.True(helperRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Any(m => SyntaxFactory.AreEquivalent(m, SyntaxFactory.ParseExpression("SearchOption.AllDirectories"))));
            }

            [Fact]
            public void Ros2BridgeRuntimeCompositionRejectsUnregisteredRootSiblingPartial()
            {
                var root = CreateSourceFixture(
                    "Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge",
                    "Ros2BridgeRuntime.cs",
                    "Decomposed/Ros2BridgeWorkerLease/RuntimeControl.cs",
                    "Decomposed/Ros2BridgeWorkerLease/WorkerLoop.cs",
                    "Decomposed/Ros2BridgeWorkerLease/PreparationFlow.cs",
                    "Decomposed/Ros2BridgeWorkerLease/ConnectionHandshake.cs",
                    "Decomposed/Ros2BridgeWorkerLease/Retirement.cs",
                    "Decomposed/Ros2BridgeWorkerLease/DisposalAndDiagnostics.cs",
                    "Decomposed/Ros2BridgeWorkerLease/ValueTypes.cs");
                var runtimeRoot = Path.Combine(
                    root,
                    "Packages",
                    "dev.unity2foxglove.ros2bridge",
                    "Runtime",
                    "Ros2Bridge");
                var extra = Path.Combine(runtimeRoot, "Ros2BridgeRuntime.Extra.cs");
                try
                {
                    File.WriteAllText(extra, "internal sealed partial class Ros2BridgeWorkerLease { }");
                    Assert.Throws<InvalidDataException>(
                        () => PhaseValidationSourceHelpers.ReadRos2BridgeRuntimeSources(root));
                }
                finally
                {
                    DeleteSourceFixture(root);
                }
            }

            [Fact]
            public void Ros2BridgeRuntimeCompositionRejectsUnregisteredRootPartialWithDifferentFileName()
            {
                var root = CreateSourceFixture(
                    "Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge",
                    "Ros2BridgeRuntime.cs",
                    "Decomposed/Ros2BridgeWorkerLease/RuntimeControl.cs",
                    "Decomposed/Ros2BridgeWorkerLease/WorkerLoop.cs",
                    "Decomposed/Ros2BridgeWorkerLease/PreparationFlow.cs",
                    "Decomposed/Ros2BridgeWorkerLease/ConnectionHandshake.cs",
                    "Decomposed/Ros2BridgeWorkerLease/Retirement.cs",
                    "Decomposed/Ros2BridgeWorkerLease/DisposalAndDiagnostics.cs",
                    "Decomposed/Ros2BridgeWorkerLease/ValueTypes.cs");
                var runtimeRoot = Path.Combine(
                    root,
                    "Packages",
                    "dev.unity2foxglove.ros2bridge",
                    "Runtime",
                    "Ros2Bridge");
                try
                {
                    File.WriteAllText(
                        Path.Combine(runtimeRoot, "ExtraRuntime.cs"),
                        "internal sealed partial class Ros2BridgeWorkerLease { }");
                    Assert.Throws<InvalidDataException>(
                        () => PhaseValidationSourceHelpers.ReadRos2BridgeRuntimeSources(root));
                }
                finally
                {
                    DeleteSourceFixture(root);
                }
            }

            [Fact]
            public void Ros2BridgeRuntimeCompositionRejectsConditionalRootPartial()
            {
                var root = CreateSourceFixture(
                    "Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge",
                    "Ros2BridgeRuntime.cs",
                    "Decomposed/Ros2BridgeWorkerLease/RuntimeControl.cs",
                    "Decomposed/Ros2BridgeWorkerLease/WorkerLoop.cs",
                    "Decomposed/Ros2BridgeWorkerLease/PreparationFlow.cs",
                    "Decomposed/Ros2BridgeWorkerLease/ConnectionHandshake.cs",
                    "Decomposed/Ros2BridgeWorkerLease/Retirement.cs",
                    "Decomposed/Ros2BridgeWorkerLease/DisposalAndDiagnostics.cs",
                    "Decomposed/Ros2BridgeWorkerLease/ValueTypes.cs");
                var runtimeRoot = Path.Combine(
                    root,
                    "Packages",
                    "dev.unity2foxglove.ros2bridge",
                    "Runtime",
                    "Ros2Bridge");
                try
                {
                    File.WriteAllText(
                        Path.Combine(runtimeRoot, "ConditionalWorker.cs"),
                        "#if UNDECLARED_RUNTIME_SYMBOL\ninternal sealed partial class Ros2BridgeWorkerLease { }\n#endif");
                    Assert.Throws<InvalidDataException>(
                        () => PhaseValidationSourceHelpers.ReadRos2BridgeRuntimeSources(root));
                }
                finally
                {
                    DeleteSourceFixture(root);
                }
            }

            [Fact]
            public void Ros2BridgeRuntimeCompositionRejectsConjunctiveConditionalRootPartial()
            {
                var root = CreateSourceFixture(
                    "Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge",
                    "Ros2BridgeRuntime.cs",
                    "Decomposed/Ros2BridgeWorkerLease/RuntimeControl.cs",
                    "Decomposed/Ros2BridgeWorkerLease/WorkerLoop.cs",
                    "Decomposed/Ros2BridgeWorkerLease/PreparationFlow.cs",
                    "Decomposed/Ros2BridgeWorkerLease/ConnectionHandshake.cs",
                    "Decomposed/Ros2BridgeWorkerLease/Retirement.cs",
                    "Decomposed/Ros2BridgeWorkerLease/DisposalAndDiagnostics.cs",
                    "Decomposed/Ros2BridgeWorkerLease/ValueTypes.cs");
                var runtimeRoot = Path.Combine(
                    root,
                    "Packages",
                    "dev.unity2foxglove.ros2bridge",
                    "Runtime",
                    "Ros2Bridge");
                try
                {
                    File.WriteAllText(
                        Path.Combine(runtimeRoot, "ConjunctiveWorker.cs"),
                        "#if EXTRA_WORKER_A && EXTRA_WORKER_B\ninternal sealed partial class Ros2BridgeWorkerLease { }\n#endif");
                    Assert.Throws<InvalidDataException>(
                        () => PhaseValidationSourceHelpers.ReadRos2BridgeRuntimeSources(root));
                }
                finally
                {
                    DeleteSourceFixture(root);
                }
            }

            [Fact]
            public void Ros2BridgeRuntimeCompositionRejectsNegatedConjunctiveConditionalRootPartial()
            {
                var root = CreateSourceFixture(
                    "Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge",
                    "Ros2BridgeRuntime.cs",
                    "Decomposed/Ros2BridgeWorkerLease/RuntimeControl.cs",
                    "Decomposed/Ros2BridgeWorkerLease/WorkerLoop.cs",
                    "Decomposed/Ros2BridgeWorkerLease/PreparationFlow.cs",
                    "Decomposed/Ros2BridgeWorkerLease/ConnectionHandshake.cs",
                    "Decomposed/Ros2BridgeWorkerLease/Retirement.cs",
                    "Decomposed/Ros2BridgeWorkerLease/DisposalAndDiagnostics.cs",
                    "Decomposed/Ros2BridgeWorkerLease/ValueTypes.cs");
                var runtimeRoot = Path.Combine(
                    root,
                    "Packages",
                    "dev.unity2foxglove.ros2bridge",
                    "Runtime",
                    "Ros2Bridge");
                try
                {
                    File.WriteAllText(
                        Path.Combine(runtimeRoot, "NegatedConjunctiveWorker.cs"),
                        "#if EXTRA_WORKER_A && !EXTRA_WORKER_B\ninternal sealed partial class Ros2BridgeWorkerLease { }\n#endif");
                    Assert.Throws<InvalidDataException>(
                        () => PhaseValidationSourceHelpers.ReadRos2BridgeRuntimeSources(root));
                }
                finally
                {
                    DeleteSourceFixture(root);
                }
            }

            [Fact]
            public void Ros2BridgeRuntimeCompositionRejectsMissingRegisteredFragment()
            {
                var root = CreateSourceFixture(
                    "Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge",
                    "Ros2BridgeRuntime.cs",
                    "Decomposed/Ros2BridgeWorkerLease/RuntimeControl.cs",
                    "Decomposed/Ros2BridgeWorkerLease/WorkerLoop.cs",
                    "Decomposed/Ros2BridgeWorkerLease/PreparationFlow.cs",
                    "Decomposed/Ros2BridgeWorkerLease/ConnectionHandshake.cs",
                    "Decomposed/Ros2BridgeWorkerLease/Retirement.cs",
                    "Decomposed/Ros2BridgeWorkerLease/DisposalAndDiagnostics.cs",
                    "Decomposed/Ros2BridgeWorkerLease/ValueTypes.cs");
                var fragment = Path.Combine(
                    root,
                    "Packages",
                    "dev.unity2foxglove.ros2bridge",
                    "Runtime",
                    "Ros2Bridge",
                    "Decomposed",
                    "Ros2BridgeWorkerLease",
                    "RuntimeControl.cs");
                try
                {
                    File.Delete(fragment);
                    Assert.Throws<FileNotFoundException>(
                        () => PhaseValidationSourceHelpers.ReadRos2BridgeRuntimeSources(root));
                }
                finally
                {
                    DeleteSourceFixture(root);
                }
            }

            [Fact]
            public void Ros2CustomCdrEmitterCompositionRejectsNestedDuplicateFragmentName()
            {
                var root = CreateSourceFixture(
                    "Packages/dev.unity2foxglove.ros2bridge/Editor/FoxRun",
                    "Ros2CustomCdrEmitter.cs",
                    "Decomposed/FoxRunBridgeSourceEmitter/DispatchEmission.cs",
                    "Decomposed/FoxRunBridgeSourceEmitter/CdrReaders.cs",
                    "Decomposed/FoxRunBridgeSourceEmitter/CdrWriters.cs",
                    "Decomposed/FoxRunBridgeSourceEmitter/ShapeProjection.cs",
                    "Decomposed/FoxRunBridgeSourceEmitter/NamingAndValidation.cs",
                    "Decomposed/FoxRunBridgeSourceEmitter/DataModels.cs");
                var fragmentDirectory = Path.Combine(
                    root,
                    "Packages",
                    "dev.unity2foxglove.ros2bridge",
                    "Editor",
                    "FoxRun",
                    "Decomposed",
                    "FoxRunBridgeSourceEmitter");
                var nestedDirectory = Path.Combine(fragmentDirectory, "Nested");
                var duplicate = Path.Combine(nestedDirectory, "DispatchEmission.cs");
                try
                {
                    Directory.CreateDirectory(nestedDirectory);
                    File.WriteAllText(duplicate, "internal partial class FoxRunBridgeSourceEmitter { }");
                    Assert.Throws<InvalidDataException>(
                        () => PhaseValidationSourceHelpers.ReadRos2CustomCdrEmitterSources(root));
                }
                finally
                {
                    DeleteSourceFixture(root);
                }
            }

            [Fact]
            public void Ros2CustomCdrEmitterCompositionWithTrailingBlanksParses()
            {
                var root = CreateSourceFixture(
                    "Packages/dev.unity2foxglove.ros2bridge/Editor/FoxRun",
                    "Ros2CustomCdrEmitter.cs",
                    "Decomposed/FoxRunBridgeSourceEmitter/DispatchEmission.cs",
                    "Decomposed/FoxRunBridgeSourceEmitter/CdrReaders.cs",
                    "Decomposed/FoxRunBridgeSourceEmitter/CdrWriters.cs",
                    "Decomposed/FoxRunBridgeSourceEmitter/ShapeProjection.cs",
                    "Decomposed/FoxRunBridgeSourceEmitter/NamingAndValidation.cs",
                    "Decomposed/FoxRunBridgeSourceEmitter/DataModels.cs");
                var paths = new[]
                {
                    Path.Combine(
                        root,
                        "Packages",
                        "dev.unity2foxglove.ros2bridge",
                        "Editor",
                        "FoxRun",
                        "Ros2CustomCdrEmitter.cs"),
                    Path.Combine(
                        root,
                        "Packages",
                        "dev.unity2foxglove.ros2bridge",
                        "Editor",
                        "FoxRun",
                        "Decomposed",
                        "FoxRunBridgeSourceEmitter",
                        "DispatchEmission.cs"),
                };
                try
                {
                    foreach (var path in paths)
                        File.AppendAllText(
                            path,
                            Environment.NewLine + Environment.NewLine,
                            Encoding.UTF8);

                    var source = PhaseValidationSourceHelpers.ReadRos2CustomCdrEmitterSources(root);
                    var diagnostics = CSharpSyntaxTree.ParseText(source)
                        .GetDiagnostics()
                        .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                        .ToArray();
                    Assert.Empty(diagnostics);
                }
                finally
                {
                    DeleteSourceFixture(root);
                }
            }

            private static string CreateSourceFixture(string relativeRoot, params string[] relativeFiles)
            {
                var repositoryRoot = PhaseValidationSourceHelpers.FindRequiredRepoRoot();
                var fixtureRoot = Path.Combine(
                    Path.GetTempPath(),
                    "phase192-source-fixture-" + Guid.NewGuid().ToString("N"));
                try
                {
                    foreach (var relativeFile in relativeFiles)
                    {
                        var source = Path.Combine(
                            repositoryRoot,
                            relativeRoot.Replace('/', Path.DirectorySeparatorChar),
                            relativeFile.Replace('/', Path.DirectorySeparatorChar));
                        var target = Path.Combine(
                            fixtureRoot,
                            relativeRoot.Replace('/', Path.DirectorySeparatorChar),
                            relativeFile.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        File.Copy(source, target);
                    }
                }
                catch
                {
                    DeleteSourceFixture(fixtureRoot);
                    throw;
                }
                return fixtureRoot;
            }

            private static void DeleteSourceFixture(string fixtureRoot)
            {
                if (Directory.Exists(fixtureRoot))
                    Directory.Delete(fixtureRoot, true);
            }

            [Fact]
            public void RestoredSdkTestIdSetRemainsExplicit()
            {
                var source = TestSources.Text(
                    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Decomposed/Harness/RuntimeValidationOptimizationTests/FoxgloveRuntimeSourceCompositionTests.cs");
                var expected = new HashSet<string>(new[]
                {
                    "SplitPythonScannersUseDeclaredSourceSections",
                    "RequiredRepoTextReadsPythonFacadesWithTheirSections",
                    "SchemaGeneratorFacadeDoesNotHideSectionMarkers",
                    "MessagePackInputDispatchEmitterCompositionPreservesDeclaredSections",
                    "RuntimePythonReadersUseTheSplitAwareSourceEntryPoint",
                    "GeneratedSourcePathFilterIsPlatformIndependent",
                    "FoxgloveRuntimeCompositionFailsClosedAndPreservesTrailingGateOrder",
                    "Ros2ForUnitySubscriptionHubCompositionPreservesSplitMethods",
                    "Ros2ForUnitySubscriptionHubCompositionFallsBackToMonolithicFacade",
                    "Ros2ForUnitySubscriptionHubCompositionRejectsMissingFragment",
                    "Ros2ForUnitySubscriptionHubCompositionRejectsUnexpectedFragment",
                    "Ros2ForUnitySubscriptionHubCompositionRejectsMalformedFragmentWrapper",
                    "Ros2ForUnitySubscriptionBindingReaderRejectsUnexpectedFragment",
                    "SharedRos2ForUnitySubscriptionHubHelperReadsMonolithicFacade",
                    "Ros2CustomCdrEmitterCompositionIgnoresTrailingBlankLines",
                    "Ros2BridgeRuntimeCompositionRejectsUnregisteredRootSiblingPartial",
                    "Ros2BridgeRuntimeCompositionRejectsUnregisteredRootPartialWithDifferentFileName",
                    "Ros2BridgeRuntimeCompositionRejectsConditionalRootPartial",
                    "Ros2BridgeRuntimeCompositionRejectsConjunctiveConditionalRootPartial",
                    "Ros2BridgeRuntimeCompositionRejectsNegatedConjunctiveConditionalRootPartial",
                    "Ros2BridgeRuntimeCompositionRejectsMissingRegisteredFragment",
                    "Ros2CustomCdrEmitterCompositionRejectsNestedDuplicateFragmentName",
                    "Ros2CustomCdrEmitterCompositionWithTrailingBlanksParses",
                }, StringComparer.Ordinal);
                var actual = CSharpSyntaxTree.ParseText(source)
                    .GetRoot()
                    .DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Where(method => method.AttributeLists
                        .SelectMany(list => list.Attributes)
                        .Any(attribute => attribute.Name.ToString() is "Fact" or "Theory"))
                    .Where(method => method.Identifier.ValueText != nameof(RestoredSdkTestIdSetRemainsExplicit))
                    .Select(method => method.Identifier.ValueText)
                    .ToHashSet(StringComparer.Ordinal);

                Assert.True(expected.SetEquals(actual),
                    "Restored SDK test IDs changed. Expected: "
                    + string.Join(", ", expected.OrderBy(name => name, StringComparer.Ordinal))
                    + "; actual: "
                    + string.Join(", ", actual.OrderBy(name => name, StringComparer.Ordinal)));
                Assert.Equal(6, Count(source, "[InlineData(") - 1);

                foreach (var (path, methodName) in new[]
                {
                    ("Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/McapReplayEngineReviewTests.cs", "ReplaySourceCompositionPreservesOriginalMemberOrder"),
                    ("Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/RuntimeHarnessTests.cs", "FoxgloveSessionCompositionHasValidSyntaxAndContainsAllMethods"),
                })
                {
                    var standaloneRoot = CSharpSyntaxTree.ParseText(TestSources.Text(path)).GetRoot();
                    Assert.True(standaloneRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                        .Any(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                            && m.Identifier.ValueText == methodName));
                }
            }

            private static int Count(string source, string value)
                => source.Split(new[] { value }, StringSplitOptions.None).Length - 1;
        }
}

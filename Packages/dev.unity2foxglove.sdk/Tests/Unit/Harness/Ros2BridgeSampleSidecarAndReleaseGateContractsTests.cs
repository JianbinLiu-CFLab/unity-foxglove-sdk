// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Structured YAML, JSON, XML, CMake, C++, shell, Python AST, and Roslyn AST contracts for ROS2 Bridge sample, sidecar, and release gate.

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
    /// Verifies structural contracts for the ROS2 Bridge sample scene, Foxglove layout,
    /// C++ sidecar and launch kit, package release validator, and release gate CLI wiring.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class Ros2BridgeSampleSidecarAndReleaseGateContractsTests
    {
        /// <summary>
        /// Verifies the ROS2 Bridge sample asmdef, Unity YAML scene, Foxglove layout JSON,
        /// sidecar CMake/package.xml/C++ source, bash/PowerShell preflight scripts, and bridge provider AST.
        /// </summary>
        [Fact]
        public void Ros2BridgeSampleSceneLayoutAndLaunchKitContractsHold()
        {
            var phase98Root = P46BrParseSingle("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase98Validation.cs");
            var namespacePrefix = P46BrExtractStringField(phase98Root, "NamespacePrefix");
            var requiredProductTopics = P46BrExtractProductTopicList(phase98Root, "RequiredProductTopics");
            var optionalDracoTopic = Assert.Single(P46BrExtractProductTopicList(phase98Root, "OptionalDracoTopic"));
            var layoutTopics = P46BrExtractProductTopicList(phase98Root, "LayoutTopics");
            Assert.NotEmpty(requiredProductTopics);
            Assert.NotEmpty(layoutTopics);
            var allProductTopics = requiredProductTopics.Concat(new[] { optionalDracoTopic }).ToList();
            var requiredRos2Schemas = allProductTopics.Select(item => item.Schema).Distinct(StringComparer.Ordinal).ToList();
            Assert.Equal(allProductTopics.Count, layoutTopics.Count);
            foreach (var product in allProductTopics)
                Assert.True(product.Topic.StartsWith(namespacePrefix + "/", StringComparison.Ordinal), product.Topic);

            var asmdef = JObject.Parse(File.ReadAllText(P46BrResolveFile(
                "Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample/Scripts/Unity2Foxglove.Ros2Bridge.Sample.asmdef")));
            var refs = ((JArray)asmdef["references"]).Values<string>().ToArray();
            Assert.Contains("Unity2Foxglove.Ros2Bridge.Generated", refs);

            var sceneBlocks = P46BrParseUnityYamlDocuments(
                "Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample/Scenes/Ros2BridgeSample.unity");
            Assert.True(sceneBlocks.Count > 5);
            var controllerBlock = sceneBlocks.Single(b =>
                b.Fields.TryGetValue("m_EditorClassIdentifier", out var id)
                && string.Equals(id, "Assembly-CSharp::Ros2BridgeSampleController", StringComparison.Ordinal));
            Assert.True(controllerBlock.Fields.TryGetValue("_provider", out var providerRef)
                && P46BrHasInlineMapKey(providerRef, "fileID"));
            Assert.Contains(sceneBlocks, b =>
                b.Fields.TryGetValue("m_Script", out var scriptRef)
                && P46BrInlineMapValue(scriptRef, "guid") == "6e1c973bf0174cf5ae0ec73f69d8a242");
            Assert.Contains(sceneBlocks, b =>
                b.ListFields.TryGetValue("_foxRunPublishTransportIds", out var transportIds)
                && transportIds.Contains("unity2foxglove.ros2bridge"));
            var sceneTopics = sceneBlocks
                .Where(b => b.Fields.ContainsKey("_topic"))
                .Select(b => b.Fields["_topic"])
                .ToHashSet(StringComparer.Ordinal);
            foreach (var product in allProductTopics)
            {
                var relativeTopic = product.Topic.Substring(namespacePrefix.Length);
                Assert.Contains(relativeTopic, sceneTopics);
            }
            foreach (var (topic, _) in layoutTopics)
                Assert.Contains(topic, sceneTopics);
            Assert.Contains(sceneBlocks, b =>
                b.Fields.TryGetValue("_frameId", out var fid) && string.Equals(fid, "Moving Cube", StringComparison.Ordinal));
            Assert.Contains(sceneBlocks, b =>
                b.Fields.TryGetValue("_childFrameId", out var cfid) && string.Equals(cfid, "Moving Cube", StringComparison.Ordinal));

            var cubeRoot = P46BrParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs");
            Assert.Contains(cubeRoot.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null
                    && SyntaxFactory.AreEquivalent(
                        r.Expression,
                        SyntaxFactory.ParseExpression("_cachedExplicitFrameId ?? SanitizeFrameId(_frameId, gameObject.name)")));

            var layout = JObject.Parse(File.ReadAllText(P46BrResolveFile(
                "Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample/FoxgloveRos2BridgeLayout.json")));
            var layoutTopicPairs = ((JArray)layout["savedProps"]?["topics"])
                .OfType<JObject>()
                .Select(o => (o["topic"]?.Value<string>(), o["schemaName"]?.Value<string>()))
                .ToHashSet();
            foreach (var pair in layoutTopics)
                Assert.Contains(pair, layoutTopicPairs);

            var cmakeTokens = P46BrLexHashCommentTokens("Tools/ros2_bridge/unity2foxglove_ros2_bridge/CMakeLists.txt");
            Assert.True(P46BrHasSeq(cmakeTokens, "install", "(", "DIRECTORY", "launch"));
            Assert.True(P46BrHasSeq(cmakeTokens, "install", "(", "DIRECTORY", "scripts"));
            Assert.True(P46BrHasSeq(cmakeTokens, "find_package", "(", "rclcpp"));
            Assert.True(P46BrHasSeq(cmakeTokens, "find_package", "(", "nlohmann_json"));

            var pkgXml = XDocument.Load(P46BrResolveFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/package.xml"));
            var execDepends = pkgXml.Descendants("exec_depend").Select(e => e.Value.Trim()).ToHashSet(StringComparer.Ordinal);
            Assert.Contains("launch", execDepends);
            Assert.Contains("launch_ros", execDepends);

            var (cppTokens, cppStrings, cppDirectives) = P46BrLexSidecarCppBundle();
            Assert.Contains("init_and_remove_ros_arguments", cppTokens);
            Assert.True(P46BrHasSeq(cppTokens, "parse_args", "(", "non_ros_args", ")"));
            Assert.Contains("read_exact", cppTokens);
            Assert.Contains("create_generic_publisher", cppTokens);
            Assert.True(cppTokens.Contains("nlohmann") || cppDirectives.Any(d => P46BrHasSubstring(d, "nlohmann")));
            Assert.Contains(cppStrings, s => P46BrHasSubstring(s, "0.0.0.0"));
            Assert.Contains(cppStrings, s => P46BrHasSubstring(s, "reject non-loopback host"));
            Assert.Contains(cppStrings, s => s == "cdr-body-only" || P46BrHasSubstring(s, "cdr-body-only"));

            var bashTokens = P46BrLexBashWords("Tools/ros2_bridge/unity2foxglove_ros2_bridge/scripts/run_bridge_sample.sh");
            Assert.True(P46BrHasSeq(bashTokens, "$(", "ros2", "interface", "package", "foxglove_msgs", ")"));
            Assert.False(P46BrHasSeq(
                P46BrLexBashWordsText("interfaces=\"$(ros2 interface package\nfoxglove_msgs)\""),
                "ros2", "interface", "package", "foxglove_msgs"));
            Assert.False(P46BrHasSeq(
                P46BrLexBashWordsText("ros2 interface package; foxglove_msgs"),
                "ros2", "interface", "package", "foxglove_msgs"));
            Assert.True(P46BrHasSeq(
                P46BrLexBashWordsText("interfaces=\"$(ros2 interface package \\\nfoxglove_msgs)\""),
                "$(", "ros2", "interface", "package", "foxglove_msgs", ")"));
            Assert.False(P46BrHasSeq(
                P46BrLexBashWordsText("interfaces=\"$(ros2 interface package\\\nfoxglove_msgs)\""),
                "ros2", "interface", "package", "foxglove_msgs"));
            Assert.False(P46BrHasSeq(
                P46BrLexBashWordsText("interfaces=\"$(ros2 interface package\\\\\nfoxglove_msgs)\""),
                "ros2", "interface", "package", "foxglove_msgs"));
            foreach (var schema in requiredRos2Schemas)
                Assert.True(P46BrHasSeq(bashTokens, schema), schema);

            var (ps1Tokens, ps1Strings) = P46BrLexPs1("Tools/ros2_bridge/unity2foxglove_ros2_bridge/scripts/run_bridge_sample.ps1");
            Assert.True(P46BrHasSeq(ps1Tokens, "\"interface\"", ",", "\"package\"", ",", "\"foxglove_msgs\""));
            foreach (var schema in requiredRos2Schemas)
                Assert.Contains(schema, ps1Strings);

            var providerRoots = P46BrParseWithPartials(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeTransportProvider.cs",
                "UNITY_5_3_OR_NEWER");
            Assert.Contains(providerRoots.SelectMany(r => r.DescendantNodes().OfType<IdentifierNameSyntax>()),
                id => id.Identifier.ValueText == "IFoxRunOrdinaryPayloadMapper");
            Assert.Contains(providerRoots.SelectMany(r => r.DescendantNodes().OfType<MemberAccessExpressionSyntax>()),
                ma => SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("Ros2BridgeFrame.CreateOwned")));
            Assert.Contains(providerRoots.SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                i => SyntaxFactory.AreEquivalent(i, SyntaxFactory.ParseExpression("runtime.TryEnqueue(frame, out reason)")));

            var phase17Root = P46BrParseSingle("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase17Validation.cs");
            Assert.Contains(phase17Root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("samples.Count == 3")));
            Assert.Contains(phase17Root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("bridgeSamples.Count == 1")));
            Assert.Contains(phase17Root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && P46BrHasSubstring(l.Token.ValueText, "dev.unity2foxglove.ros2bridge"));

            var programRoots = P46BrParseWithPartials("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Program.cs");
            var programStrings = programRoots.SelectMany(r => r.DescendantNodes().OfType<LiteralExpressionSyntax>())
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("--phase98-sample-send-all", programStrings);
            Assert.Contains("--phase98-live", programStrings);
            Assert.Contains(programRoots.SelectMany(r => r.DescendantNodes().OfType<IdentifierNameSyntax>()),
                id => id.Identifier.ValueText == "RunPhase98SampleSendAll");

            P46BrAssertValidateUnityPackageAst();
            P46BrAssertRuntimeCsprojCompiles("Phase98Validation.cs");
        }

        /// <summary>
        /// Verifies the ROS2 release gate CLI dispatch, Phase98 evidence boundary alignment,
        /// release package validator AST, and runtime test project wiring.
        /// </summary>
        [Fact]
        public void ReleaseGateEvidenceAndCliWiringContractsHold()
        {
            var programRoots = P46BrParseWithPartials("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Program.cs");
            var programStrings = programRoots.SelectMany(r => r.DescendantNodes().OfType<LiteralExpressionSyntax>())
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("--phase91-ros2-cdr-mcap", programStrings);
            Assert.Contains("--phase92-ros2-product-mcap", programStrings);
            Assert.Contains("--phase93-ros2-full-mcap", programStrings);
            Assert.Contains("--phase98-live", programStrings);
            Assert.Contains("--phase99-live", programStrings);
            Assert.Contains("--evidence-dir", programStrings);
            Assert.Contains(programRoots.SelectMany(r => r.DescendantNodes().OfType<IdentifierNameSyntax>()),
                id => id.Identifier.ValueText == "RunPhase99Live");

            var p98Roots = P46BrParseWithPartials("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase98Validation.cs");
            var p98Strings = p98Roots.SelectMany(r => r.DescendantNodes().OfType<LiteralExpressionSyntax>())
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains(p98Roots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>()),
                m => m.Identifier.ValueText == "GenerateLiveEvidence");
            Assert.Contains("deferred_to_phase99_manual_gate", p98Strings);

            var p98FieldNames = p98Roots.SelectMany(r => r.DescendantNodes().OfType<VariableDeclaratorSyntax>())
                .Select(v => v.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("RequiredProductTopics", p98FieldNames);
            Assert.Contains("OptionalDracoTopic", p98FieldNames);

            var p98PropNames = p98Roots.SelectMany(r => r.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                .Select(p => p.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("ProductTopics", p98PropNames);
            Assert.Contains("AllSchema", p98PropNames);
            Assert.Contains("SentFrames", p98PropNames);

            P46BrAssertValidateUnityPackageAst();
            P46BrAssertRuntimeCsprojCompiles("Phase99Validation.cs");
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

        private sealed class P46BrYamlDoc
        {
            public Dictionary<string, string> Fields { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
            public Dictionary<string, List<string>> ListFields { get; } = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        }

        private static bool P46BrHasInlineMapKey(string inlineMap, string key)
            => P46BrParseInlineMap(inlineMap).ContainsKey(key);

        private static string P46BrInlineMapValue(string inlineMap, string key)
            => P46BrParseInlineMap(inlineMap).TryGetValue(key, out var val) ? val : null;

        private static Dictionary<string, string> P46BrParseInlineMap(string inlineMap)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrWhiteSpace(inlineMap))
                return result;
            var trimmed = inlineMap.Trim();
            if (trimmed.Length < 2 || trimmed[0] != '{' || trimmed[trimmed.Length - 1] != '}')
                return result;
            var inner = trimmed.Substring(1, trimmed.Length - 2);
            foreach (var part in inner.Split(','))
            {
                var colon = part.IndexOf(':');
                if (colon <= 0)
                    continue;
                result[part.Substring(0, colon).Trim()] = part.Substring(colon + 1).Trim();
            }
            return result;
        }

        private static List<P46BrYamlDoc> P46BrParseUnityYamlDocuments(string relativePath)
        {
            var rawLines = File.ReadAllLines(P46BrResolveFile(relativePath));
            Assert.True(rawLines.Length > 0 && rawLines[0].Length >= 5 && rawLines[0].Substring(0, 5) == "%YAML");
            var docs = new List<P46BrYamlDoc>();
            P46BrYamlDoc current = null;
            string activeListKey = null;
            foreach (var raw in rawLines)
            {
                if (raw.Length >= 7 && raw.Substring(0, 7) == "--- !u!")
                {
                    current = new P46BrYamlDoc();
                    docs.Add(current);
                    activeListKey = null;
                    continue;
                }
                if (current == null)
                    continue;
                var trimmed = raw.Trim();
                if (trimmed.Length == 0)
                    continue;
                if (trimmed.Length >= 2 && trimmed[0] == '-' && trimmed[1] == ' ' && activeListKey != null)
                {
                    if (!current.ListFields.TryGetValue(activeListKey, out var items))
                    {
                        items = new List<string>();
                        current.ListFields[activeListKey] = items;
                    }
                    items.Add(trimmed.Substring(2).Trim());
                    continue;
                }
                var colon = trimmed.IndexOf(':');
                if (colon > 0)
                {
                    var key = trimmed.Substring(0, colon).Trim();
                    var value = trimmed.Substring(colon + 1).Trim();
                    if (value.Length == 0)
                    {
                        activeListKey = key;
                    }
                    else
                    {
                        activeListKey = null;
                        current.Fields[key] = value;
                    }
                }
            }
            return docs;
        }

        private static string P46BrExtractStringField(CompilationUnitSyntax root, string fieldName)
        {
            var variable = root.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == fieldName);
            var literal = Assert.IsType<LiteralExpressionSyntax>(variable.Initializer?.Value);
            Assert.True(literal.IsKind(SyntaxKind.StringLiteralExpression));
            return literal.Token.ValueText;
        }

        private static List<(string Topic, string Schema)> P46BrExtractProductTopicList(CompilationUnitSyntax root, string fieldName)
        {
            var variable = root.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == fieldName);
            var list = new List<(string Topic, string Schema)>();
            foreach (var creation in variable.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
            {
                if (creation.Type.ToString() != "ProductTopic" || creation.ArgumentList == null || creation.ArgumentList.Arguments.Count != 2)
                    continue;
                var topicLit = Assert.IsType<LiteralExpressionSyntax>(creation.ArgumentList.Arguments[0].Expression);
                var schemaLit = Assert.IsType<LiteralExpressionSyntax>(creation.ArgumentList.Arguments[1].Expression);
                list.Add((topicLit.Token.ValueText, schemaLit.Token.ValueText));
            }
            return list;
        }

        private static List<string> P46BrLexBashWords(string relativePath)
            => P46BrLexBashWordsText(File.ReadAllText(P46BrResolveFile(relativePath)));

        private static string P46BrStripBashLineContinuations(string text)
        {
            var lf = text.Replace("\r\n", "\n");
            var sb = new StringBuilder(lf.Length);
            var inSingleQuote = false;
            var i = 0;
            while (i < lf.Length)
            {
                var ch = lf[i];
                if (inSingleQuote)
                {
                    if (ch == '\'')
                        inSingleQuote = false;
                    sb.Append(ch);
                    i++;
                    continue;
                }
                if (ch == '\'')
                {
                    inSingleQuote = true;
                    sb.Append(ch);
                    i++;
                    continue;
                }
                if (ch == '\\' && i + 1 < lf.Length)
                {
                    if (lf[i + 1] == '\n')
                    {
                        i += 2;
                        continue;
                    }
                    sb.Append(ch);
                    sb.Append(lf[i + 1]);
                    i += 2;
                    continue;
                }
                sb.Append(ch);
                i++;
            }
            return sb.ToString();
        }

        private static List<string> P46BrLexBashWordsText(string text)
        {
            var normalized = P46BrStripBashLineContinuations(text);
            var tokens = new List<string>();
            foreach (var rawLine in normalized.Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line[0] == '#')
                {
                    tokens.Add("\n");
                    continue;
                }
                var i = 0;
                while (i < line.Length)
                {
                    var ch = line[i];
                    if (ch == '#' && (i == 0 || char.IsWhiteSpace(line[i - 1])))
                        break;
                    if (ch == '$' && i + 1 < line.Length && line[i + 1] == '(')
                    {
                        tokens.Add("$(");
                        i += 2;
                        continue;
                    }
                    if (ch == ')' || ch == ';')
                    {
                        tokens.Add(ch.ToString());
                        i++;
                        continue;
                    }
                    if (char.IsWhiteSpace(ch) || ch == '"' || ch == '\'' || ch == '(' || ch == '$' || ch == '=')
                    {
                        i++;
                        continue;
                    }
                    var start = i;
                    while (i < line.Length && !char.IsWhiteSpace(line[i])
                        && line[i] != '"' && line[i] != '\'' && line[i] != '(' && line[i] != ')'
                        && line[i] != '$' && line[i] != '=' && line[i] != ';')
                    {
                        i++;
                    }
                    tokens.Add(line.Substring(start, i - start));
                }
                tokens.Add("\n");
            }
            return tokens;
        }

        private static List<string> P46BrLexHashCommentTokens(string relativePath)
        {
            var text = File.ReadAllText(P46BrResolveFile(relativePath));
            var tokens = new List<string>();
            var i = 0;
            while (i < text.Length)
            {
                var ch = text[i];
                if (char.IsWhiteSpace(ch))
                {
                    i++;
                    continue;
                }
                if (ch == '#')
                {
                    while (i < text.Length && text[i] != '\n')
                        i++;
                    continue;
                }
                if (ch == '"' || ch == '\'')
                {
                    var quote = ch;
                    i++;
                    var sb = new StringBuilder();
                    while (i < text.Length && text[i] != quote)
                    {
                        if (sourceEscape(text, quote, ref i, sb))
                            continue;
                        sb.Append(text[i++]);
                    }
                    if (i < text.Length)
                        i++;
                    tokens.Add(sb.ToString());
                    continue;
                }
                if (ch == '(' || ch == ')' || ch == '{' || ch == '}' || ch == ';' || ch == '=')
                {
                    tokens.Add(ch.ToString());
                    i++;
                    continue;
                }
                var start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i])
                    && text[i] != '(' && text[i] != ')' && text[i] != '{' && text[i] != '}'
                    && text[i] != ';' && text[i] != '=' && text[i] != '"' && text[i] != '\'' && text[i] != '#')
                {
                    i++;
                }
                tokens.Add(text.Substring(start, i - start));
            }
            return tokens;

            static bool sourceEscape(string s, char quote, ref int idx, StringBuilder sb)
            {
                if (quote == '"' && s[idx] == '\\' && idx + 1 < s.Length)
                {
                    sb.Append(s[idx + 1]);
                    idx += 2;
                    return true;
                }
                return false;
            }
        }

        private static (List<string> Tokens, List<string> Strings) P46BrLexPs1(string relativePath)
        {
            var text = File.ReadAllText(P46BrResolveFile(relativePath));
            var tokens = new List<string>();
            var strings = new List<string>();
            var i = 0;
            while (i < text.Length)
            {
                var ch = text[i];
                if (char.IsWhiteSpace(ch))
                {
                    i++;
                    continue;
                }
                if (ch == '#')
                {
                    while (i < text.Length && text[i] != '\n')
                        i++;
                    continue;
                }
                if (ch == '"' || ch == '\'')
                {
                    var quote = ch;
                    i++;
                    var sb = new StringBuilder();
                    while (i < text.Length && text[i] != quote)
                    {
                        if (quote == '"' && text[i] == '`' && i + 1 < text.Length)
                        {
                            sb.Append(text[i + 1]);
                            i += 2;
                        }
                        else
                        {
                            sb.Append(text[i++]);
                        }
                    }
                    if (i < text.Length)
                        i++;
                    var val = sb.ToString();
                    strings.Add(val);
                    tokens.Add("\"" + val + "\"");
                    continue;
                }
                if (ch == ',' || ch == '(' || ch == ')' || ch == '{' || ch == '}' || ch == '@')
                {
                    tokens.Add(ch.ToString());
                    i++;
                    continue;
                }
                var start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i])
                    && text[i] != ',' && text[i] != '(' && text[i] != ')' && text[i] != '{'
                    && text[i] != '}' && text[i] != '"' && text[i] != '\'' && text[i] != '#')
                {
                    i++;
                }
                tokens.Add(text.Substring(start, i - start));
            }
            return (tokens, strings);
        }

        private static (List<string> Tokens, List<string> Strings, List<string> Directives) P46BrLexSidecarCppBundle()
        {
            var tokens = new List<string>();
            var strings = new List<string>();
            var directives = new List<string>();
            var mainCpp = P46BrResolveFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge.cpp");
            var inlDir = P46BrResolveFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge");
            var files = new List<string> { mainCpp };
            if (Directory.Exists(inlDir))
                files.AddRange(Directory.GetFiles(inlDir, "*.inl").OrderBy(p => p, StringComparer.Ordinal));
            foreach (var f in files)
                P46BrLexCppInto(File.ReadAllText(f), tokens, strings, directives);
            return (tokens, strings, directives);
        }

        private static void P46BrLexCppInto(string source, List<string> tokens, List<string> strings, List<string> directives)
        {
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
        }

        private static bool P46BrHasSubstring(string text, string needle)
            => text != null && text.IndexOf(needle, StringComparison.Ordinal) >= 0;

        private static bool P46BrHasSeq(IReadOnlyList<string> tokens, params string[] sequence)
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

        private static void P46BrAssertRuntimeCsprojCompiles(params string[] fileNames)
        {
            var doc = XDocument.Load(P46BrResolveFile("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var includes = doc.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => e.Attribute("Include")?.Value?.Replace('\\', '/'))
                .Where(v => !string.IsNullOrEmpty(v))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var name in fileNames)
                Assert.Contains(name, includes);
        }

        private static CompilationUnitSyntax P46BrParseSingle(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P46BrResolveFile(relativePath))).GetCompilationUnitRoot();

        private static List<CompilationUnitSyntax> P46BrParseWithPartials(string relativePath, params string[] symbols)
        {
            var opts = symbols != null && symbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(symbols)
                : CSharpParseOptions.Default;
            var fullPath = P46BrResolveFile(relativePath);
            var dir = Path.GetDirectoryName(fullPath);
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            var list = new List<CompilationUnitSyntax>
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), opts).GetCompilationUnitRoot()
            };
            foreach (var partial in Directory.GetFiles(dir, stem + ".*.cs").OrderBy(p => p, StringComparer.Ordinal))
                list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(partial), opts).GetCompilationUnitRoot());
            var decompDir = Path.Combine(dir, "Decomposed", stem);
            if (Directory.Exists(decompDir))
            {
                foreach (var partial in Directory.GetFiles(decompDir, "*.cs").OrderBy(p => p, StringComparer.Ordinal))
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(partial), opts).GetCompilationUnitRoot());
            }
            return list;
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

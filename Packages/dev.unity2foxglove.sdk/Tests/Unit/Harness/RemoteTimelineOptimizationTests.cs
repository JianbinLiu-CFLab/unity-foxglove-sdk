// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-95 remote timeline validation source-shape checks.

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "140-95")]
    [Trait("Domain", "Harness")]
    public sealed class RemoteTimelineOptimizationTests
    {
        private static readonly string CachedRepoRoot = FindRepoRoot();

        [Fact]
        public void Phase139ReadersCacheRepoRootAndSourceReads()
        {
            foreach (var file in new[]
            {
                "Phase139Validation.cs",
                "Phase139BValidation.cs",
                "Phase139CValidation.cs",
                "Phase139DValidation.cs"
            })
            {
                var root = CSharpSyntaxTree.ParseText(RuntimeText(file)).GetRoot();
                var fields = root.DescendantNodes().OfType<FieldDeclarationSyntax>().ToArray();
                Assert.True(fields.Any(f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                    && f.Declaration.Type.ToString() == "string"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "CachedRepoRoot")));
                Assert.True(fields.Any(f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                    && f.Declaration.Type.ToString() == "Dictionary<string, string>"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "SourceCache")));
                Assert.True(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Any(m => SyntaxFactory.AreEquivalent(m, SyntaxFactory.ParseExpression("SourceCache.TryGetValue"))));
            }
        }

        [Fact]
        public void Phase139DReadsAllServerPartialsThroughOneCachedAggregator()
        {
            var root = CSharpSyntaxTree.ParseText(RuntimeText("Phase139DValidation.cs")).GetRoot();
            var stringLiterals = root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(lit => lit.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(lit => lit.Token.ValueText)
                .ToArray();

            Assert.True(stringLiterals.Any(s => s.EndsWith("FoxgloveManager.Server.cs", StringComparison.Ordinal)));
            Assert.True(stringLiterals.Any(s => s.EndsWith("FoxgloveManager.Server.RemoteMcap.cs", StringComparison.Ordinal)));
            Assert.True(stringLiterals.Any(s => s.EndsWith("FoxgloveManager.Server.ReplayCursor.cs", StringComparison.Ordinal)));
            Assert.True(stringLiterals.Any(s => s.EndsWith("FoxgloveManager.Server.Secrets.cs", StringComparison.Ordinal)));
            var aggregators = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Count(m => m.Identifier.ValueText == "ReadManagerServerSources"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ReturnType.ToString() == "string"
                    && m.ParameterList.Parameters.Count == 0);
            Assert.Equal(1, aggregators);
            Assert.False(root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword))
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "ManagerServerSourcePath")));
        }

        [Fact]
        public void CursorBridgeKeepsDomConstructionOutOfRenderLoop()
        {
            var helperSource = Text("Tools/foxglove-extensions/unity-cursor-bridge/src/helpers.ts");
            var panelSource = Text("Tools/foxglove-extensions/unity-cursor-bridge/src/panel.ts");
            var domSource = Text("Tools/foxglove-extensions/unity-cursor-bridge/src/panel_dom.ts");
            var render = ExtractFunction(panelSource, "context.onRender =");

            // Phase 140K Stage 1 promoted the cursor rate to a panel setting. Phase 164 caches the
            // derived interval outside onRender so the render loop only reads the current value.
            Assert.Contains("export const DEFAULT_MAX_HZ = 60;", helperSource, StringComparison.Ordinal);
            Assert.Contains("let minIntervalMs = 1000 / state.maxHz;", panelSource, StringComparison.Ordinal);
            Assert.Contains("minIntervalMs = 1000 / state.maxHz;", panelSource, StringComparison.Ordinal);
            Assert.Contains("shouldSendCursor(", render, StringComparison.Ordinal);
            Assert.Contains("state.enabled", render, StringComparison.Ordinal);
            Assert.Contains("currentTime", render, StringComparison.Ordinal);
            Assert.Contains("lastCursorSec", render, StringComparison.Ordinal);
            Assert.Contains("lastCursorNsec", render, StringComparison.Ordinal);
            Assert.Contains("lastSentAtMs", render, StringComparison.Ordinal);
            Assert.Contains("nowMs", render, StringComparison.Ordinal);
            Assert.Contains("minIntervalMs", render, StringComparison.Ordinal);
            Assert.Contains("renderState.didSeek === true", render, StringComparison.Ordinal);
            Assert.Contains(
                "shouldSendCursor(state.enabled,currentTime,lastCursorSec,lastCursorNsec,lastSentAtMs,nowMs,minIntervalMs,renderState.didSeek===true,)",
                CompactWhitespace(render),
                StringComparison.Ordinal);
            Assert.DoesNotContain("1000 / state.maxHz", render, StringComparison.Ordinal);
            Assert.Contains("export function buildPanelDom", domSource, StringComparison.Ordinal);
            Assert.Contains("panel.replayTime.textContent", render, StringComparison.Ordinal);
            Assert.DoesNotContain("replaceChildren", render, StringComparison.Ordinal);
        }

        [Fact]
        public void ExtractFunctionIgnoresLiteralBraces()
        {
            const string source = @"
context.onRender = () => {
  const label = ""{literal}"";
  const format = ""value {0}"";
  keepMe();
};
function later() { dropMe(); }";

            var renderLines = ExtractFunction(source, "context.onRender =")
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Select(line => line.Trim())
                .ToArray();

            Assert.True(renderLines.Any(line => string.Equals(line, "keepMe();", StringComparison.Ordinal)));
            Assert.False(renderLines.Any(line => line.StartsWith("function later()", StringComparison.Ordinal)));
        }

        [Fact]
        public void ExtractFunctionIgnoresTemplateInterpolationBraces()
        {
            const string source = @"
context.onRender = () => {
  const label = `value ${x ? ""{nested}"" : ""plain""}`;
  keepMe();
};
function later() { dropMe(); }";

            var renderLines = ExtractFunction(source, "context.onRender =")
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Select(line => line.Trim())
                .ToArray();

            Assert.True(renderLines.Any(line => string.Equals(line, "keepMe();", StringComparison.Ordinal)));
            Assert.False(renderLines.Any(line => line.StartsWith("function later()", StringComparison.Ordinal)));
        }

        [Fact]
        public void Phase14095MigratedConsolePhaseIsRemoved()
        {
            var registryRoot = CSharpSyntaxTree.ParseText(RuntimeText("PhaseValidationRegistry.cs")).GetRoot();
            Assert.False(registryRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Any(lit => lit.IsKind(SyntaxKind.StringLiteralExpression) && lit.Token.ValueText == "--phase140-95"));
            Assert.False(registryRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "Phase140_95Validation"));

            var projectDoc = XDocument.Parse(RuntimeText("FoxgloveSdk.Tests.csproj"));
            Assert.False(projectDoc.Descendants().Attributes()
                .Any(attr => attr.Value.Replace('\\', '/').EndsWith("Phase140_95Validation.cs", StringComparison.Ordinal)));
        }

        private static string RuntimeText(string fileName)
            => Text("Packages/dev.unity2foxglove.sdk/Tests/Runtime/" + fileName);

        private static string Text(string relativePath)
        {
            var path = Path.Combine(CachedRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "Expected source file: " + path);
            return File.ReadAllText(path);
        }

        private static string ExtractFunction(string source, string signature)
        {
            var index = source.IndexOf(signature, StringComparison.Ordinal);
            if (index < 0)
                return string.Empty;

            var brace = source.IndexOf('{', index);
            if (brace < 0)
                return string.Empty;

            var depth = 0;
            var inString = false;
            var inChar = false;
            var inLineComment = false;
            var inBlockComment = false;
            var templateDepth = 0;
            for (var i = brace; i < source.Length; i++)
            {
                var ch = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';

                if (inLineComment)
                {
                    if (ch == '\n')
                        inLineComment = false;
                    continue;
                }

                if (inBlockComment)
                {
                    if (ch == '*' && next == '/')
                    {
                        inBlockComment = false;
                        i++;
                    }
                    continue;
                }

                if (inString)
                {
                    if (ch == '"' && !IsEscaped(source, i))
                        inString = false;
                    continue;
                }

                if (inChar)
                {
                    if (ch == '\'' && !IsEscaped(source, i))
                        inChar = false;
                    continue;
                }

                if (templateDepth > 0)
                {
                    if (ch == '`' && !IsEscaped(source, i))
                    {
                        templateDepth = 0;
                        continue;
                    }
                    continue;
                }

                if (ch == '/' && next == '/')
                {
                    inLineComment = true;
                    i++;
                    continue;
                }

                if (ch == '/' && next == '*')
                {
                    inBlockComment = true;
                    i++;
                    continue;
                }

                if (ch == '"')
                {
                    inString = true;
                    continue;
                }

                if (ch == '\'')
                {
                    inChar = true;
                    continue;
                }

                if (ch == '`')
                {
                    templateDepth = 1;
                    continue;
                }

                if (ch == '{') depth++;
                else if (ch == '}')
                {
                    depth--;
                    if (depth == 0)
                        return source.Substring(index, i - index + 1);
                }
            }

            return source.Substring(index);
        }

        private static bool IsEscaped(string source, int index)
        {
            var slashCount = 0;
            for (var i = index - 1; i >= 0 && source[i] == '\\'; i--)
                slashCount++;
            return slashCount % 2 == 1;
        }

        private static int Count(string source, string value)
        {
            var count = 0;
            var index = 0;
            while ((index = source.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }

            return count;
        }

        private static string CompactWhitespace(string source)
        {
            var compact = new StringBuilder(source.Length);
            foreach (var character in source)
            {
                if (!char.IsWhiteSpace(character))
                    compact.Append(character);
            }

            return compact.ToString();
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }
    }
}

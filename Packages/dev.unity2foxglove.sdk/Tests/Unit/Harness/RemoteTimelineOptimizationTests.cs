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
            var panelSource = Text("Tools/foxglove-extensions/unity-cursor-bridge/src/panel.ts");
            var render = ExtractFunction(panelSource, "context.onRender =");
            Assert.NotEmpty(render);

            // Phase 140K Stage 1 promoted the cursor rate to a panel setting. Phase 164 caches the
            // derived interval outside onRender so the render loop only reads the current value.
            Assert.DoesNotContain("1000 / state.maxHz", render, StringComparison.Ordinal);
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
        public void ExtractFunctionIgnoresRegexLiteralQuotesAndBraces()
        {
            const string source = @"
const quote = /""/;
context.onRender = () => {
  if (enabled) /[}]/.test(text);
  if ((a + b) / c > 0) /}/.test(text);
  const interval = 1000 / state.maxHz;
  const escaped = text.replace(/}/g, """");
  panel.replaceChildren();
};
function later() { dropMe(); }";

            var render = ExtractFunction(source, "context.onRender =");
            Assert.NotEmpty(render);
            var renderLines = render
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Select(line => line.Trim())
                .ToArray();

            Assert.True(renderLines.Any(line => string.Equals(line, "panel.replaceChildren();", StringComparison.Ordinal)));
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
            var sigTokens = TokenizeTypeScript(signature);
            if (sigTokens.Count == 0)
                return string.Empty;
            var tokens = TokenizeTypeScript(source);
            var matchTokenIndex = -1;
            for (var i = 0; i <= tokens.Count - sigTokens.Count; i++)
            {
                var matched = true;
                for (var j = 0; j < sigTokens.Count; j++)
                {
                    if (!string.Equals(tokens[i + j].Text, sigTokens[j].Text, StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched)
                {
                    matchTokenIndex = i;
                    break;
                }
            }
            if (matchTokenIndex < 0)
                return string.Empty;

            var startOffset = tokens[matchTokenIndex].Start;
            var braceTokenIndex = -1;
            for (var i = matchTokenIndex + sigTokens.Count; i < tokens.Count; i++)
            {
                if (tokens[i].Text == "{")
                {
                    braceTokenIndex = i;
                    break;
                }
            }
            if (braceTokenIndex < 0)
                return string.Empty;

            var depth = 0;
            for (var i = braceTokenIndex; i < tokens.Count; i++)
            {
                if (tokens[i].Text == "{")
                {
                    depth++;
                }
                else if (tokens[i].Text == "}")
                {
                    depth--;
                    if (depth == 0)
                        return source.Substring(startOffset, tokens[i].End - startOffset);
                }
            }

            return source.Substring(startOffset);
        }

        private static System.Collections.Generic.List<(string Text, int Start, int End)> TokenizeTypeScript(string source)
        {
            var tokens = new System.Collections.Generic.List<(string Text, int Start, int End)>();
            var parenIsCondition = new System.Collections.Generic.Stack<bool>();
            var i = 0;
            var prevCanPrecedeRegex = true;
            var prevIsConditionKeyword = false;
            var prevWasDot = false;
            while (i < source.Length)
            {
                var ch = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';
                if (char.IsWhiteSpace(ch))
                {
                    i++;
                    continue;
                }
                if (ch == '/' && next == '/')
                {
                    i += 2;
                    while (i < source.Length && source[i] != '\n')
                        i++;
                    continue;
                }
                if (ch == '/' && next == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/'))
                        i++;
                    i = Math.Min(i + 2, source.Length);
                    continue;
                }
                if (ch == '/' && prevCanPrecedeRegex)
                {
                    var start = i++;
                    var inCharClass = false;
                    while (i < source.Length && source[i] != '\n')
                    {
                        if (source[i] == '\\' && i + 1 < source.Length)
                        {
                            i += 2;
                            continue;
                        }
                        if (source[i] == '[')
                        {
                            inCharClass = true;
                        }
                        else if (source[i] == ']')
                        {
                            inCharClass = false;
                        }
                        else if (source[i] == '/' && !inCharClass)
                        {
                            i++;
                            while (i < source.Length && char.IsLetter(source[i]))
                                i++;
                            break;
                        }
                        i++;
                    }
                    tokens.Add((source.Substring(start, i - start), start, i));
                    prevCanPrecedeRegex = false;
                    prevIsConditionKeyword = false;
                    prevWasDot = false;
                    continue;
                }
                if (ch == '"' || ch == '\'')
                {
                    var quote = ch;
                    var start = i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '\\') { i += 2; continue; }
                        if (source[i] == quote) { i++; break; }
                        i++;
                    }
                    tokens.Add((source.Substring(start, i - start), start, i));
                    prevCanPrecedeRegex = false;
                    prevIsConditionKeyword = false;
                    prevWasDot = false;
                    continue;
                }
                if (ch == '`')
                {
                    var start = i++;
                    var exprDepth = 0;
                    while (i < source.Length)
                    {
                        if (source[i] == '\\') { i += 2; continue; }
                        if (exprDepth == 0 && source[i] == '`') { i++; break; }
                        if (exprDepth == 0 && source[i] == '$' && i + 1 < source.Length && source[i + 1] == '{')
                        {
                            exprDepth = 1;
                            i += 2;
                            continue;
                        }
                        if (exprDepth > 0)
                        {
                            if (source[i] == '/' && i + 1 < source.Length && source[i + 1] == '/')
                            {
                                i += 2;
                                while (i < source.Length && source[i] != '\n') i++;
                                continue;
                            }
                            if (source[i] == '/' && i + 1 < source.Length && source[i + 1] == '*')
                            {
                                i += 2;
                                while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                                i = Math.Min(i + 2, source.Length);
                                continue;
                            }
                            if (source[i] == '"' || source[i] == '\'')
                            {
                                var q = source[i++];
                                while (i < source.Length)
                                {
                                    if (source[i] == '\\') { i += 2; continue; }
                                    if (source[i] == q) { i++; break; }
                                    i++;
                                }
                                continue;
                            }
                            if (source[i] == '{') exprDepth++;
                            else if (source[i] == '}') exprDepth--;
                        }
                        i++;
                    }
                    tokens.Add((source.Substring(start, i - start), start, i));
                    prevCanPrecedeRegex = false;
                    prevIsConditionKeyword = false;
                    prevWasDot = false;
                    continue;
                }
                if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '$')
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_' || source[i] == '$'))
                        i++;
                    var ident = source.Substring(start, i - start);
                    tokens.Add((ident, start, i));
                    if (prevWasDot)
                    {
                        prevCanPrecedeRegex = false;
                        prevIsConditionKeyword = false;
                    }
                    else
                    {
                        prevCanPrecedeRegex = ident == "return" || ident == "case" || ident == "throw"
                            || ident == "typeof" || ident == "void" || ident == "delete"
                            || ident == "in" || ident == "instanceof" || ident == "of"
                            || ident == "new" || ident == "yield" || ident == "await"
                            || ident == "else" || ident == "do" || ident == "export" || ident == "default";
                        prevIsConditionKeyword = ident == "if" || ident == "while" || ident == "for" || ident == "with"
                            || (ident == "await" && prevIsConditionKeyword);
                    }
                    prevWasDot = false;
                    continue;
                }
                if ((ch == '+' && next == '+') || (ch == '-' && next == '-'))
                {
                    tokens.Add((source.Substring(i, 2), i, i + 2));
                    i += 2;
                    prevCanPrecedeRegex = false;
                    prevIsConditionKeyword = false;
                    prevWasDot = false;
                    continue;
                }
                tokens.Add((ch.ToString(), i, i + 1));
                if (ch == '(')
                {
                    parenIsCondition.Push(prevIsConditionKeyword);
                    prevCanPrecedeRegex = true;
                }
                else if (ch == ')')
                {
                    prevCanPrecedeRegex = parenIsCondition.Count > 0 && parenIsCondition.Pop();
                }
                else
                {
                    prevCanPrecedeRegex = ch == ',' || ch == '=' || ch == ':' || ch == '?'
                        || ch == '!' || ch == '[' || ch == '{' || ch == '}' || ch == ';'
                        || ch == '&' || ch == '|' || ch == '^' || ch == '~' || ch == '+'
                        || ch == '-' || ch == '*' || ch == '%' || ch == '<' || ch == '>';
                }
                prevIsConditionKeyword = false;
                prevWasDot = ch == '.';
                i++;
            }
            return tokens;
        }

        private static bool IsEscaped(string source, int index)
        {
            var slashCount = 0;
            for (var i = index - 1; i >= 0 && source[i] == '\\'; i--)
                slashCount++;
            return slashCount % 2 == 1;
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

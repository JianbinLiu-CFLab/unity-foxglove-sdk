// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/TestHelpers
// Purpose: Shared Terun catalog contract assertions used by Terun and boundary contract tests.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.TestHelpers
{
    /// <summary>
    /// Shared contract checks for Terun publish panel catalog field typing and manager catalog snapshotting.
    /// </summary>
    internal static class TerunCatalogBoundaryHelper
    {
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

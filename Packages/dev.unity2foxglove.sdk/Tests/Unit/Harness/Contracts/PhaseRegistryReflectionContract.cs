// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness/Contracts
// Purpose: Structured Roslyn AST and reflection reader for PhaseValidationRegistry metadata contracts.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness.Contracts
{
    /// <summary>
    /// Structured metadata for one registered entry in <c>PhaseValidationRegistry.All</c>.
    /// </summary>
    internal sealed class PhaseRegistryEntry
    {
        public PhaseRegistryEntry(
            string kind,
            string category,
            string flag,
            string description,
            string targetMethodExpression,
            bool includeInDefault,
            IReadOnlyList<string> evidenceFlags,
            IReadOnlyList<string> aliases)
        {
            Kind = kind;
            Category = category;
            Flag = flag;
            Description = description;
            TargetMethodExpression = targetMethodExpression;
            IncludeInDefault = includeInDefault;
            EvidenceFlags = evidenceFlags;
            Aliases = aliases;
        }

        public string Kind { get; }
        public string Category { get; }
        public string Flag { get; }
        public string Description { get; }
        public string TargetMethodExpression { get; }
        public bool IncludeInDefault { get; }
        public IReadOnlyList<string> EvidenceFlags { get; }
        public IReadOnlyList<string> Aliases { get; }

        public bool HasEvidence(string evidenceName)
        {
            return EvidenceFlags.Any(e => string.Equals(e, evidenceName, StringComparison.Ordinal));
        }

        public IEnumerable<string> AllFlags()
        {
            if (!string.IsNullOrEmpty(Flag))
                yield return Flag;
            for (var i = 0; i < Aliases.Count; i++)
                yield return Aliases[i];
        }
    }

    /// <summary>
    /// Reads <c>PhaseValidationRegistry</c> metadata via Roslyn AST or runtime reflection without
    /// raw-string source searches.
    /// </summary>
    internal static class PhaseRegistryReflectionContract
    {
        public const string RegistryRelativePath = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs";

        private static readonly HashSet<string> RegistrationFactories = new HashSet<string>(StringComparer.Ordinal)
        {
            "Ci",
            "Local",
            "DefaultOnly",
            "Manual",
        };

        /// <summary>
        /// Loads all entries from <c>PhaseValidationRegistry.cs</c> using Roslyn AST parsing under the given symbols.
        /// </summary>
        public static IReadOnlyList<PhaseRegistryEntry> LoadEntriesFromSourceAst(params string[] preprocessorSymbols)
        {
            var root = RoslynNegativeContractAssert.ParseRepositoryFile(RegistryRelativePath, preprocessorSymbols);
            return ExtractEntriesFromSyntax(root);
        }

        /// <summary>
        /// Loads all entries including optional R2FU-guarded entries (<c>UNITY2FOXGLOVE_R2FU_VALIDATION</c>).
        /// </summary>
        public static IReadOnlyList<PhaseRegistryEntry> LoadAllKnownEntries()
        {
            return LoadEntriesFromSourceAst("UNITY2FOXGLOVE_R2FU_VALIDATION");
        }

        /// <summary>
        /// Extracts structured entries from a compiled runtime test assembly containing <c>PhaseValidationRegistry</c>.
        /// </summary>
        public static IReadOnlyList<PhaseRegistryEntry> LoadEntriesFromCompiledAssembly(Assembly runtimeTestsAssembly)
        {
            if (runtimeTestsAssembly == null)
                throw new ArgumentNullException(nameof(runtimeTestsAssembly));

            var registryType = runtimeTestsAssembly.GetType("Unity.FoxgloveSDK.Tests.PhaseValidationRegistry", throwOnError: true);
            var allProperty = registryType.GetProperty("All", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (allProperty == null)
                throw new MissingMemberException(registryType.FullName, "All");

            var rawEntries = (System.Collections.IEnumerable)allProperty.GetValue(null);
            var results = new List<PhaseRegistryEntry>();
            foreach (var item in rawEntries)
            {
                var itemType = item.GetType();
                var flag = (string)itemType.GetProperty("Flag")?.GetValue(item) ?? string.Empty;
                var name = (string)itemType.GetProperty("Name")?.GetValue(item) ?? string.Empty;
                var category = itemType.GetProperty("Category")?.GetValue(item)?.ToString() ?? string.Empty;
                var includeInDefault = (bool)(itemType.GetProperty("IncludeInDefault")?.GetValue(item) ?? false);
                var evidenceObj = itemType.GetProperty("Evidence")?.GetValue(item);
                var evidenceFlags = (evidenceObj?.ToString() ?? string.Empty)
                    .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim())
                    .OrderBy(s => s, StringComparer.Ordinal)
                    .ToArray();
                var runDelegate = itemType.GetProperty("Run")?.GetValue(item) as Delegate;
                var targetExpr = runDelegate != null && runDelegate.Method.DeclaringType != null
                    ? runDelegate.Method.DeclaringType.Name + "." + runDelegate.Method.Name
                    : string.Empty;
                var aliases = (itemType.GetProperty("Aliases")?.GetValue(item) as IEnumerable<string>)?.ToArray()
                    ?? Array.Empty<string>();
                var kind = MapCategoryToKind(category, flag);

                results.Add(new PhaseRegistryEntry(
                    kind,
                    category,
                    flag,
                    name,
                    targetExpr,
                    includeInDefault,
                    evidenceFlags,
                    aliases));
            }

            return results;
        }

        /// <summary>
        /// Asserts that no duplicate primary or alias flags exist across <paramref name="entries"/>.
        /// </summary>
        public static void AssertNoDuplicateFlags(IReadOnlyList<PhaseRegistryEntry> entries)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                foreach (var flag in entry.AllFlags())
                {
                    Assert.True(seen.Add(flag), "Duplicate validation flag in PhaseValidationRegistry: " + flag);
                }
            }
        }

        /// <summary>
        /// Finds the single registry entry matching <paramref name="flag"/> and fails with a clear message if absent.
        /// </summary>
        public static PhaseRegistryEntry RequireFlagEntry(IReadOnlyList<PhaseRegistryEntry> entries, string flag)
        {
            var matches = entries
                .Where(e => e.AllFlags().Any(f => string.Equals(f, flag, StringComparison.Ordinal)))
                .ToArray();
            Assert.True(matches.Length == 1,
                "Expected exactly one PhaseValidationRegistry entry for flag '" + flag + "', found " + matches.Length + ".");
            return matches[0];
        }

        /// <summary>
        /// Extracts structured entries from a parsed <c>PhaseValidationRegistry.cs</c> syntax tree.
        /// </summary>
        internal static IReadOnlyList<PhaseRegistryEntry> ExtractEntriesFromSyntax(CompilationUnitSyntax root)
        {
            var allProp = root.DescendantNodes()
                .OfType<PropertyDeclarationSyntax>()
                .Single(p => string.Equals(p.Identifier.ValueText, "All", StringComparison.Ordinal));

            var entries = new List<PhaseRegistryEntry>();
            foreach (var invocation in allProp.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var kind = (invocation.Expression as IdentifierNameSyntax)?.Identifier.ValueText;
                if (kind == null || !RegistrationFactories.Contains(kind))
                    continue;

                var positional = new List<ExpressionSyntax>();
                var named = new Dictionary<string, ExpressionSyntax>(StringComparer.Ordinal);
                foreach (var arg in invocation.ArgumentList.Arguments)
                {
                    if (arg.NameColon != null)
                        named[arg.NameColon.Name.Identifier.ValueText] = arg.Expression;
                    else
                        positional.Add(arg.Expression);
                }

                string flag;
                string description;
                string targetExpr;
                bool defaultInclude;
                string category = MapKindToCategory(kind);
                if (string.Equals(kind, "DefaultOnly", StringComparison.Ordinal))
                {
                    flag = string.Empty;
                    description = ReadStringLiteral(positional.ElementAtOrDefault(0));
                    targetExpr = positional.ElementAtOrDefault(1)?.ToString() ?? string.Empty;
                    defaultInclude = true;
                }
                else
                {
                    flag = ReadStringLiteral(positional.ElementAtOrDefault(0));
                    description = ReadStringLiteral(positional.ElementAtOrDefault(1));
                    targetExpr = positional.ElementAtOrDefault(2)?.ToString() ?? string.Empty;
                    defaultInclude = string.Equals(kind, "Ci", StringComparison.Ordinal)
                        || string.Equals(kind, "Local", StringComparison.Ordinal);
                    if (string.Equals(kind, "Ci", StringComparison.Ordinal))
                    {
                        if (named.TryGetValue("includeInDefault", out var incExpr))
                            defaultInclude = ReadBoolLiteral(incExpr, defaultInclude);
                        else if (positional.Count > 3 && positional[3] is LiteralExpressionSyntax boolLit)
                            defaultInclude = ReadBoolLiteral(boolLit, defaultInclude);
                    }
                }

                var evidenceFlags = named.TryGetValue("evidence", out var evidenceExpr)
                    ? ExtractEvidenceFlags(evidenceExpr)
                    : Array.Empty<string>();
                var aliases = ExtractAliases(named, positional, kind);

                entries.Add(new PhaseRegistryEntry(
                    kind,
                    category,
                    flag,
                    description,
                    targetExpr,
                    defaultInclude,
                    evidenceFlags,
                    aliases));
            }

            return entries;
        }

        private static string ReadStringLiteral(ExpressionSyntax expr)
        {
            if (expr is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression))
                return literal.Token.ValueText;
            return expr?.ToString() ?? string.Empty;
        }

        private static bool ReadBoolLiteral(ExpressionSyntax expr, bool fallback)
        {
            if (expr is LiteralExpressionSyntax literal)
            {
                if (literal.IsKind(SyntaxKind.TrueLiteralExpression))
                    return true;
                if (literal.IsKind(SyntaxKind.FalseLiteralExpression))
                    return false;
            }
            return fallback;
        }

        private static string MapKindToCategory(string kind)
        {
            if (string.Equals(kind, "Ci", StringComparison.Ordinal)
                || string.Equals(kind, "DefaultOnly", StringComparison.Ordinal))
                return "CiSafe";
            if (string.Equals(kind, "Local", StringComparison.Ordinal))
                return "LocalEvidence";
            if (string.Equals(kind, "Manual", StringComparison.Ordinal))
                return "ManualSmoke";
            throw new InvalidOperationException("Unknown PhaseValidationRegistry factory kind: " + kind);
        }

        private static string MapCategoryToKind(string category, string flag)
        {
            if (string.Equals(category, "CiSafe", StringComparison.Ordinal))
                return string.IsNullOrEmpty(flag) ? "DefaultOnly" : "Ci";
            if (string.Equals(category, "LocalEvidence", StringComparison.Ordinal))
                return "Local";
            if (string.Equals(category, "ManualSmoke", StringComparison.Ordinal))
                return "Manual";
            throw new InvalidOperationException("Unknown PhaseValidationRegistry category: " + category);
        }

        private static IReadOnlyList<string> ExtractEvidenceFlags(ExpressionSyntax expr)
        {
            var flags = new List<string>();
            CollectEvidenceFlags(expr, flags);
            return flags.OrderBy(f => f, StringComparer.Ordinal).ToArray();
        }

        private static void CollectEvidenceFlags(ExpressionSyntax expr, List<string> flags)
        {
            if (expr is BinaryExpressionSyntax binary && binary.IsKind(SyntaxKind.BitwiseOrExpression))
            {
                CollectEvidenceFlags(binary.Left, flags);
                CollectEvidenceFlags(binary.Right, flags);
                return;
            }

            if (expr is MemberAccessExpressionSyntax access)
                flags.Add(access.Name.Identifier.ValueText);
            else if (expr is IdentifierNameSyntax id)
                flags.Add(id.Identifier.ValueText);
        }

        private static IReadOnlyList<string> ExtractAliases(
            Dictionary<string, ExpressionSyntax> named,
            List<ExpressionSyntax> positional,
            string kind)
        {
            if (named.TryGetValue("aliases", out var aliasesExpr))
                return ExtractStringLiteralsFromExpression(aliasesExpr);

            var aliases = new List<string>();
            if (!string.Equals(kind, "DefaultOnly", StringComparison.Ordinal))
            {
                for (var i = 3; i < positional.Count; i++)
                {
                    if (positional[i] is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
                        aliases.Add(lit.Token.ValueText);
                }
            }
            return aliases;
        }

        private static IReadOnlyList<string> ExtractStringLiteralsFromExpression(ExpressionSyntax expr)
        {
            return expr.DescendantNodesAndSelf()
                .OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();
        }
    }
}

// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness/Contracts
// Purpose: Fail-closed preprocessor directive path-condition solver for exhaustive Roslyn branch coverage.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.UnitTests.Harness.Contracts
{
    /// <summary>
    /// Extracts preprocessor directive path conditions from C# source text and computes a concrete set of
    /// symbol profiles that guarantees every reachable <c>#if</c>/<c>#elif</c>/<c>#else</c> branch is parsed,
    /// failing closed when coverage cannot be guaranteed.
    /// </summary>
    internal static class RoslynPreprocessorBranchSolver
    {
        private const int ExhaustiveFileSymbolLimit = 6;
        private const int MaxSymbolsPerBranchPath = 14;

        private sealed class DirectiveFrame
        {
            public readonly List<ExpressionSyntax> PriorConditions = new List<ExpressionSyntax>();
            public ExpressionSyntax CurrentCondition;
        }

        private sealed class BranchPathConstraint
        {
            public readonly List<ExpressionSyntax> MustBeTrue = new List<ExpressionSyntax>();
            public readonly List<ExpressionSyntax> MustBeFalse = new List<ExpressionSyntax>();
            public readonly int LineNumber;

            public BranchPathConstraint(int lineNumber)
            {
                LineNumber = lineNumber;
            }
        }

        /// <summary>
        /// Computes preprocessor symbol profiles covering every reachable directive branch in
        /// <paramref name="sourceText"/>. Throws <see cref="InvalidOperationException"/> if directives are
        /// malformed, use unsupported expressions, or exceed the branch-path symbol solver budget.
        /// </summary>
        public static IReadOnlyList<string[]> ResolveCoveringProfiles(
            string sourceText,
            string logicalPath,
            IReadOnlyList<string[]> standardProfiles,
            IEnumerable<string[]> extraProfiles = null)
        {
            var tree = CSharpSyntaxTree.ParseText(
                sourceText,
                CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9),
                logicalPath);
            var root = tree.GetCompilationUnitRoot();

            var directives = CollectDirectives(root);
            var allSymbols = CollectSymbolsFromDirectives(directives);
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            var profiles = new List<string[]>();

            void AddProfile(IEnumerable<string> symbols)
            {
                var ordered = (symbols ?? Array.Empty<string>())
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(s => s, StringComparer.Ordinal)
                    .ToArray();
                var key = string.Join(";", ordered);
                if (seenKeys.Add(key))
                    profiles.Add(ordered);
            }

            if (allSymbols.Count == 0)
            {
                AddProfile(Array.Empty<string>());
            }
            else if (allSymbols.Count <= ExhaustiveFileSymbolLimit)
            {
                var combinations = 1 << allSymbols.Count;
                for (var mask = 0; mask < combinations; mask++)
                {
                    var active = new List<string>(allSymbols.Count);
                    for (var bit = 0; bit < allSymbols.Count; bit++)
                    {
                        if ((mask & (1 << bit)) != 0)
                            active.Add(allSymbols[bit]);
                    }
                    AddProfile(active);
                }
            }
            else
            {
                AddProfile(Array.Empty<string>());
                if (standardProfiles != null)
                {
                    foreach (var profile in standardProfiles)
                        AddProfile(profile);
                }

                var constraints = ExtractBranchConstraints(directives, logicalPath);
                foreach (var constraint in constraints)
                {
                    if (profiles.Any(p => SatisfiesConstraint(constraint, p, logicalPath)))
                        continue;

                    var branchSymbols = CollectConstraintSymbols(constraint);
                    if (branchSymbols.Count > MaxSymbolsPerBranchPath)
                    {
                        throw new InvalidOperationException(
                            "RoslynNegativeContractAssert cannot guarantee preprocessor branch coverage for "
                            + logicalPath + ":" + constraint.LineNumber + " because the branch path references "
                            + branchSymbols.Count + " distinct symbols (limit " + MaxSymbolsPerBranchPath
                            + "): " + string.Join(", ", branchSymbols) + ".");
                    }

                    var limit = 1 << branchSymbols.Count;
                    var env = new Dictionary<string, bool>(branchSymbols.Count, StringComparer.Ordinal);
                    for (var mask = 0; mask < limit; mask++)
                    {
                        for (var bit = 0; bit < branchSymbols.Count; bit++)
                            env[branchSymbols[bit]] = (mask & (1 << bit)) != 0;

                        if (EvaluateConstraint(constraint, env, logicalPath))
                        {
                            var active = new List<string>(branchSymbols.Count);
                            for (var bit = 0; bit < branchSymbols.Count; bit++)
                            {
                                if ((mask & (1 << bit)) != 0)
                                    active.Add(branchSymbols[bit]);
                            }
                            AddProfile(active);
                            break;
                        }
                    }
                }

                AddProfile(allSymbols);
            }

            if (extraProfiles != null)
            {
                foreach (var profile in extraProfiles)
                {
                    if (profile != null)
                        AddProfile(profile);
                }
            }

            return profiles;
        }

        private static List<DirectiveTriviaSyntax> CollectDirectives(CompilationUnitSyntax root)
        {
            var result = new List<DirectiveTriviaSyntax>();
            foreach (var trivia in root.DescendantTrivia())
            {
                if (!trivia.HasStructure)
                    continue;
                var structure = trivia.GetStructure();
                if (structure is IfDirectiveTriviaSyntax
                    || structure is ElifDirectiveTriviaSyntax
                    || structure is ElseDirectiveTriviaSyntax
                    || structure is EndIfDirectiveTriviaSyntax)
                {
                    result.Add((DirectiveTriviaSyntax)structure);
                }
            }
            return result;
        }

        private static List<string> CollectSymbolsFromDirectives(IReadOnlyList<DirectiveTriviaSyntax> directives)
        {
            var symbols = new HashSet<string>(StringComparer.Ordinal);
            foreach (var directive in directives)
            {
                ExpressionSyntax condition = null;
                if (directive is IfDirectiveTriviaSyntax ifDir)
                    condition = ifDir.Condition;
                else if (directive is ElifDirectiveTriviaSyntax elifDir)
                    condition = elifDir.Condition;

                if (condition != null)
                    CollectSymbolsFromExpression(condition, symbols);
            }
            return symbols.OrderBy(s => s, StringComparer.Ordinal).ToList();
        }

        private static void CollectSymbolsFromExpression(ExpressionSyntax condition, HashSet<string> symbols)
        {
            foreach (var identifier in condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
            {
                var text = identifier.Identifier.ValueText;
                if (!string.Equals(text, "true", StringComparison.Ordinal)
                    && !string.Equals(text, "false", StringComparison.Ordinal))
                {
                    symbols.Add(text);
                }
            }
        }

        private static List<BranchPathConstraint> ExtractBranchConstraints(
            IReadOnlyList<DirectiveTriviaSyntax> directives,
            string logicalPath)
        {
            var stack = new Stack<DirectiveFrame>();
            var constraints = new List<BranchPathConstraint>();

            void RecordActiveBranch(DirectiveTriviaSyntax directive)
            {
                var line = directive.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                var constraint = new BranchPathConstraint(line);
                foreach (var frame in stack)
                {
                    foreach (var prior in frame.PriorConditions)
                        constraint.MustBeFalse.Add(prior);
                    if (frame.CurrentCondition != null)
                        constraint.MustBeTrue.Add(frame.CurrentCondition);
                }
                constraints.Add(constraint);
            }

            foreach (var directive in directives)
            {
                if (directive is IfDirectiveTriviaSyntax ifDir)
                {
                    var frame = new DirectiveFrame { CurrentCondition = ifDir.Condition };
                    stack.Push(frame);
                    RecordActiveBranch(directive);
                }
                else if (directive is ElifDirectiveTriviaSyntax elifDir)
                {
                    if (stack.Count == 0)
                        throw new InvalidOperationException("Unmatched #elif directive in " + logicalPath + ".");
                    var frame = stack.Peek();
                    if (frame.CurrentCondition == null)
                        throw new InvalidOperationException("#elif after #else in " + logicalPath + ".");
                    frame.PriorConditions.Add(frame.CurrentCondition);
                    frame.CurrentCondition = elifDir.Condition;
                    RecordActiveBranch(directive);
                }
                else if (directive is ElseDirectiveTriviaSyntax)
                {
                    if (stack.Count == 0)
                        throw new InvalidOperationException("Unmatched #else directive in " + logicalPath + ".");
                    var frame = stack.Peek();
                    if (frame.CurrentCondition != null)
                        frame.PriorConditions.Add(frame.CurrentCondition);
                    frame.CurrentCondition = null;
                    RecordActiveBranch(directive);
                }
                else if (directive is EndIfDirectiveTriviaSyntax)
                {
                    if (stack.Count == 0)
                        throw new InvalidOperationException("Unmatched #endif directive in " + logicalPath + ".");
                    stack.Pop();
                }
            }

            if (stack.Count != 0)
                throw new InvalidOperationException("Unclosed #if directive in " + logicalPath + ".");

            return constraints;
        }

        private static List<string> CollectConstraintSymbols(BranchPathConstraint constraint)
        {
            var symbols = new HashSet<string>(StringComparer.Ordinal);
            foreach (var expr in constraint.MustBeTrue)
                CollectSymbolsFromExpression(expr, symbols);
            foreach (var expr in constraint.MustBeFalse)
                CollectSymbolsFromExpression(expr, symbols);
            return symbols.OrderBy(s => s, StringComparer.Ordinal).ToList();
        }

        private static bool SatisfiesConstraint(
            BranchPathConstraint constraint,
            string[] activeSymbols,
            string logicalPath)
        {
            var activeSet = new HashSet<string>(activeSymbols ?? Array.Empty<string>(), StringComparer.Ordinal);
            foreach (var expr in constraint.MustBeTrue)
            {
                if (!EvaluateExpression(expr, s => activeSet.Contains(s), logicalPath))
                    return false;
            }
            foreach (var expr in constraint.MustBeFalse)
            {
                if (EvaluateExpression(expr, s => activeSet.Contains(s), logicalPath))
                    return false;
            }
            return true;
        }

        private static bool EvaluateConstraint(
            BranchPathConstraint constraint,
            IReadOnlyDictionary<string, bool> env,
            string logicalPath)
        {
            foreach (var expr in constraint.MustBeTrue)
            {
                if (!EvaluateExpression(expr, s => env.TryGetValue(s, out var v) && v, logicalPath))
                    return false;
            }
            foreach (var expr in constraint.MustBeFalse)
            {
                if (EvaluateExpression(expr, s => env.TryGetValue(s, out var v) && v, logicalPath))
                    return false;
            }
            return true;
        }

        private static bool EvaluateExpression(
            ExpressionSyntax expression,
            Func<string, bool> lookup,
            string logicalPath)
        {
            if (expression == null)
                throw new InvalidOperationException("Missing preprocessor directive condition in " + logicalPath + ".");
            if (expression is ParenthesizedExpressionSyntax paren)
                return EvaluateExpression(paren.Expression, lookup, logicalPath);
            if (expression is LiteralExpressionSyntax lit)
            {
                if (lit.IsKind(SyntaxKind.TrueLiteralExpression))
                    return true;
                if (lit.IsKind(SyntaxKind.FalseLiteralExpression))
                    return false;
            }
            if (expression is IdentifierNameSyntax id)
            {
                var name = id.Identifier.ValueText;
                if (string.Equals(name, "true", StringComparison.Ordinal))
                    return true;
                if (string.Equals(name, "false", StringComparison.Ordinal))
                    return false;
                return lookup(name);
            }
            if (expression is PrefixUnaryExpressionSyntax prefix && prefix.IsKind(SyntaxKind.LogicalNotExpression))
                return !EvaluateExpression(prefix.Operand, lookup, logicalPath);
            if (expression is BinaryExpressionSyntax binary)
            {
                if (binary.IsKind(SyntaxKind.LogicalAndExpression))
                    return EvaluateExpression(binary.Left, lookup, logicalPath)
                        && EvaluateExpression(binary.Right, lookup, logicalPath);
                if (binary.IsKind(SyntaxKind.LogicalOrExpression))
                    return EvaluateExpression(binary.Left, lookup, logicalPath)
                        || EvaluateExpression(binary.Right, lookup, logicalPath);
                if (binary.IsKind(SyntaxKind.EqualsExpression))
                    return EvaluateExpression(binary.Left, lookup, logicalPath)
                        == EvaluateExpression(binary.Right, lookup, logicalPath);
                if (binary.IsKind(SyntaxKind.NotEqualsExpression))
                    return EvaluateExpression(binary.Left, lookup, logicalPath)
                        != EvaluateExpression(binary.Right, lookup, logicalPath);
            }

            throw new InvalidOperationException(
                "Unsupported preprocessor directive expression '" + expression + "' in " + logicalPath + ".");
        }
    }
}

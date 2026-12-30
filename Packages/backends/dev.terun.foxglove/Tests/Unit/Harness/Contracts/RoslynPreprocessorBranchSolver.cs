// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness/Contracts
// Purpose: Fail-closed preprocessor directive path-condition solver with #define/#undef awareness and Roslyn BranchTaken proof.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.UnitTests.Harness.Contracts
{
    /// <summary>
    /// Fail-closed preprocessor directive path-condition solver for the supported C# subset:
    /// top-level unconditional <c>#define</c>/<c>#undef</c> overrides, boolean <c>#if</c>/<c>#elif</c>/<c>#else</c>/<c>#endif</c>
    /// expressions (<c>!</c>, <c>&amp;&amp;</c>, <c>||</c>, <c>==</c>, <c>!=</c>, parentheses, <c>true</c>/<c>false</c>),
    /// bounded branch-path symbol solving (limit 14 free symbols per path), and Roslyn
    /// <see cref="BranchingDirectiveTriviaSyntax.BranchTaken"/> verification.
    /// Rejects conditional <c>#define</c>/<c>#undef</c>, malformed directives, unsupported expressions,
    /// solver overflow, and unverified branch coverage with <see cref="InvalidOperationException"/>.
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
        /// Parses <paramref name="sourceText"/> across covering preprocessor symbol profiles and proves via
        /// Roslyn's <c>BranchTaken</c> metadata that every satisfiable directive branch is entered.
        /// Throws <see cref="InvalidOperationException"/> on malformed directives, unsupported expressions,
        /// solver budget overflow, or unverified branch coverage.
        /// </summary>
        public static IReadOnlyList<CompilationUnitSyntax> ParseAndVerifyCoveringTrees(
            string sourceText,
            string logicalPath,
            IReadOnlyList<string[]> standardProfiles,
            IEnumerable<string[]> extraProfiles = null)
        {
            var baseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9);
            var baseTree = CSharpSyntaxTree.ParseText(sourceText, baseOptions, logicalPath);
            ValidatePreprocessorDiagnostics(baseTree, logicalPath);

            var root = baseTree.GetCompilationUnitRoot();
            var directives = CollectAllDirectives(root);
            var inFileOverrides = CollectInFileSymbolOverrides(directives, logicalPath);
            var branchingDirectives = directives
                .Where(d => d is IfDirectiveTriviaSyntax
                            || d is ElifDirectiveTriviaSyntax
                            || d is ElseDirectiveTriviaSyntax
                            || d is EndIfDirectiveTriviaSyntax)
                .ToList();

            var constraints = ExtractBranchConstraints(branchingDirectives, logicalPath);
            var allSymbols = CollectSymbolsFromDirectives(branchingDirectives)
                .Where(s => !inFileOverrides.ContainsKey(s))
                .ToList();

            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            var profiles = new List<string[]>();

            void AddProfile(IEnumerable<string> symbols)
            {
                var ordered = (symbols ?? Array.Empty<string>())
                    .Where(s => !string.IsNullOrWhiteSpace(s) && !inFileOverrides.ContainsKey(s))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(s => s, StringComparer.Ordinal)
                    .ToArray();
                var key = string.Join(";", ordered);
                if (seenKeys.Add(key))
                    profiles.Add(ordered);
            }

            var satisfiableLines = new HashSet<int>();
            if (allSymbols.Count == 0)
            {
                AddProfile(Array.Empty<string>());
                foreach (var constraint in constraints)
                {
                    if (SatisfiesConstraint(constraint, Array.Empty<string>(), inFileOverrides, logicalPath))
                        satisfiableLines.Add(constraint.LineNumber);
                }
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

                foreach (var constraint in constraints)
                {
                    if (profiles.Any(p => SatisfiesConstraint(constraint, p, inFileOverrides, logicalPath)))
                        satisfiableLines.Add(constraint.LineNumber);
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

                foreach (var constraint in constraints)
                {
                    if (profiles.Any(p => SatisfiesConstraint(constraint, p, inFileOverrides, logicalPath)))
                    {
                        satisfiableLines.Add(constraint.LineNumber);
                        continue;
                    }

                    var freeSymbols = CollectConstraintSymbols(constraint)
                        .Where(s => !inFileOverrides.ContainsKey(s))
                        .ToList();
                    if (freeSymbols.Count > MaxSymbolsPerBranchPath)
                    {
                        throw new InvalidOperationException(
                            "RoslynNegativeContractAssert cannot guarantee preprocessor branch coverage for "
                            + logicalPath + ":" + constraint.LineNumber + " because the branch path references "
                            + freeSymbols.Count + " distinct free symbols (limit " + MaxSymbolsPerBranchPath
                            + "): " + string.Join(", ", freeSymbols) + ".");
                    }

                    var limit = 1 << freeSymbols.Count;
                    var env = new Dictionary<string, bool>(freeSymbols.Count + inFileOverrides.Count, StringComparer.Ordinal);
                    foreach (var pair in inFileOverrides)
                        env[pair.Key] = pair.Value;

                    for (var mask = 0; mask < limit; mask++)
                    {
                        for (var bit = 0; bit < freeSymbols.Count; bit++)
                            env[freeSymbols[bit]] = (mask & (1 << bit)) != 0;

                        if (EvaluateConstraint(constraint, env, logicalPath))
                        {
                            var active = new List<string>(freeSymbols.Count);
                            for (var bit = 0; bit < freeSymbols.Count; bit++)
                            {
                                if ((mask & (1 << bit)) != 0)
                                    active.Add(freeSymbols[bit]);
                            }
                            AddProfile(active);
                            satisfiableLines.Add(constraint.LineNumber);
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

            var trees = new List<CompilationUnitSyntax>(profiles.Count);
            var takenLines = new HashSet<int>();
            foreach (var profile in profiles)
            {
                var options = profile.Length > 0 ? baseOptions.WithPreprocessorSymbols(profile) : baseOptions;
                var parsed = CSharpSyntaxTree.ParseText(sourceText, options, logicalPath);
                ValidatePreprocessorDiagnostics(parsed, logicalPath);
                var unit = parsed.GetCompilationUnitRoot();
                trees.Add(unit);

                foreach (var trivia in unit.DescendantTrivia())
                {
                    if (trivia.HasStructure
                        && trivia.GetStructure() is BranchingDirectiveTriviaSyntax branchDir
                        && branchDir.BranchTaken)
                    {
                        takenLines.Add(branchDir.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
                    }
                }
            }

            foreach (var expectedLine in satisfiableLines.OrderBy(l => l))
            {
                if (!takenLines.Contains(expectedLine))
                {
                    throw new InvalidOperationException(
                        "RoslynNegativeContractAssert failed to prove Roslyn BranchTaken coverage for satisfiable "
                        + "preprocessor directive at " + logicalPath + ":" + expectedLine + ".");
                }
            }

            return trees;
        }

        private static void ValidatePreprocessorDiagnostics(SyntaxTree tree, string logicalPath)
        {
            foreach (var diagnostic in tree.GetDiagnostics())
            {
                if (diagnostic.Severity != DiagnosticSeverity.Error)
                    continue;

                var id = diagnostic.Id ?? string.Empty;
                if (id == "CS1024" || id == "CS1025" || id == "CS1027" || id == "CS1028"
                    || id == "CS1032" || id == "CS1038" || id == "CS1040" || id == "CS1517")
                {
                    var line = diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1;
                    throw new InvalidOperationException(
                        "Malformed preprocessor directive (" + id + ") at " + logicalPath + ":" + line
                        + ": " + diagnostic.GetMessage());
                }
            }
        }

        private static List<DirectiveTriviaSyntax> CollectAllDirectives(CompilationUnitSyntax root)
        {
            var result = new List<DirectiveTriviaSyntax>();
            foreach (var trivia in root.DescendantTrivia())
            {
                if (trivia.HasStructure && trivia.GetStructure() is DirectiveTriviaSyntax directive)
                    result.Add(directive);
            }
            return result;
        }

        private static Dictionary<string, bool> CollectInFileSymbolOverrides(
            IReadOnlyList<DirectiveTriviaSyntax> directives,
            string logicalPath)
        {
            var overrides = new Dictionary<string, bool>(StringComparer.Ordinal);
            var conditionalDepth = 0;
            foreach (var directive in directives)
            {
                if (directive is IfDirectiveTriviaSyntax)
                {
                    conditionalDepth++;
                }
                else if (directive is EndIfDirectiveTriviaSyntax)
                {
                    if (conditionalDepth > 0)
                        conditionalDepth--;
                }
                else if (directive is DefineDirectiveTriviaSyntax def && !string.IsNullOrEmpty(def.Name.ValueText))
                {
                    if (conditionalDepth > 0)
                    {
                        var line = def.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                        throw new InvalidOperationException(
                            "Conditional #define directive at " + logicalPath + ":" + line
                            + " is outside the supported preprocessor subset.");
                    }
                    overrides[def.Name.ValueText] = true;
                }
                else if (directive is UndefDirectiveTriviaSyntax undef && !string.IsNullOrEmpty(undef.Name.ValueText))
                {
                    if (conditionalDepth > 0)
                    {
                        var line = undef.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                        throw new InvalidOperationException(
                            "Conditional #undef directive at " + logicalPath + ":" + line
                            + " is outside the supported preprocessor subset.");
                    }
                    overrides[undef.Name.ValueText] = false;
                }
            }
            return overrides;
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
            IReadOnlyDictionary<string, bool> inFileOverrides,
            string logicalPath)
        {
            var activeSet = new HashSet<string>(activeSymbols ?? Array.Empty<string>(), StringComparer.Ordinal);
            Func<string, bool> lookup = name => inFileOverrides.TryGetValue(name, out var fixedVal)
                ? fixedVal
                : activeSet.Contains(name);

            foreach (var expr in constraint.MustBeTrue)
            {
                if (!EvaluateExpression(expr, lookup, logicalPath))
                    return false;
            }
            foreach (var expr in constraint.MustBeFalse)
            {
                if (EvaluateExpression(expr, lookup, logicalPath))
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
            if (expression == null || expression.ContainsDiagnostics)
                throw new InvalidOperationException("Invalid preprocessor directive condition in " + logicalPath + ".");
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

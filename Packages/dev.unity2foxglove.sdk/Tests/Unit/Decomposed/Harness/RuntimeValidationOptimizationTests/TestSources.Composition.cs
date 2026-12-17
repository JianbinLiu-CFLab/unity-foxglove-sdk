// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Shared directory-level source readers for runtime validation optimization tests.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit.Sdk;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    internal static partial class TestSources
    {
        public static string SourceGeneratorSources()
        {
            var dir = Path.Combine(
                RepoRoot,
                "Packages",
                "dev.unity2foxglove.sdk",
                "Editor",
                "SourceGenerators",
                "src");
            if (!Directory.Exists(dir))
                throw new DirectoryNotFoundException("Source generator src directory not found: " + dir);

            var files = Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            return string.Join(Environment.NewLine, files.Select(File.ReadAllText));
        }

        public static string ManagerEditorSources()
        {
            var dir = Path.Combine(
                RepoRoot,
                "Packages",
                "dev.unity2foxglove.sdk",
                "Editor",
                "Manager");
            if (!Directory.Exists(dir))
                throw new DirectoryNotFoundException("Manager editor directory not found: " + dir);

            var files = Directory.GetFiles(dir, "FoxgloveManagerEditor*.cs")
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            return string.Join(Environment.NewLine, files.Select(File.ReadAllText));
        }

        public static string ManagerPublishingSources()
        {
            var dir = Path.Combine(
                RepoRoot,
                "Packages",
                "dev.unity2foxglove.sdk",
                "Runtime",
                "Components",
                "Manager");
            if (!Directory.Exists(dir))
                throw new DirectoryNotFoundException("Manager directory not found: " + dir);

            var files = Directory.GetFiles(dir, "FoxgloveManager.Publishing*.cs")
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            return string.Join(Environment.NewLine, files.Select(File.ReadAllText));
        }

        private static IEnumerable<string> EnumerateCSharpSections(
            string facadePath,
            string sectionDirectory)
        {
            var files = Directory.GetFiles(sectionDirectory, "*.cs", SearchOption.AllDirectories);
            var marker = File.ReadLines(facadePath)
                .Select(line => Regex.Match(
                    line,
                    @"^\s*///\s*<remarks>Phase192 source sections:\s*(?<names>[^<]+)</remarks>\s*$",
                    RegexOptions.CultureInvariant))
                .FirstOrDefault(match => match.Success);
            if (marker == null)
                return files.OrderBy(path => path, StringComparer.Ordinal);

            var names = marker.Groups["names"].Value
                .Split(',')
                .Select(name => name.Trim())
                .Where(name => name.Length > 0)
                .ToArray();
            var filesByName = files.ToDictionary(
                path => Path.GetRelativePath(sectionDirectory, path).Replace('\\', '/'),
                StringComparer.OrdinalIgnoreCase);
            if (!(names.Length == filesByName.Count
                  && names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Length
                  && names.All(filesByName.ContainsKey)))
                throw new InvalidDataException("Invalid Phase192 source-section order in " + facadePath);
            return names.Select(name => filesByName[name]);
        }

        private static string Phase184AcceptanceSources()
        {
            var directory = Path.Combine(
                RepoRoot,
                "Unity2Foxglove",
                "Assets",
                "Scripts",
                "ManualAcceptance");
            var sectionDirectory = Path.Combine(
                directory,
                "Decomposed",
                "Phase184FoxRunProfileAcceptance");
            var facadePath = Path.Combine(directory, "Phase184FoxRunProfileAcceptance.cs");
            var facade = File.ReadAllText(facadePath);
            var mainSections = new[]
            {
                "Phase184FoxRunProfileAcceptance.Lifecycle.cs",
                "Phase184FoxRunProfileAcceptance.Context.cs",
            };
            var source = facade;
            var insertion = new StringBuilder();
            foreach (var name in mainSections)
            {
                var section = File.ReadAllText(Path.Combine(sectionDirectory, name));
                var declaration = "public sealed partial class Phase184FoxRunProfileAcceptance";
                var declarationIndex = FindOrdinalOffset(section, declaration, 0);
                if (declarationIndex < 0)
                    throw new InvalidDataException("Missing Phase184 acceptance declaration in " + name);
                var openBrace = FindOrdinalOffset(section, "{", declarationIndex);
                var close = section.LastIndexOf("\n    }\n}", StringComparison.Ordinal);
                if (!(openBrace >= 0 && close > openBrace))
                    throw new InvalidDataException("Invalid Phase184 acceptance section " + name);
                insertion.Append(section.Substring(openBrace + 1, close - openBrace - 1));
            }

            var facadeClose = source.LastIndexOf("\n    }\n}\n", StringComparison.Ordinal);
            if (facadeClose < 0)
                throw new InvalidDataException("Invalid Phase184 acceptance facade.");
            source = source.Insert(facadeClose, insertion.ToString());
            var remaining = new[]
            {
                "Phase184TransportClientMarkerState.cs",
                "Phase184AcceptanceRoute.cs",
                "Phase184FoxgloveProfileRoute.Implementation.cs",
                "Phase184MultiTargetRoute.Implementation.cs",
                "Phase184DegradedTargetRoute.Implementation.cs",
                "Phase184QosContractRoute.Implementation.cs",
                "Phase184StreamRoute.Implementation.cs",
                "Phase184AcceptanceText.cs",
            };
            foreach (var name in remaining)
                source += Environment.NewLine + File.ReadAllText(Path.Combine(sectionDirectory, name));
            return source;
        }

        private static string McapReplayEngineSources()
        {
            var paths = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayEngine.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/Decomposed/McapReplayEngine/Load.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/Decomposed/McapReplayEngine/History.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/Decomposed/McapReplayEngine/TryReadIndexedBoundedHistory.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/Decomposed/McapReplayEngine/HistoryCandidate.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/Decomposed/McapReplayEngine/SortPending.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/Decomposed/McapReplayEngine/FinishTickResult.cs"
            };

            var facade = TextWithoutComposition(paths[0]);
            var fragments = paths.Skip(1).Select(path => TextWithoutComposition(path));
            return string.Join(
                Environment.NewLine + Environment.NewLine,
                new[] { facade }.Concat(fragments))
                + Environment.NewLine
                + "    }"
                + Environment.NewLine
                + "}";
        }

        private static string TextWithoutComposition(string relativePath)
        {
            var path = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                throw new FileNotFoundException("Source file not found: " + relativePath + " (" + path + ")", path);
            var lines = File.ReadAllLines(path);
            if (relativePath.EndsWith("McapReplayEngine.cs", StringComparison.Ordinal))
            {
                if (lines.Length < 3)
                    throw new InvalidDataException("MCAP replay facade is too short: " + relativePath);
                return string.Join(Environment.NewLine, lines.Take(lines.Length - 2));
            }

            var classLine = Array.FindIndex(
                lines,
                line => FindOrdinalOffset(line, "partial class McapReplayEngine", 0) >= 0);
            if (classLine < 0)
                throw new InvalidDataException("MCAP replay fragment class is missing: " + relativePath);
            var openBrace = Array.FindIndex(
                lines,
                classLine,
                line => line.Trim() == "{");
            if (!(openBrace >= 0 && lines.Length - openBrace >= 4))
                throw new InvalidDataException("MCAP replay fragment is too short: " + relativePath);
            return string.Join(Environment.NewLine, lines.Skip(openBrace + 1).Take(lines.Length - openBrace - 3));
        }

        public static void AssertConsolePhaseRemoved(
            string validationFile,
            string flag,
            string entryPoint)
        {
            var csprojDoc = XDocument.Parse(Runtime("FoxgloveSdk.Tests.csproj"));
            var compileIncludes = csprojDoc
                .Descendants()
                .Where(element => string.Equals(element.Name.LocalName, "Compile", StringComparison.Ordinal))
                .Select(element => (element.Attribute("Include")?.Value ?? string.Empty).Replace('\\', '/'))
                .ToArray();
            var normalizedFile = validationFile.Replace('\\', '/');
            if (compileIncludes.Any(include =>
                    string.Equals(include, normalizedFile, StringComparison.Ordinal)
                    || include.EndsWith("/" + normalizedFile, StringComparison.Ordinal)))
            {
                throw new XunitException(
                    "Retired console validation still compiled in FoxgloveSdk.Tests.csproj: " + validationFile);
            }

            var removedPath = Path.Combine(
                RepoRoot,
                "Packages",
                "dev.unity2foxglove.sdk",
                "Tests",
                "Runtime",
                validationFile);
            if (File.Exists(removedPath))
            {
                throw new XunitException(
                    "Migrated console validation source still exists: " + removedPath);
            }

            var registryRoot = CSharpSyntaxTree.ParseText(Runtime("PhaseValidationRegistry.cs")).GetRoot();
            var hasFlag = registryRoot.DescendantNodes()
                .OfType<LiteralExpressionSyntax>()
                .Any(lit => lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && string.Equals(lit.Token.ValueText, flag, StringComparison.Ordinal));
            if (hasFlag)
                throw new XunitException("Retired console validation flag still registered: " + flag);

            var expectedEntry = SyntaxFactory.ParseExpression(entryPoint);
            var hasEntry = registryRoot.DescendantNodes()
                .OfType<ExpressionSyntax>()
                .Any(expr => SyntaxFactory.AreEquivalent(expr, expectedEntry));
            if (hasEntry)
                throw new XunitException("Retired console validation entry point still registered: " + entryPoint);
        }

        public static string Slice(string source, string startText, string endText)
        {
            var normalized = NormalizeLineEndings(source);
            var normalizedStart = NormalizeLineEndings(startText);
            var normalizedEnd = NormalizeLineEndings(endText);
            var start = FindOrdinalOffset(normalized, normalizedStart, 0);
            if (start < 0)
                throw new XunitException("Could not locate source slice start: " + startText);

            var end = FindOrdinalOffset(normalized, normalizedEnd, start + normalizedStart.Length);
            if (end < 0)
                throw new XunitException("Could not locate source slice end: " + endText);

            return normalized.Substring(start, end - start);
        }

        private static int FindOrdinalOffset(string text, string value, int startIndex)
        {
            if (string.IsNullOrEmpty(value))
                return startIndex;
            var limit = text.Length - value.Length;
            for (var i = startIndex; i <= limit; i++)
            {
                if (string.CompareOrdinal(text, i, value, 0, value.Length) == 0)
                    return i;
            }

            return -1;
        }
    }
}

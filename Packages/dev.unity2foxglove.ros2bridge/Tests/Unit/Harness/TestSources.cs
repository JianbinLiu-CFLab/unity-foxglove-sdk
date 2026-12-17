// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2Bridge.Tests/Unit
// Purpose: Repository-source helpers owned by the ROS2 Bridge test assembly.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        private static readonly string CachedRepoRoot = FindRepoRoot();

        public static string Runtime(string fileName)
            => Text("Packages/dev.unity2foxglove.sdk/Tests/Runtime/" + fileName);

        public static string Text(string relativePath)
        {
            if (string.Equals(
                    relativePath.Replace('\\', '/'),
                    "Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge.cpp",
                    StringComparison.Ordinal))
                return ReadUnity2FoxgloveRos2BridgeSources();

            var path = Path.Combine(
                CachedRepoRoot,
                relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                throw new FileNotFoundException("Source file not found: " + relativePath + " (" + path + ")", path);
            var source = File.ReadAllText(path);
            var sectionDirectory = Path.Combine(
                Path.GetDirectoryName(path)!,
                "Decomposed",
                Path.GetFileNameWithoutExtension(path));
            if (!Directory.Exists(sectionDirectory))
                return source;

            var sectionFiles = Directory.GetFiles(sectionDirectory, "*.cs");
            var marker = source
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Select(line => Regex.Match(
                    line,
                    @"^\s*///\s*<remarks>Phase192 source sections:\s*(?<names>[^<]+)</remarks>\s*$"))
                .FirstOrDefault(match => match.Success);
            if (marker == null)
                throw new InvalidDataException(
                    "Missing Phase192 source sections marker in " + path);

            var names = marker.Groups["names"].Value
                .Split(',')
                .Select(name => name.Trim())
                .Where(name => name.Length > 0)
                .ToArray();
            var filesByName = sectionFiles.ToDictionary(
                file => Path.GetFileName(file),
                StringComparer.OrdinalIgnoreCase);
            if (names.Length != filesByName.Count
                || names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length
                || names.Any(name => !filesByName.ContainsKey(name)))
            {
                throw new InvalidDataException(
                    "Invalid Phase192 source sections marker in " + path);
            }

            var orderedFiles = names.Select(name => filesByName[name]);

            return source + Environment.NewLine + string.Join(
                Environment.NewLine,
                orderedFiles.Select(File.ReadAllText));
        }

        private static string ReadUnity2FoxgloveRos2BridgeSources()
        {
            var relativePath = "Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge.cpp";
            var path = Path.Combine(
                CachedRepoRoot,
                relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                throw new FileNotFoundException("Source file not found: " + relativePath + " (" + path + ")", path);

            var sections = new List<string>();
            foreach (var line in File.ReadAllLines(path))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith(
                        "#include \"unity2foxglove_ros2_bridge/",
                        StringComparison.Ordinal)
                    && trimmed.EndsWith(".inl\"", StringComparison.Ordinal))
                {
                    var include = trimmed.Substring(10, trimmed.Length - 11);
                    var fragmentPath = Path.Combine(
                        Path.GetDirectoryName(path)!,
                        include.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(fragmentPath))
                        throw new FileNotFoundException("Source fragment not found: " + fragmentPath, fragmentPath);
                    sections.Add(File.ReadAllText(fragmentPath).TrimEnd('\r', '\n'));
                }
                else
                {
                    sections.Add(line);
                }
            }

            return string.Join(Environment.NewLine, sections) + Environment.NewLine;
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
                end = normalized.Length;

            return normalized.Substring(start, end - start);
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
                CachedRepoRoot,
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

        private static string NormalizeLineEndings(string text)
            => (text ?? string.Empty)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace("\r", "\n", StringComparison.Ordinal);

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || (Directory.Exists(Path.Combine(dir.FullName, "Packages", "dev.unity2foxglove.sdk"))
                        && Directory.Exists(Path.Combine(dir.FullName, "Packages", "dev.unity2foxglove.ros2bridge"))))
                    return dir.FullName;

                dir = dir.Parent;
            }

            dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException(
                "Could not locate repository root from " + AppContext.BaseDirectory);
        }
    }
}

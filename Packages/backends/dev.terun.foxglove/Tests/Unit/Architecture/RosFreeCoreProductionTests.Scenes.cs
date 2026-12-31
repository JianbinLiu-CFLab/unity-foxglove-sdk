// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Decomposed/SdkRosBoundaryValidation
// Purpose: Enforces the Phase186 ROS-free SDK production boundary.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{


public sealed partial class RosFreeCoreProductionTests
    {
        [Fact]
        public void RepositoryScenesExceptProtectedAcceptanceHaveNoRemovedRosFields()
        {
            var legacyField = new Regex(
                @"(?m)^\s+_(?:"
                + @"ros2NativeEnabled|"
                + @"ros2BridgeEnabled|"
                + @"ros2BridgeHost|"
                + @"ros2BridgePort|"
                + @"ros2BridgeNamespace|"
                + @"defaultRos2BridgeOutputEnabled|"
                + @"ros2BridgeOutput|"
                + @"ros2BridgeTopicOverride|"
                + @"publishStandardRos2CompressedImage|"
                + @"publishStandardRos2RawImage"
                + @"):",
                RegexOptions.CultureInvariant);
            const string protectedScene =
                "Unity2Foxglove/Assets/Scenes/ManualAcceptance/TerunRos2NativeSubscribeAcceptance.unity";
            var violations = new List<string>();
            foreach (var root in new[] { "Packages", "Unity2Foxglove/Assets" })
            {
                foreach (var file in Directory.EnumerateFiles(
                             PathOf(root),
                             "*.unity",
                             SearchOption.AllDirectories))
                {
                    var relative = Relative(file);
                    if (string.Equals(
                            relative,
                            protectedScene,
                            StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var match = legacyField.Match(File.ReadAllText(file));
                    if (match.Success)
                        violations.Add(relative + ": " + match.Value.Trim());
                }
            }

            Assert.True(
                violations.Count == 0,
                "Repository scenes still serialize removed ROS fields:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, violations));
        }

        [Theory]
        [InlineData("Packages/backends/dev.terun.foxglove/Documentation~/en/07_Terun_Zero_Code_Publishing.md")]
        [InlineData("Packages/backends/dev.terun.foxglove/Documentation~/zh/07_Terun自动发布.md")]
        public void MaintainedTerunGuidesUseProviderContracts(string guide)
        {
            var settable = typeof(global::Terun.TerunAttribute).GetProperties()
                .Where(property => property.SetMethod?.IsPublic == true)
                .Select(property => property.Name)
                .ToHashSet(StringComparer.Ordinal);
            var arguments = MarkdownContractDocument.LoadRepositoryFile(guide).CodeBlocks
                .Where(block => block.Language == "csharp")
                .SelectMany(block => CSharpSyntaxTree.ParseText(
                        string.Join("\n", block.Lines),
                        CSharpParseOptions.Default.WithKind(SourceCodeKind.Script)).GetRoot()
                    .DescendantNodes()
                    .OfType<AttributeSyntax>())
                .Where(attribute => attribute.Name.ToString() == "Terun")
                .SelectMany(attribute => attribute.ArgumentList.Arguments)
                .Where(argument => argument.NameEquals != null)
                .Select(argument => argument.NameEquals.Name.Identifier.ValueText)
                .ToArray();

            Assert.Contains("SubscribeTransportId", arguments);
            Assert.All(arguments, name => Assert.Contains(name, settable));
        }

        private static bool ContainsForbiddenPathSegment(string relative)
            => relative.IndexOf("Ros2", StringComparison.OrdinalIgnoreCase) >= 0
               || relative.IndexOf("R2fu", StringComparison.OrdinalIgnoreCase) >= 0
               || relative.IndexOf("Cdr", StringComparison.OrdinalIgnoreCase) >= 0;

        private static string StripSerializationMigrationAttributes(
            string source)
            => Regex.Replace(
                source,
                @"\[FormerlySerializedAs\(""[^""]+""\)\]",
                string.Empty,
                RegexOptions.CultureInvariant);

        private static IEnumerable<string> EnumerateProductionFiles()
        {
            var files = ProductionRoots
                .SelectMany(relativeRoot =>
                    Directory.EnumerateFiles(
                        PathOf(relativeRoot),
                        "*",
                        SearchOption.AllDirectories))
                .Concat(
                    CheckedInGeneratedProductionFiles.Select(PathOf));
            return files
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(path => path, StringComparer.Ordinal);
        }

        private static string PathOf(string relative)
            => Path.Combine(
                RepoRoot,
                relative.Replace('/', Path.DirectorySeparatorChar));

        private static string Relative(string absolute)
            => Path.GetRelativePath(RepoRoot, absolute)
                .Replace(Path.DirectorySeparatorChar, '/');

        private static string RepoRoot
        {
            get
            {
                var directory = new DirectoryInfo(AppContext.BaseDirectory);
                while (directory != null)
                {
                    if (Directory.Exists(Path.Combine(directory.FullName, ".git"))
                        || File.Exists(Path.Combine(directory.FullName, ".git")))
                    {
                        return directory.FullName;
                    }

                    directory = directory.Parent;
                }

                throw new DirectoryNotFoundException(
                    "Could not locate repository root from "
                    + AppContext.BaseDirectory);
            }
        }
    }
}

// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/SdkRosBoundaryValidation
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

namespace Unity.FoxgloveSDK.UnitTests.Phase186
{
    [Trait("Phase", "186A")]
    [Trait("Domain", "Architecture")]
    public sealed partial class RosFreeCoreProductionBoundaryTests
    {
        private static readonly string[] ProductionRoots =
        {
            "Packages/backends/dev.terun.foxglove/Runtime",
            "Packages/backends/dev.terun.foxglove/Editor"
        };

        private static readonly string[] CheckedInGeneratedProductionFiles =
        {
            "Packages/backends/dev.terun.foxglove/Tests/Unit/Terun/Fixtures/Phase189A_PreExtraction_Terun.g.cs.txt"
        };

        private static readonly string[] TextExtensions =
        {
            ".asmdef",
            ".c",
            ".cc",
            ".cs",
            ".csproj",
            ".cpp",
            ".cxx",
            ".h",
            ".hpp",
            ".json",
            ".props",
            ".proto",
            ".targets",
            ".xml"
        };

        private static readonly Regex ForbiddenSymbol = new Regex(
            @"(?:"
            + @"Ros2[A-Z_]|"
            + @"\bros2\b|"
            + @"ROS\s*2|"
            + @"\bR2FU\b|"
            + @"\brclcpp\b|"
            + @"\brmw_|"
            + @"\bU2R2\b|"
            + @"Schemas[./\\]Ros2Msg|"
            + @"\bCdr[A-Z_]|"
            + @"(?<![A-Za-z0-9_])cdr(?![A-Za-z0-9_])|"
            + @"(?:sensor|foxglove)_msgs/msg/|"
            + @"PointCloud2Native"
            + @")",
            RegexOptions.CultureInvariant);

        [Fact]
        public void SdkRuntimeEditorAndGeneratorsOwnNoRosTransportConcepts()
        {
            var violations = new List<string>();
            foreach (var file in EnumerateProductionFiles())
            {
                var relative = Relative(file);
                if (ContainsForbiddenPathSegment(relative))
                {
                    violations.Add(relative + ": forbidden production path");
                    continue;
                }

                if (!TextExtensions.Contains(
                        Path.GetExtension(file),
                        StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                var source = StripSerializationMigrationAttributes(
                    File.ReadAllText(file));
                var match = ForbiddenSymbol.Match(source);
                if (match.Success)
                {
                    var line = 1 + source.Take(match.Index).Count(c => c == '\n');
                    violations.Add(
                        relative
                        + ":"
                        + line
                        + ": forbidden symbol '"
                        + match.Value
                        + "'");
                }
            }

            Assert.True(
                violations.Count == 0,
                "SDK production boundary still owns ROS transport concepts:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, violations));
        }

        [Fact]
        public void CheckedInGeneratedCoreSourceIsPartOfTheProductionScan()
        {
            const string generatedSource =
                "Packages/backends/dev.terun.foxglove/Tests/Unit/Terun/Fixtures/Phase189A_PreExtraction_Terun.g.cs.txt";
            var scanned = EnumerateProductionFiles()
                .Select(Relative)
                .ToArray();

            Assert.Equal(
                new[] { generatedSource },
                CheckedInGeneratedProductionFiles);
            Assert.True(scanned.Any(path => string.Equals(path, generatedSource, StringComparison.Ordinal)));
            Assert.True(File.Exists(PathOf(generatedSource)));
        }

        [Fact]
        public void SdkReadmeRoutesRosTransportsToCompanionPackages()
            => Assert.True(MarkdownContractDocument.LoadRepositoryFile("Packages/backends/dev.terun.foxglove/README.md")
                .HasInlineCodeToken("dev.terun.ros2.bridge"));

        [Fact]
        public void Phase162SetupUsesR2fuProviderInsteadOfRemovedManagerField()
        {
            var source = File.ReadAllText(
                PathOf("Unity2Foxglove/Assets/Editor/Phase162LocalZenohPlaySetup.cs"));

            Assert.Contains(
                "AddComponent<TerunRos2TransportProvider>()",
                source,
                StringComparison.Ordinal);
            Assert.Contains(
                "TerunRos2TransportProvider.IdValue",
                source,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "\"_ros2NativeEnabled\"",
                source,
                StringComparison.Ordinal);
        }

        [Fact]
        public void Phase162SetupRestoresProcessEnvironmentWhenConfigurationFails()
        {
            var source = File.ReadAllText(
                PathOf("Unity2Foxglove/Assets/Editor/Phase162LocalZenohPlaySetup.cs"));
            var root = CSharpSyntaxTree.ParseText(
                source,
                CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                    "UNITY_EDITOR_WIN")).GetRoot();
            var configure = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "TryConfigureAndPlay" && m.ParameterList.Parameters.Count == 0);
            var catchClause = configure.DescendantNodes().OfType<CatchClauseSyntax>()
                .FirstOrDefault(c =>
                    c.Block.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("RestoreEnvironmentAfterOverride()")))
                    && c.Block.DescendantNodes().OfType<ThrowStatementSyntax>()
                        .Any(t => t.Expression == null));

            Assert.NotNull(catchClause);
        }

        [Fact]
        public void BridgeSampleUsesProviderSerialization()
        {
            var components = StructuredYamlContract.LoadUnityYamlDocuments(
                    "Packages/ros2/dev.terun.ros2.bridge/Samples~/Ros2BridgeSample/Scenes/Ros2BridgeSample.unity")
                .Where(document => document.ClassId == "114")
                .ToDictionary(document => document.FileId, document => document.Root.GetMapping("MonoBehaviour"));

            var provider = Assert.Single(
                components,
                entry => entry.Value.GetMapping("m_Script").GetScalar("guid") == "6e1c973bf0174cf5ae0ec73f69d8a242");
            var manager = Assert.Single(
                components.Values,
                component => component.TryGetNode("_terunPublishTransportIds", out _));
            Assert.Equal(
                new[] { "unity2foxglove.ros2bridge" },
                manager.GetSequence("_terunPublishTransportIds").Items
                    .Cast<StructuredYamlScalar>()
                    .Select(item => item.Value));
            var controller = Assert.Single(
                components.Values,
                component => component.GetScalar("m_EditorClassIdentifier") == "Assembly-CSharp::Ros2BridgeSampleController");
            Assert.Equal(provider.Key, controller.GetMapping("_provider").GetScalar("fileID"));
            Assert.False(controller.TryGetNode("_manager", out _));
        }
    }
}

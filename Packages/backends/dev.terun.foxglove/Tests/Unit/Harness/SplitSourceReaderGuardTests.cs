// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-89 Roslyn AST and behavioral runtime validation optimization contracts.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class SplitSourceReaderGuardTests
    {
        [Fact]
        public void FoxgloveLogHubSectionsStayWithinSourceSizeBudget()
        {
            var files = new[]
            {
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.DeferredSources.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.Lifecycle.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.Registration.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.Publishing.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.TransportSelection.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.Scanning.cs",
            };

            foreach (var file in files)
            {
                var lineCount = TestSources.Text(file).Split('\n').Length;
                Assert.True(lineCount <= 500, file + " has " + lineCount + " lines.");
            }
        }

        [Fact]
        public void RegisteredCSharpSourceEnumerationIsRecursive()
        {
            var root = CSharpSyntaxTree.ParseText(TestSources.TestHelper("SplitSourceReaders.cs")).GetRoot();
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => string.Equals(m.Identifier.ValueText, "ReadRegisteredCSharpSource", StringComparison.Ordinal));

            Assert.True(method.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("SearchOption.AllDirectories"))));
        }

        [Fact]
        public void MediaFoundationSourceReaderRejectsMissingFragment()
        {
            var fixtureRoot = TestSources.CreateMediaFoundationFixture();
            try
            {
                File.Delete(Path.Combine(
                    fixtureRoot,
                    "Packages",
                    "backends", "dev.terun.foxglove",
                    "Runtime",
                    "Schemas",
                    "Proto",
                    "Video",
                    "MediaFoundationH264EncoderSidecar.NativeLifecycle.cs"));

                var error = Assert.Throws<InvalidDataException>(() =>
                {
                    MediaFoundationSourceReaders.ReadMediaFoundationH264EncoderSidecarSources(fixtureRoot);
                });
                Assert.True(Regex.IsMatch(error.Message, Regex.Escape("Missing:"), RegexOptions.CultureInvariant), error.Message);
            }
            finally
            {
                Directory.Delete(fixtureRoot, recursive: true);
            }
        }

        [Fact]
        public void MediaFoundationSourceReaderRejectsUnregisteredFragment()
        {
            var fixtureRoot = TestSources.CreateMediaFoundationFixture();
            try
            {
                var directory = Path.Combine(
                    fixtureRoot,
                    "Packages",
                    "backends", "dev.terun.foxglove",
                    "Runtime",
                    "Schemas",
                    "Proto",
                    "Video");
                File.WriteAllText(
                    Path.Combine(directory, "MediaFoundationH264EncoderSidecar.Diagnostics.cs"),
                    "namespace Fixture { public partial class MediaFoundationH264EncoderSidecar { } }");

                var error = Assert.Throws<InvalidDataException>(() =>
                {
                    MediaFoundationSourceReaders.ReadMediaFoundationH264EncoderSidecarSources(fixtureRoot);
                });
                Assert.True(Regex.IsMatch(error.Message, Regex.Escape("unexpected:"), RegexOptions.CultureInvariant), error.Message);
            }
            finally
            {
                Directory.Delete(fixtureRoot, recursive: true);
            }
        }

        [Fact]
        public void IncludedCppSourceReaderRejectsMissingFragment()
        {
            var fixtureRoot = TestSources.CreateBridgeSmokeCppFixture();
            try
            {
                File.Delete(Path.Combine(
                    fixtureRoot,
                    "Tools",
                    "ros2_bridge",
                    "unity2foxglove_ros2_bridge",
                    "test",
                    "test_bridge_smoke",
                    "TransportIntegrationTests.inl"));

                var error = Assert.Throws<InvalidDataException>(() =>
                {
                    RepositorySourceReaders.ReadIncludedCppSource(
                        fixtureRoot,
                        "Tools/ros2_bridge/unity2foxglove_ros2_bridge/test/test_bridge_smoke.cpp");
                });
                Assert.True(Regex.IsMatch(error.Message, Regex.Escape("Missing:"), RegexOptions.CultureInvariant), error.Message);
            }
            finally
            {
                Directory.Delete(fixtureRoot, recursive: true);
            }
        }

        [Fact]
        public void IncludedCppSourceReaderRejectsUnregisteredFragment()
        {
            var fixtureRoot = TestSources.CreateBridgeSmokeCppFixture();
            try
            {
                var directory = Path.Combine(
                    fixtureRoot,
                    "Tools",
                    "ros2_bridge",
                    "unity2foxglove_ros2_bridge",
                    "test",
                    "test_bridge_smoke");
                File.WriteAllText(Path.Combine(directory, "Diagnostics.inl"), "int diagnostics = 0;\n");

                var error = Assert.Throws<InvalidDataException>(() =>
                {
                    RepositorySourceReaders.ReadIncludedCppSource(
                        fixtureRoot,
                        "Tools/ros2_bridge/unity2foxglove_ros2_bridge/test/test_bridge_smoke.cpp");
                });
                Assert.True(Regex.IsMatch(error.Message, Regex.Escape("unexpected:"), RegexOptions.CultureInvariant), error.Message);
            }
            finally
            {
                Directory.Delete(fixtureRoot, recursive: true);
            }
        }

        [Fact]
        public void AcceptanceSourceManifestPreservesSceneGuidOwnership()
        {
            var root = TestSources.RepoRoot;
            var sectionDirectory = Path.Combine(
                root,
                "Unity2Foxglove",
                "Assets",
                "Scripts",
                "ManualAcceptance",
                "TerunProfileAcceptance");
            var expectedSources = new[]
            {
                "TerunProfileAcceptance.Context.cs",
                "TerunProfileAcceptance.Lifecycle.cs",
                "TerunProfileAcceptance.cs",
                "TerunProfileAcceptanceRoute.cs",
                "TerunProfileAcceptanceText.cs",
                "TerunProfileClientMarkerState.cs",
                "TerunProfileDegradedTargetRoute.Impl.cs",
                "TerunProfileDegradedTargetRoute.cs",
                "TerunProfileFoxgloveRoute.Impl.cs",
                "TerunProfileFoxgloveRoute.cs",
                "TerunProfileMultiTargetRoute.Impl.cs",
                "TerunProfileMultiTargetRoute.cs",
                "TerunProfileQosContractRoute.Impl.cs",
                "TerunProfileQosContractRoute.cs",
                "TerunProfileStreamRoute.Impl.cs",
                "TerunProfileStreamRoute.cs",
            };
            var actualSources = Directory.GetFiles(sectionDirectory, "*.cs", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(sectionDirectory, path).Replace('\\', '/'))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(expectedSources.OrderBy(name => name, StringComparer.Ordinal), actualSources);

            var expectedOwnership = new Dictionary<string, (string Stub, string Component)>(StringComparer.Ordinal)
            {
                ["983acb559504477ebd0c4d69a7d1edbe"] = ("TerunProfileFoxgloveRoute.cs", "Unity2Foxglove.ManualAcceptance.TerunProfileFoxgloveRoute"),
                ["7b052fef51264defb3b5934d0271da7a"] = ("TerunProfileMultiTargetRoute.cs", "Unity2Foxglove.ManualAcceptance.TerunProfileMultiTargetRoute"),
                ["7f1320889ffd4aae8580cf5507278c6a"] = ("TerunProfileDegradedTargetRoute.cs", "Unity2Foxglove.ManualAcceptance.TerunProfileDegradedTargetRoute"),
                ["ae2bf84a4ef244ccb4185841a415279b"] = ("TerunProfileQosContractRoute.cs", "Unity2Foxglove.ManualAcceptance.TerunProfileQosContractRoute"),
                ["f08839578006415a9d94a9ce4ef663a9"] = ("TerunProfileStreamRoute.cs", "Unity2Foxglove.ManualAcceptance.TerunProfileStreamRoute"),
            };
            var sceneOwnership = StructuredYamlContract.LoadUnityYamlDocuments(
                    "Unity2Foxglove/Assets/Scenes/ManualAcceptance/TerunProfileAcceptance.unity")
                .Where(document => document.ClassId == "114")
                .Select(document => document.Root.GetMapping("MonoBehaviour"))
                .Select(component => (
                    Guid: component.GetMapping("m_Script").GetScalar("guid"),
                    Component: component.GetScalar("m_EditorClassIdentifier").Split("::").Last()))
                .Where(entry => expectedOwnership.ContainsKey(entry.Guid))
                .ToArray();
            Assert.Equal(expectedOwnership.Count, sceneOwnership.Length);
            Assert.Equal(expectedOwnership.Count, sceneOwnership.Select(entry => entry.Guid).Distinct(StringComparer.Ordinal).Count());
            foreach (var (guid, expected) in expectedOwnership)
            {
                var stubPath = Path.Combine(sectionDirectory, expected.Stub);
                var metaPath = stubPath + ".meta";
                Assert.True(File.Exists(stubPath), "Phase184 root stub missing: " + expected.Stub);
                Assert.True(File.Exists(metaPath), "Phase184 root stub meta missing: " + expected.Stub);
                Assert.Equal(guid, StructuredYamlContract.ParseYamlMappingLines(File.ReadAllLines(metaPath)).GetScalar("guid"));
                var stubType = expected.Component[(expected.Component.LastIndexOf('.') + 1)..];
                var stub = File.ReadAllText(stubPath);
                var syntax = CSharpSyntaxTree.ParseText(stub);
                Assert.Empty(syntax.GetDiagnostics());
                var declarations = syntax.GetRoot()
                    .DescendantNodes()
                    .OfType<ClassDeclarationSyntax>()
                    .Where(candidate => candidate.Identifier.ValueText == stubType)
                    .ToArray();
                Assert.Single(declarations);
                var declaration = declarations[0];
                Assert.True(declaration.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.PublicKeyword)));
                Assert.True(declaration.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.SealedKeyword)));
                Assert.True(declaration.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.PartialKeyword)));
                var namespaceName = string.Join(
                    ".",
                    declaration.Ancestors()
                        .OfType<BaseNamespaceDeclarationSyntax>()
                        .Select(namespaceDeclaration => namespaceDeclaration.Name.ToString())
                        .Reverse());
                Assert.Equal(expected.Component[..expected.Component.LastIndexOf('.')], namespaceName);
                var ownership = sceneOwnership.Single(entry => entry.Guid == guid);
                Assert.Equal(expected.Component, ownership.Component);
            }
        }

        [Fact]
        public void CursorBridgeReaderRejectsNestedProductionSources()
        {
            using var temporary = new TemporaryFixtureDirectory();
            var sourceRoot = Path.Combine(temporary.Path, "Tools", "foxglove-extensions", "unity-cursor-bridge", "src");
            Directory.CreateDirectory(Path.Combine(sourceRoot, "subdir"));
            foreach (var name in new[] { "index.ts", "helpers.ts", "panel.ts", "panel_dom.ts", "index.test.ts" })
                File.WriteAllText(Path.Combine(sourceRoot, name), "export {};");
            File.WriteAllText(Path.Combine(sourceRoot, "subdir", "production.ts"), "export {};");

            var error = Assert.Throws<InvalidDataException>(
                () => SplitSourceReaders.ReadCursorBridgeSources(temporary.Path));

            Assert.True(Regex.IsMatch(error.Message, Regex.Escape("source set mismatch"), RegexOptions.CultureInvariant), error.Message);
            Assert.True(Regex.IsMatch(error.Message, Regex.Escape("subdir/production.ts"), RegexOptions.CultureInvariant), error.Message);
        }

        [Fact]
        public void CursorBridgeReaderRejectsNestedUnknownTestsAndAllowsRootIndexTest()
        {
            using var temporary = new TemporaryFixtureDirectory();
            var sourceRoot = Path.Combine(temporary.Path, "Tools", "foxglove-extensions", "unity-cursor-bridge", "src");
            Directory.CreateDirectory(Path.Combine(sourceRoot, "subdir"));
            foreach (var name in new[] { "index.ts", "helpers.ts", "panel.ts", "panel_dom.ts", "index.test.ts" })
                File.WriteAllText(Path.Combine(sourceRoot, name), "export {};");
            File.WriteAllText(Path.Combine(sourceRoot, "subdir", "unexpected.test.ts"), "export {};");

            var error = Assert.Throws<InvalidDataException>(
                () => SplitSourceReaders.ReadCursorBridgeSources(temporary.Path));

            Assert.True(Regex.IsMatch(error.Message, Regex.Escape("unknown test files"), RegexOptions.CultureInvariant), error.Message);
            Assert.True(Regex.IsMatch(error.Message, Regex.Escape("subdir/unexpected.test.ts"), RegexOptions.CultureInvariant), error.Message);
        }

        private sealed class TemporaryFixtureDirectory : IDisposable
        {
            public TemporaryFixtureDirectory()
            {
                Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path);
            }

            public string Path { get; }

            public void Dispose()
            {
                if (Directory.Exists(Path))
                    Directory.Delete(Path, recursive: true);
            }
        }
    }
}

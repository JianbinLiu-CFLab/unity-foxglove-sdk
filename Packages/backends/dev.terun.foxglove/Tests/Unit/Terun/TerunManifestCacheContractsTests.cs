// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunManifestCacheContractsTests
    {
        [Fact]
        public void ManifestGenerationContractsHold()
        {
            var props = XDocument.Load(RepoPath("Packages/backends/dev.terun.foxglove/Tests/FoxgloveSdk.TestSurface.props"));
            var compiled = props.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(s => !string.IsNullOrEmpty(s))
                .ToList();
            Assert.Contains(compiled, c => c.Contains("Editor/Shared/TerunManifest", StringComparison.Ordinal)
                || c.Contains("Editor\\Shared\\TerunManifest", StringComparison.Ordinal));

            var generator = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            Assert.Contains(
                generator.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TerunManifestWriter.WriteManifestFiles");
            Assert.Contains(
                generator.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "CollectManifestMembers");
            Assert.Contains(
                generator.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "GenerateManifestFilesOnly");

            var writer = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunManifestWriter.cs");
            Assert.Contains(
                writer.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "UTF8Encoding"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count == 1
                    && o.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.FalseLiteralExpression));

            var hook = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunManifestPlayModeHook.cs");
            Assert.Contains(
                hook.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "EditorApplication.playModeStateChanged");
            Assert.Contains(
                hook.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "PlayModeStateChange.ExitingEditMode");
            Assert.Contains(
                hook.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TerunCodeGenerator.GenerateManifestFilesOnlyWithResult");
        }

        [Fact]
        public void ManifestVersionContractHolds()
        {
            var manifestRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunManifestWriter.cs");
            Assert.True(manifestRoot.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                HasExactMods(f, SyntaxKind.PublicKeyword, SyntaxKind.ConstKeyword)
                && f.Declaration.Type.ToString() == "int"
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "CurrentManifestVersion"
                    && v.Initializer?.Value.ToString() == "4")));
            Assert.True(manifestRoot.DescendantNodes().OfType<ArgumentSyntax>().Any(arg =>
                arg.NameColon?.Name.Identifier.ValueText == "manifestVersion"
                && arg.Expression.ToString() == "CurrentManifestVersion"));
        }

        private static bool HasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
            => member.Modifiers.Select(m => m.Kind()).OrderBy(k => k)
                .SequenceEqual(expected.OrderBy(k => k));

        private static string RepoPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static SyntaxNode Parse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(RepoPath(relativePath))).GetRoot();
    }
}

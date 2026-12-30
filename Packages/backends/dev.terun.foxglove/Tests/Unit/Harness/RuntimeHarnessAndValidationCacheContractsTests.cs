// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class RuntimeHarnessAndValidationCacheContractsTests
    {
        private static readonly string P43VhRepoRoot = P43VhFindRepoRoot();

        [Fact]
        public void ValidationHarnessOptimizationAndBoundaryContractsHold()
        {
            var sampleAssets = P43VhParse(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/Architecture/UnityDemoSamplesAssetsTests.cs");
            Assert.Contains(
                sampleAssets.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => P43VhHasExactMods(f, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "Lazy<string>"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "RepoRoot"));
            Assert.Contains(
                sampleAssets.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "RepoRoot.Value");

            var repoReaders = P43VhParse(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/Decomposed/PhaseValidationSourceHelpers/RepositoryReaders.cs");
            var splitReaders = P43VhParse(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/Decomposed/PhaseValidationSourceHelpers/SplitReaders.cs");
            Assert.Contains(
                splitReaders.DescendantNodes().OfType<UsingDirectiveSyntax>(),
                u => u.Name?.ToString() == "System.Text");
            var readCam = P43VhSingleMethod(splitReaders, "ReadCameraPublisherSources");
            Assert.Contains(
                readCam.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "StringBuilder");
            Assert.Contains(
                readCam.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "source.Append"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "File.ReadAllText(file)");
            Assert.Contains(
                repoReaders.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "FindRequiredRepoRoot");
            Assert.Contains(
                repoReaders.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "ReadRequiredRepoText");
            Assert.Contains(
                repoReaders.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("Missing repository file", StringComparison.Ordinal));

            var originGuard = P43VhParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Transport/Abstractions/IOriginGuardedFoxgloveTransport.cs");
            var originTrivia = string.Concat(originGuard.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.Contains("file://", originTrivia, StringComparison.Ordinal);
            Assert.Contains("opaque <c>null</c>", originTrivia, StringComparison.Ordinal);

            var wsBackend = P43VhParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/Decomposed/ManagedWsBackend/ManagedWsBackend.LifecycleAndMessaging.cs");
            var wsTrivia = string.Concat(wsBackend.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.Contains("local file origins are accepted", wsTrivia, StringComparison.Ordinal);
        }

        [Fact]
        public void ManifestGenerationAndReflectionSchemaCacheContractsHold()
        {
            var props = XDocument.Load(P43VhPath("Packages/backends/dev.terun.foxglove/Tests/FoxgloveSdk.TestSurface.props"));
            var compiled = props.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(s => !string.IsNullOrEmpty(s))
                .ToList();
            Assert.Contains(compiled, c => c.Contains("Editor/Shared/TerunManifest", StringComparison.Ordinal)
                || c.Contains("Editor\\Shared\\TerunManifest", StringComparison.Ordinal));

            var generator = P43VhParse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            Assert.Contains(
                generator.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TerunManifestWriter.WriteManifestFiles");
            Assert.Contains(
                generator.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "CollectManifestMembers");
            Assert.Contains(
                generator.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "GenerateManifestFilesOnly");

            var writer = P43VhParse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunManifestWriter.cs");
            Assert.Contains(
                writer.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "UTF8Encoding"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count == 1
                    && o.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.FalseLiteralExpression));

            var hook = P43VhParse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunManifestPlayModeHook.cs");
            Assert.Contains(
                hook.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "EditorApplication.playModeStateChanged");
            Assert.Contains(
                hook.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "PlayModeStateChange.ExitingEditMode");
            Assert.Contains(
                hook.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TerunCodeGenerator.GenerateManifestFilesOnlyWithResult");

            var svcValidator = P43VhParse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunServiceValidator.cs");
            Assert.Contains(
                svcValidator.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => P43VhHasExactMods(f, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "PropertyInfo"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "IsByRefLikeProperty"));
            var isByRefLike = P43VhSingleMethod(svcValidator, "IsByRefLike");
            Assert.Contains(
                isByRefLike.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression) && b.ToString() == "IsByRefLikeProperty != null");
            Assert.Contains(
                isByRefLike.DescendantNodes().OfType<CastExpressionSyntax>(),
                c => c.Type.ToString() == "bool" && c.Expression.ToString() == "IsByRefLikeProperty.GetValue(type)");

            var dtoMembers = P43VhParse(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunServiceDtoValidation/TerunServiceDtoReflectionMembers.cs");
            var serializable = P43VhSingleMethod(dtoMembers, "SerializableMembers");
            Assert.Contains(
                serializable.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "members" && v.Initializer?.Value.ToString() == "current.GetMembers(flags)");
            Assert.Contains(
                serializable.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Array.Sort"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "members"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "CompareMemberOrder");
            var isIgnored = P43VhSingleMethod(dtoMembers, "IsIgnored");
            Assert.Contains(
                isIgnored.DescendantNodes().OfType<ForEachStatementSyntax>(),
                f => f.Identifier.ValueText == "attribute"
                    && f.Expression.ToString() == "member.GetCustomAttributes(false)");

            var schemaBuilder = P43VhParse(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunServiceSchema/TerunServiceSchemaReflectionBuilder.cs");
            var buildMethod = schemaBuilder.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Build" && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.Contains(
                buildMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "typeKey" && v.Initializer?.Value.ToString() == "FullTypeName(type)");
            var fullTypeName = P43VhSingleMethod(schemaBuilder, "FullTypeName");
            Assert.Contains(
                fullTypeName.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.ToString() == "(type.FullName ?? type.Name).Replace('+', '.')");
        }

        private static bool P43VhHasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            return actual.SequenceEqual(expected.OrderBy(k => k));
        }

        private static MethodDeclarationSyntax P43VhSingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static string P43VhPath(string relativePath)
            => Path.Combine(P43VhRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static SyntaxNode P43VhParse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P43VhPath(relativePath))).GetRoot();

        private static string P43VhFindRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }

            throw new DirectoryNotFoundException("Repository root not found.");
        }
    }
}

// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Roslyn AST contracts for RecordingController metadata writes, ReplayFileValidator Terun isolation, and ReplayCursorEndpoint pooled body reads.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplayValidatorBoundaryContractsTests
    {
        [Fact]
        public void RecordingMetadataAndReplayValidatorBoundaryContractsHold()
        {
            var recording = Parse("Packages/backends/dev.terun.foxglove/Runtime/Core/Recording/RecordingController.cs");
            Assert.Contains(
                recording.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "recorder.WriteMetadata"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.Token.ValueText == "foxglove.parameters.snapshot");
            Assert.Contains(
                recording.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TryWriteTerunSchemaMetadata"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "recorder");
            var writeSchema = SingleMethod(recording, "TryWriteTerunSchemaMetadata");
            Assert.Contains(
                writeSchema.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "recorder.WriteMetadata"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "TerunSchemaMcapMetadata.MetadataName");

            var validator = Parse("Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/ReplayFileValidator.cs");
            var validateMethod = SingleMethod(validator, "ValidateReplayFileForLoad");
            Assert.True(HasExactMods(validateMethod, SyntaxKind.InternalKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("void", validateMethod.ReturnType.ToString());
            var readMagic = SingleMethod(validator, "ReadExactReplayMagic");
            Assert.True(HasExactMods(readMagic, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("void", readMagic.ReturnType.ToString());
            Assert.DoesNotContain(
                validateMethod.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText.Contains("Terun", StringComparison.Ordinal));
            Assert.DoesNotContain(
                validateMethod.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                lit => lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText.Contains("Terun", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void ReplayCursorEndpointUsesPooledBodyReadsAndCachedAcceptedResponse()
        {
            var cursor = Parse("Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            Assert.Contains(
                cursor.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => HasExactMods(f, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "byte[]"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "AcceptedCursorResponseBytes"));
            var handle = SingleMethod(cursor, "Handle");
            Assert.Contains(
                handle.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TryWrite"
                    && i.ArgumentList.Arguments.Count == 4
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "context"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "202"
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "AcceptedCursorResponseBytes"
                    && i.ArgumentList.Arguments[3].Expression.ToString() == "cors");

            var readBody = SingleMethod(cursor, "ReadBody");
            Assert.Contains(
                readBody.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "maxBodyBytes"
                    && v.Initializer?.Value.ToString() == "generation.Options.MaxBodyBytes");
            Assert.Contains(
                readBody.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ArrayPool<byte>.Shared.Rent"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "maxBodyBytes + 1");
            Assert.Contains(
                readBody.DescendantNodes().OfType<FinallyClauseSyntax>(),
                fin => fin.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(i => i.Expression.ToString() == "ArrayPool<byte>.Shared.Return"
                        && i.ArgumentList.Arguments.Count == 1
                        && i.ArgumentList.Arguments[0].Expression.ToString() == "buffer"));
            Assert.DoesNotContain(
                readBody.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                a => a.Type.ElementType.ToString() == "char");
        }

        private static bool HasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            return actual.SequenceEqual(expected.OrderBy(k => k));
        }

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static SyntaxNode Parse(string relativePath)
        {
            var full = Path.Combine(TestRepoRootLocator.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }
    }
}

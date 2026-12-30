// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: Roslyn AST contracts for WsSendQueue monotonic waits and topic neutrality, plus WsFrameCodec allocation bounds.

using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    [Trait("Domain", "Transport")]
    public sealed class WsSendQueueClockContractsTests
    {
        private const string SendQueuePath = "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsSendQueue.cs";
        private const string FrameCodecPath = "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsFrameCodec.cs";

        [Fact]
        public void WsSendQueueUsesMonotonicWaitAndRemainsTopicAgnostic()
        {
            var sendQueueRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(SendQueuePath);
            var waitMethods = sendQueueRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "WaitUntilEmpty"))
                .ToArray();
            Assert.NotEmpty(waitMethods);
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                waitMethods,
                "UtcNow",
                n => n is MemberAccessExpressionSyntax ma
                     && IsTypeReceiverNamed(ma.Expression, "DateTime"));

            foreach (var root in sendQueueRoots)
            {
                var publicTopicMembers = root.DescendantNodes()
                    .OfType<MemberDeclarationSyntax>()
                    .Where(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword)))
                    .Where(m =>
                        (m is PropertyDeclarationSyntax p
                         && ((string.Equals(p.Identifier.ValueText, "Topic", StringComparison.Ordinal)
                              && string.Equals(p.Type.ToString(), "string", StringComparison.Ordinal))
                             || (string.Equals(p.Identifier.ValueText, "ChannelId", StringComparison.Ordinal)
                                 && string.Equals(p.Type.ToString(), "uint", StringComparison.Ordinal))))
                        || (m is FieldDeclarationSyntax f
                            && ((string.Equals(f.Declaration.Type.ToString(), "string", StringComparison.Ordinal)
                                 && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "Topic", StringComparison.Ordinal)))
                                || (string.Equals(f.Declaration.Type.ToString(), "uint", StringComparison.Ordinal)
                                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "ChannelId", StringComparison.Ordinal))))))
                    .ToArray();
                Assert.Empty(publicTopicMembers);

                var cadenceIdentifiers = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && t.ValueText.Contains("PublishCadence", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(cadenceIdentifiers);

                var cadenceOrTopicStrings = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    .Where(t => t.ValueText.Contains("PublishCadence", StringComparison.Ordinal)
                                || t.ValueText.Contains("topic=", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(cadenceOrTopicStrings);
            }
        }

        [Fact]
        public void WsFrameCodecTryReadFrameAvoidsSmallHeaderArrayAllocations()
        {
            var frameCodecRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(FrameCodecPath);
            var tryReadFrame = frameCodecRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "TryReadFrame"))
                .ToArray();
            Assert.NotEmpty(tryReadFrame);
            foreach (var m in tryReadFrame)
            {
                Assert.DoesNotContain(
                    m.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                    arr => arr.Type.ElementType is PredefinedTypeSyntax pt
                           && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                           && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                               string.Equals(s.ToString(), "2", StringComparison.Ordinal)
                               || string.Equals(s.ToString(), "4", StringComparison.Ordinal)
                               || string.Equals(s.ToString(), "8", StringComparison.Ordinal))));
            }
        }

        private static bool IsTypeReceiverNamed(ExpressionSyntax expr, string typeSimpleName)
        {
            var terminal = expr switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
                _ => null,
            };
            return string.Equals(terminal, typeSimpleName, StringComparison.Ordinal);
        }
    }
}

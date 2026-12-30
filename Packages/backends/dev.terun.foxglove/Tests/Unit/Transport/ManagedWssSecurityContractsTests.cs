// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: Roslyn AST security contracts for ManagedWssBackend protocol negotiation, WsConnection monotonic timing, and FoxgloveTlsOptions key flags.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    [Trait("Domain", "Transport")]
    public sealed class ManagedWssSecurityContractsTests
    {
        private const string WssPath = "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/ManagedWssBackend.cs";
        private const string ConnPath = "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsConnection.cs";
        private const string TlsPath = "Packages/backends/dev.terun.foxglove/Runtime/Transport/Security/FoxgloveTlsOptions.cs";

        [Fact]
        public void WssConnectionAndTlsKeyStorageContractsHold()
        {
            var wssRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(WssPath);
            Assert.Contains(
                wssRoots[0].DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon?.Name.Identifier.ValueText == "enabledSslProtocols"
                    && a.Expression.ToString() == "SslProtocols.None");

            var connRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(ConnPath);
            var conn = connRoots[0];
            Assert.Contains(
                conn.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.SubtractExpression)
                    && b.Left.ToString() == "nowMs"
                    && b.Right.ToString() == "_connectedAtMs");
            Assert.Contains(
                conn.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.DivideExpression)
                    && b.Left.ToString() == "Stopwatch.GetTimestamp()"
                    && b.Right.ToString() == "StopwatchTicksPerMillisecond");
            var sendTextEncoded = conn.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "SendTextEncoded");
            var actualMods = sendTextEncoded.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            Assert.True(actualMods.SequenceEqual(new[] { SyntaxKind.InternalKeyword }));
            Assert.Equal("EnqueueResult", sendTextEncoded.ReturnType.ToString());
            Assert.Equal(2, sendTextEncoded.ParameterList.Parameters.Count);
            Assert.Equal("byte[]", sendTextEncoded.ParameterList.Parameters[0].Type?.ToString());
            Assert.Equal("FramePriority", sendTextEncoded.ParameterList.Parameters[1].Type?.ToString());
            Assert.DoesNotContain(
                conn.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "WriteFrame");

            var tlsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(TlsPath);
            AssertTlsOptionsNoExportableFlag(tlsRoots);
        }

        [Fact]
        public void QualifiedTlsExportableMutationsAreCaught()
        {
            foreach (var badTls in new[]
            {
                "class T { object f = X509KeyStorageFlags.Exportable; }",
                "class T { object f = X509KeyStorageFlags.DefaultKeySet | System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.Exportable; }",
                "class T { object f = global::System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.Exportable; }",
            })
            {
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    AssertTlsOptionsNoExportableFlag(
                        RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badTls)));
            }
            AssertTlsOptionsNoExportableFlag(
                RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                    "class T { object f = System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.DefaultKeySet; }"));
        }

        private static void AssertTlsOptionsNoExportableFlag(IEnumerable<CompilationUnitSyntax> tlsRoots)
        {
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                tlsRoots,
                "Exportable",
                n => n is MemberAccessExpressionSyntax ma
                     && IsTypeReceiverNamed(ma.Expression, "X509KeyStorageFlags"));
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

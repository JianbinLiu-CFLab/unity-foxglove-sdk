// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: Roslyn AST contracts for FoxgloveCertificateDistributor bind resolution, header cap, fingerprint publication, and FileInfo avoidance.

using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    [Trait("Domain", "Transport")]
    public sealed class CertificateDistributorContractsTests
    {
        private const string DistributorPath = "Packages/backends/dev.terun.foxglove/Runtime/Transport/Security/FoxgloveCertificateDistributor.cs";

        [Fact]
        public void CertificateDistributorEnforcesBindHeaderCapAndLockFreeFingerprintContracts()
        {
            var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(DistributorPath);
            Assert.NotEmpty(roots);
            var cert = roots[0];
            Assert.Contains(
                cert.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TransportHostResolver.ResolveBindAddress"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "host");
            Assert.Contains(
                cert.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword))
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "MaxRequestHeaders"
                        && v.Initializer?.Value.ToString() == "100"));
            Assert.Contains(
                cert.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.GreaterThanExpression)
                    && b.Left.ToString() == "headerCount"
                    && b.Right.ToString() == "MaxRequestHeaders");
            Assert.Contains(
                cert.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_rootCaSha256Fingerprint"));
            Assert.Contains(
                cert.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Interlocked.CompareExchange"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].ToString() == "ref _rootCaSha256Fingerprint");
            RoslynNegativeContractAssert.AssertNoObjectCreation(roots, "FileInfo");
        }
    }
}

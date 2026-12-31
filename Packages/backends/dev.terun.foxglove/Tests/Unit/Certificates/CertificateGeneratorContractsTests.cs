// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Certificates
// Purpose: Roslyn AST and Unity asset contract for FoxgloveLocalDevCertificateGenerator pair transaction usage.

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Certificates
{
    [Trait("Domain", "Certificates")]
    public sealed class CertificateGeneratorContractsTests
    {
        [Fact]
        public void CertificateGeneratorUsesPairTransactionAndValidMeta()
        {
            var repoRoot = TestRepoRootLocator.FindRepoRoot();
            var genPaths = new[]
            {
                "Packages/backends/dev.terun.foxglove/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Certificates/MonoSecurityLocalDevCertificateBackend.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Certificates/OpenSslLocalDevCertificateBackend.cs",
            }.Select(p => Path.Combine(repoRoot, p.Replace('/', Path.DirectorySeparatorChar)));
            var genNodes = genPaths
                .SelectMany(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p)).GetRoot().DescendantNodes())
                .ToArray();
            Assert.True(genNodes.OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "FoxgloveCertificatePairTransaction.Begin"));
            Assert.True(genNodes.OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "transaction.PfxTempPath"));
            Assert.True(genNodes.OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "transaction.RootCaTempPath"));
            Assert.True(genNodes.OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "transaction.Commit"
                    && inv.ArgumentList.Arguments.Count == 0));

            var csprojPath = Path.Combine(
                repoRoot,
                "Packages/backends/dev.terun.foxglove/Tests/Unit/FoxgloveSdk.UnitTests.csproj".Replace('/', Path.DirectorySeparatorChar));
            var includes = XDocument.Load(csprojPath).Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => ((string)e.Attribute("Include") ?? string.Empty).Replace('\\', '/'))
                .ToArray();
            Assert.Contains("../../Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs", includes);

            var metaPath = Path.Combine(
                repoRoot,
                "Packages/backends/dev.terun.foxglove/Editor/Certificates/FoxgloveCertificatePairTransaction.cs.meta".Replace('/', Path.DirectorySeparatorChar));
            var metaLines = File.ReadAllText(metaPath).Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            var guidLine = Assert.Single(metaLines, l => l.StartsWith("guid:", StringComparison.Ordinal));
            var guid = guidLine.Substring("guid:".Length).Trim();
            Assert.True(Guid.TryParseExact(guid, "N", out _), "Expected valid 32-hex GUID in FoxgloveCertificatePairTransaction.cs.meta.");
            Assert.True(metaLines.Any(l => string.Equals(l, "MonoImporter:", StringComparison.Ordinal)));
        }
    }
}

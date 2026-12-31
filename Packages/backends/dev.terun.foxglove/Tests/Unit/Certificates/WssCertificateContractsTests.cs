// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Certificates
// Purpose: Consolidated Certificates contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Certificates
{
    [Trait("Domain", "Certificates")]
    public sealed class WssCertificateContractsTests
    {
        /// <summary>
        /// Verifies Phase52 FoxgloveSession backpressure decoupling, WSS loopback documentation,
        /// and local-development certificate generator safety guards.
        /// </summary>
        [Fact]
        public void SecureWssCertGeneratorAndSessionBackpressureContractsHold()
        {
            var sessionRoots = R2RcbParseWithPartials(CoreRoot + "/Runtime/Core/Session/FoxgloveSession/FoxgloveSession.cs");
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                sessionRoots,
                "MaxQueuedFrames",
                node => node is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "ManagedWsBackend", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                sessionRoots,
                "MaxQueuedBytes",
                node => node is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "ManagedWsBackend", StringComparison.Ordinal));

            var wssDocLines = R2RcbAllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                CoreRoot + "/Documentation~/en/15_Secure_WSS.md"));
            Assert.Contains(wssDocLines, l => l.IndexOf("official Foxglove SDK", StringComparison.Ordinal) >= 0);
            Assert.Contains(wssDocLines, l => l.IndexOf("WSS is not required for hosted Foxglove Web on local loopback", StringComparison.Ordinal) >= 0);

            var certGenRoots = new[]
                {
                    CoreRoot + "/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs",
                    CoreRoot + "/Editor/Certificates/FoxgloveLocalDevCertificateOptions.cs",
                    CoreRoot + "/Editor/Certificates/BuiltInLocalDevCertificateBackend.cs",
                    CoreRoot + "/Editor/Certificates/MonoSecurityLocalDevCertificateBackend.cs",
                    CoreRoot + "/Editor/Certificates/OpenSslLocalDevCertificateBackend.cs",
                    CoreRoot + "/Editor/Certificates/OpenSslResolver.cs",
                }
                .SelectMany(R2RcbParseWithPartials)
                .ToArray();
            foreach (var forbiddenOrdinal in new[] { "certutil", "security add-trusted-cert", "update-ca-certificates" })
                R2RcbAssertNoTokenOrLiteral(certGenRoots, forbiddenOrdinal, StringComparison.Ordinal);
            foreach (var forbiddenIgnoreCase in new[] { "winget", "choco", "brew install", "apt install" })
                R2RcbAssertNoTokenOrLiteral(certGenRoots, forbiddenIgnoreCase, StringComparison.OrdinalIgnoreCase);

            RoslynNegativeContractAssert.AssertNoObjectCreation(certGenRoots, "CertificateRequest");
            foreach (var root in certGenRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv =>
                    {
                        var args = inv.ArgumentList.Arguments;
                        for (var i = 0; i + 1 < args.Count; i++)
                        {
                            if (SyntaxFactory.AreEquivalent(args[i].Expression, SyntaxFactory.ParseExpression("Array.Empty<string>()"))
                                && SyntaxFactory.AreEquivalent(args[i + 1].Expression, SyntaxFactory.ParseExpression("ToArray(context.IpAddresses)")))
                            {
                                return true;
                            }
                        }
                        return false;
                    });
            }
        }

        private const string CoreRoot = "Packages/backends/dev.terun.foxglove";

        private static IReadOnlyList<CompilationUnitSyntax> R2RcbParseWithPartials(string primaryRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var parentDir = string.Equals(Path.GetFileName(dir), stem, StringComparison.Ordinal)
                    ? Path.GetDirectoryName(dir)
                    : null;
                if (!string.IsNullOrEmpty(parentDir))
                {
                    foreach (var sibling in Directory.GetFiles(parentDir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, part).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            return roots;
        }

        private static void R2RcbAssertNoTokenOrLiteral(
            IEnumerable<SyntaxNode> nodes,
            string fragment,
            StringComparison comparison)
        {
            foreach (var node in nodes)
            {
                foreach (var token in node.DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken)
                        || token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        Assert.False(
                            token.ValueText.IndexOf(fragment, comparison) >= 0,
                            "Forbidden AST token/literal containing '" + fragment + "': " + token.ValueText);
                    }
                }
            }
        }

        private static IReadOnlyList<string> R2RcbAllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }
    }
}

// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunManagerSearchTests
    {
        [Fact]
        public void TerunManagerSearchResetsCooldownFromNamedInterval()
        {
            var path = Path.Combine(TestSources.RepoRoot, "Packages", "backends", "dev.terun.foxglove",
                "Runtime", "Components", "Terun", "Decomposed", "FoxgloveLogHub", "LifecycleAndRegistration.cs");
            var root = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();
            var resolve = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "ResolveManager");
            var reset = resolve.Body.Statements.OfType<ExpressionStatementSyntax>()
                .Select(statement => statement.Expression).OfType<AssignmentExpressionSyntax>()
                .Single(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left is IdentifierNameSyntax field && field.Identifier.ValueText == "_managerSearchCooldown");
            Assert.Equal("ManagerSearchIntervalSeconds", Assert.IsType<IdentifierNameSyntax>(reset.Right).Identifier.ValueText);
        }
    }
}

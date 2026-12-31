// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class PlayerBuildToolingContractsTests
    {
        [Fact]
        public void PlayerBuildDirectoryContractsHold()
        {
            var buildPath = Path.Combine(TestSources.RepoRoot, "Unity2Foxglove", "Assets", "Editor", "FoxgloveBuild.cs");
            var buildText = File.ReadAllText(buildPath);
            var buildRoot = CSharpSyntaxTree.ParseText(buildText, path: buildPath).GetRoot();
            Assert.Contains(buildRoot.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax andExpr
                    && andExpr.Kind() == SyntaxKind.LogicalAndExpression
                    && andExpr.Left.ToString() == "!string.IsNullOrEmpty(outputDir)"
                    && andExpr.Right.ToString() == "!Directory.Exists(outputDir)"
                    && s.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                        .Any(inv => inv.Expression.ToString() == "Directory.CreateDirectory"
                            && inv.ArgumentList.Arguments.Count == 1
                            && inv.ArgumentList.Arguments[0].Expression.ToString() == "outputDir"));
            Assert.Contains(buildRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Path.GetFullPath"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "Path.Combine(Application.dataPath, \"..\")");
            Assert.Contains(buildRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "File.Exists"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "scenePath");
        }
    }
}

// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace FoxgloveSdk.UnitTests.Profiling
{
    public sealed class CdrProfilerScopeTests
    {
        [Theory]
        [InlineData("Cdr/Ros2CdrWriter.cs", "Ros2CdrWriter.ToArray")]
        [InlineData("Builders/Ros2CdrFrameTransformBuilder.cs", "CdrBuild.FrameTransform")]
        [InlineData("Builders/Ros2CdrSceneUpdateBuilder.cs", "CdrBuild.SceneUpdate")]
        [InlineData("Builders/Ros2CdrPointCloudBuilder.cs", "CdrBuild.PointCloud")]
        [InlineData("Builders/Ros2CdrSensorPointCloud2Builder.cs", "CdrBuild.PointCloud2")]
        [InlineData("Builders/Ros2CdrLaserScanBuilder.cs", "CdrBuild.LaserScan")]
        public void CdrOperationsOpenBoundedProfilerScopes(string file, string marker)
        {
            var path = Path.Combine(TestSources.RepoRoot,
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg", file);
            var tree = SyntaxFactory.ParseCompilationUnit(File.ReadAllText(path));
            var call = Assert.Single(tree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SyntaxFactory.AreEquivalent(i.Expression,
                    SyntaxFactory.ParseExpression("FoxgloveProfiler.Global.BeginSample")));
            var argument = Assert.Single(call.ArgumentList.Arguments);
            Assert.Equal(marker, Assert.IsType<LiteralExpressionSyntax>(argument.Expression).Token.ValueText);
            var statement = Assert.IsType<ExpressionStatementSyntax>(call.Parent);
            var block = Assert.IsType<BlockSyntax>(statement.Parent);
            var work = Assert.IsType<TryStatementSyntax>(block.Statements[block.Statements.IndexOf(statement) + 1]);
            Assert.Contains(work.Finally.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SyntaxFactory.AreEquivalent(i, SyntaxFactory.ParseExpression("FoxgloveProfiler.Global.EndSample()")));
        }
    }
}

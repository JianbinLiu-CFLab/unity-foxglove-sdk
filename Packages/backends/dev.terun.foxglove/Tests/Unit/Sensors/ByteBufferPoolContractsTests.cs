// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class ByteBufferPoolContractsTests
    {
        private static readonly string PcPoolRepoRoot = PcPoolFindRepoRoot();

        [Fact]
        public void ByteBufferPoolEvictionAndPreferredRetentionContractsHold()
        {
            var packedBuilderRoot = PcPoolParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/PointCloud/PointCloudPackedDataBuilder.cs");
            var rentMethod = PcPoolFindMethod(packedBuilderRoot, "Rent", paramCount: 2);
            var returnMethod = PcPoolFindMethod(packedBuilderRoot, "Return", paramCount: 2);
            var evictMethod = PcPoolFindMethod(packedBuilderRoot, "EvictNonPreferredBuffersFor");
            var buildPooled = PcPoolFindMethod(packedBuilderRoot, "BuildPooled");
            var buildByFrame = PcPoolFindMethod(packedBuilderRoot, "Build", paramCount: 1);
            var packMethod = PcPoolFindMethod(packedBuilderRoot, "Pack", paramCount: 3);

            Assert.True(rentMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "BuffersBySize.Remove"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "length"));
            Assert.True(evictMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "BuffersBySize.Remove"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "emptySizeToRemove.Value"));

            var returnStatements = returnMethod.DescendantNodes().OfType<IfStatementSyntax>().ToArray();
            var budgetIdx = Array.FindIndex(returnStatements,
                s => s.Condition.ToString() == "RetainedBytes + buffer.Length > MaxRetainedBytes");
            var lookupIdx = Array.FindIndex(returnStatements,
                s => s.Condition.ToString().StartsWith("!BuffersBySize.TryGetValue(buffer.Length", StringComparison.Ordinal));
            Assert.True(budgetIdx >= 0 && lookupIdx > budgetIdx);

            Assert.True(packedBuilderRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Any(v => v.Identifier.ValueText == "MaxPreferredSizes"));
            Assert.True(returnMethod.DescendantNodes().OfType<ParameterSyntax>()
                .Any(p => p.Identifier.ValueText == "preferRetention"));
            Assert.True(returnMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "EvictNonPreferredBuffersFor"));
            Assert.NotNull(PcPoolFindMethod(packedBuilderRoot, "RecycleData"));
            Assert.NotNull(buildPooled);
            Assert.True(buildByFrame.DescendantNodes().OfType<ReturnStatementSyntax>()
                .Any(r => r.Expression != null && r.Expression.ToString() == "Build(frame, layout)"));
            Assert.True(packMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "PointCloudPackedByteBufferPool.Rent"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "capacity"));
            Assert.True(packMethod.DescendantNodes().OfType<CatchClauseSyntax>()
                .Any(c => c.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "PointCloudPackedByteBufferPool.Return"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].ToString() == "data")));

            var msgBuilderRoot = PcPoolParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/PointCloudMessageBuilder.cs");
            Assert.True(msgBuilderRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "packed.RecycleData"));

            foreach (var rosRel in new[]
            {
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrPointCloudBuilder.cs",
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrSensorPointCloud2Builder.cs"
            })
            {
                var rosRoot = PcPoolParse(rosRel);
                Assert.True(rosRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "packed.Dispose"));
            }

            var frameRoot = PcPoolParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/PointCloud/PackedPointCloudFrame.cs");
            Assert.True(frameRoot.DescendantNodes().OfType<ParameterSyntax>()
                .Any(p => p.Identifier.ValueText == "ownsPooledData"));
            var frameRecycle = PcPoolFindMethod(frameRoot, "RecycleData");
            Assert.True(frameRecycle.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword)));
            Assert.True(frameRecycle.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "PointCloudPackedByteBufferPool.Return"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].ToString() == "Data"
                    && inv.ArgumentList.Arguments[1].ToString() == "_preferPooledDataRetention"));
        }

        private static bool PcPoolHasNamedBoolArg(InvocationExpressionSyntax inv, string name, string value)
            => inv.ArgumentList.Arguments.Any(a => a.NameColon != null
                && a.NameColon.Name.Identifier.ValueText == name
                && a.Expression.ToString() == value);

        private static MethodDeclarationSyntax PcPoolFindMethod(SyntaxNode scope, string name, int? paramCount = null)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name
                    && (paramCount == null || m.ParameterList.Parameters.Count == paramCount.Value));

        private static SyntaxNode PcPoolParse(string relativePath)
            => CSharpSyntaxTree.ParseText(PcPoolReadText(relativePath)).GetRoot();

        private static string PcPoolReadText(string relativePath)
        {
            var full = Path.Combine(PcPoolRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string PcPoolFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || File.Exists(Path.Combine(dir.FullName, ".git"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }
    }
}

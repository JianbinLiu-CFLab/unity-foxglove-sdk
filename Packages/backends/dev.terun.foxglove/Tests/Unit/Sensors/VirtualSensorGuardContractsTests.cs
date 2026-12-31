// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class VirtualSensorGuardContractsTests
    {
        [Fact]
        public void VirtualLidarAndImuSafetyGuardContractsHold()
        {
            var lidar = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidar.cs");
            var lidarStrings = GatherStringValues(lidar);
            Assert.Contains(lidarStrings, s => s.IndexOf("Physics layers included in LiDAR raycasts", StringComparison.Ordinal) >= 0
                && s.IndexOf("own layer to avoid self-collision returns", StringComparison.Ordinal) >= 0);
            var start = FindMethod(lidar, "Start");
            Assert.True(HasCall(start, "WarnIfOwnLayerIncludedInRaycastMask"));
            var warnSelf = FindMethod(lidar, "WarnIfOwnLayerIncludedInRaycastMask");
            Assert.Contains(warnSelf.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LeftShiftExpression)
                    && b.Left.ToString() == "1"
                    && b.Right.ToString() == "gameObject.layer");
            Assert.Contains(GatherStringValues(warnSelf),
                s => s.IndexOf("includes this GameObject's layer", StringComparison.Ordinal) >= 0);

            var scheduler = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            var schedule = FindMethod(scheduler, "SchedulePendingScan");
            Assert.Contains(schedule.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "commandBudget"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "Math.Max(1, maxRaycastCommandsPerFixedUpdate)");
            Assert.Contains(schedule.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LessThanExpression)
                    && b.Left.ToString() == "batchCount"
                    && b.Right.ToString() == "commandBudget");
            Assert.Contains(schedule.DescendantNodes().OfType<PostfixUnaryExpressionSyntax>(),
                p => p.IsKind(SyntaxKind.PostIncrementExpression) && p.Operand.ToString() == "scanColumnCursor");
            Assert.Contains(scheduler.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon != null
                    && a.NameColon.Name.Identifier.ValueText == "profileInvalidation"
                    && a.Expression.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.Contains(GatherStringValues(scheduler),
                s => s.IndexOf("timingOverrun={8} profileInvalidation={9}", StringComparison.Ordinal) >= 0);

            var imu = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs");
            Assert.True(HasCall(imu, "ImuSubStep.NormalizeRateHz", "_globalPhysicsRateHzOverride")
                || HasCall(imu, "NormalizeRateHz", "_globalPhysicsRateHzOverride"));
            var fixedUpdate = FindMethod(imu, "FixedUpdate");
            Assert.Contains(fixedUpdate.DescendantNodes().OfType<ConditionalExpressionSyntax>(),
                c => c.Condition.ToString() == "initializedEpochThisTick"
                    && c.WhenTrue.ToString() == "linearBody"
                    && c.WhenFalse.ToString() == "_lastBodyAcceleration");
            var update = FindMethod(imu, "Update");
            Assert.True(HasCall(update, "LogDroppedSamplesIfNeeded"));
            Assert.Contains(imu.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "_queue.DroppedCount");
        }

        private static List<string> GatherStringValues(SyntaxNode root)
        {
            var results = new List<string>();
            foreach (var token in root.DescendantTokens())
            {
                if (token.IsKind(SyntaxKind.StringLiteralToken)
                    || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    results.Add(token.ValueText);
            }
            return results;
        }

        private static bool HasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            return actual.SequenceEqual(expected.OrderBy(k => k));
        }

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
            => root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && (expectedArgs.Length == 0
                        || (i.ArgumentList.Arguments.Count == expectedArgs.Length
                            && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok))));

        private static CompilationUnitSyntax ParseCSharp(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = Path.Combine(TestRepoRootLocator.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

    }
}

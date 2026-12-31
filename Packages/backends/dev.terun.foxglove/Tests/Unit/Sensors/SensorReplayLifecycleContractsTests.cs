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
    public sealed class SensorReplayLifecycleContractsTests
    {
        private static readonly string UsvRepoRoot = UsvFindRepoRoot();

        [Fact]
        public void LaserScanReplayAndImuLifecycleContractsHold()
        {
            var laserRoot = UsvParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveLaserScanPublisher.cs");
            Assert.True(laserRoot.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Any(ld =>
                ld.Declaration.Type.ToString() == "long"
                && ld.Declaration.Variables.Any(v => v.Identifier.ValueText == "generation")));
            var genAssign = laserRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.Left.ToString() == "generation" && a.Right.ToString() == "_publishGeneration");
            var copyCall = laserRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(inv => inv.Expression.ToString() == "CopyRequiredValues");
            var staleCheck = laserRoot.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Single(b => b.IsKind(SyntaxKind.NotEqualsExpression)
                    && b.Left.ToString() == "generation"
                    && b.Right.ToString() == "_publishGeneration");
            Assert.True(genAssign.SpanStart < copyCall.SpanStart);
            Assert.True(copyCall.SpanStart < staleCheck.SpanStart);
            Assert.True(laserRoot.DescendantNodes().OfType<PostfixUnaryExpressionSyntax>()
                .Any(p => p.IsKind(SyntaxKind.PostIncrementExpression) && p.Operand.ToString() == "_publishGeneration"));
            Assert.True(laserRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "SuppressLivePublishersForReplay"));
            Assert.True(laserRoot.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                b.IsKind(SyntaxKind.NotEqualsExpression)
                && b.Left.ToString() == "_startAngleDegrees"
                && b.Right.ToString() == "_cachedStartAngleDegrees"));
            Assert.True(laserRoot.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                b.IsKind(SyntaxKind.NotEqualsExpression)
                && b.Left.ToString() == "_endAngleDegrees"
                && b.Right.ToString() == "_cachedEndAngleDegrees"));

            var transformRoot = UsvParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs");
            Assert.True(transformRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "SuppressLivePublishersForReplay"));

            var runtimeReplayRoot = UsvParse("Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.RecordingAndReplay.cs");
            Assert.True(runtimeReplayRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Any(p => p.Identifier.ValueText == "ReplaySuppressesLivePublishing"));
            Assert.True(runtimeReplayRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "SetReplayLiveSuppression"));

            var imuRoot = UsvParse("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs");
            Assert.True(imuRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_lifecycleGeneration")));
            Assert.True(imuRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "RetireQueuedSamplesForLifecycleTransition"));
            foreach (var lifecycleName in new[] { "OnDisable", "OnEnable" })
            {
                var method = UsvSingleMethod(imuRoot, lifecycleName);
                Assert.True(UsvHasExactMods(method, SyntaxKind.PrivateKeyword), lifecycleName);
                Assert.Equal("void", method.ReturnType.ToString());
                Assert.Empty(method.ParameterList.Parameters);
            }
            Assert.True(imuRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "SuppressLivePublishersForReplay"));
            Assert.True(imuRoot.DescendantNodes().OfType<IfStatementSyntax>().Any(ifs =>
                ifs.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "ShouldSuppressLiveOutputForReplay")));
        }

        private static MethodDeclarationSyntax UsvSingleMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static bool UsvHasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            var wanted = expected.OrderBy(k => k).ToArray();
            return actual.SequenceEqual(wanted);
        }

        private static SyntaxNode UsvParse(string relativePath)
        {
            var full = Path.Combine(UsvRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }

        private static string UsvFindRepoRoot()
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

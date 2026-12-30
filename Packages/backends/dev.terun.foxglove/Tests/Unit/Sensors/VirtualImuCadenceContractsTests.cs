// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Roslyn AST contracts for VirtualImu burst caps, drop logging, dead-field removal, VirtualLidar cleanup, and PackedPointCloud exception logging.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class VirtualImuCadenceContractsTests
    {
        private const string VirtualImuPath = "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs";
        private const string VirtualLidarPath = "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidar.cs";
        private const string VirtualLidarEditorPath = "Packages/backends/dev.terun.foxglove/Editor/Sensors/VirtualLidarEditor.cs";
        private const string VirtualLidarScanFramePublisherPath = "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanFramePublisher.cs";
        private const string PackedPointCloudPublisherPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.PackedPointCloud.cs";

        [Fact]
        public void VirtualImuBurstCapDropLoggingAndPointCloudErrorContractsHold()
        {
            var imuRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(VirtualImuPath);
            var defaultCapConsts = imuRoots
                .SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>())
                .Where(f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword)))
                .SelectMany(f => f.Declaration.Variables)
                .Where(v => string.Equals(v.Identifier.ValueText, "DefaultMaxWebSocketSamplesPerFrame", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(defaultCapConsts);
            foreach (var c in defaultCapConsts)
            {
                Assert.True(TryGetIntLiteral(c.Initializer?.Value, out var defaultVal) && defaultVal > 1,
                    "DefaultMaxWebSocketSamplesPerFrame must remain greater than 1.");
            }

            foreach (var root in imuRoots)
            {
                var fieldVars = root.DescendantNodes()
                    .OfType<VariableDeclaratorSyntax>()
                    .Where(v => string.Equals(v.Identifier.ValueText, "_maxWebSocketSamplesPerFrame", StringComparison.Ordinal))
                    .ToArray();
                foreach (var variable in fieldVars)
                {
                    Assert.False(TryGetIntLiteral(variable.Initializer?.Value, out var initVal) && initVal == 1,
                        "VirtualImu._maxWebSocketSamplesPerFrame must not default to 1.");
                }

                var clampAssignments = root.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                                && a.Left is IdentifierNameSyntax id
                                && string.Equals(id.Identifier.ValueText, "_maxWebSocketSamplesPerFrame", StringComparison.Ordinal)
                                && TryGetIntLiteral(a.Right, out var rhs) && rhs == 1)
                    .ToArray();
                Assert.Empty(clampAssignments);
            }

            var dropLogMethods = FindMethods(imuRoots, "LogDroppedSamplesIfNeeded");
            Assert.NotEmpty(dropLogMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(dropLogMethods, "Log", IsDebugReceiver);
            RoslynNegativeContractAssert.AssertNoInvocation(dropLogMethods, "LogWarning", IsDebugReceiver);
            RoslynNegativeContractAssert.AssertNoInvocation(imuRoots, "ShouldPublishNow");
            RoslynNegativeContractAssert.AssertNoInvocation(imuRoots, "ShouldPublishNowFixed");

            var packedRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(PackedPointCloudPublisherPath);
            foreach (var root in packedRoots)
            {
                var truncatedExceptionLogs = root.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .Where(b => b.IsKind(SyntaxKind.AddExpression)
                                && b.Left is LiteralExpressionSyntax lit
                                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                                && lit.Token.ValueText.Contains("PointCloud2 native frame subscriber failed:", StringComparison.Ordinal)
                                && b.Right is MemberAccessExpressionSyntax ma
                                && string.Equals(ma.Name.Identifier.ValueText, "Message", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(truncatedExceptionLogs);
            }
        }

        [Fact]
        public void VirtualLidarAndImuLifecycleContractsHold()
        {
            var imuRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(VirtualImuPath);
            foreach (var root in imuRoots)
            {
                var fixedDeltaWrites = root.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(a => a.Left is MemberAccessExpressionSyntax ma
                                && string.Equals(ma.Expression.ToString(), "Time", StringComparison.Ordinal)
                                && string.Equals(ma.Name.Identifier.ValueText, "fixedDeltaTime", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(fixedDeltaWrites);
            }

            AssertNoIdentifierOrString(imuRoots, "ResetStaticPhysicsOverrideState");
            AssertNoIdentifierOrString(imuRoots, "_fixedDeltaOverrideUsers");
            AssertNoIdentifierOrString(imuRoots, "_publishOnStart");
            AssertNoIdentifierOrString(imuRoots, "_enableNoise");

            var onEnableMethods = FindMethods(imuRoots, "OnEnable");
            Assert.NotEmpty(onEnableMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(onEnableMethods, "ApplyGlobalPhysicsRateOverride");

            AssertNoIdentifierOrString(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(VirtualLidarPath), "_scanSubSteps");
            AssertNoIdentifierOrString(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(VirtualLidarEditorPath), "_scanSubSteps");

            var scanFramePubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(VirtualLidarScanFramePublisherPath);
            foreach (var root in scanFramePubRoots)
            {
                var selfUsings = root.DescendantNodes()
                    .OfType<UsingDirectiveSyntax>()
                    .Where(u => u.Alias == null
                                && string.Equals(u.Name?.ToString(), "Unity.FoxgloveSDK.Components", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(selfUsings);
            }
        }

        private static MethodDeclarationSyntax[] FindMethods(IEnumerable<CompilationUnitSyntax> roots, string methodName)
            => roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();

        private static bool IsDebugReceiver(InvocationExpressionSyntax call)
        {
            if (call.Expression is not MemberAccessExpressionSyntax ma)
                return false;
            var receiver = ma.Expression.ToString();
            return string.Equals(receiver, "Debug", StringComparison.Ordinal)
                   || string.Equals(receiver, "UnityEngine.Debug", StringComparison.Ordinal);
        }

        private static bool TryGetIntLiteral(ExpressionSyntax expr, out int value)
        {
            value = 0;
            if (expr is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.NumericLiteralExpression)
                && lit.Token.Value is int intVal)
            {
                value = intVal;
                return true;
            }
            return false;
        }

        private static void AssertNoIdentifierOrString(IEnumerable<SyntaxNode> scopes, string symbol)
        {
            foreach (var scope in scopes)
            {
                Assert.Empty(scope.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && string.Equals(t.ValueText, symbol, StringComparison.Ordinal)));
                Assert.Empty(scope.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    .Where(t => t.ValueText.Contains(symbol, StringComparison.Ordinal)));
            }
        }
    }
}

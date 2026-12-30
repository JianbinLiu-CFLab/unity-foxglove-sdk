// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Roslyn AST contract for VirtualImu override queue planning and native frame dispatch wiring.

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
    public sealed class VirtualImuDispatchContractsTests
    {
        [Fact]
        public void VirtualImuOverrideQueueAndDispatchContractsHold()
        {
            var full = Path.Combine(
                TestRepoRootLocator.FindRepoRoot(),
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs".Replace('/', Path.DirectorySeparatorChar));
            var imuRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
            AssertMutableField(imuRoot, "_initialized", "bool");
            AssertMutableField(imuRoot, "_nextDroppedSamplesLogTime", "double");

            Assert.True(imuRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString() == "_globalPhysicsRateHzOverride > 0"));
            Assert.True(imuRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression is MemberAccessExpressionSyntax ma
                && ma.Name.Identifier.ValueText == "NormalizeRateHz"
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].ToString() == "_globalPhysicsRateHzOverride"));
            Assert.True(imuRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "Time.unscaledTimeAsDouble"));

            var fixedUpdate = imuRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "FixedUpdate");
            Assert.True(fixedUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "ImuSubStep.PlanTickSamples"));

            var update = imuRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Update");
            Assert.True(update.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_nativeFrameDispatch.Invoke"));
        }

        private static void AssertMutableField(SyntaxNode root, string fieldName, string typeName)
        {
            var field = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
            Assert.True(field.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.DoesNotContain(field.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword)
                || m.IsKind(SyntaxKind.ReadOnlyKeyword)
                || m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal(typeName, field.Declaration.Type.ToString());
        }
    }
}

// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Roslyn AST contracts for VirtualImuEditor property caching and FoxgloveCameraCalibrationPublisher matrix caching.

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
    public sealed class SensorEditorCacheContractsTests
    {
        [Fact]
        public void VirtualImuEditorAndCameraCalibrationCacheContractsHold()
        {
            var imuRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/Sensors/VirtualImuEditor.cs");
            var showAdvanced = AssertField(imuRoot, "_showAdvancedImuModel", "bool", expectReadOnly: false);
            Assert.Null(showAdvanced.Declaration.Variables.Single(v => v.Identifier.ValueText == "_showAdvancedImuModel").Initializer);
            var onEnable = SingleMethod(imuRoot, "OnEnable");
            Assert.True(HasInvocation(onEnable, "CacheProperties"));
            AssertField(imuRoot, "_orientationCovarianceElements", "SerializedProperty[]", expectReadOnly: true);
            var cacheProps = SingleMethod(imuRoot, "CacheProperties");
            Assert.True(HasInvocation(cacheProps, "CacheCovarianceElements", "_orientationCovarianceProperty", "_orientationCovarianceElements"));

            var calRoot = Parse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraCalibrationPublisher.cs");
            AssertMatrixField(calRoot, "_k", "9");
            AssertMatrixField(calRoot, "_r", "9");
            AssertMatrixField(calRoot, "_p", "12");
            AssertField(calRoot, "_cachedMainCamera", "Camera", expectReadOnly: false);
            var build = SingleMethod(calRoot, "BuildCalibration");
            Assert.True(HasInvocation(build, "WriteMatrices", "fx", "fy", "cx", "cy"));
            var resolve = SingleMethod(calRoot, "ResolveSourceCamera");
            Assert.True(resolve.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString() == "now < _nextMainCameraResolveTime"));
            Assert.True(resolve.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                && a.Left.ToString() == "_cachedMainCamera"
                && a.Right.ToString() == "Camera.main"));
        }

        private static void AssertMatrixField(SyntaxNode root, string name, string length)
        {
            var field = AssertField(root, name, "double[]", expectReadOnly: true);
            var variable = field.Declaration.Variables.Single(v => v.Identifier.ValueText == name);
            Assert.NotNull(variable.Initializer);
            Assert.Equal("new double[" + length + "]", variable.Initializer.Value.ToString());
        }

        private static FieldDeclarationSyntax AssertField(SyntaxNode root, string fieldName, string typeName, bool expectReadOnly)
        {
            var field = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
            Assert.True(field.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.DoesNotContain(field.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword) || m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal(expectReadOnly, field.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword)));
            Assert.Equal(typeName, field.Declaration.Type.ToString());
            return field;
        }

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static bool HasInvocation(SyntaxNode scope, string target, params string[] expectedArgs)
            => scope.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == target
                && inv.ArgumentList.Arguments.Count == expectedArgs.Length
                && expectedArgs.Select((e, i) => inv.ArgumentList.Arguments[i].ToString() == e).All(x => x));

        private static SyntaxNode Parse(string relativePath)
        {
            var full = Path.Combine(TestRepoRootLocator.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }
    }
}

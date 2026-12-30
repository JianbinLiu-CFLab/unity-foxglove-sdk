// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class CameraIntrinsicFallbackTests
    {
        [Theory]
        [InlineData("FoxgloveCameraInfoPublisher", "BuildSensorCameraInfoFrame")]
        [InlineData("FoxgloveCameraCalibrationPublisher", "BuildCalibration")]
        public void FallbackDerivesHorizontalFocalLengthFromVerticalFovAndAspect(string publisher, string builder)
        {
            var file = Path.Combine(TestSources.RepoRoot,
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers", publisher + ".cs");
            var method = SyntaxFactory.ParseCompilationUnit(File.ReadAllText(file)).DescendantNodes()
                .OfType<MethodDeclarationSyntax>().Single(node => node.Identifier.ValueText == builder);
            var statements = method.Body.Statements;
            var vertical = statements.Single(statement =>
                SetsFallbackFocalLength(statement, "fy", "height / (2.0 * Math.Tan(fovRad / 2.0))"));
            Assert.True(SetsFallbackFocalLength(statements[statements.IndexOf(vertical) + 1],
                "fx", "fy * ((double)width / Math.Max(1.0, height))"));
        }

        private static bool SetsFallbackFocalLength(StatementSyntax statement, string name, string formula)
        {
            var assignment = name + " = " + formula + ";";
            return SyntaxFactory.AreEquivalent(statement, SyntaxFactory.ParseStatement(assignment))
                || SyntaxFactory.AreEquivalent(statement, SyntaxFactory.ParseStatement("var " + assignment));
        }
    }
}

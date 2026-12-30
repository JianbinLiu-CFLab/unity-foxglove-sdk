// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Roslyn AST contract for LidarScanDiagnostics interval gating and safe divisor handling.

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
    public sealed class LidarScanDiagnosticsContractsTests
    {
        [Fact]
        public void LidarScanDiagnosticsGuardsIntervalAndDivisor()
        {
            var full = Path.Combine(
                TestRepoRootLocator.FindRepoRoot(),
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/LidarScanDiagnostics.cs".Replace('/', Path.DirectorySeparatorChar));
            var lidarRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
            var field = lidarRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_scans"));
            Assert.True(field.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.DoesNotContain(field.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword) || m.IsKind(SyntaxKind.ReadOnlyKeyword) || m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal("int", field.Declaration.Type.ToString());
            Assert.True(lidarRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString() == "_scans < LogIntervalTicks"));
            Assert.True(lidarRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                v.Identifier.ValueText == "divisor"
                && v.Initializer != null
                && v.Initializer.Value.ToString() == "Math.Max(1, _scans)"));
        }
    }
}

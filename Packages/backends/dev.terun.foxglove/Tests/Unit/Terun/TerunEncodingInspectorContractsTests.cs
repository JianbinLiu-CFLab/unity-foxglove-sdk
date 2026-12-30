// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunEncodingInspectorContractsTests
    {
        [Fact]
        public void TerunEncodingInspectorMapsExplicitEnumValues()
        {
            var full = Path.Combine(
                TestSources.RepoRoot,
                "Packages", "backends", "dev.terun.foxglove", "Editor", "Shared", "TerunEncodingEditorLabels.cs");
            Assert.True(File.Exists(full), "Missing file: " + full);
            var root = CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
            var draw = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "DrawTerunEncoding");

            var selectedDecl = draw.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "selected");
            var toIndex = Assert.IsType<SwitchExpressionSyntax>(selectedDecl.Initializer?.Value);
            Assert.Equal("rawValue", toIndex.GoverningExpression.ToString());
            Assert.Contains(toIndex.Arms, a => a.Pattern.ToString() == "(int)TerunEncoding.Protobuf" && a.Expression.ToString() == "0");
            Assert.Contains(toIndex.Arms, a => a.Pattern.ToString() == "(int)TerunEncoding.JSON" && a.Expression.ToString() == "1");
            Assert.Contains(toIndex.Arms, a => a.Pattern.ToString() == "(int)TerunEncoding.MessagePack" && a.Expression.ToString() == "2");

            var assign = draw.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) && a.Left.ToString() == "property.intValue");
            var fromIndex = Assert.IsType<SwitchExpressionSyntax>(assign.Right);
            Assert.Equal("selected", fromIndex.GoverningExpression.ToString());
            Assert.Contains(fromIndex.Arms, a => a.Pattern.ToString() == "0" && a.Expression.ToString() == "(int)TerunEncoding.Protobuf");
            Assert.Contains(fromIndex.Arms, a => a.Pattern.ToString() == "1" && a.Expression.ToString() == "(int)TerunEncoding.JSON");
            Assert.Contains(fromIndex.Arms, a => a.Pattern is DiscardPatternSyntax && a.Expression.ToString() == "(int)TerunEncoding.MessagePack");
        }
    }
}

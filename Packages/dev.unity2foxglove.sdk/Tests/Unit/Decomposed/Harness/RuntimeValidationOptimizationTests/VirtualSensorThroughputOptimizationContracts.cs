// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-94 Roslyn AST contracts for virtual sensor throughput validation optimizations.

using System;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "140-94")]
    [Trait("Domain", "Harness")]
    public sealed class VirtualSensorThroughputOptimizationTests
    {
        [Fact]
        public void CameraPublisherReadersUseStringBuilderAndSourceCaches()
        {
            foreach (var file in new[] { "Phase138MValidation.cs", "Phase138PValidation.cs", "Phase138QValidation.cs", "Phase138TValidation.cs" })
            {
                var root = CSharpSyntaxTree.ParseText(TestSources.Runtime(file)).GetRoot();
                var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Single(m => string.Equals(m.Identifier.ValueText, "ReadCameraPublisherSources", StringComparison.Ordinal));
                Assert.True(method.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id =>
                    string.Equals(id.Identifier.ValueText, "StringBuilder", StringComparison.Ordinal)));
                Assert.True(method.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                    inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Name.Identifier.ValueText, "AppendLine", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Count == 1
                    && SyntaxFactory.AreEquivalent(inv.ArgumentList.Arguments[0].Expression, SyntaxFactory.ParseExpression("File.ReadAllText(file)"))));
                Assert.False(method.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                    a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("output"))
                    && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("File.ReadAllText(file)"))));
            }

            foreach (var file in new[] { "Phase138HValidation.cs", "Phase138IValidation.cs", "Phase138JValidation.cs", "Phase138MValidation.cs", "Phase138QValidation.cs" })
            {
                var root = CSharpSyntaxTree.ParseText(TestSources.Runtime(file)).GetRoot();
                Assert.True(root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                    && SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("Dictionary<string, string>"))));
                Assert.True(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                    string.Equals(ma.Name.Identifier.ValueText, "TryGetValue", StringComparison.Ordinal)));
                Assert.True(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                    SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("File.ReadAllText"))));
            }
        }

        [Fact]
        public void VirtualSensorValidationHotPathsAvoidExtraReadsAndAllocations()
        {
            var phase138PRoot = CSharpSyntaxTree.ParseText(TestSources.Runtime("Phase138PValidation.cs")).GetRoot();
            var readHygiene = phase138PRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => string.Equals(m.Identifier.ValueText, "ReadSourceHygieneFile", StringComparison.Ordinal));
            var phase138LRoot = CSharpSyntaxTree.ParseText(TestSources.Runtime("Phase138LValidation.cs")).GetRoot();
            var hasField = phase138LRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => string.Equals(m.Identifier.ValueText, "HasField", StringComparison.Ordinal));
            var phase138C2Source = TestSources.Runtime("Phase138C2Validation.cs");
            var phase138C2Root = CSharpSyntaxTree.ParseText(phase138C2Source).GetRoot();

            Assert.True(readHygiene.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id =>
                string.Equals(id.Identifier.ValueText, "FileStream", StringComparison.Ordinal)));
            Assert.True(readHygiene.DescendantNodes().OfType<GenericNameSyntax>().Any(g =>
                SyntaxFactory.AreEquivalent(g, SyntaxFactory.ParseTypeName("Span<byte>"))));
            Assert.True(readHygiene.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("stream.Read(header)"))));
            Assert.False(phase138PRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("File.ReadAllBytes(path)"))));
            Assert.True(phase138PRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                string.Equals(m.Identifier.ValueText, "ScanTrackedSourceHygiene", StringComparison.Ordinal)));
            Assert.False(phase138PRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                string.Equals(m.Identifier.ValueText, "TrackedSourceHasUtf8Bom", StringComparison.Ordinal)));

            Assert.True(hasField.DescendantNodes().OfType<ForStatementSyntax>().Any(f =>
                f.Condition != null && SyntaxFactory.AreEquivalent(f.Condition, SyntaxFactory.ParseExpression("i < fields.Length"))));
            Assert.False(hasField.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                string.Equals(ma.Name.Identifier.ValueText, "Any", StringComparison.Ordinal)));

            Assert.True(phase138C2Root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                && SyntaxFactory.AreEquivalent(f.Declaration.Type, SyntaxFactory.ParseTypeName("byte[]"))
                && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "OkPayload", StringComparison.Ordinal))));
            Assert.Equal(1, TestSources.Count(phase138C2Source, "Encoding.UTF8.GetBytes(\"{\\\"ok\\\":true}\")"));
            var c2Invocations = phase138C2Root.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            Assert.True(c2Invocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("session.Publish(77, OkPayload, 1)"))));
            Assert.True(c2Invocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("session.Publish(78, OkPayload, 2)"))));
            Assert.True(c2Invocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("session.Publish(79, OkPayload, 3)"))));
        }

        [Fact]
        public void RayUnitChecksUseSquaredMagnitude()
        {
            foreach (var file in new[] { "Phase138Validation.cs", "Phase138BValidation.cs" })
            {
                var root = CSharpSyntaxTree.ParseText(TestSources.Runtime(file)).GetRoot();
                Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                    inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Name.Identifier.ValueText, "LengthSquared", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Count == 0));
                Assert.False(root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                    string.Equals(v.Identifier.ValueText, "mag", StringComparison.Ordinal)
                    && v.Initializer != null
                    && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("dir.Length()"))));
            }
        }

        [Fact]
        public void Phase14094MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_94Validation.cs", "--phase140-94", "Phase140_94Validation.Validate");

        [Fact]
        public void SharedMethodExtractorIgnoresBracesInsideLiteralsAndComments()
        {
            const string source = @"
private static void Probe()
{
    var json = ""}"";
    var character = '}';
    // }
    /* } */
    KeepThisStatement();
}

private static void Next() { }
";

            var method = TestSources.ExtractMethod(source, "private static void Probe()");

            Assert.True(Regex.IsMatch(method, Regex.Escape("KeepThisStatement();"), RegexOptions.CultureInvariant));
            Assert.False(Regex.IsMatch(method, Regex.Escape("private static void Next()"), RegexOptions.CultureInvariant));
        }
    }
}

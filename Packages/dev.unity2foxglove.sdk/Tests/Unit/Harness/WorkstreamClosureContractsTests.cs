// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class WorkstreamClosureContractsTests
    {
        private static readonly string ClosureGuardRepoRoot = ClosureGuardFindRepoRoot();

        [Fact]
        public void ClosureGuardsAndDemoRollbackWiringContractsHold()
        {
            foreach (var rel in new[]
                     {
                         "Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Scripts/FoxgloveDemoSetup.cs",
                         "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs",
                     })
            {
                var root = ClosureGuardParse(rel);
                Assert.True(root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .Any(f => f.Declaration.Type.ToString() == "WiringGenerationGate"
                        && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_wiringGeneration")),
                    rel + " missing WiringGenerationGate field");
                Assert.True(root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .Any(f => f.Declaration.Type.ToString() == "DemoWiringOwnership"
                        && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_wiringOwnership")),
                    rel + " missing DemoWiringOwnership field");

                var tryInit = ClosureGuardFindMethod(root, "TryInitializeDemo");
                Assert.True(tryInit.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Any(l =>
                    l.Declaration.Variables.Any(v =>
                        v.Identifier.ValueText == "committed"
                        && v.Initializer != null
                        && v.Initializer.Value.ToString() == "false")));
                Assert.True(tryInit.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Any(l =>
                    l.Declaration.Variables.Any(v =>
                        v.Identifier.ValueText == "wiringGeneration"
                        && v.Initializer != null
                        && v.Initializer.Value.ToString() == "_wiringGeneration.Activate()")));
                Assert.True(tryInit.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                    inv.Expression.ToString() == "OnParameterChangedForRuntime"
                    && inv.ArgumentList.Arguments.Count >= 2
                    && inv.ArgumentList.Arguments[0].ToString() == "rt"
                    && inv.ArgumentList.Arguments[1].ToString() == "wiringGeneration"));
                Assert.True(tryInit.DescendantNodes().OfType<IfStatementSyntax>().Any(i =>
                    i.Condition.ToString() == "!committed"
                    && (i.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>()
                            .Any(inv => inv.Expression.ToString() == "ownership.Dispose")
                        || i.Statement.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>()
                            .Any(ca => ca.Expression.ToString() == "ownership" && ca.WhenNotNull.ToString() == ".Dispose()"))));

                var onDisable = ClosureGuardFindMethod(root, "OnDisable");
                Assert.True(onDisable.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "ClearRuntimeWiring" && inv.ArgumentList.Arguments.Count == 0));
                var clearWiring = ClosureGuardFindMethod(root, "ClearRuntimeWiring");
                Assert.True(clearWiring.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "_wiringGeneration.Invalidate" && inv.ArgumentList.Arguments.Count == 0));
                Assert.True(clearWiring.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>()
                    .Any(ca => ca.Expression.ToString() == "ownership" && ca.WhenNotNull.ToString() == ".Dispose()"));

                var onParamChanged = ClosureGuardFindMethod(root, "OnParameterChangedForRuntime");
                Assert.True(onParamChanged.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                    inv.Expression.ToString() == "_wiringGeneration.IsCurrent"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "wiringGeneration"));
            }

            var bridgeRoot = ClosureGuardParse("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs", "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            Assert.True(bridgeRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "PackedPointCloudTfAnchorResolver.Resolve"));

            var batchRoot = ClosureGuardParse("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase110StringSmokeBatchAcceptance.cs", "UNITY_EDITOR", "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN");
            Assert.True(batchRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Type.ToString() == "RunInBackgroundLease"));
            Assert.True(batchRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Type.ToString() == "OptionalStartExecutorGate"));

            var phase127Root = ClosureGuardParse("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs", "UNITY_EDITOR", "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN");
            Assert.True(phase127Root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Type.ToString() == "OptionalStartExecutorGate"));
        }

        private static MethodDeclarationSyntax ClosureGuardFindMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static SyntaxNode ClosureGuardParse(string relativePath, params string[] symbols)
            => CSharpSyntaxTree.ParseText(
                ClosureGuardReadText(relativePath),
                symbols.Length == 0
                    ? CSharpParseOptions.Default
                    : CSharpParseOptions.Default.WithPreprocessorSymbols(symbols)).GetRoot();

        private static string ClosureGuardReadText(string relativePath)
        {
            var full = Path.Combine(ClosureGuardRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string ClosureGuardFindRepoRoot()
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

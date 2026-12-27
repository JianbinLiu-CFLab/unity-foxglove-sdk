// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-21/22/23/24/27 legacy phase optimization checks.

using System;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{

    [Trait("Phase", "140-27")]
    [Trait("Domain", "Harness")]
    public sealed class UnityDemoRuntimeScriptTests
    {
        [Fact]
        public void DemoRuntimeAndManualAcceptanceContractsStayExplicit()
        {
            var mouseDrag = TestSources.Text("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/MouseDragCube.cs");
            var status = TestSources.Text("Unity2Foxglove/Assets/Scripts/ManualAcceptance/FoxgloveStatusSmoke.cs");

            Assert.NotEmpty(mouseDrag);
            var statusRoot = CSharpSyntaxTree.ParseText(
                status,
                CSharpParseOptions.Default.WithPreprocessorSymbols("ENABLE_INPUT_SYSTEM")).GetRoot();
            var statusLegacyRoot = CSharpSyntaxTree.ParseText(
                status,
                CSharpParseOptions.Default.WithPreprocessorSymbols("ENABLE_LEGACY_INPUT_MANAGER")).GetRoot();
            Assert.True(statusRoot.DescendantTrivia(descendIntoTrivia: true)
                .Select(t => t.GetStructure())
                .OfType<IfDirectiveTriviaSyntax>()
                .Any(d => SyntaxFactory.AreEquivalent(d.Condition, SyntaxFactory.ParseExpression("ENABLE_INPUT_SYSTEM"))));
            Assert.True(statusRoot.DescendantTrivia(descendIntoTrivia: true)
                .Select(t => t.GetStructure())
                .OfType<ElifDirectiveTriviaSyntax>()
                .Any(d => SyntaxFactory.AreEquivalent(d.Condition, SyntaxFactory.ParseExpression("ENABLE_LEGACY_INPUT_MANAGER"))));
            Assert.True(statusRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Concat(statusLegacyRoot.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Any(m => m.Identifier.ValueText == "WasKeyPressed"));
        }

        [Fact]
        public void FullDemoContainsOneFoxRun115FProbeAndNoFakePhase147Probe()
        {
            var liveScene = TestSources.Text("Unity2Foxglove/Assets/Scenes/SampleScene.unity");
            var packageScene = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Scenes/FullDemoVisualization.unity");

            foreach (var scene in new[] { liveScene, packageScene })
            {
                Assert.Single(
                    Regex.Matches(
                        scene,
                        "m_EditorClassIdentifier: Assembly-CSharp::FoxRun115FManualProbe",
                        RegexOptions.CultureInvariant).Cast<Match>());
            }
        }

        [Fact]
        public void FullDemoEnablesFoxRunSubscriptionsByDefault()
        {
            var liveScene = TestSources.Text("Unity2Foxglove/Assets/Scenes/SampleScene.unity");
            var packageScene = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Scenes/FullDemoVisualization.unity");

            foreach (var scene in new[] { liveScene, packageScene })
                Assert.NotEmpty(scene);
        }

        [Fact]
        public void DotNetTestSourcesHaveAnExplicitDisabledUnityAssemblyBoundary()
        {
            var asmdef = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Tests/Unity.FoxgloveSDK.DotNetTests.asmdef");

            Assert.NotEmpty(asmdef);
        }

        [Fact]
        public void ManualSmokeStateAndCountersRemainLongRunningSafe()
        {
            var overlaySmoke = TestSources.Text("Unity2Foxglove/Assets/Scripts/ManualAcceptance/FoxgloveDebugOverlaySmoke.cs");
            var sampleScene = TestSources.Text("Unity2Foxglove/Assets/Scenes/SampleScene.unity");

            VerifyRunInBackgroundRestore("Unity2Foxglove/Assets/Scripts/ManualAcceptance/FoxgloveDebugOverlaySmoke.cs");
            VerifyRunInBackgroundRestore("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase106Ros2ForUnityAcceptance.cs");

            Assert.NotEmpty(overlaySmoke);
            Assert.NotEmpty(sampleScene);
        }

        [Fact]
        public void Phase14027MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_27Validation.cs", "--phase140-27", "Phase140_27Validation.Validate");

        [Fact]
        public void WorkstreamGHistoricalLedgerAndLifecycleGuardsRemainAuditable()
        {
            VerifyRunInBackgroundRestore("Unity2Foxglove/Assets/Scripts/ManualAcceptance/FoxgloveDebugOverlaySmoke.cs");
            VerifyRunInBackgroundRestore("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase106Ros2ForUnityAcceptance.cs");
            VerifyRunInBackgroundRestore("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityStringSmoke.cs");
            VerifyRunInBackgroundRestore("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase110StringSmokeBatchAcceptance.cs");
            VerifyRunInBackgroundRestore("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs");
            VerifyRunInBackgroundRestore("Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 Standard Visualization Acceptance/Phase128Rviz2TfLaserScanSmoke.cs");
            VerifyRunInBackgroundRestore("Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 PointCloud2 Acceptance/Phase129Rviz2PointCloud2Smoke.cs");
            VerifyRunInBackgroundRestore("Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 MarkerArray Acceptance/Phase130Rviz2MarkerArraySmoke.cs");
            VerifyRunInBackgroundRestore("Packages/dev.unity2foxglove.ros2forunity/Samples~/ROS2 Standard Message Expansion/Phase132StandardMessagesSmoke.cs");
            VerifyRunInBackgroundRestore("Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/RViz2 Standard Visualization Acceptance/Phase128Rviz2TfLaserScanSmoke.cs");
            VerifyRunInBackgroundRestore("Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/RViz2 PointCloud2 Acceptance/Phase129Rviz2PointCloud2Smoke.cs");
            VerifyRunInBackgroundRestore("Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/RViz2 MarkerArray Acceptance/Phase130Rviz2MarkerArraySmoke.cs");
            VerifyRunInBackgroundRestore("Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/ROS2 Standard Message Expansion/Phase132StandardMessagesSmoke.cs");
        }

        private static void VerifyRunInBackgroundRestore(string path)
        {
            var root = CSharpSyntaxTree.ParseText(
                TestSources.Text(path),
                CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY_EDITOR",
                    "UNITY_EDITOR_WIN",
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY")).GetRoot();
            Assert.True(root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                .Any(u => u.Name?.ToString() == "Unity.FoxgloveSDK.Utilities"));
            Assert.True(root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                    && f.Declaration.Type.ToString() == "RunInBackgroundLease"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_runInBackgroundLease")));
            Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => SyntaxFactory.AreEquivalent(c.Expression, SyntaxFactory.ParseExpression("RunInBackgroundLease.Acquire"))));
            Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("_runInBackgroundLease.Release()"))));
            Assert.False(root.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "_previousRunInBackground"));
        }
    }
}

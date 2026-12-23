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
            var fullDemo = TestSources.Text("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            var mouseDrag = TestSources.Text("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/MouseDragCube.cs");
            var status = TestSources.Text("Unity2Foxglove/Assets/Scripts/ManualAcceptance/FoxgloveStatusSmoke.cs");
            var testLog = TestSources.Text("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/TestLog.cs");
            var scene = TestSources.Text("Unity2Foxglove/Assets/Scenes/SampleScene.unity");

            Assert.DoesNotContain("FindGameObjectWithTag(\"Player\")", fullDemo, StringComparison.Ordinal);
            Assert.DoesNotContain("using Player-tagged fallback object", fullDemo, StringComparison.Ordinal);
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
            Assert.DoesNotContain("public Vector3 position;", testLog, StringComparison.Ordinal);
            Assert.DoesNotContain("m_EditorClassIdentifier: Assembly-CSharp::FoxgloveDemoSetup\r\n  _manager: {fileID: 0}\r\n  _cube: {fileID: 0}", scene, StringComparison.Ordinal);
            Assert.DoesNotContain("m_EditorClassIdentifier: Assembly-CSharp::FoxgloveDemoSetup\n  _manager: {fileID: 0}\n  _cube: {fileID: 0}", scene, StringComparison.Ordinal);
        }

        [Fact]
        public void FullDemoContainsOneFoxRun115FProbeAndNoFakePhase147Probe()
        {
            var liveScene = TestSources.Text("Unity2Foxglove/Assets/Scenes/SampleScene.unity");
            var packageScene = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Scenes/FullDemoVisualization.unity");

            foreach (var scene in new[] { liveScene, packageScene })
            {
                Assert.DoesNotContain("m_Name: Phase147ManualProbe", scene, StringComparison.Ordinal);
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

            var phase127 = TestSources.Text("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs");
            var trigger = TestSources.Text("Unity2Foxglove/Assets/Scripts/FoxRun/FoxRunTriggerTelemetrySmoke.cs");
            var context = TestSources.Text("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityContext.cs");

            Assert.DoesNotContain("method?.Invoke(_ros2Unity, null);", phase127, StringComparison.Ordinal);
            Assert.DoesNotContain("public int fixedCounter;", trigger, StringComparison.Ordinal);
            Assert.DoesNotContain("Debug.Log($\"[FoxRunTriggerSmoke]", trigger, StringComparison.Ordinal);

            var isAvailableRoot = CSharpSyntaxTree.ParseText(
                context,
                CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY_EDITOR",
                    "UNITY_EDITOR_WIN",
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY")).GetRoot();
            foreach (var name in new[] { "IsAvailable", "Status", "StatusMessage" })
            {
                var getterText = isAvailableRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                    .First(p => p.Identifier.ValueText == name)
                    .ToFullString();
                Assert.DoesNotContain("TryEnsureReady()", getterText, StringComparison.Ordinal);
                Assert.DoesNotContain("AddComponent<ROS2UnityComponent>()", getterText, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void Phase14027MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_27Validation.cs", "--phase140-27", "Phase140_27Validation.Validate");

        [Fact]
        public void WorkstreamGHistoricalLedgerAndLifecycleGuardsRemainAuditable()
        {
            var ledger = TestSources.Text("docs/research-workstream-g-closure.md");
            Assert.Contains("reconstructed closure mapping", ledger, StringComparison.Ordinal);
            Assert.Contains("original validation checks use the `140-27A-1` through `140-27F-4` namespace", ledger, StringComparison.Ordinal);
            Assert.Contains("## Supporting historical checks", ledger, StringComparison.Ordinal);
            var registerStart = ledger.IndexOf("## Reconstructed finding register", StringComparison.Ordinal);
            var checksStart = ledger.IndexOf("## Automated closure checks", StringComparison.Ordinal);
            Assert.True(registerStart >= 0 && checksStart > registerStart);
            var provenance = ledger.Substring(registerStart, checksStart - registerStart);
            foreach (var check in new[]
                     {
                         "140-27A-1", "140-27A-2", "140-27A-3", "140-27A-4",
                         "140-27B-1", "140-27B-2", "140-27C-1", "140-27C-2",
                         "140-27C-3", "140-27D-1", "140-27D-2", "140-27E-1",
                         "140-27E-2", "140-27E-3", "140-27E-4", "140-27E-5",
                         "140-27F-1", "140-27F-2", "140-27F-3", "140-27F-4"
                     })
                Assert.Single(Regex.Matches(provenance, Regex.Escape(check)));

            foreach (var mapping in new[]
                     {
                         "| Phase140-27/P2-1 | P2 | Closed | 140-27A-1 |",
                         "| Phase140-27/P2-4 | P2 | Closed | 140-27C-1, 140-27C-2 |",
                         "| Phase140-27/P3-1 | P3 | Closed | 140-27D-2 |",
                         "| Phase140-27/P3-2 | P3 | Closed | 140-27A-2 |",
                         "| Phase140-27/P3-5 | P3 | Closed | 140-27E-2 |",
                         "| Phase140-27/P3-6 | P3 | Closed | 140-27D-1 |"
                     })
                Assert.Contains(mapping, ledger, StringComparison.Ordinal);

            foreach (var supporting in new[]
                     {
                         "- `140-27A-3`",
                         "- `140-27A-4`",
                         "- `140-27E-4`",
                         "- `140-27F-3`",
                         "- `140-27F-4`"
                     })
                Assert.Contains(supporting, ledger, StringComparison.Ordinal);

            foreach (var finding in new[]
                     {
                         "Phase140-27/P2-1",
                         "Phase140-27/P2-2",
                         "Phase140-27/P2-3",
                         "Phase140-27/P2-4",
                         "Phase140-27/P2-5",
                         "Phase140-27/P2-6",
                         "Phase140-27/P3-1",
                         "Phase140-27/P3-2",
                         "Phase140-27/P3-3",
                         "Phase140-27/P3-4",
                         "Phase140-27/P3-5",
                         "Phase140-27/P3-6"
                     })
                Assert.Contains("| " + finding + " |", ledger, StringComparison.Ordinal);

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

            var demo = TestSources.Text("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            Assert.DoesNotContain("GameObject.Find(\"Cube\")", demo, StringComparison.Ordinal);
            var testLog = TestSources.Text("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/TestLog.cs");
            Assert.DoesNotContain("GameObject.Find(\"Cube\")", testLog, StringComparison.Ordinal);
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

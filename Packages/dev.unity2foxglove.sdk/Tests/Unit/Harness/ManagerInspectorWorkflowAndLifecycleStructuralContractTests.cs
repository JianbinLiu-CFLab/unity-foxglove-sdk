// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST and XML contracts for manager Inspector workflows, lifecycle teardown, and script test pins.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies AST-level structural contracts for FoxgloveManager Inspector workflows,
    /// playback bounds guards, publisher teardown/resolution, and pinned Python checks.
    /// </summary>
    public sealed class ManagerInspectorWorkflowAndLifecycleStructuralContractTests
    {
        private const string CoreRoot = "Packages/dev.unity2foxglove.sdk";
        private const string BridgeRoot = "Packages/dev.unity2foxglove.ros2bridge";
        private const string ScriptContractTestPath =
            "Scripts/smoke/ros2/regression_checks/test_r2fu_build_and_smoke_script_contracts.py";
        private const string ExpectedScriptContractTestSha256 =
            "fa4bad0776ed0248e44f439e64de87f3c7c08a4451af0bd8b85ce0c88c6ff4c7";

        /// <summary>
        /// Verifies top-level Inspector sections, Publish Data headings, transport mode,
        /// WSS auto-expand, MCAP workflow order, playback guards, preflight boundary, and layout helper.
        /// </summary>
        [Fact]
        public void ManagerInspectorWorkflowsAndPlaybackBoundsHold()
        {
            var editorRoot = ParseTree(CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.cs");
            var onGui = FindMethod(editorRoot, "OnInspectorGUI");
            var drawSectionTitles = onGui.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(inv => inv.Expression.ToString() == "DrawSection" && inv.ArgumentList.Arguments.Count == 4)
                .Select(inv => (Node: inv, Title: StringLiteralValue(inv.ArgumentList.Arguments[0].Expression)))
                .ToList();
            var expectedOrder = new[]
            {
                "Connection & Security",
                "Data Transport",
                "MCAP Record & Replay",
                "TerunServices",
                "Diagnostics",
            };
            Assert.Equal(expectedOrder, drawSectionTitles.Select(item => item.Title).ToArray());

            var forbiddenSections = new[]
            {
                "Publish Data", "Subscribe Data", "Server", "Publisher Encoding", "ROS2 Bridge",
                "Coordinate System", "Assets", "Playback Control", "MCAP Recording", "MCAP Replay",
                "Security", "Transport Health",
            };
            foreach (var forbidden in forbiddenSections)
                Assert.DoesNotContain(drawSectionTitles, item => item.Title == forbidden);

            var allSubheaders = editorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(inv => inv.Expression.ToString() == "Subheader" && inv.ArgumentList.Arguments.Count == 1)
                .Select(inv => StringLiteralValue(inv.ArgumentList.Arguments[0].Expression))
                .ToList();
            foreach (var forbidden in new[] { "Coordinates", "Recording", "Replay", "Replay Preflight" })
                Assert.DoesNotContain(forbidden, allSubheaders);

            var publishDataRoot = ParseTree(CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            var drawPublishData = FindMethod(publishDataRoot, "DrawPublishDataSection");
            var publishSubheaders = drawPublishData.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(inv => inv.Expression.ToString().EndsWith("Subheader", StringComparison.Ordinal))
                .Select(inv => (Pos: inv.SpanStart, Title: StringLiteralValue(inv.ArgumentList.Arguments[0].Expression)))
                .ToList();
            Assert.Contains(publishSubheaders, item => item.Title == "Publish Destinations");
            Assert.Contains(publishSubheaders, item => item.Title == "Component Publishers");
            Assert.DoesNotContain(publishSubheaders, item => item.Title == "Rate" || item.Title == "Encoding");
            Assert.Contains(drawPublishData.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "DrawFloatProperty"
                    && inv.ArgumentList.Arguments.Count >= 2
                    && StringLiteralValue(inv.ArgumentList.Arguments[0].Expression) == "_defaultPublishRateHz"
                    && StringLiteralValue(inv.ArgumentList.Arguments[1].Expression) == "Default Publish Rate Hz");
            Assert.Contains(drawPublishData.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "DrawGlobalEncodingProperty"
                    && inv.ArgumentList.Arguments.Count >= 2
                    && StringLiteralValue(inv.ArgumentList.Arguments[0].Expression) == "_defaultPublisherEncoding"
                    && StringLiteralValue(inv.ArgumentList.Arguments[1].Expression) == "WebSocket Encoding");

            var connSec = FindMethod(editorRoot, "DrawConnectionSecuritySection");
            var transportUsing = connSec.DescendantNodes().OfType<UsingStatementSyntax>()
                .FirstOrDefault(u => u.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "DrawTransportModeProperty"));
            Assert.NotNull(transportUsing);
            var scopeCreation = transportUsing.Expression as ObjectCreationExpressionSyntax;
            Assert.NotNull(scopeCreation);
            Assert.Equal("EditorGUI.DisabledScope", scopeCreation.Type.ToString());
            Assert.Equal("!GetBool(\"_foxgloveOutputEnabled\")", scopeCreation.ArgumentList.Arguments[0].Expression.ToString());
            Assert.Contains(connSec.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "DrawProperty"
                    && inv.ArgumentList.Arguments.Count == 1
                    && StringLiteralValue(inv.ArgumentList.Arguments[0].Expression) == "_allowedBrowserOrigins");
            Assert.Contains(connSec.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "DrawSecureWebSocketSection"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "isSecure");

            var labelsField = FindFieldDeclarator(editorRoot, "TransportModeLabels");
            var labelStrings = labelsField.Initializer.Value.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();
            Assert.Equal(new[] { "Web Socket", "Secure Web Socket" }, labelStrings);
            var transportDrawer = FindMethod(editorRoot, "DrawTransportModeProperty");
            Assert.Contains(transportDrawer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EditorGUILayout.Popup"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[2].Expression.ToString() == "TransportModeLabels");
            Assert.DoesNotContain("None", CollectStringLiterals(transportDrawer));

            var ensureSecure = FindMethod(editorRoot, "EnsureSecureSettingsVisible");
            Assert.Contains(ensureSecure.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                assign => assign.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && assign.Left.ToString() == "_connectionSecurityExpanded"
                    && assign.Right.ToString() == "true");
            Assert.Contains(onGui.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EnsureSecureSettingsVisible"
                    && inv.ArgumentList.Arguments.Count == 0);

            var mcapRoot = ParseTree(CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            var drawMcap = FindMethod(mcapRoot, "DrawMcapSection");
            var mcapCalls = drawMcap.DescendantNodes().OfType<InvocationExpressionSyntax>().ToList();
            var playbackPos = mcapCalls.First(i => IsDrawProperty(i, "_enablePlaybackControl")).SpanStart;
            var recordingPos = mcapCalls.First(i => IsDrawProperty(i, "_enableRecording")).SpanStart;
            var replayPos = mcapCalls.First(i => IsDrawProperty(i, "_enableReplay")).SpanStart;
            var autoPlayPos = mcapCalls.First(i => i.Expression.ToString() == "DrawReplayAutoPlayControl").SpanStart;
            var disablePubsPos = mcapCalls.First(i => IsDrawProperty(i, "_disableLivePublishers")).SpanStart;
            var replayPathBrowse = mcapCalls.First(i => i.Expression.ToString() == "DrawStackedPathBrowse"
                && i.ArgumentList.Arguments.Count >= 1
                && i.ArgumentList.Arguments[0].Expression.ToString() == "replayPath");
            var preflightCall = mcapCalls.First(i => i.Expression.ToString() == "_mcapReplayPreflight.Draw"
                && i.ArgumentList.Arguments.Count == 3
                && i.ArgumentList.Arguments[0].Expression.ToString() == "serializedObject"
                && i.ArgumentList.Arguments[1].Expression.ToString() == "target"
                && i.ArgumentList.Arguments[2].Expression.ToString() == "replayPath");
            Assert.True(playbackPos < recordingPos && recordingPos < replayPos);
            Assert.True(replayPos < autoPlayPos && autoPlayPos < disablePubsPos
                && disablePubsPos < replayPathBrowse.SpanStart && replayPathBrowse.SpanStart < preflightCall.SpanStart);

            var managerRoot = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.cs");
            var durationField = managerRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .First(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_playbackDurationSeconds"));
            Assert.Contains(durationField.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal("float", durationField.Declaration.Type.ToString());
            var durationAttrs = durationField.AttributeLists.SelectMany(l => l.Attributes).ToList();
            Assert.Contains(durationAttrs, a => a.Name.ToString() == "SerializeField");
            Assert.Contains(durationAttrs, a => a.Name.ToString() == "Min"
                && a.ArgumentList != null
                && a.ArgumentList.Arguments.Count == 1
                && a.ArgumentList.Arguments[0].Expression.ToString() == "0f");

            var setupRoot = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            var setupPlayback = FindMethod(setupRoot, "SetupPlaybackControl");
            var ifs = setupPlayback.DescendantNodes().OfType<IfStatementSyntax>().ToList();
            var positiveGuard = ifs.FirstOrDefault(s =>
                s.Condition.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>()
                    .Any(b => b.IsKind(SyntaxKind.LessThanOrEqualExpression)
                        && b.Left.ToString() == "_playbackDurationSeconds"
                        && b.Right.ToString() == "0f")
                && s.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                    .Any(i => i.ToString() == "float.IsNaN(_playbackDurationSeconds)")
                && s.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                    .Any(i => i.ToString() == "float.IsInfinity(_playbackDurationSeconds)")
                && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>().Any());
            Assert.NotNull(positiveGuard);
            Assert.Contains(CollectStringLiterals(positiveGuard),
                lit => lit.Contains("Playback control disabled because Playback Duration Seconds must be positive", StringComparison.Ordinal));
            var overflowGuard = ifs.FirstOrDefault(s =>
                s.Condition.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>()
                    .Any(b => b.IsKind(SyntaxKind.GreaterThanExpression)
                        && b.Left.ToString() == "durationNsDouble"
                        && b.Right.ToString() == "ulong.MaxValue - startNs")
                && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>().Any());
            Assert.NotNull(overflowGuard);
            Assert.Contains(CollectStringLiterals(overflowGuard),
                lit => lit.Contains("Playback control disabled because the computed playback window is too large", StringComparison.Ordinal));

            var preflightRoot = ParseTree(CoreRoot + "/Editor/Manager/McapReplayPreflightDrawer.cs");
            var preflightClass = preflightRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "McapReplayPreflightDrawer");
            Assert.Contains(preflightClass.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));
            Assert.Contains(preflightClass.Modifiers, m => m.IsKind(SyntaxKind.SealedKeyword));

            var layoutRoot = ParseTree(CoreRoot + "/Editor/Manager/FoxgloveManagerInspectorLayout.cs");
            var layoutClass = layoutRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "FoxgloveManagerInspectorLayout");
            Assert.Contains(layoutClass.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));
            Assert.Contains(layoutClass.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            var layoutMethods = layoutClass.Members.OfType<MethodDeclarationSyntax>()
                .Select(m => m.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);
            Assert.Contains("WorkflowSection", layoutMethods);
            Assert.Contains("Subheader", layoutMethods);
        }

        /// <summary>
        /// Verifies Editor callback cleanup ownership, undo sequencing, optional field guards,
        /// invalid output mode errors, and instance-scoped camera inspector foldout state.
        /// </summary>
        [Fact]
        public void InspectorLifecycleCleanupUndoAndStateGuardsHold()
        {
            var preflightRoot = ParseTree(CoreRoot + "/Editor/Manager/McapReplayPreflightDrawer.cs");
            var preflightClass = preflightRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "McapReplayPreflightDrawer");
            Assert.NotNull(preflightClass.BaseList);
            Assert.Contains(preflightClass.BaseList.Types, t => t.Type.ToString() == "IDisposable");
            var preflightCtor = preflightClass.Members.OfType<ConstructorDeclarationSyntax>().Single();
            Assert.Contains(preflightCtor.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "AssemblyReloadEvents.beforeAssemblyReload"
                    && a.Right.ToString() == "CancelPendingWork");
            var preflightDispose = FindMethod(preflightClass, "Dispose");
            Assert.Contains(preflightDispose.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && a.Left.ToString() == "AssemblyReloadEvents.beforeAssemblyReload"
                    && a.Right.ToString() == "CancelPendingWork");
            var cancelWork = FindMethod(preflightClass, "CancelPendingWork");
            Assert.Contains(cancelWork.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && a.Left.ToString() == "EditorApplication.update"
                    && a.Right.ToString() == "CompleteAnalyzeReplayMcapIfReady");
            Assert.Contains(cancelWork.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && a.Left.ToString() == "EditorApplication.update"
                    && a.Right.ToString() == "CompleteFindLatestRecordingIfReady");
            Assert.Contains(cancelWork.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_pendingLatestSerializedObject"
                    && a.Right.ToString() == "null");

            var editorRoot = ParseTree(CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.cs");
            var editorOnDisable = FindMethod(editorRoot, "OnDisable");
            Assert.Contains(editorOnDisable.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_mcapReplayPreflight.Dispose" && i.ArgumentList.Arguments.Count == 0);
            Assert.DoesNotContain("_ros2BridgeHealthDrawer", CollectIdentifiers(editorRoot));

            var providerDrawer = ParseTree(BridgeRoot + "/Editor/Ros2BridgeProviderDrawer.cs");
            var healthField = providerDrawer.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .First(f => f.Declaration.Type.ToString() == "Ros2BridgeHealthDrawer");
            Assert.Contains(healthField.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(healthField.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            var healthDrawer = ParseTree(BridgeRoot + "/Editor/Ros2Bridge/Ros2BridgeHealthDrawer.cs");
            var healthCtor = healthDrawer.DescendantNodes().OfType<ConstructorDeclarationSyntax>().Single();
            Assert.Contains(healthCtor.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "AssemblyReloadEvents.beforeAssemblyReload"
                    && a.Right.ToString() == "BeforeAssemblyReload");

            var analyzeWorker = FindMethod(preflightClass, "AnalyzeReplayMcapWorker");
            var sizeDecl = analyzeWorker.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "sizeBytes"
                    && v.Initializer.Value.ToString() == "new FileInfo(path).Length");
            var openReadDecl = analyzeWorker.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "indexed"
                    && v.Initializer.Value.ToString() == "McapIndexedReader.OpenRead(path)");
            var openReadStatement = (LocalDeclarationStatementSyntax)openReadDecl.Parent.Parent;
            Assert.False(openReadStatement.UsingKeyword.IsKind(SyntaxKind.None));
            Assert.True(sizeDecl.SpanStart < openReadDecl.SpanStart);

            var findLatest = FindMethod(preflightClass, "FindLatestReadableRecordingWorker");
            Assert.Contains(findLatest.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Directory.EnumerateFiles"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "recordingsDir"
                    && StringLiteralValue(i.ArgumentList.Arguments[1].Expression) == "*.mcap"
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "SearchOption.AllDirectories");
            Assert.Contains(findLatest.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.ToString() == "LatestRecordingCandidate.FromPath(path)");
            Assert.Contains(findLatest.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>()
                    .Any(b => b.IsKind(SyntaxKind.LessThanOrEqualExpression)
                        && b.Left.ToString() == "candidate.LastWriteTimeUtc"
                        && b.Right.ToString() == "latestReadable.LastWriteTimeUtc")
                    && s.Statement.DescendantNodesAndSelf().OfType<ContinueStatementSyntax>().Any());
            Assert.DoesNotContain(preflightRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("LastWriteTimeUtc.CompareTo", StringComparison.Ordinal));

            var infoEditor = ParseTree(CoreRoot + "/Editor/Publishers/FoxgloveCameraInfoPublisherEditor.cs");
            var tfSection = FindMethod(infoEditor, "DrawOptionalTfAnchorSection");
            Assert.Contains(tfSection.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "tfAnchorEnabled"
                    && v.Initializer.Value.ToString() == "publishCameraTfAnchor != null && publishCameraTfAnchor.boolValue");
            Assert.Contains(tfSection.DescendantNodes().OfType<UsingStatementSyntax>(),
                u => u.Expression is ObjectCreationExpressionSyntax ctor
                    && ctor.Type.ToString() == "EditorGUI.DisabledScope"
                    && ctor.ArgumentList.Arguments[0].Expression.ToString() == "!tfAnchorEnabled");
            var transportSection = FindMethod(infoEditor, "DrawAdvancedTransportSection");
            Assert.Contains(transportSection.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "publishRateSource.enumValueIndex"
                    && b.Right.ToString() == "(int)PublisherRateSource.OverrideLocal");
            Assert.Contains(transportSection.DescendantNodes().OfType<UsingStatementSyntax>(),
                u => u.Expression is ObjectCreationExpressionSyntax ctor
                    && ctor.Type.ToString() == "EditorGUI.DisabledScope"
                    && ctor.ArgumentList.Arguments[0].Expression.ToString() == "!usesLocalRate");

            var mcapRoot = ParseTree(CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            var replayAutoPlay = FindMethod(mcapRoot, "DrawReplayAutoPlayControl");
            Assert.Contains(replayAutoPlay.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "replayAutoPlay.boolValue"
                    && a.Right.ToString() == "false");
            Assert.DoesNotContain(replayAutoPlay.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Undo.RecordObject" || i.Expression.ToString() == "EditorUtility.SetDirty");

            var genCert = FindMethod(editorRoot, "GenerateLocalDevCertificate");
            var undoCall = genCert.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "Undo.RecordObject"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "target"
                    && StringLiteralValue(i.ArgumentList.Arguments[1].Expression) == "Generate Local Dev WSS Certificate");
            var applyCall = genCert.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "serializedObject.ApplyModifiedProperties");
            Assert.True(undoCall.SpanStart < applyCall.SpanStart);

            var pcEditor = ParseTree(CoreRoot + "/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            var drawPcMode = FindMethod(pcEditor, "DrawPointCloudOutputMode");
            var rangeIf = drawPcMode.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition.ToString().Contains("PointCloudOutputModeLabels.Length", StringComparison.Ordinal));
            Assert.Contains(rangeIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "EditorGUILayout.HelpBox"
                    && i.ArgumentList.Arguments.Count == 2
                    && StringLiteralValue(i.ArgumentList.Arguments[0].Expression).Contains("Point cloud output mode is outside the supported enum range", StringComparison.Ordinal)
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "MessageType.Error");
            Assert.Contains(rangeIf.Statement.DescendantNodes().OfType<ReturnStatementSyntax>(), _ => true);

            var camEditor = ParseTree(CoreRoot + "/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            foreach (var fieldName in new[] { "_showAdvancedJpeg", "_showDiagnostics" })
            {
                var field = camEditor.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .First(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
                Assert.Contains(field.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
                Assert.DoesNotContain(field.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
                Assert.Equal("bool", field.Declaration.Type.ToString());
            }
            Assert.DoesNotContain("_showRos2Outputs", CollectIdentifiers(camEditor));
            var camDisable = FindMethod(camEditor, "OnDisable");
            Assert.Contains(camDisable.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_openH264CheckTask"
                    && a.Right.ToString() == "null");
        }

        /// <summary>
        /// Verifies manager duplicate prevention, origin defaults, teardown ordering, replay scoping,
        /// publisher multi-manager disambiguation, and single-call stacktrace suppression.
        /// </summary>
        [Fact]
        public void RuntimeManagerLifecycleAndPublisherResolutionHold()
        {
            var managerRoot = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.cs");
            var managerClass = managerRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "FoxgloveManager");
            Assert.Contains(managerClass.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.Contains(managerClass.Modifiers, m => m.IsKind(SyntaxKind.PartialKeyword));
            Assert.Contains(managerClass.AttributeLists.SelectMany(l => l.Attributes),
                a => a.Name.ToString() == "DisallowMultipleComponent");
            var originsField = managerClass.Members.OfType<FieldDeclarationSyntax>()
                .First(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_allowedBrowserOrigins"));
            Assert.Contains(originsField.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal("System.Collections.Generic.List<string>", originsField.Declaration.Type.ToString());
            Assert.Equal("new()", originsField.Declaration.Variables.Single().Initializer.Value.ToString());

            foreach (var callbackName in new[] { "OnDisable", "OnDestroy" })
            {
                var callback = FindMethod(managerClass, callbackName);
                Assert.Contains(callback.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    i => i.Expression.ToString() == "StopServer"
                        && i.ArgumentList.Arguments.Count == 1
                        && i.ArgumentList.Arguments[0].NameColon?.Name.Identifier.ValueText == "restoreLivePublishers"
                        && i.ArgumentList.Arguments[0].Expression.ToString() == "true");
            }

            var serverRoot = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var stopServer = serverRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "StopServer" && m.ParameterList.Parameters.Count == 1);
            var teardownCall = stopServer.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "FoxgloveManagerTeardownState.RunStopServer");
            Assert.True(teardownCall.ArgumentList.Arguments.Count >= 2);
            Assert.Equal("_runtime.Stop", teardownCall.ArgumentList.Arguments[0].Expression.ToString());
            Assert.Equal("_sharedSensorClock.Reset", teardownCall.ArgumentList.Arguments[1].Expression.ToString());

            var setupRoot = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            var disablePubs = FindMethod(setupRoot, "DisableLivePublishers");
            Assert.Contains(disablePubs.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FindObjectsByType<FoxgloveManager>");
            Assert.Contains(disablePubs.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ShouldDisableLivePublisherForReplay");
            var shouldDisable = FindMethod(setupRoot, "ShouldDisableLivePublisherForReplay");
            Assert.Contains(shouldDisable.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "publisher.ConfiguredManager");
            Assert.Contains(shouldDisable.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "publisher.gameObject.scene.handle"
                    && b.Right.ToString() == "gameObject.scene.handle");

            var pubBase = ParseTree(CoreRoot + "/Runtime/Components/Publishing/FoxglovePublisherBase.Configuration.cs");
            var resolveMgr = FindMethod(pubBase, "ResolveManager");
            Assert.Contains(resolveMgr.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ResolveManagerFromCandidates"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "managers");
            Assert.Contains(CollectInterpolatedAndStringText(resolveMgr),
                text => text.Contains("Multiple FoxgloveManager instances found; assign Manager explicitly.", StringComparison.Ordinal));
            var fromCandidates = FindMethod(pubBase, "ResolveManagerFromCandidates");
            Assert.Contains(fromCandidates.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax b
                    && b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "sameSceneCount"
                    && b.Right.ToString() == "1"
                    && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                        .Any(r => r.Expression?.ToString() == "sameSceneManager"));

            var diagRoot = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Diagnostics.cs");
            var logNoStack = FindMethod(diagRoot, "LogDiagnosticsWithoutStackTrace");
            Assert.Contains(logNoStack.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogFormat"
                    && i.ArgumentList.Arguments.Count == 5
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "LogType.Log"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "LogOption.NoStacktrace");
            var docTrivia = string.Concat(logNoStack.GetLeadingTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                .Select(t => t.ToFullString()));
            Assert.Contains("for this log call only", docTrivia, StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies the Humble runtime validation text cache, runtime csproj compilation entries,
        /// and the SHA-256 pin for the companion Python AST contract suite.
        /// </summary>
        [Fact]
        public void RuntimeValidationCacheCsprojEntriesAndPythonPinHold()
        {
            var humbleVal = ParseTree(CoreRoot + "/Tests/Runtime/R2fuHumbleRuntimePackageValidation.cs");
            var humbleHelpers = ParseTree(CoreRoot + "/Tests/Runtime/Decomposed/R2fuHumbleRuntimePackageValidation/ValidationRegistryWiresPhase160.cs");
            var cacheField = humbleVal.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .First(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "FileTextCache"));
            Assert.Contains(cacheField.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(cacheField.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Contains(cacheField.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.Equal("Dictionary<string, string>", cacheField.Declaration.Type.ToString());
            var readRepoText = FindMethod(humbleHelpers, "ReadRepoText");
            var cacheHitIf = readRepoText.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "FileTextCache.TryGetValue"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "path"
                    && inv.ArgumentList.Arguments[1].ToString() == "out var cached");
            Assert.Contains(cacheHitIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null && r.Expression.ToString() == "cached");
            var cacheAssign = readRepoText.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "FileTextCache[path]"
                    && a.Right.ToString() == "text");
            Assert.True(cacheHitIf.SpanStart < cacheAssign.SpanStart);

            var csprojPath = Path.Combine(RepoRoot, CoreRoot, "Tests", "Runtime", "FoxgloveSdk.Tests.csproj");
            var doc = XDocument.Load(csprojPath);
            var compiles = doc.Descendants().Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(v => !string.IsNullOrEmpty(v))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var expected in new[]
            {
                "Phase70Validation.cs",
                "Phase134_30Validation.cs",
                "Phase164_30Validation.cs",
                "Phase163_25Validation.cs",
                "Phase163_2Validation.cs",
            })
                Assert.Contains(expected, compiles);

            var scriptPath = Path.Combine(RepoRoot, ScriptContractTestPath.Replace('/', Path.DirectorySeparatorChar));
            var normalizedBytes = Encoding.UTF8.GetBytes(File.ReadAllText(scriptPath, Encoding.UTF8).Replace("\r\n", "\n"));
            using var sha = SHA256.Create();
            var actualHash = BitConverter.ToString(sha.ComputeHash(normalizedBytes)).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(ExpectedScriptContractTestSha256, actualHash);
        }

        private static string RepoRoot
        {
            get
            {
                var dir = AppContext.BaseDirectory;
                while (!string.IsNullOrEmpty(dir))
                {
                    if (File.Exists(Path.Combine(dir, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                        return dir;
                    dir = Path.GetDirectoryName(dir);
                }
                throw new DirectoryNotFoundException("Could not locate repository root.");
            }
        }

        private static SyntaxNode ParseTree(string relativePath)
        {
            var fullPath = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var text = File.ReadAllText(fullPath, Encoding.UTF8);
            var options = CSharpParseOptions.Default.WithPreprocessorSymbols(
                "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN");
            return CSharpSyntaxTree.ParseText(text, options).GetRoot();
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);

        private static bool IsDrawProperty(InvocationExpressionSyntax inv, string propName)
            => inv.Expression.ToString() == "DrawProperty"
                && inv.ArgumentList.Arguments.Count >= 1
                && StringLiteralValue(inv.ArgumentList.Arguments[0].Expression) == propName;

        private static string StringLiteralValue(ExpressionSyntax expr)
            => expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression)
                ? lit.Token.ValueText
                : string.Empty;

        private static HashSet<string> CollectIdentifiers(SyntaxNode scope)
            => scope.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Select(i => i.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);

        private static HashSet<string> CollectStringLiterals(SyntaxNode scope)
            => scope.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);

        private static List<string> CollectInterpolatedAndStringText(SyntaxNode scope)
        {
            var results = new List<string>();
            foreach (var node in scope.DescendantNodes())
            {
                if (node is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
                    results.Add(lit.Token.ValueText);
                else if (node is InterpolatedStringExpressionSyntax interp)
                    results.Add(string.Concat(interp.Contents.OfType<InterpolatedStringTextSyntax>().Select(t => t.TextToken.ValueText)));
            }
            return results;
        }
    }
}

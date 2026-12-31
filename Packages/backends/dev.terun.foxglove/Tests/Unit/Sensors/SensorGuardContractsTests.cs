// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Consolidated Sensors contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class SensorGuardContractsTests
    {
        [Fact]
        public void ManagerBridgeProviderAndInspectorContracts()
        {
            var managerProvidersRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            var pubBaseRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            Assert.Contains(pubBaseRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ShouldPrepareOrdinaryTransportPayload");
            Assert.Contains(pubBaseRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "PublishOrdinaryTransport");
            Assert.Contains(managerProvidersRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "HasOrdinaryTransportDemand");
            Assert.Contains(managerProvidersRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "PublishOrdinaryTransports");
            var routeCreation = Assert.Single(
                managerProvidersRoot.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "TerunTransportPublishRoute");
            var routeArgs = routeCreation.ArgumentList.Arguments.Select(a => a.Expression.ToString()).ToArray();
            Assert.Contains("request.DeliveryPolicy", routeArgs);
            Assert.Contains("contribution.MessageEncoding", routeArgs);
            Assert.Contains("contribution.SchemaEncoding", routeArgs);

            var providerRoot = ParseP3DCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.cs");
            var providerClass = Assert.Single(providerRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Ros2BridgeTransportProvider");
            Assert.Contains(providerClass.BaseList.Types, t => t.Type.ToString() == "ITerunOrdinaryPayloadMapper");
            Assert.Contains(providerClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "TryMapOrdinary");
            Assert.Contains(providerClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "FoxgloveRos2MsgSchemaCatalog.TryGet");

            var mappingRoot = ParseP3DCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.Mapping.cs");
            var tryMapOrdinary = Assert.Single(mappingRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryMapOrdinary");
            Assert.Contains(tryMapOrdinary.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString().StartsWith("MatchesLogicalType<", StringComparison.Ordinal));
            Assert.Contains(tryMapOrdinary.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "Ros2CdrPayloadValidator.Validate" && i.ArgumentList.Arguments[0].ToString() == "payload");
            Assert.Contains(tryMapOrdinary.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "Ros2BridgeMessageCodec.TryEncodeProtobuf");
            var codecRoot = ParseP3DCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeGeneratedMessageCodec.cs");
            var tryEncodeProtobuf = Assert.Single(codecRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryEncodeProtobuf");
            Assert.Contains(tryEncodeProtobuf.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "Ros2CdrSerializerRegistry.TryGetByClrType");
            Assert.Contains(tryEncodeProtobuf.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "Ros2BridgeOrdinaryLogicalSchema.Matches");
            Assert.Contains(tryEncodeProtobuf.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "serializer.Serialize" && i.ArgumentList.Arguments[0].ToString() == "message");
            Assert.Contains(
                tryMapOrdinary.DescendantNodes().OfType<IsPatternExpressionSyntax>(),
                p => p.Expression.ToString() == "request.Value"
                     && p.Pattern is DeclarationPatternSyntax dp
                     && dp.Type.ToString() == "PackedPointCloudFrame");
            Assert.Contains(tryMapOrdinary.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "Ros2CdrSensorPointCloud2Builder.SerializeOwned");

            var schemaNamesRoot = ParseP3DCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Publishing/Ros2PublisherSchemaNames.cs");
            var schemaNamesClass = Assert.Single(schemaNamesRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Ros2PublisherSchemaNames");
            foreach (var pair in new[]
            {
                ("FrameTransform", "Ros2CdrFrameTransformBuilder.SchemaName"),
                ("SceneUpdate", "Ros2CdrSceneUpdateBuilder.SchemaName"),
                ("CompressedImage", "Ros2CdrCompressedImageBuilder.SchemaName"),
                ("CameraCalibration", "Ros2CdrCameraCalibrationBuilder.SchemaName"),
                ("LaserScan", "Ros2CdrLaserScanBuilder.SchemaName"),
                ("PointCloud", "Ros2CdrPointCloudBuilder.SchemaName"),
                ("CompressedPointCloud", "Ros2CdrCompressedPointCloudBuilder.SchemaName")
            })
            {
                var field = Assert.Single(schemaNamesClass.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == pair.Item1));
                Assert.True(HasModifier(field.Modifiers, SyntaxKind.PublicKeyword));
                Assert.True(HasModifier(field.Modifiers, SyntaxKind.ConstKeyword));
                Assert.Equal(pair.Item2, field.Declaration.Variables.Single().Initializer?.Value.ToString());
            }

            var labelsRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/Shared/PublisherEncodingEditorLabels.cs");
            var globalInit = Assert.Single(
                labelsRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "GlobalEncodingLabels");
            var globalItems = globalInit.Initializer.Value.DescendantNodes().OfType<LiteralExpressionSyntax>().Select(l => l.Token.ValueText).ToArray();
            Assert.Equal(new[] { "JSON", "Protobuf", "MsgPack" }, globalItems);
            Assert.Contains(labelsRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "DrawGlobalEncoding");
            Assert.Contains(labelsRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "DrawPublisherOverride");

            var publishDataRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            Assert.Contains(
                publishDataRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "DrawGlobalEncodingProperty"
                     && i.ArgumentList.Arguments.Count >= 1
                     && IsStringLiteral(i.ArgumentList.Arguments[0].Expression, "_defaultPublisherEncoding"));
            Assert.Contains(publishDataRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "TerunTransportProviderDrawerRegistry.Capture");

            var pubBaseEditorRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxglovePublisherBaseEditor.cs");
            Assert.Contains(pubBaseEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "PublisherEncodingEditorLabels.DrawPublisherOverride");
            Assert.Contains(pubBaseEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "PublisherEncodingEditorLabels.DrawEffectiveEncoding");

            var camEditorRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var camEditorSecRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Sections.cs");
            AssertHasStringLiteral(camEditorRoot, "Provider Payload");
            Assert.Contains(camEditorSecRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "PublisherEncodingEditorLabels.DrawPublisherOverride");
            Assert.Contains(camEditorSecRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "PublisherEncodingEditorLabels.DrawEffectiveEncoding");

            var pcEditorRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            AssertHasStringLiteral(pcEditorRoot, "Packed Provider Frame");
            Assert.Contains(pcEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "PublisherEncodingEditorLabels.DrawPublisherOverride");
            Assert.Contains(pcEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "PublisherEncodingEditorLabels.DrawEffectiveEncoding");
        }

        [Fact]
        public void BridgeProviderIsolationAndInspectorContracts()
        {
            var providerRoot = ParseP3DCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.cs");
            var providerClass = Assert.Single(providerRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Ros2BridgeTransportProvider");
            foreach (var fieldName in new[] { "_host", "_port", "_queueCapacity" })
            {
                var field = Assert.Single(providerClass.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
                Assert.True(HasModifier(field.Modifiers, SyntaxKind.PrivateKeyword));
                Assert.Contains(field.AttributeLists.SelectMany(a => a.Attributes), attr => attr.Name.ToString() == "SerializeField");
            }
            Assert.Contains(providerClass.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(), oc => oc.Type.ToString() == "Ros2BridgeRuntime");
            Assert.Contains(providerClass.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryMap");

            var managerProvidersRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            Assert.Contains(managerProvidersRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "PublishOrdinaryTransport");
            var demandProp = Assert.Single(managerProvidersRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "HasOrdinaryTransportDemand");
            Assert.Contains(demandProp.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "_activeTerunTransportSession");
            Assert.Contains(demandProp.DescendantNodes().OfType<BinaryExpressionSyntax>(), b => b.IsKind(SyntaxKind.IsExpression) && b.Right.ToString() == "ITerunOrdinaryPayloadMapper");
            Assert.DoesNotContain(demandProp.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "IsRunning");

            var pubBaseRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var pubOrdinary = Assert.Single(pubBaseRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "PublishOrdinaryTransport");
            Assert.Contains(pubOrdinary.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "_manager.PublishOrdinaryTransports");

            var sceneCubeRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs");
            var onValidate = Assert.Single(sceneCubeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnValidate");
            Assert.True(HasModifier(onValidate.Modifiers, SyntaxKind.ProtectedKeyword));
            Assert.True(HasModifier(onValidate.Modifiers, SyntaxKind.OverrideKeyword));
            Assert.Contains(onValidate.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "base.OnValidate");

            var compressedPcRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedPointCloudPublisher.cs");
            Assert.DoesNotContain(compressedPcRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => GetInvokedMethodName(i.Expression) == "PublishOrdinaryTransport");

            var publishDataRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            AssertHasStringLiteral(publishDataRoot, "Publish Destinations");
            Assert.Contains(publishDataRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.Expression.ToString() == "TerunTransportProviderDrawerRegistry");

            var bridgeDrawerRoot = ParseP3DCSharp("Packages/ros2/dev.terun.ros2.bridge/Editor/Ros2BridgeProviderDrawer.cs");
            AssertHasStringLiteral(bridgeDrawerRoot, "ROS 2 Bridge");
            AssertHasStringLiteral(bridgeDrawerRoot, "Queued Frames");
            Assert.Contains(bridgeDrawerRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == "stats.LastError");

            var bridgeEditorRoot = ParseP3DCSharp("Packages/ros2/dev.terun.ros2.bridge/Editor/Ros2BridgeTransportProviderEditor.cs");
            Assert.Contains(
                bridgeEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Ros2BridgeProviderDrawer.DrawStats"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].ToString() == "stats");

            var camEditorRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var pcEditorRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            AssertHasStringLiteral(camEditorRoot, "Provider Payload");
            AssertHasStringLiteral(pcEditorRoot, "Packed Provider Frame");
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
        /// Verifies Phase92 ROS2 Bridge Provider payload strictness, core Manager/Editor Provider
        /// neutrality, Bridge package manifest, and sensor/README documentation contracts.
        /// </summary>
        [Fact]
        public void BridgeNeutralityManifestAndDocsContractsHold()
        {
            var providerRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.cs");
            Assert.NotEmpty(providerRoots);
            foreach (var root in providerRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.CoalesceAssignmentExpression)
                         && string.Equals(a.Left.ToString(), "payload", StringComparison.Ordinal));
            }

            var managerServerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            foreach (var root in managerServerRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)),
                    l => string.Equals(l.Token.ValueText, "cdr", StringComparison.Ordinal));
            }
            R1P130AssertNoTokenOrLiteral(managerServerRoots, "Ros2Bridge", StringComparison.Ordinal);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(managerServerRoots, "RegisterRos2InteractivePublishTargetChannels");

            var managerProviderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            R1P130AssertNoTokenOrLiteral(managerProviderRoots, "Ros2Bridge", StringComparison.Ordinal);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(managerProviderRoots, "Ros2InteractivePublishSchemas");

            var labelsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/PublisherEncodingEditorLabels.cs");
            foreach (var root in labelsRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)),
                    l => string.Equals(l.Token.ValueText, "ROS2", StringComparison.Ordinal)
                         || string.Equals(l.Token.ValueText, "CDR", StringComparison.Ordinal));
            }

            var cameraEditorRoots = R1P130ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            R1P130AssertNoTokenOrLiteral(cameraEditorRoots, "ROS2", StringComparison.Ordinal);
            R1P130AssertNoTokenOrLiteral(cameraEditorRoots, "cdr", StringComparison.Ordinal);

            var pointCloudEditorRoots = R1P130ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            R1P130AssertNoTokenOrLiteral(pointCloudEditorRoots, "ROS2", StringComparison.Ordinal);

            using (var bridgePkg = StructuredConfigContract.LoadJsonDocument(
                       "Packages/ros2/dev.terun.ros2.bridge/package.json"))
            {
                var raw = bridgePkg.RootElement.GetRawText();
                Assert.Contains("CDR codecs", raw, StringComparison.Ordinal);
                Assert.Contains("ROS schema adapters", raw, StringComparison.Ordinal);
            }

            var sensorDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/en/14_Typed_Sensor_Publishers.md");
            var sensorLines = R1P130AllDocLines(sensorDoc);
            Assert.Contains(sensorLines, l => l.IndexOf("companion Providers", StringComparison.Ordinal) >= 0);
            Assert.Contains(sensorLines, l => l.IndexOf("CompressedPointCloud", StringComparison.Ordinal) >= 0);

            var rootReadme = MarkdownContractDocument.LoadRepositoryFile("README.md");
            var rootLines = R1P130AllDocLines(rootReadme);
            Assert.Contains(rootLines, l =>
                l.IndexOf("ROS2", StringComparison.Ordinal) >= 0
                || l.IndexOf("ROS 2", StringComparison.Ordinal) >= 0);
        }

        private static CompilationUnitSyntax ParseP3DCSharp(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            var options = new CSharpParseOptions(preprocessorSymbols: new[]
            {
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY"
            });
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static void AssertHasStringLiteral(SyntaxNode root, string expected)
        {
            Assert.Contains(
                root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == expected);
        }

        private static bool IsStringLiteral(ExpressionSyntax expr, string expected)
            => expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression) && lit.Token.ValueText == expected;

        private static string GetInvokedMethodName(ExpressionSyntax expr) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText,
            GenericNameSyntax gen => gen.Identifier.ValueText,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
            _ => null
        };

        private static bool HasModifier(SyntaxTokenList modifiers, SyntaxKind kind)
            => modifiers.Any(m => m.IsKind(kind));

        private const string CoreRoot = "Packages/backends/dev.terun.foxglove";

        private const string BridgeRoot = "Packages/ros2/dev.terun.ros2.bridge";

        private static string RepoRoot
        {
            get
            {
                var dir = AppContext.BaseDirectory;
                while (!string.IsNullOrEmpty(dir))
                {
                    if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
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

        private static string StringLiteralValue(ExpressionSyntax expr)
            => expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression)
                ? lit.Token.ValueText
                : string.Empty;

        private static HashSet<string> CollectIdentifiers(SyntaxNode scope)
            => scope.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Select(i => i.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);

        private static IReadOnlyList<CompilationUnitSyntax> R1P130ParseWithPartials(string primaryRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, part).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            return roots;
        }

        private static void R1P130AssertNoTokenOrLiteral(
            IEnumerable<SyntaxNode> nodes,
            string fragment,
            StringComparison comparison)
        {
            foreach (var node in nodes)
            {
                foreach (var token in node.DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken)
                        || token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        Assert.False(
                            token.ValueText.IndexOf(fragment, comparison) >= 0,
                            "Forbidden AST token/literal containing '" + fragment + "': " + token.ValueText);
                    }
                }
            }
        }

        private static IReadOnlyList<string> R1P130AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }
    }
}

// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST structural contracts covering recording sidecar startup, canonical manifest writers, recording cleanup, Manager/Bridge Provider routing, and Inspector neutrality.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class ManagerEditorAndBridgeProviderStructuralContractTests
    {
        [Fact]
        public void Phase115CRecordingWritersInspectorAndReplayPreflightContracts()
        {
            var setupRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            var setupRecording = Assert.Single(setupRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "SetupRecording");
            Assert.Contains(setupRecording.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "SchemaEvidenceSidecarWriter.StageSidecar");
            Assert.Contains(setupRecording.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Block.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => i.Expression.ToString() == "CleanupPendingRecordingSidecar"));
            Assert.DoesNotContain(setupRecording.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => GetInvokedMethodName(i.Expression) == "PublishStagedSidecar");

            var serverRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var startServer = Assert.Single(serverRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "StartServer");
            var runtimeStart = Assert.Single(startServer.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "_runtime.StartWithSessionSetup");
            var publishSidecar = Assert.Single(startServer.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "PublishPendingRecordingSidecar");
            Assert.True(runtimeStart.Span.End < publishSidecar.SpanStart);
            var cleanupSteps = Assert.Single(serverRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CreateStartupCleanupSteps");
            Assert.Contains(cleanupSteps.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "CleanupPendingRecordingSidecar");

            var schemaInfoRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxRunSchemaInfoWriter.cs");
            Assert.Contains(
                schemaInfoRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "value.ToString"
                     && i.ArgumentList.Arguments.Count == 2
                     && IsStringLiteral(i.ArgumentList.Arguments[0].Expression, "G9")
                     && i.ArgumentList.Arguments[1].ToString() == "CultureInfo.InvariantCulture");

            AssertManifestTempAndReplace("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunManifestWriter.cs");
            AssertManifestTempAndReplace("Packages/dev.unity2foxglove.sdk/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestWriter.cs");

            var recRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Core/Recording/RecordingController.cs");
            var attachCatch = Assert.Single(
                recRoot.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Block.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .Any(a => a.IsKind(SyntaxKind.SubtractAssignmentExpression) && a.Left.ToString() == "parameters.OnParameterChanged" && a.Right.ToString() == "OnParameterChanged")
                     && c.Block.DescendantNodes().OfType<InvocationExpressionSyntax>()
                         .Any(i => i.Expression.ToString() == "session.SetRecorder" && i.ArgumentList.Arguments.Count == 1 && i.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.NullLiteralExpression)));
            var unsubInCatch = attachCatch.Block.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.IsKind(SyntaxKind.SubtractAssignmentExpression) && a.Left.ToString() == "parameters.OnParameterChanged");
            var setNullInCatch = attachCatch.Block.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "session.SetRecorder");
            Assert.True(unsubInCatch.Span.End < setNullInCatch.SpanStart);
            Assert.Contains(
                recRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Interlocked.Exchange"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                     && i.ArgumentList.Arguments[0].Expression.ToString() == "_parameters"
                     && i.ArgumentList.Arguments[1].Expression.IsKind(SyntaxKind.NullLiteralExpression));

            var overlayRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveDebugOverlay.cs");
            foreach (var name in new[] { "Publish", "PublishValue" })
            {
                var method = Assert.Single(overlayRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);
                Assert.Contains(
                    method.DescendantNodes().OfType<CatchClauseSyntax>(),
                    c => c.Block.DescendantNodes().OfType<ReturnStatementSyntax>()
                        .Any(r => r.Expression is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.FalseLiteralExpression)));
            }

            var codecsRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeMcapCodecs.cs");
            var codecsClass = Assert.Single(codecsRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Ros2BridgeMcapCodecs");
            var encodingField = Assert.Single(
                codecsClass.Members.OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "SchemaEncoding"));
            Assert.True(HasModifier(encodingField.Modifiers, SyntaxKind.PublicKeyword));
            Assert.True(HasModifier(encodingField.Modifiers, SyntaxKind.ConstKeyword));
            Assert.True(IsStringLiteral(encodingField.Declaration.Variables.Single().Initializer?.Value, "ros2msg"));
            Assert.Single(codecsClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CreateFactories" && HasModifier(m.Modifiers, SyntaxKind.PublicKeyword) && HasModifier(m.Modifiers, SyntaxKind.StaticKeyword));

            var editorRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var editorClass = Assert.Single(editorRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "FoxgloveManagerEditor");
            foreach (var fieldName in new[] { "_connectionSecurityExpanded", "_dataTransportExpanded", "_dataTransportPublishExpanded", "_dataTransportSubscribeExpanded", "_schemaEvidenceAdvancedExpanded" })
                AssertField(editorClass, fieldName, "bool", isPrivate: true, isStatic: false, isReadOnly: false);

            var layoutRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerInspectorLayout.cs");
            Assert.Contains(layoutRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "WorkflowSubsection");

            var mcapEditorRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            AssertHasStringLiteral(mcapEditorRoot, "Schema Evidence (Advanced)");
            AssertHasStringLiteral(mcapEditorRoot, "Refresh Evidence Now");
            AssertHasStringLiteral(mcapEditorRoot, "Edit Project Settings");
            Assert.Contains(
                mcapEditorRoot.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains("Evidence refreshes automatically on Play, Build, and Recording", StringComparison.Ordinal));
            Assert.Contains(mcapEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "SettingsService.OpenProjectSettings");

            var settingsRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidenceSettings.cs");
            foreach (var name in new[] { "SyncSerializedManager", "SyncOpenSceneManagers", "SyncManagersInScene", "SaveAndSync" })
                Assert.Contains(settingsRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);
            Assert.Contains(
                settingsRoot.DescendantNodes().OfType<UsingStatementSyntax>(),
                u => u.Declaration?.Variables.Any(v => v.Identifier.ValueText == "serialized" && v.Initializer?.Value is ObjectCreationExpressionSyntax oc && oc.Type.ToString() == "SerializedObject" && oc.ArgumentList.Arguments.Count == 1 && oc.ArgumentList.Arguments[0].ToString() == "manager") == true);

            var hookRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunManifestPlayModeHook.cs");
            Assert.Contains(hookRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "Unity2FoxgloveSchemaEvidenceSettings.SyncOpenSceneManagers");
            Assert.Contains(
                hookRoot.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Block.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                         .Any(a => a.Left.ToString() == "EditorApplication.isPlaying" && a.Right is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.FalseLiteralExpression))
                     && c.Block.DescendantNodes().OfType<LiteralExpressionSyntax>()
                         .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains("Failed to refresh canonical manifest before Play Mode", StringComparison.Ordinal)));

            var buildRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunBuildPreprocess.cs");
            var buildClass = Assert.Single(buildRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "FoxrunBuildPreprocess");
            Assert.Contains(buildClass.BaseList.Types, t => t.Type.ToString() == "IProcessSceneWithReport");
            Assert.Contains(
                buildClass.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Unity2FoxgloveSchemaEvidenceSettings.SyncManagersInScene"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].ToString() == "scene");

            var drawerRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/McapReplayPreflightDrawer.cs");
            foreach (var literal in new[]
            {
                "Replay Identity Preflight",
                "Recorded FoxRun Hash: ",
                "Current FoxRun Hash: ",
                "Match",
                "Mismatch",
                "Missing Evidence",
                "schema-evidence.json",
                "globalManifestHash",
                "foxRun",
                "Open Recording Evidence",
                "Compare With Current",
                "Copy Identity Summary"
            })
            {
                AssertHasStringLiteral(drawerRoot, literal);
            }
            Assert.Contains(drawerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "Unity2FoxgloveSchemaEvidencePaths.ResolveFoxRunOutputDirectory");
            Assert.Contains(drawerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "EditorUtility.RevealInFinder");
            Assert.Contains(drawerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "Unity2FoxgloveSchemaManifestGenerator.GenerateArtifacts");
            Assert.Contains(drawerRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>(), a => a.Left.ToString() == "EditorGUIUtility.systemCopyBuffer");
            var applyPath = Assert.Single(drawerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ApplyReplayPath");
            Assert.Contains(applyPath.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "GUI.FocusControl" && i.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.NullLiteralExpression));
            Assert.Contains(applyPath.DescendantNodes().OfType<AssignmentExpressionSyntax>(), a => a.Left.ToString() == "EditorGUIUtility.editingTextField" && a.Right is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(applyPath.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "serializedObject.ApplyModifiedProperties");
            Assert.Contains(applyPath.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "serializedObject.Update");
            Assert.Contains(applyPath.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "InternalEditorUtility.RepaintAllViews");
        }

        [Fact]
        public void Phase92ManagerBridgeProviderAndInspectorContracts()
        {
            var managerProvidersRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs");
            var pubBaseRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            Assert.Contains(pubBaseRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ShouldPrepareOrdinaryTransportPayload");
            Assert.Contains(pubBaseRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "PublishOrdinaryTransport");
            Assert.Contains(managerProvidersRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "HasOrdinaryTransportDemand");
            Assert.Contains(managerProvidersRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "PublishOrdinaryTransports");
            var routeCreation = Assert.Single(
                managerProvidersRoot.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "FoxRunTransportPublishRoute");
            var routeArgs = routeCreation.ArgumentList.Arguments.Select(a => a.Expression.ToString()).ToArray();
            Assert.Contains("request.DeliveryPolicy", routeArgs);
            Assert.Contains("contribution.MessageEncoding", routeArgs);
            Assert.Contains("contribution.SchemaEncoding", routeArgs);

            var providerRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeTransportProvider.cs");
            var providerClass = Assert.Single(providerRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Ros2BridgeTransportProvider");
            Assert.Contains(providerClass.BaseList.Types, t => t.Type.ToString() == "IFoxRunOrdinaryPayloadMapper");
            Assert.Contains(providerClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "TryMapOrdinary");
            Assert.Contains(providerClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "FoxgloveRos2MsgSchemaCatalog.TryGet");

            var mappingRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Decomposed/Ros2BridgeTransportProvider/Mapping.cs");
            var tryMapOrdinary = Assert.Single(mappingRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryMapOrdinary");
            Assert.Contains(tryMapOrdinary.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString().StartsWith("MatchesLogicalType<", StringComparison.Ordinal));
            Assert.Contains(tryMapOrdinary.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "Ros2CdrPayloadValidator.Validate" && i.ArgumentList.Arguments[0].ToString() == "payload");
            Assert.Contains(tryMapOrdinary.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "Ros2CdrSerializerRegistry.TryGetByClrType");
            Assert.Contains(tryMapOrdinary.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "Ros2BridgeOrdinaryLogicalSchema.Matches");
            Assert.Contains(tryMapOrdinary.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "serializer.Serialize" && i.ArgumentList.Arguments[0].ToString() == "message");
            Assert.Contains(
                tryMapOrdinary.DescendantNodes().OfType<IsPatternExpressionSyntax>(),
                p => p.Expression.ToString() == "request.Value"
                     && p.Pattern is DeclarationPatternSyntax dp
                     && dp.Type.ToString() == "PackedPointCloudFrame");
            Assert.Contains(tryMapOrdinary.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "Ros2CdrSensorPointCloud2Builder.SerializeOwned");

            var schemaNamesRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Publishing/Ros2PublisherSchemaNames.cs");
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

            var labelsRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/Shared/PublisherEncodingEditorLabels.cs");
            var globalInit = Assert.Single(
                labelsRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "GlobalEncodingLabels");
            var globalItems = globalInit.Initializer.Value.DescendantNodes().OfType<LiteralExpressionSyntax>().Select(l => l.Token.ValueText).ToArray();
            Assert.Equal(new[] { "JSON", "Protobuf", "MsgPack" }, globalItems);
            Assert.Contains(labelsRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "DrawGlobalEncoding");
            Assert.Contains(labelsRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "DrawPublisherOverride");

            var publishDataRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            Assert.Contains(
                publishDataRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "DrawGlobalEncodingProperty"
                     && i.ArgumentList.Arguments.Count >= 1
                     && IsStringLiteral(i.ArgumentList.Arguments[0].Expression, "_defaultPublisherEncoding"));
            Assert.Contains(publishDataRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "FoxRunTransportProviderDrawerRegistry.Capture");

            var pubBaseEditorRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxglovePublisherBaseEditor.cs");
            Assert.Contains(pubBaseEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "PublisherEncodingEditorLabels.DrawPublisherOverride");
            Assert.Contains(pubBaseEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "PublisherEncodingEditorLabels.DrawEffectiveEncoding");

            var camEditorRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var camEditorSecRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.Sections.cs");
            AssertHasStringLiteral(camEditorRoot, "Provider Payload");
            Assert.Contains(camEditorSecRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "PublisherEncodingEditorLabels.DrawPublisherOverride");
            Assert.Contains(camEditorSecRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "PublisherEncodingEditorLabels.DrawEffectiveEncoding");

            var pcEditorRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            AssertHasStringLiteral(pcEditorRoot, "Packed Provider Frame");
            Assert.Contains(pcEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "PublisherEncodingEditorLabels.DrawPublisherOverride");
            Assert.Contains(pcEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "PublisherEncodingEditorLabels.DrawEffectiveEncoding");
        }

        [Fact]
        public void Phase95BridgeProviderIsolationAndInspectorContracts()
        {
            var providerRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeTransportProvider.cs");
            var providerClass = Assert.Single(providerRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Ros2BridgeTransportProvider");
            foreach (var fieldName in new[] { "_host", "_port", "_queueCapacity" })
            {
                var field = Assert.Single(providerClass.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
                Assert.True(HasModifier(field.Modifiers, SyntaxKind.PrivateKeyword));
                Assert.Contains(field.AttributeLists.SelectMany(a => a.Attributes), attr => attr.Name.ToString() == "SerializeField");
            }
            Assert.Contains(providerClass.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(), oc => oc.Type.ToString() == "Ros2BridgeRuntime");
            Assert.Contains(providerClass.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryMap");

            var managerProvidersRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs");
            Assert.Contains(managerProvidersRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "PublishOrdinaryTransport");
            var demandProp = Assert.Single(managerProvidersRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "HasOrdinaryTransportDemand");
            Assert.Contains(demandProp.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "_activeFoxRunTransportSession");
            Assert.Contains(demandProp.DescendantNodes().OfType<BinaryExpressionSyntax>(), b => b.IsKind(SyntaxKind.IsExpression) && b.Right.ToString() == "IFoxRunOrdinaryPayloadMapper");
            Assert.DoesNotContain(demandProp.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "IsRunning");

            var pubBaseRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var shouldAny = pubBaseRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "ShouldPrepareAnyPublishPayload" && m.ParameterList.Parameters.Count == 3);
            Assert.Contains(shouldAny.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "ShouldPrepareOrdinaryTransportPayload");
            var pubOrdinary = Assert.Single(pubBaseRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "PublishOrdinaryTransport");
            Assert.Contains(pubOrdinary.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "_manager.PublishOrdinaryTransports");

            var sceneCubeRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs");
            var onValidate = Assert.Single(sceneCubeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnValidate");
            Assert.True(HasModifier(onValidate.Modifiers, SyntaxKind.ProtectedKeyword));
            Assert.True(HasModifier(onValidate.Modifiers, SyntaxKind.OverrideKeyword));
            Assert.Contains(onValidate.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "base.OnValidate");

            var compressedPcRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedPointCloudPublisher.cs");
            Assert.DoesNotContain(compressedPcRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => GetInvokedMethodName(i.Expression) == "PublishOrdinaryTransport");

            var publishDataRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            AssertHasStringLiteral(publishDataRoot, "Publish Destinations");
            Assert.Contains(publishDataRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.Expression.ToString() == "FoxRunTransportProviderDrawerRegistry");

            var bridgeDrawerRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.ros2bridge/Editor/Ros2BridgeProviderDrawer.cs");
            AssertHasStringLiteral(bridgeDrawerRoot, "ROS 2 Bridge");
            AssertHasStringLiteral(bridgeDrawerRoot, "Queued Frames");
            Assert.Contains(bridgeDrawerRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == "stats.LastError");

            var bridgeEditorRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.ros2bridge/Editor/Ros2BridgeTransportProviderEditor.cs");
            Assert.Contains(
                bridgeEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Ros2BridgeProviderDrawer.DrawStats"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].ToString() == "stats");

            var camEditorRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var pcEditorRoot = ParseP3DCSharp("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            AssertHasStringLiteral(camEditorRoot, "Provider Payload");
            AssertHasStringLiteral(pcEditorRoot, "Packed Provider Frame");
        }

        private static void AssertManifestTempAndReplace(string relativePath)
        {
            var root = ParseP3DCSharp(relativePath);
            Assert.Contains(
                root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == ".tmp-");
            Assert.Contains(
                root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ReplaceFile"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "tempPath"
                     && i.ArgumentList.Arguments[1].ToString() == "path");
            var replaceFile = Assert.Single(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ReplaceFile");
            var catchTypes = replaceFile.DescendantNodes().OfType<CatchClauseSyntax>()
                .Select(c => c.Declaration?.Type.ToString())
                .ToArray();
            Assert.Contains("IOException", catchTypes);
            Assert.Contains("UnauthorizedAccessException", catchTypes);
            Assert.Contains(
                replaceFile.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "CopyTempOverDestination"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "tempPath"
                     && i.ArgumentList.Arguments[1].ToString() == "path");
            var copyFallback = Assert.Single(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CopyTempOverDestination");
            var copyCatchTypes = copyFallback.DescendantNodes().OfType<CatchClauseSyntax>()
                .Select(c => c.Declaration?.Type.ToString())
                .ToArray();
            Assert.Contains("IOException", copyCatchTypes);
            Assert.Contains("UnauthorizedAccessException", copyCatchTypes);
            Assert.Contains(
                copyFallback.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "File.Copy"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "tempPath"
                     && i.ArgumentList.Arguments[1].ToString() == "path"
                     && i.ArgumentList.Arguments[2].NameColon?.Name.Identifier.ValueText == "overwrite"
                     && i.ArgumentList.Arguments[2].Expression.IsKind(SyntaxKind.TrueLiteralExpression));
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

        private static void AssertField(ClassDeclarationSyntax cls, string name, string type, bool isPrivate, bool isStatic, bool isReadOnly)
        {
            var field = Assert.Single(cls.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));
            Assert.Equal(type, field.Declaration.Type.ToString());
            Assert.Equal(isPrivate, HasModifier(field.Modifiers, SyntaxKind.PrivateKeyword));
            Assert.Equal(isStatic, HasModifier(field.Modifiers, SyntaxKind.StaticKeyword));
            Assert.Equal(isReadOnly, HasModifier(field.Modifiers, SyntaxKind.ReadOnlyKeyword));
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
    }
}

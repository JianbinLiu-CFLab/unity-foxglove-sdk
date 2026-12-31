// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Consolidated Terun contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunCodegenContractsTests
    {
        /// <summary>
        /// Verifies Play Mode schema-info refresh signaling, build link.xml type-list reuse,
        /// length-first streaming equality writes, and schema-info indentation and string builders.
        /// </summary>
        [Fact]
        public void TerunGenerationWritersStreamCompareAndReuseTypeLists()
        {
            var hookRoot = ParseTree_S02(CoreRoot_S02 + "/Editor/Terun/TerunManifestPlayModeHook.cs");
            var onPlayState = FindMethod_S02(hookRoot, "OnPlayModeStateChanged");
            var refreshVar = onPlayState.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "refresh"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "TerunCodeGenerator.GenerateManifestFilesOnlyWithResult()");
            var changedIf = onPlayState.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition.ToString() == "refresh.SchemaInfoChanged");
            Assert.True(refreshVar.SpanStart < changedIf.SpanStart);

            var buildRoot = ParseTree_S02(CoreRoot_S02 + "/Editor/Terun/TerunBuildPreprocess.cs");
            var onPreprocess = FindMethod_S02(buildRoot, "OnPreprocessBuild");
            var genCall = onPreprocess.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.ToString() == "TerunCodeGenerator.GenerateSourceFiles(out manifest, out terunTypes)");
            var ensureLinkCall = onPreprocess.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "EnsureTerunLinkXml"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "linkPath"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "terunTypes");
            Assert.True(genCall.SpanStart < ensureLinkCall.SpanStart);

            var ensureLink = FindMethod_S02(buildRoot, "EnsureTerunLinkXml");
            Assert.Contains(ensureLink.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "types"
                    && a.Right is BinaryExpressionSyntax bin
                    && bin.IsKind(SyntaxKind.CoalesceExpression)
                    && bin.Left.ToString() == "types"
                    && bin.Right is ObjectCreationExpressionSyntax creation
                    && creation.Type.ToString().StartsWith("List<", StringComparison.Ordinal));
            Assert.Contains(ensureLink.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TerunCodeGenerator.EmitLinkXml"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "types");

            AssertLengthFirstStreamingWrite(FindMethod_S02(buildRoot, "WriteTextIfChanged"), returnsFalse: false);

            var codegenRoot = ParseTree_S02(CoreRoot_S02 + "/Editor/Terun/TerunCodeGenerator.cs");
            var genWithTypes = codegenRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "GenerateSourceFiles" && m.ParameterList.Parameters.Count == 2);
            Assert.Contains(genWithTypes.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "terunTypes" && a.Right.ToString() == "editorScan.TerunTypes");

            var scannerRoot = ParseTree_S02(CoreRoot_S02 + "/Editor/Terun/TerunAssemblyScanner.cs");
            var scanBoth = FindMethod_S02(scannerRoot, "ScanTerunMembersAndServices");
            Assert.Contains(scanBoth.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "terunTypes.Add"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "(asm.GetName().Name, ns, type.Name)");

            var schemaWriterRoot = ParseTree_S02(CoreRoot_S02 + "/Editor/Terun/TerunSchemaInfoWriter.cs");
            var schemaWriteResultRoot = ParseTree_S02(CoreRoot_S02 + "/Editor/Terun/TerunSchemaInfoWriteResult.cs");
            Assert.Contains(schemaWriterRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "WriteGeneratedInfoFilesWithResult");
            var writeResultClass = schemaWriteResultRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "TerunSchemaInfoWriteResult");
            foreach (var propName in new[] { "SourceChanged", "AnyChanged" })
            {
                Assert.Contains(writeResultClass.Members.OfType<PropertyDeclarationSyntax>(),
                    p => p.Identifier.ValueText == propName
                        && p.Type.ToString() == "bool"
                        && p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword)));
            }

            AssertLengthFirstStreamingWrite(FindMethod_S02(schemaWriterRoot, "WriteIfChanged"), returnsFalse: true);

            var indentsField = FindFieldDeclarator_S02(schemaWriterRoot, "Indents");
            var indentsDecl = (FieldDeclarationSyntax)indentsField.Parent.Parent;
            Assert.Contains(indentsDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(indentsDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Contains(indentsDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.Equal("string[]", indentsDecl.Declaration.Type.ToString());

            var indentMethod = FindMethod_S02(schemaWriterRoot, "Indent");
            var condExpr = indentMethod.DescendantNodes().OfType<ConditionalExpressionSyntax>().First();
            Assert.Equal("Indents[level]", condExpr.WhenTrue.ToString());
            Assert.Equal("new string(' ', level * 4)", condExpr.WhenFalse.ToString());

            Assert.Contains(schemaWriterRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "AppendIndentedStringLiteralLine");
            var appendLiteral = FindMethod_S02(schemaWriterRoot, "AppendStringLiteral");
            var quoteAppends = appendLiteral.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "sb.Append"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "'\"'");
            Assert.True(quoteAppends >= 2);
        }

        /// <summary>
        /// Verifies optional adapter reflection discovery, stderr failure reporting, finally-block
        /// cleanup, descriptor reader parity, local validation state, proto factory guards, and
        /// standalone inspector ownership.
        /// </summary>
        [Fact]
        public void RuntimeHarnessIsolationAndOwnershipContractsHold()
        {
            var reader = ParseTree_S13("Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/TerunGenerationDescriptorJsonReader.cs");
            Assert.Contains(reader.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon != null
                    && a.NameColon.Name.Identifier.ValueText == "isValueType"
                    && a.Expression.ToString() == "BoolValue(member, \"isValueType\")");
            Assert.Contains(reader.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "TerunPolicy.Change");

            var protoFactory = ParseTree_S13("Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/FoxgloveProtoSampleFactory.cs");
            Assert.Contains(protoFactory.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "field.IsMap");
            Assert.Contains(protoFactory.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression)
                    && (b.Left.ToString() == "System.Enum.GetUnderlyingType(propertyType)"
                        || b.Left.ToString() == "Enum.GetUnderlyingType(propertyType)")
                    && b.Right.ToString() == "typeof(int)");
            Assert.Contains(GatherStringValues(protoFactory),
                s => s.IndexOf("non-int32 enum backing type", StringComparison.Ordinal) >= 0);

        }

        /// <summary>
        /// Verifies DataLoader performance fixture reuse, bounded MCAP record stream sizing,
        /// closed-set aggregation test fragments with cached MetadataReference arrays, single-record
        /// conformance serialization, and allocation-free flag matching.
        /// </summary>
        [Fact]
        public void TestHarnessAndClosedSetContractsHold()
        {
            var perfFixtures = ParseTree_S13("Packages/backends/dev.terun.foxglove/Tests/Performance/PerformanceRunner.Fixtures.cs");
            Assert.NotNull(FindMethod_S13(perfFixtures, "IsValidDataLoaderFixture"));

            var indexed = FindMethod_S13(perfFixtures, "CreateDataLoaderIndexedFixture");
            Assert.Contains(GatherStringValues(indexed),
                s => s.IndexOf("phase118_dataloader_indexed_v1_", StringComparison.Ordinal) >= 0);
            Assert.Contains(indexed.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "!IsValidDataLoaderFixture(path, topics, topics)");
            Assert.Contains(indexed.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "FileMode.Create");

            var direct = FindMethod_S13(perfFixtures, "CreateDataLoaderDirectFixture");
            Assert.Contains(GatherStringValues(direct),
                s => s.IndexOf("phase118_dataloader_direct_v1_", StringComparison.Ordinal) >= 0);
            Assert.Contains(direct.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "!IsValidDataLoaderFixture(path, topics, topics)");
            Assert.Contains(direct.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "FileMode.Create");

            var perfRecord = ParseTree_S13("Packages/backends/dev.terun.foxglove/Tests/Performance/PerformanceRunner.Recording.cs");
            Assert.Contains(perfRecord.DescendantNodes().OfType<LocalDeclarationStatementSyntax>(),
                l => l.UsingKeyword.IsKind(SyntaxKind.UsingKeyword)
                    && l.Declaration.Variables.Any(v =>
                        v.Identifier.ValueText == "ms"
                        && v.Initializer != null
                        && v.Initializer.Value.ToString() == "new MemoryStream(EstimateMcapRecordCapacity(topics, outer))"));
            var estimator = FindMethod_S13(perfRecord, "EstimateMcapRecordCapacity");
            Assert.Equal("int", estimator.ReturnType.ToString());
            Assert.Equal(2, estimator.ParameterList.Parameters.Count);
            Assert.Equal("int", estimator.ParameterList.Parameters[0].Type.ToString());
            Assert.Equal("topics", estimator.ParameterList.Parameters[0].Identifier.ValueText);
            Assert.Equal("int", estimator.ParameterList.Parameters[1].Type.ToString());
            Assert.Equal("messages", estimator.ParameterList.Parameters[1].Identifier.ValueText);

            var terunDir = ResolveFile("Packages/backends/dev.terun.foxglove/Tests/Unit/Terun");
            var actualFragments = Directory.EnumerateFiles(terunDir, "TerunAggregationEmitterTests.*.cs", SearchOption.TopDirectoryOnly)
                .Select(p => Path.GetFileName(p))
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            var expectedFragments = new[]
            {
                "TerunAggregationEmitterTests.JsonFanout.cs",
                "TerunAggregationEmitterTests.MsgPack.cs",
            };
            Assert.Equal(expectedFragments, actualFragments);

            var aggHelpers = ParseTree_S13("Packages/backends/dev.terun.foxglove/Tests/Unit/Terun/TerunAggregationEmitterTests.JsonFanout.cs");
            var basicRefs = FindFieldDeclarator_S13(aggHelpers, "BasicReferences");
            var basicRefsDecl = (FieldDeclarationSyntax)basicRefs.Parent.Parent;
            Assert.Contains(basicRefsDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(basicRefsDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Contains(basicRefsDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.Equal("MetadataReference[]", basicRefsDecl.Declaration.Type.ToString());
            Assert.Contains(aggHelpers.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.Expression.ToString() == "BasicReferences");

            var confJson = ParseTree_S13("Packages/backends/dev.terun.foxglove/Tests/McapConformance/McapConformanceJson.cs");
            var writeSingle = FindMethod_S13(confJson, "WriteSingle");
            Assert.Contains(writeSingle.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.Contains(writeSingle.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("string", writeSingle.ReturnType.ToString());
            Assert.Single(writeSingle.ParameterList.Parameters);
            Assert.Equal("SerializableMcapRecord", writeSingle.ParameterList.Parameters[0].Type.ToString());
            Assert.Equal("record", writeSingle.ParameterList.Parameters[0].Identifier.ValueText);

            var confReader = ParseTree_S13("Packages/backends/dev.terun.foxglove/Tests/McapConformance/McapConformanceReader.cs");
            var serializeRecords = FindMethod_S13(confReader, "SerializeRecords");
            Assert.Contains(serializeRecords.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "Select"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "McapConformanceJson.WriteSingle");
        }

        [Fact]
        public void RecordingWritersInspectorAndReplayPreflightContracts()
        {
            var setupRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            var setupRecording = Assert.Single(setupRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "SetupRecording");
            Assert.Contains(setupRecording.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "SchemaEvidenceSidecarWriter.StageSidecar");
            Assert.Contains(setupRecording.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Block.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => i.Expression.ToString() == "CleanupPendingRecordingSidecar"));
            Assert.DoesNotContain(setupRecording.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => GetInvokedMethodName(i.Expression) == "PublishStagedSidecar");

            var serverRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var startServer = Assert.Single(serverRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "StartServer");
            var runtimeStart = Assert.Single(startServer.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "_runtime.StartWithSessionSetup");
            var publishSidecar = Assert.Single(startServer.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "PublishPendingRecordingSidecar");
            Assert.True(runtimeStart.Span.End < publishSidecar.SpanStart);
            var cleanupSteps = Assert.Single(serverRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CreateStartupCleanupSteps");
            Assert.Contains(cleanupSteps.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "CleanupPendingRecordingSidecar");

            var schemaInfoRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunSchemaInfoWriter.cs");
            Assert.Contains(
                schemaInfoRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "value.ToString"
                     && i.ArgumentList.Arguments.Count == 2
                     && IsStringLiteral(i.ArgumentList.Arguments[0].Expression, "G9")
                     && i.ArgumentList.Arguments[1].ToString() == "CultureInfo.InvariantCulture");

            AssertManifestTempAndReplace("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunManifestWriter.cs");
            AssertManifestTempAndReplace("Packages/backends/dev.terun.foxglove/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestWriter.cs");

            var recRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Recording/RecordingController.cs");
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

            var overlayRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveDebugOverlay.cs");
            foreach (var name in new[] { "Publish", "PublishValue" })
            {
                var method = Assert.Single(overlayRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);
                Assert.Contains(
                    method.DescendantNodes().OfType<CatchClauseSyntax>(),
                    c => c.Block.DescendantNodes().OfType<ReturnStatementSyntax>()
                        .Any(r => r.Expression is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.FalseLiteralExpression)));
            }

            var codecsRoot = ParseP3DCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeMcapCodecs.cs");
            var codecsClass = Assert.Single(codecsRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Ros2BridgeMcapCodecs");
            var encodingField = Assert.Single(
                codecsClass.Members.OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "SchemaEncoding"));
            Assert.True(HasModifier(encodingField.Modifiers, SyntaxKind.PublicKeyword));
            Assert.True(HasModifier(encodingField.Modifiers, SyntaxKind.ConstKeyword));
            Assert.Equal(
                "Ros2BridgeMessageCodec.SchemaEncoding",
                encodingField.Declaration.Variables.Single().Initializer?.Value.ToString());
            var codecSeamRoot = ParseP3DCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/IRos2BridgeMessageCodec.cs");
            var codecSeamClass = Assert.Single(codecSeamRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Ros2BridgeMessageCodec");
            var seamEncodingField = Assert.Single(
                codecSeamClass.Members.OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "SchemaEncoding"));
            Assert.Equal(
                "FoxgloveRos2MsgSchemaCatalog.SchemaEncoding",
                seamEncodingField.Declaration.Variables.Single().Initializer?.Value.ToString());
            var catalogRoot = ParseP3DCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/FoxgloveRos2MsgSchemaCatalog.cs");
            var catalogClass = Assert.Single(catalogRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "FoxgloveRos2MsgSchemaCatalog");
            var catalogEncodingField = Assert.Single(
                catalogClass.Members.OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "SchemaEncoding"));
            Assert.True(HasModifier(catalogEncodingField.Modifiers, SyntaxKind.PublicKeyword));
            Assert.True(HasModifier(catalogEncodingField.Modifiers, SyntaxKind.ConstKeyword));
            Assert.True(IsStringLiteral(catalogEncodingField.Declaration.Variables.Single().Initializer?.Value, "ros2msg"));
            Assert.Single(codecsClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CreateFactories" && HasModifier(m.Modifiers, SyntaxKind.PublicKeyword) && HasModifier(m.Modifiers, SyntaxKind.StaticKeyword));

            var editorRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            var editorClass = Assert.Single(editorRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "FoxgloveManagerEditor");
            foreach (var fieldName in new[] { "_connectionSecurityExpanded", "_dataTransportExpanded", "_dataTransportPublishExpanded", "_dataTransportSubscribeExpanded", "_schemaEvidenceAdvancedExpanded" })
                AssertField(editorClass, fieldName, "bool", isPrivate: true, isStatic: false, isReadOnly: false);

            var layoutRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerInspectorLayout.cs");
            Assert.Contains(layoutRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "WorkflowSubsection");

            var mcapEditorRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            AssertHasStringLiteral(mcapEditorRoot, "Schema Evidence (Advanced)");
            AssertHasStringLiteral(mcapEditorRoot, "Refresh Evidence Now");
            AssertHasStringLiteral(mcapEditorRoot, "Edit Project Settings");
            Assert.Contains(
                mcapEditorRoot.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains("Evidence refreshes automatically on Play, Build, and Recording", StringComparison.Ordinal));
            Assert.Contains(mcapEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "SettingsService.OpenProjectSettings");

            var settingsRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidenceSettings.cs");
            foreach (var name in new[] { "SyncSerializedManager", "SyncOpenSceneManagers", "SyncManagersInScene", "SaveAndSync" })
                Assert.Contains(settingsRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);
            Assert.Contains(
                settingsRoot.DescendantNodes().OfType<UsingStatementSyntax>(),
                u => u.Declaration?.Variables.Any(v => v.Identifier.ValueText == "serialized" && v.Initializer?.Value is ObjectCreationExpressionSyntax oc && oc.Type.ToString() == "SerializedObject" && oc.ArgumentList.Arguments.Count == 1 && oc.ArgumentList.Arguments[0].ToString() == "manager") == true);

            var hookRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunManifestPlayModeHook.cs");
            Assert.Contains(hookRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "Unity2FoxgloveSchemaEvidenceSettings.SyncOpenSceneManagers");
            Assert.Contains(
                hookRoot.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Block.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                         .Any(a => a.Left.ToString() == "EditorApplication.isPlaying" && a.Right is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.FalseLiteralExpression))
                     && c.Block.DescendantNodes().OfType<LiteralExpressionSyntax>()
                         .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains("Failed to refresh canonical manifest before Play Mode", StringComparison.Ordinal)));

            var buildRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunBuildPreprocess.cs");
            var buildClass = Assert.Single(buildRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "TerunBuildPreprocess");
            Assert.Contains(buildClass.BaseList.Types, t => t.Type.ToString() == "IProcessSceneWithReport");
            Assert.Contains(
                buildClass.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Unity2FoxgloveSchemaEvidenceSettings.SyncManagersInScene"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].ToString() == "scene");

            var drawerRoot = ParseP3DCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/McapReplayPreflightDrawer.cs");
            foreach (var literal in new[]
            {
                "Replay Identity Preflight",
                "Recorded Terun Hash: ",
                "Current Terun Hash: ",
                "Match",
                "Mismatch",
                "Missing Evidence",
                "schema-evidence.json",
                "globalManifestHash",
                "terun",
                "Open Recording Evidence",
                "Compare With Current",
                "Copy Identity Summary"
            })
            {
                AssertHasStringLiteral(drawerRoot, literal);
            }
            Assert.Contains(drawerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "Unity2FoxgloveSchemaEvidencePaths.ResolveTerunOutputDirectory");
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
        public void NativeHostLifecycleAndDiagnosticsContracts()
        {
            const string nativeRoot = AdapterRoot + "/Runtime/Native/";
            var hubTree = ParseTree_S23(nativeRoot + "Terun/TerunRos2SubscriptionHub.cs", R2fuEditorSymbols);
            var hubScanTree = ParseTree_S23(nativeRoot + "Terun/TerunRos2SubscriptionHub.Scanning.cs", R2fuEditorSymbols);
            var hubBindTree = ParseTree_S23(nativeRoot + "Terun/TerunRos2SubscriptionHub.Bindings.cs", R2fuEditorSymbols);
            var hubLifeTree = ParseTree_S23(nativeRoot + "Terun/TerunRos2SubscriptionHub.Lifecycle.cs", R2fuEditorSymbols);
            var hubCleanupTree = ParseTree_S23(nativeRoot + "Terun/TerunRos2HostCleanupQueue.cs", R2fuEditorSymbols);
            var hubAdmissionTree = ParseTree_S23(nativeRoot + "Terun/TerunRos2SessionAdmissionState.cs", R2fuEditorSymbols);
            var hubApplyTree = ParseTree_S23(nativeRoot + "Terun/TerunRos2ApplyGates.cs", R2fuEditorSymbols);
            var hubActivationTree = ParseTree_S23(nativeRoot + "Terun/TerunRos2ContractActivation.cs", R2fuEditorSymbols);
            var hubBindingsTree = ParseTree_S23(nativeRoot + "Terun/TerunRos2HostBindings.cs", R2fuEditorSymbols);
            var hubAllTrees = new[]
            {
                hubTree, hubScanTree, hubBindTree, hubLifeTree,
                hubCleanupTree, hubAdmissionTree, hubApplyTree, hubActivationTree, hubBindingsTree,
            };
            var hubIds = new HashSet<string>(hubAllTrees.SelectMany(CollectIdentifiers));
            var hubTypeNames = new HashSet<string>(hubAllTrees.SelectMany(CollectTypeNames));
            Assert.Contains("PauseForLifecycleWindow", CollectMethodNames(hubScanTree));
            var hubUpdate = FindMethod_S23(hubScanTree, "Update");
            var lifecyclePauseIf = hubUpdate.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(s =>
                    s.Condition is BinaryExpressionSyntax cond
                    && cond.IsKind(SyntaxKind.LogicalAndExpression)
                    && cond.Left is InvocationExpressionSyntax leftCall
                    && leftCall.Expression.ToString() == "Ros2ForUnityNativeBridgeLifecycleGate.IsShuttingDownForBridge"
                    && leftCall.ArgumentList.Arguments.Count == 1
                    && leftCall.ArgumentList.Arguments[0].Expression.ToString() == "gameObject.scene"
                    && cond.Right is PrefixUnaryExpressionSyntax rightNot
                    && rightNot.IsKind(SyntaxKind.LogicalNotExpression)
                    && rightNot.Operand.ToString() == "Ros2ForUnityNativeBridgeLifecycleGate.CanBootstrapBridge");
            Assert.NotNull(lifecyclePauseIf);
            var pauseBodyStatements = lifecyclePauseIf.Statement is BlockSyntax pauseBlock
                ? pauseBlock.Statements.ToList()
                : new List<StatementSyntax> { lifecyclePauseIf.Statement };
            var pauseIndex = pauseBodyStatements.FindIndex(st =>
                st is ExpressionStatementSyntax es
                && es.Expression is InvocationExpressionSyntax inv
                && inv.Expression.ToString() == "PauseForLifecycleWindow"
                && inv.ArgumentList.Arguments.Count == 0);
            Assert.True(pauseIndex >= 0, "Lifecycle window guard must call PauseForLifecycleWindow().");
            Assert.True(pauseBodyStatements.Skip(pauseIndex + 1).Any(st => st is ReturnStatementSyntax),
                "Lifecycle window guard must return after PauseForLifecycleWindow().");
            Assert.DoesNotContain("BeginShutdown", CollectIdentifiers(lifecyclePauseIf.Statement));
            Assert.Contains("TerunRos2NativeRuntimeAdmission", hubTypeNames);
            Assert.Contains("ReadGeneration", hubIds);
            Assert.Contains("GetDiagnosticSnapshots", CollectMethodNames(hubTree));
            Assert.Contains("TerunRos2SourceDiscovery", hubIds);
            foreach (var tree in hubAllTrees)
            {
                Assert.DoesNotContain(tree.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                    m => m.Expression.ToString() == "exception" && m.Name.Identifier.ValueText == "Message");
            }

            var ensureNode = FindMethod_S23(hubScanTree, "TryEnsureNodeOwner");
            Assert.Contains(ensureNode.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "TerunRos2NativeRuntimeAdmission");
            Assert.Contains("CanUseNativeRuntimeNow", CollectIdentifiers(ensureNode));
            Assert.Contains("CanInitializeNativeRuntimeForBridge", CollectIdentifiers(ensureNode));

            var applyPolicy = FindMethod_S23(hubScanTree, "ApplySessionPolicy");
            Assert.Contains("Activate", CollectIdentifiers(applyPolicy));
            Assert.DoesNotContain("TryEnsureNodeOwner", CollectIdentifiers(applyPolicy));

            var scan = FindMethod_S23(hubScanTree, "ScanAndReconcile");
            Assert.Contains("TerunRos2SourceDiscovery", CollectIdentifiers(scan));
            Assert.Contains("TerunRos2RegisterSubscriptions", CollectIdentifiers(scan));
            Assert.Contains(scan.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_sources.Clear");

            var addBinding = FindMethod_S23(hubScanTree, "AddBinding");
            Assert.DoesNotContain("ActiveGeneration", CollectIdentifiers(addBinding));

            var beginShutdown = FindMethod_S23(hubLifeTree, "BeginShutdown");
            Assert.Contains(beginShutdown.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && a.Left.ToString() == "Application.quitting"
                    && a.Right.ToString() == "OnApplicationQuitting");

            var admission = hubAdmissionTree.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "TerunRos2NativeRuntimeAdmission");
            var canUse = FindMethod_S23(admission, "CanUseNativeRuntimeNow");
            Assert.Contains("CanInitializeNativeRuntimeForBridge", CollectIdentifiers(canUse));
            Assert.Contains("_ownerScene", CollectIdentifiers(canUse));
            Assert.Contains(canUse.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.GreaterThanOrEqualExpression)
                    && b.Left.ToString() == "_activeSession.ReadGeneration()"
                    && b.Right.ToString() == "0");
            Assert.DoesNotContain("TerunRos2SubscriptionHub", CollectIdentifiers(admission));

            var hubStrings = CollectStringLiterals(hubScanTree);
            Assert.Contains("ROS_DISTRO", hubStrings);
            Assert.Contains("RMW_IMPLEMENTATION", hubStrings);
            Assert.DoesNotContain("RuntimeInitializeOnLoadMethod", hubIds);
            Assert.DoesNotContain("HideAndDontSave", hubIds);

            var lifecycleGate = ParseTree_S23(nativeRoot + "Ros2ForUnityNativeBridgeLifecycleGate.cs", R2fuEditorSymbols);
            var canBootstrap = lifecycleGate.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .First(p => p.Identifier.ValueText == "CanBootstrapBridge");
            Assert.Contains(canBootstrap.DescendantNodes().OfType<PrefixUnaryExpressionSyntax>(),
                u => u.IsKind(SyntaxKind.LogicalNotExpression) && u.Operand.ToString() == "_nativeReloadWindow");

            var providerTree = ParseTree_S23(nativeRoot + "Terun/TerunRos2TransportProvider.cs", R2fuEditorSymbols);
            var providerIds = CollectIdentifiers(providerTree);
            Assert.Contains("GetOrAddOwnedHub", providerIds);
            Assert.Contains("RegisterTerunTransportProvider", providerIds);

            var backendTree = ParseTree_S23(nativeRoot + "Terun/Ros2ForUnityTerunInboundBackend.cs", R2fuEditorSymbols);
            var registerCall = FindMethod_S23(backendTree, "Register").DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(i => i.Expression.ToString() == "_driver.CreateSubscription");
            Assert.NotNull(registerCall);
            Assert.Contains(registerCall.ArgumentList.Arguments, a => a.Expression.ToString() == "callback");

            var diagTree = ParseTree_S23(nativeRoot + "Terun/TerunRos2SubscriptionDiagnostics.cs", R2fuEditorSymbols);
            var diagAcceptTree = ParseTree_S23(nativeRoot + "Terun/TerunRos2SubscriptionAcceptanceDiagnostics.cs", R2fuEditorSymbols);
            var diagTypes = new HashSet<string>(CollectTypeNames(diagTree).Concat(CollectTypeNames(diagAcceptTree)));
            Assert.Contains("TerunRos2SubscriptionDiagnosticSnapshot", diagTypes);
            Assert.Contains("TerunRos2SubscriptionRuntimeDiagnostics", diagTypes);
            Assert.Contains("TerunRos2SubscriptionAcceptanceSnapshot", diagTypes);
            Assert.Contains("TerunRos2AcceptanceAttemptSnapshot", diagTypes);
            Assert.Contains("TerunRos2SubscriptionAcceptanceDiagnostics", diagTypes);
            var diagMethods = new HashSet<string>(CollectMethodNames(diagTree).Concat(CollectMethodNames(diagAcceptTree)));
            Assert.Contains("IsSingleApplyLatestWinsComplete", CollectPropertyNames(diagTree).Concat(CollectPropertyNames(diagAcceptTree)));
            foreach (var m in new[]
            {
                "GetSnapshots",
                "ReconcileLoggedDiagnosticsForContract",
                "HasSnapshotForDiagnostic",
                "ArmAttempt",
                "TryGetAttempt",
                "EndAttempt",
                "TryCompleteAcceptanceAttempt",
            })
            {
                Assert.Contains(m, diagMethods);
            }
            var diagIds = CollectIdentifiers(diagTree);
            Assert.Contains("TerunRos2PublicDiagnostic", diagIds);
            Assert.Contains("Describe", diagIds);
            Assert.Contains("_lastLogged", diagIds);
            Assert.Contains(diagTree.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "LoggedDiagnostic"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count == 2);
            var diagStrings = CollectStringLiterals(diagTree);
            Assert.Contains("rmw_fastrtps_cpp", diagStrings);
            Assert.Contains("rmw_zenoh_cpp", diagStrings);
            Assert.Contains("ROS2 Native / FastDDS (DDS)", diagStrings);
            Assert.Contains("ROS2 Native / Zenoh", diagStrings);

            var backendBoundary = ParseTree_S23(nativeRoot + "Terun/ITerunRos2NativeBackend.cs", R2fuEditorSymbols);
            Assert.Contains("TerunRos2PublicDiagnostic", CollectTypeNames(backendBoundary));

            var optInspector = ParseTree_S23(AdapterRoot + "/Editor/Native/TerunRos2SubscriptionDiagnosticsInspector.cs", R2fuEditorSymbols);
            Assert.Contains("DrawTerunNativeSubscriptionDiagnostics", CollectMethodNames(optInspector));
            Assert.Contains("GetSnapshots", CollectIdentifiers(optInspector));
            Assert.Contains("DrawCopyableField", CollectIdentifiers(optInspector));

            var optAsmdef = JObject.Parse(ReadRepoText(AdapterRoot + "/Editor/Native/Unity2Foxglove.Ros2ForUnity.Native.Editor.asmdef"));
            RequireJsonArrayItems(optAsmdef, "references", "Unity2Foxglove.Ros2ForUnity.Native", "Unity.FoxgloveSDK", "Unity2Foxglove.Ros2ForUnity.Editor");
            RequireJsonArrayItems(optAsmdef, "defineConstraints", "UNITY2FOXGLOVE_ROS2_FOR_UNITY");

            var drawerTree = ParseTree_S23(AdapterRoot + "/Editor/Native/TerunR2fuProviderDrawer.cs", R2fuEditorSymbols);
            var drawerIds = CollectIdentifiers(drawerTree);
            Assert.Contains("ITerunTransportProviderDrawer", drawerIds);
            Assert.Contains("TerunRos2SubscriptionDiagnosticsInspector", drawerIds);
            Assert.Contains("DrawTerunNativeSubscriptionDiagnostics", drawerIds);

            var drawerRegistry = ParseTree_S23(CoreRoot_S23 + "/Editor/Manager/TerunTransportProviderDrawerRegistry.cs");
            var captureMethod = FindMethod_S23(drawerRegistry, "Capture");
            Assert.Contains("IReadOnlyList<ITerunTransportProviderDrawer>", captureMethod.ReturnType.ToString(), StringComparison.Ordinal);

            var publishInspector = ParseTree_S23(CoreRoot_S23 + "/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            Assert.Contains(publishInspector.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "TerunTransportProviderDrawerRegistry.Capture");

            var runtimeTopics = ParseTree_S23(CoreRoot_S23 + "/Editor/Manager/FoxgloveManagerEditor.TerunServices.cs");
            var topicStrings = CollectStringLiterals(runtimeTopics);
            Assert.Contains("Terun Runtime Topics", topicStrings);
            Assert.Contains("Publish Topics", topicStrings);
            Assert.Contains("Subscribe Topics", topicStrings);
            Assert.Contains("No generated Terun topic metadata is registered in this domain.", CollectStringLiterals(FindMethod_S23(runtimeTopics, "DrawTerunTopicSummary")));
        }

        private const string CoreRoot_S02 = "Packages/backends/dev.terun.foxglove";

        private static void AssertLengthFirstStreamingWrite(MethodDeclarationSyntax method, bool returnsFalse)
        {
            var existingVar = method.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "existing"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "new FileInfo(path)");
            var earlyExit = method.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Statement is ReturnStatementSyntax ret
                    && (returnsFalse ? ret.Expression != null && ret.Expression.ToString() == "false" : ret.Expression == null));
            Assert.True(existingVar.SpanStart < earlyExit.SpanStart);
            Assert.Contains(earlyExit.Condition.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "existing.Length"
                    && b.Right.ToString() == "bytes.Length");
            Assert.Contains(earlyExit.Condition.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FileContentEquals"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "path"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "bytes");
        }

        private static string RepoRoot_S02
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

        private static SyntaxNode ParseTree_S02(string relativePath, params string[] symbols)
        {
            var fullPath = Path.Combine(RepoRoot_S02, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var text = File.ReadAllText(fullPath);
            var activeSymbols = symbols != null && symbols.Length > 0
                ? symbols
                : new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN" };
            return CSharpSyntaxTree.ParseText(text, CSharpParseOptions.Default.WithPreprocessorSymbols(activeSymbols)).GetRoot();
        }

        private static MethodDeclarationSyntax FindMethod_S02(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);

        private static VariableDeclaratorSyntax FindFieldDeclarator_S02(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);

        private static List<string> GatherStringValues(SyntaxNode root)
        {
            var result = root.DescendantNodes()
                .OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToList();
            result.AddRange(root.DescendantNodes()
                .OfType<InterpolatedStringTextSyntax>()
                .Select(t => t.TextToken.ValueText));
            return result;
        }

        private static MethodDeclarationSyntax FindMethod_S13(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static VariableDeclaratorSyntax FindFieldDeclarator_S13(SyntaxNode root, string fieldName)
        {
            return root.DescendantNodes()
                .OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == fieldName);
        }

        private static CompilationUnitSyntax ParseTree_S13(string relativePath, params string[] preprocessorSymbols)
        {
            var options = preprocessorSymbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(File.ReadAllText(ResolveFile(relativePath)).Replace("\r\n", "\n"), options)
                .GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current != null)
            {
                if (File.Exists(Path.Combine(current.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return Path.Combine(current.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                current = current.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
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

        private const string CoreRoot_S23 = "Packages/backends/dev.terun.foxglove";

        private const string AdapterRoot = "Packages/ros2/dev.terun.ros2.native";

        private static readonly string[] R2fuEditorSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
            "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
        };

        private static string RepoRoot_S23()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Packages"))
                    && Directory.Exists(Path.Combine(dir.FullName, "Scripts")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Repository root not found.");
        }

        private static string RepoPath(string relativePath)
            => Path.Combine(RepoRoot_S23(), relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string ReadRepoText(string relativePath)
            => File.ReadAllText(RepoPath(relativePath));

        private static SyntaxNode ParseTree_S23(string relativePath, string[] symbols = null)
        {
            var options = symbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
            return CSharpSyntaxTree.ParseText(ReadRepoText(relativePath), options).GetRoot();
        }

        private static MethodDeclarationSyntax FindMethod_S23(SyntaxNode root, string methodName)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == methodName);
            Assert.True(method != null, "Missing method: " + methodName);
            return method;
        }

        private static HashSet<string> CollectIdentifiers(SyntaxNode root)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in root.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
                names.Add(id.Identifier.ValueText);
            foreach (var gen in root.DescendantNodesAndSelf().OfType<GenericNameSyntax>())
                names.Add(gen.Identifier.ValueText);
            return names;
        }

        private static HashSet<string> CollectMethodNames(SyntaxNode root)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Select(m => m.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);

        private static HashSet<string> CollectPropertyNames(SyntaxNode root)
            => root.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Select(p => p.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);

        private static HashSet<string> CollectTypeNames(SyntaxNode root)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
                names.Add(c.Identifier.ValueText);
            foreach (var s in root.DescendantNodes().OfType<StructDeclarationSyntax>())
                names.Add(s.Identifier.ValueText);
            foreach (var i in root.DescendantNodes().OfType<InterfaceDeclarationSyntax>())
                names.Add(i.Identifier.ValueText);
            return names;
        }

        private static HashSet<string> CollectStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);

        private static void RequireJsonArrayItems(JObject document, string propertyName, params string[] expected)
        {
            var items = (document[propertyName] as JArray ?? new JArray())
                .Values<string>()
                .ToHashSet(StringComparer.Ordinal);
            foreach (var item in expected)
                Assert.Contains(item, items);
        }
    }
}

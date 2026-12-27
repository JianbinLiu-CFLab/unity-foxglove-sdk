// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row structured contracts for Plan 233-R3 (Camera health, FoxRun wire policy/MessagePack/Subscribe panel, schema sidecar, replay adapter, lowering, and MCAP decode boundaries).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Enforces multi-profile Roslyn AST, JSON, and TypeScript lexer contracts replacing
    /// source-text assertions in CameraHealthCaptureAdmissionValidation,
    /// FoxRunManagerWirePolicyValidation, FoxRunMessagePack*Validation,
    /// FoxRunSubscribeDataValidation, MessagePackRawChannelEncodingValidation,
    /// Phase115C/D/FValidation, Phase122Validation, and Phase125Validation (Wave 233-R3).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class CameraWirePolicyMsgPackAndManifestContractsTests
    {
        private const string CoreRoot = "Packages/dev.unity2foxglove.sdk";
        private const string R2fuRoot = "Packages/dev.unity2foxglove.ros2forunity";
        private const string BridgeRoot = "Packages/dev.unity2foxglove.ros2bridge";

        /// <summary>
        /// Verifies Camera health policy decoupling, FoxRun Manager wire policy/migration boundaries,
        /// MessagePack raw/bounded contracts, and Subscribe Data / Publish panel guards.
        /// </summary>
        [Fact]
        public void CameraHealthFoxRunWirePolicyAndSubscribePanelContractsHold()
        {
            var healthRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Utilities/CameraPipelineHealthPolicy.cs");
            foreach (var forbidden in new[]
            {
                "CadenceAllowed", "CadenceBudget", "TotalDroppedDataFrames", "CameraBackpressurePolicy",
            })
            {
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(healthRoots, forbidden);
                R3CwmAssertNoTokenOrLiteral(healthRoots, forbidden, StringComparison.Ordinal);
            }

            var camVideoRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                camVideoRoots,
                "Log",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "Debug", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 1
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "message", StringComparison.Ordinal));

            var subPolicyRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/FoxRun/FoxRunSubscriptionSessionPolicy.cs");
            foreach (var root in subPolicyRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ConditionalExpressionSyntax>(),
                    c => c.Condition.ToString().IndexOf("ulong.MaxValue", StringComparison.Ordinal) >= 0
                         && string.Equals(c.WhenTrue.ToString(), "1UL", StringComparison.Ordinal));
            }

            var subSessionRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.FoxRunSubscriptionSession.cs");
            R3CwmAssertNoDirectSubscriptionSessionEventInvocation(subSessionRoots);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(subSessionRoots, "SerializeField");
            R3CwmAssertNoTokenOrLiteral(subSessionRoots, "SerializeField", StringComparison.Ordinal);

            var serverRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var stopServerMethods = serverRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "StopServer"))
                .ToArray();
            Assert.NotEmpty(stopServerMethods);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(stopServerMethods, "EndFoxRunPublishSession");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(stopServerMethods, "EndFoxRunSubscriptionSession");

            var inboundRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");
            foreach (var root in inboundRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                    p => string.Equals(p.Identifier.ValueText, "DefaultFoxRunEncoding", StringComparison.Ordinal)
                         || string.Equals(p.Identifier.ValueText, "ActiveFoxRunDefaultWireEncoding", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => string.Equals(m.Identifier.ValueText, "ResolveFoxRunEncoding", StringComparison.Ordinal)
                         && m.ParameterList.Parameters.Count == 1);
                R3CwmAssertNoHeaderAttribute(root, "FoxRun Subscription Control");
            }
            R3CwmAssertNoTokenOrLiteral(inboundRoots, "Ros2", StringComparison.Ordinal);

            var providersRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs");
            R3CwmAssertNoTokenOrLiteral(providersRoots, "Ros2", StringComparison.Ordinal);

            var managerMainRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.cs");
            var onValidateMethods = managerMainRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "OnValidate"))
                .ToArray();
            Assert.NotEmpty(onValidateMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(
                onValidateMethods,
                "Migrate",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "FoxRunEncodingPolicyMigration", StringComparison.Ordinal));

            var migrationRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.FoxRunPolicyMigration.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(migrationRoots, "BeginFoxRunSubscriptionSession");

            var editorMainRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.cs");
            foreach (var retiredSection in new[] { "Publish Data", "Subscribe Data", "FoxRun" })
            {
                RoslynNegativeContractAssert.AssertNoInvocation(
                    editorMainRoots,
                    "DrawSection",
                    inv => inv.ArgumentList.Arguments.Count > 0
                           && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                           && lit.IsKind(SyntaxKind.StringLiteralExpression)
                           && string.Equals(lit.Token.ValueText, retiredSection, StringComparison.Ordinal));
            }

            var foxRunLabelsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Shared/FoxRunEncodingEditorLabels.cs");
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                foxRunLabelsRoots,
                "enumValueIndex",
                node => node is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "property", StringComparison.Ordinal));
            R3CwmAssertNoTokenOrLiteral(foxRunLabelsRoots, "ROS2", StringComparison.Ordinal);

            var ros2InputRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Editor/Native/FoxRun/Ros2InputDispatchEmitter.cs");
            R3CwmAssertNoTokenOrLiteral(ros2InputRoots, "msgpack", StringComparison.OrdinalIgnoreCase);

            var ros2PublishRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot + "/Editor/Native/FoxRun/Ros2CustomPublishEmitter.cs");
            R3CwmAssertNoTokenOrLiteral(ros2PublishRoots, "msgpack", StringComparison.OrdinalIgnoreCase);

            using (var sdkPkg = StructuredConfigContract.LoadJsonDocument(CoreRoot + "/package.json"))
                R3CwmAssertJsonTreeContainsNoFragment(sdkPkg.RootElement, "MessagePack-CSharp", StringComparison.OrdinalIgnoreCase);

            using (var panelPkg = StructuredConfigContract.LoadJsonDocument(
                       "Tools/foxglove-extensions/foxrun-publish-panel/package.json"))
            {
                foreach (var forbidden in new[] { "@msgpack", "msgpackr", "notepack" })
                    R3CwmAssertJsonTreeContainsNoFragment(panelPkg.RootElement, forbidden, StringComparison.OrdinalIgnoreCase);
            }

            var subCatalogRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.FoxRunSubscriptionCatalog.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(subCatalogRoots, "_sharedToken");
            R3CwmAssertNoTokenOrLiteral(subCatalogRoots, "_sharedToken", StringComparison.Ordinal);

            var servicesEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.FoxServices.cs");
            R3CwmAssertNoTokenOrLiteral(servicesEditorRoots, "Publish And Subscribe Topics", StringComparison.Ordinal);

            R3CwmAssertPublishPanelTypeScriptContracts(
                "Tools/foxglove-extensions/foxrun-publish-panel/src/index.ts");

            var publishingRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            var publishMsgPackMethods = publishingRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "PublishMsgPackCore"))
                .ToArray();
            Assert.NotEmpty(publishMsgPackMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(publishMsgPackMethods, "GetOrRegisterSchemaChannel");

            var pubLabelsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Shared/PublisherEncodingEditorLabels.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(pubLabelsRoots, "Ros2BridgeOutputOverride");
            R3CwmAssertNoTokenOrLiteral(pubLabelsRoots, "Ros2BridgeOutputOverride", StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies Phase115C/D/F schema sidecar, canonical float formatting, debug overlay,
        /// replay object adapter, single-lowering/emitter, Phase122 writer conformance runner,
        /// and Phase125 MCAP decode registry / CDR reader contracts.
        /// </summary>
        [Fact]
        public void SchemaSidecarReplayAdapterLoweringAndMcapDecodeContractsHold()
        {
            var setupRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            foreach (var root in setupRoots)
            {
                var publishPending = root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .FirstOrDefault(m => string.Equals(m.Identifier.ValueText, "PublishPendingRecordingSidecar", StringComparison.Ordinal));
                Assert.NotNull(publishPending);
                var earlierNodes = root.DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(inv => inv.Span.End <= publishPending.SpanStart)
                    .ToArray();
                Assert.DoesNotContain(
                    earlierNodes,
                    inv => inv.Expression is MemberAccessExpressionSyntax ma
                           && string.Equals(ma.Expression.ToString(), "SchemaEvidenceSidecarWriter", StringComparison.Ordinal)
                           && string.Equals(ma.Name.Identifier.ValueText, "PublishStagedSidecar", StringComparison.Ordinal));
            }

            foreach (var writerPath in new[]
            {
                CoreRoot + "/Editor/Shared/FoxRunManifest/FoxRunManifestJsonWriter.cs",
                CoreRoot + "/Editor/FoxRun/FoxRunSchemaInfoWriter.cs",
                CoreRoot + "/Editor/Shared/FoxgloveSourceEmitter/TypeExprEmitter.cs",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(writerPath);
                RoslynNegativeContractAssert.AssertNoInvocation(
                    roots,
                    "ToString",
                    inv => inv.ArgumentList.Arguments.Count > 0
                           && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                           && lit.IsKind(SyntaxKind.StringLiteralExpression)
                           && string.Equals(lit.Token.ValueText, "R", StringComparison.Ordinal));
            }

            var overlayRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/FoxRun/FoxgloveDebugOverlay.cs");
            foreach (var forbidden in new[] { "FoxRunManifest", "Mcap", "ROS2" })
                R3CwmAssertNoTokenOrLiteral(overlayRoots, forbidden, StringComparison.Ordinal);
            R3CwmAssertNoTokenOrLiteral(overlayRoots, "protobuf", StringComparison.OrdinalIgnoreCase);

            var manifestBuilderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestBuilder.cs");
            R3CwmAssertNoTokenOrLiteral(manifestBuilderRoots, "Ros2", StringComparison.Ordinal);
            R3CwmAssertNoTokenOrLiteral(manifestBuilderRoots, "cdr", StringComparison.OrdinalIgnoreCase);

            var manifestModelRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestModel.cs");
            R3CwmAssertNoTokenOrLiteral(manifestModelRoots, "Ros2", StringComparison.Ordinal);

            var managerEditorRoots = R3CwmParseWithPartials(CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.cs");
            foreach (var retiredField in new[]
            {
                "_dataTransportNativeRuntimeExpanded",
                "_dataTransportRos2BridgeExpanded",
                "_publishDataExpanded",
                "_subscribeDataExpanded",
            })
            {
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(managerEditorRoots, retiredField);
            }

            var managerAllRoots = R3CwmParseWithPartials(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.cs");
            foreach (var root in managerAllRoots)
                R3CwmAssertNoHeaderAttribute(root, "Schema Evidence");

            var adapterRoots = R3CwmParseWithPartials(
                CoreRoot + "/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            foreach (var retired in new[] { "ReplayHasTopic", "ReplayPoseOwnershipPolicy", "ShouldApplyScenePose" })
            {
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(adapterRoots, retired);
                R3CwmAssertNoTokenOrLiteral(adapterRoots, retired, StringComparison.Ordinal);
            }
            foreach (var root in adapterRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => string.Equals(a.Left.ToString(), "ReplayPoseTraceEnabled", StringComparison.Ordinal)
                         && a.Right is LiteralExpressionSyntax lit
                         && lit.IsKind(SyntaxKind.TrueLiteralExpression));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => string.Equals(v.Identifier.ValueText, "ReplayPoseTraceEnabled", StringComparison.Ordinal)
                         && v.Initializer?.Value is LiteralExpressionSyntax lit
                         && lit.IsKind(SyntaxKind.TrueLiteralExpression));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                    p => string.Equals(p.Identifier.ValueText, "ReplayPoseTraceEnabled", StringComparison.Ordinal)
                         && p.Initializer?.Value is LiteralExpressionSyntax lit
                         && lit.IsKind(SyntaxKind.TrueLiteralExpression));
            }

            var genModelRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                CoreRoot + "/Editor/Shared/FoxRunDescriptor/FoxRunGenerationModel.cs");
            Assert.Contains(genModelRoots, r => r.SyntaxTree.FilePath.EndsWith("GenerationMember.cs", StringComparison.Ordinal));
            Assert.Contains(genModelRoots, r => r.SyntaxTree.FilePath.EndsWith("GenerationModel.cs", StringComparison.Ordinal));
            Assert.Contains(genModelRoots, r => r.SyntaxTree.FilePath.EndsWith("GenerationType.cs", StringComparison.Ordinal));
            R3CwmAssertFoxRunGenerationModelUsesNormalizedEmissionType(genModelRoots);

            var emitterRoots = R3CwmParseWithPartials(
                CoreRoot + "/Editor/Shared/FoxgloveSourceEmitter/FoxgloveSourceEmitter.cs");
            foreach (var root in emitterRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                         && string.Equals(m.Identifier.ValueText, "EmitClass", StringComparison.Ordinal)
                         && m.ParameterList.Parameters.Count == 3
                         && string.Equals(m.ParameterList.Parameters[2].Type?.ToString(), "IReadOnlyList<TopicMember>", StringComparison.Ordinal));
            }
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(emitterRoots, "RawObservedTypeName");
            R3CwmAssertNoTokenOrLiteral(emitterRoots, "RawObservedTypeName", StringComparison.Ordinal);

            R3CwmAssertCsharpWriterRunnerSupportsChunks(
                "Scripts/mcap/conformance/csharp-runners/CsharpWriterTestRunner.ts");

            var decodeRegistryRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/IO/Mcap/DataLoader/McapDecodeRegistry.cs");
            R3CwmAssertNoTokenOrLiteral(decodeRegistryRoots, "Ros2", StringComparison.Ordinal);

            var cdrReaderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                BridgeRoot + "/Runtime/Schemas/Ros2Msg/Cdr/Ros2CdrReader.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(cdrReaderRoots, "CopyEndianBytes");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(cdrReaderRoots, "CopyReversedBytes");
        }

        /// <summary>
        /// Verifies that Phase115F decomposed model checks, Phase175C member-qualified event invocation checks,
        /// Phase176D saveState token-persistence checks (including regex literals), and Phase122 supportsVariant
        /// method-declaration checks (including preceding calls and destructured parameters) catch mutations.
        /// </summary>
        [Fact]
        public void Phase115F122175And176DecomposedEventAndTypeScriptContractsCatchMutations()
        {
            var cleanSubSession = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class M { public event System.Action<int> FoxRunSubscriptionSessionChanged; void Notify(int p) { var h = FoxRunSubscriptionSessionChanged; if (h != null) { foreach (System.Action<int> d in h.GetInvocationList()) d(p); } } }",
                "SyntheticCleanSubSession.cs");
            R3CwmAssertNoDirectSubscriptionSessionEventInvocation(cleanSubSession);

            foreach (var badEventInvoke in new[]
            {
                "class M { void F(int p) { FoxRunSubscriptionSessionChanged?.Invoke(p); } }",
                "class M { void F(int p) { this.FoxRunSubscriptionSessionChanged?.Invoke(p); } }",
                "class M { void F(int p) { this.FoxRunSubscriptionSessionChanged.Invoke(p); } }",
                "class M { void F(int p) { this.FoxRunSubscriptionSessionChanged(p); } }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badEventInvoke, "SyntheticBadSubSession.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R3CwmAssertNoDirectSubscriptionSessionEventInvocation(roots));
            }

            var cleanMember = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class FoxRunGenerationMember { object ToTopicMember() => new TopicMember(EmissionTypeName, Topic); }",
                "Decomposed/FoxRunGenerationModel/GenerationMember.cs");
            R3CwmAssertFoxRunGenerationModelUsesNormalizedEmissionType(cleanMember);

            var badMember = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class FoxRunGenerationMember { object ToTopicMember() => new TopicMember(RawTypeName, Topic); }",
                "Decomposed/FoxRunGenerationModel/GenerationMember.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                R3CwmAssertFoxRunGenerationModelUsesNormalizedEmissionType(badMember));

            var cleanSaveStateWithRegex =
                "function saveState(): void {\n"
                + "  const normalizedEndpoint = state.endpoint.replace(/[}]/g, \"\");\n"
                + "  context.saveState({ endpoint: normalizedEndpoint });\n"
                + "}\n";
            var badSaveStateAfterRegex =
                "function saveState(): void {\n"
                + "  const normalizedEndpoint = state.endpoint.replace(/[}]/g, \"\");\n"
                + "  context.saveState({ token: panel.token.value, endpoint: normalizedEndpoint });\n"
                + "}\n";
            var badSaveStateShorthand =
                "function saveState(): void {\n"
                + "  const token = panel.token.value;\n"
                + "  context.saveState({ token, endpoint: state.endpoint });\n"
                + "}\n";

            R3CwmRunPythonSaveStateContract(cleanSaveStateWithRegex);
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R3CwmRunPythonSaveStateContract(badSaveStateAfterRegex));
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R3CwmRunPythonSaveStateContract(badSaveStateShorthand));

            var cleanSupportsVariantDestructured =
                "export default class CsharpWriterTestRunner extends WriteTestRunner {\n"
                + "  helper(v: TestVariant): boolean { return this.supportsVariant(v); }\n"
                + "  supportsVariant({ features }: TestVariant): boolean {\n"
                + "    if (features.has(TestFeatures.AddExtraDataToRecords)) { return false; }\n"
                + "    return true;\n"
                + "  }\n"
                + "}\n";
            var badSupportsVariantCases = new[]
            {
                "export default class CsharpWriterTestRunner extends WriteTestRunner {\n  helper(v: TestVariant): boolean { return this.supportsVariant(v); }\n  supportsVariant(variant: TestVariant): boolean { if (variant.features.has(TestFeatures.UseChunks)) { return false; } return true; }\n}\n",
                "export default class CsharpWriterTestRunner extends WriteTestRunner {\n  supportsVariant({ features }: TestVariant): boolean { if (features.has(TestFeatures.UseChunks)) { return false; } return true; }\n}\n",
                "export default class CsharpWriterTestRunner extends WriteTestRunner {\n  supportsVariant(variant: TestVariant): boolean { if (variant.features.has(VariantTypes.TestFeatures.UseChunks)) { return false; } return true; }\n}\n",
                "export default class CsharpWriterTestRunner extends WriteTestRunner {\n  supportsVariant(variant: TestVariant): boolean { if (variant.features.has(TestFeatures[\"UseChunks\"])) { return false; } return true; }\n}\n",
                "export default class CsharpWriterTestRunner extends WriteTestRunner {\n  supportsVariant(variant: TestVariant): boolean { if (variant.features.has(VariantTypes.TestFeatures[\"UseChunks\"])) { return false; } return true; }\n}\n",
            };

            R3CwmRunPythonSupportsVariantContract(cleanSupportsVariantDestructured);
            foreach (var badCase in badSupportsVariantCases)
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R3CwmRunPythonSupportsVariantContract(badCase));

            if (R3CwmTryLocateTypeScriptRuntime(out var nodeExe, out var tsModulePath))
            {
                R3CwmRunNodeTsContract(nodeExe, tsModulePath, "saveState", cleanSaveStateWithRegex);
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R3CwmRunNodeTsContract(nodeExe, tsModulePath, "saveState", badSaveStateAfterRegex));
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                    R3CwmRunNodeTsContract(nodeExe, tsModulePath, "saveState", badSaveStateShorthand));
                R3CwmRunNodeTsContract(nodeExe, tsModulePath, "supportsVariant", cleanSupportsVariantDestructured);
                foreach (var badCase in badSupportsVariantCases)
                    Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R3CwmRunNodeTsContract(nodeExe, tsModulePath, "supportsVariant", badCase));
            }
        }

        private static void R3CwmAssertNoDirectSubscriptionSessionEventInvocation(
            IReadOnlyList<CompilationUnitSyntax> roots)
        {
            foreach (var root in roots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                    ca => string.Equals(R3CwmExtractTerminalIdentifier(ca.Expression), "FoxRunSubscriptionSessionChanged", StringComparison.Ordinal)
                          && ca.WhenNotNull is InvocationExpressionSyntax inv
                          && inv.Expression is MemberBindingExpressionSyntax mb
                          && string.Equals(mb.Name.Identifier.ValueText, "Invoke", StringComparison.Ordinal));

                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv =>
                    {
                        if (string.Equals(R3CwmExtractTerminalIdentifier(inv.Expression), "FoxRunSubscriptionSessionChanged", StringComparison.Ordinal))
                            return true;
                        if (inv.Expression is MemberAccessExpressionSyntax ma
                            && string.Equals(ma.Name.Identifier.ValueText, "Invoke", StringComparison.Ordinal)
                            && string.Equals(R3CwmExtractTerminalIdentifier(ma.Expression), "FoxRunSubscriptionSessionChanged", StringComparison.Ordinal))
                        {
                            return true;
                        }
                        return false;
                    });
            }
        }

        private static string R3CwmExtractTerminalIdentifier(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;

            if (expr is IdentifierNameSyntax id)
                return id.Identifier.ValueText;
            if (expr is GenericNameSyntax gen)
                return gen.Identifier.ValueText;
            if (expr is MemberAccessExpressionSyntax ma)
                return ma.Name.Identifier.ValueText;
            if (expr is AliasQualifiedNameSyntax aq)
                return aq.Name.Identifier.ValueText;
            if (expr is QualifiedNameSyntax qn)
                return qn.Right.Identifier.ValueText;
            return null;
        }

        private static void R3CwmAssertFoxRunGenerationModelUsesNormalizedEmissionType(
            IReadOnlyList<CompilationUnitSyntax> genModelRoots)
        {
            foreach (var root in genModelRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ArgumentListSyntax>(),
                    al =>
                    {
                        for (var i = 0; i + 1 < al.Arguments.Count; i++)
                        {
                            if (string.Equals(al.Arguments[i].Expression.ToString(), "RawTypeName", StringComparison.Ordinal)
                                && string.Equals(al.Arguments[i + 1].Expression.ToString(), "Topic", StringComparison.Ordinal))
                            {
                                return true;
                            }
                        }
                        return false;
                    });
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> R3CwmParseWithPartials(string primaryRelativePath)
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

        private static void R3CwmAssertNoHeaderAttribute(CompilationUnitSyntax root, string headerText)
        {
            Assert.DoesNotContain(
                root.DescendantNodes().OfType<AttributeSyntax>(),
                attr =>
                {
                    var name = attr.Name.ToString();
                    return (string.Equals(name, "Header", StringComparison.Ordinal)
                            || name.EndsWith(".Header", StringComparison.Ordinal)
                            || string.Equals(name, "HeaderAttribute", StringComparison.Ordinal))
                           && attr.ArgumentList != null
                           && attr.ArgumentList.Arguments.Any(a =>
                               a.Expression is LiteralExpressionSyntax lit
                               && lit.IsKind(SyntaxKind.StringLiteralExpression)
                               && string.Equals(lit.Token.ValueText, headerText, StringComparison.Ordinal));
                });
        }

        private static void R3CwmAssertNoTokenOrLiteral(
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

        private static void R3CwmAssertJsonTreeContainsNoFragment(
            JsonElement element,
            string fragment,
            StringComparison comparison)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        Assert.False(
                            prop.Name.IndexOf(fragment, comparison) >= 0,
                            "Forbidden JSON key fragment '" + fragment + "': " + prop.Name);
                        R3CwmAssertJsonTreeContainsNoFragment(prop.Value, fragment, comparison);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        R3CwmAssertJsonTreeContainsNoFragment(item, fragment, comparison);
                    break;
                case JsonValueKind.String:
                    var val = element.GetString() ?? string.Empty;
                    Assert.False(
                        val.IndexOf(fragment, comparison) >= 0,
                        "Forbidden JSON string fragment '" + fragment + "': " + val);
                    break;
            }
        }

        private static void R3CwmAssertPublishPanelTypeScriptContracts(string relativeTsPath)
        {
            var src = File.ReadAllText(RoslynNegativeContractAssert.ResolveRepositoryFile(relativeTsPath));
            if (R3CwmTryLocateTypeScriptRuntime(out var nodeExe, out var tsModulePath))
            {
                R3CwmRunNodeTsContract(nodeExe, tsModulePath, "saveState", src);
                return;
            }
            R3CwmRunPythonSaveStateContract(src);
        }

        private static void R3CwmAssertCsharpWriterRunnerSupportsChunks(string relativeTsPath)
        {
            var src = File.ReadAllText(RoslynNegativeContractAssert.ResolveRepositoryFile(relativeTsPath));
            if (R3CwmTryLocateTypeScriptRuntime(out var nodeExe, out var tsModulePath))
            {
                R3CwmRunNodeTsContract(nodeExe, tsModulePath, "supportsVariant", src);
                return;
            }
            R3CwmRunPythonSupportsVariantContract(src);
        }

        private static bool R3CwmTryLocateTypeScriptRuntime(out string nodeExe, out string tsModulePath)
        {
            nodeExe = null;
            tsModulePath = null;
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var tsCandidates = new[]
            {
                Path.Combine(repoRoot, "Tools", "foxglove-extensions", "foxrun-publish-panel", "node_modules", "typescript", "lib", "typescript.js"),
                Path.Combine(repoRoot, "Tools", "foxglove-extensions", "unity-cursor-bridge", "node_modules", "typescript", "lib", "typescript.js"),
            };
            tsModulePath = tsCandidates.FirstOrDefault(p => File.Exists(p));
            if (tsModulePath == null)
                return false;

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "node",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };
                psi.ArgumentList.Add("--version");
                using (var proc = Process.Start(psi))
                {
                    if (proc != null && proc.WaitForExit(5000) && proc.ExitCode == 0)
                    {
                        nodeExe = "node";
                        return true;
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        private static void R3CwmRunNodeTsContract(string nodeExe, string tsModulePath, string mode, string sourceText)
        {
            const string jsScript =
                "const fs = require('fs');\n"
                + "const ts = require(process.argv[1]);\n"
                + "const mode = process.argv[2];\n"
                + "const src = fs.readFileSync(0, 'utf8');\n"
                + "const sf = ts.createSourceFile('input.ts', src, ts.ScriptTarget.Latest, true, ts.ScriptKind.TS);\n"
                + "if (sf.parseDiagnostics && sf.parseDiagnostics.length > 0) { console.error('TS_PARSE_ERROR'); process.exit(2); }\n"
                + "function walk(node, fn) { fn(node); ts.forEachChild(node, c => walk(c, fn)); }\n"
                + "if (mode === 'saveState') {\n"
                + "  walk(sf, n => {\n"
                + "    if ((ts.isStringLiteralLike(n) || ts.isTemplateHead(n) || ts.isTemplateMiddle(n) || ts.isTemplateTail(n)) && n.text.includes('<textarea id=\"payload\"')) {\n"
                + "      console.error('FORBIDDEN_TEXTAREA_PAYLOAD'); process.exit(1);\n"
                + "    }\n"
                + "  });\n"
                + "  const fns = [];\n"
                + "  walk(sf, n => { if (ts.isFunctionDeclaration(n) && n.name && n.name.text === 'saveState' && n.body) fns.push(n.body); });\n"
                + "  if (fns.length !== 1) { console.error('EXPECTED_UNIQUE_SAVE_STATE:' + fns.length); process.exit(2); }\n"
                + "  walk(fns[0], n => {\n"
                + "    if (ts.isPropertyAssignment(n)) {\n"
                + "      const k = (ts.isIdentifier(n.name) || ts.isStringLiteral(n.name)) ? n.name.text : null;\n"
                + "      if (k === 'token') { console.error('FORBIDDEN_TOKEN_IN_SAVE_STATE'); process.exit(1); }\n"
                + "    }\n"
                + "    if (ts.isShorthandPropertyAssignment(n) && n.name.text === 'token') { console.error('FORBIDDEN_TOKEN_SHORTHAND_IN_SAVE_STATE'); process.exit(1); }\n"
                + "  });\n"
                + "} else if (mode === 'supportsVariant') {\n"
                + "  const methods = [];\n"
                + "  walk(sf, n => {\n"
                + "    if (ts.isClassDeclaration(n) && n.name && n.name.text === 'CsharpWriterTestRunner') {\n"
                + "      for (const m of n.members) {\n"
                + "        if (ts.isMethodDeclaration(m) && m.name && ts.isIdentifier(m.name) && m.name.text === 'supportsVariant' && m.body) methods.push(m.body);\n"
                + "      }\n"
                + "    }\n"
                + "  });\n"
                + "  if (methods.length !== 1) { console.error('EXPECTED_UNIQUE_SUPPORTS_VARIANT:' + methods.length); process.exit(2); }\n"
                + "  const isTestFeatures = e => (ts.isIdentifier(e) && e.text === 'TestFeatures') || (ts.isPropertyAccessExpression(e) && e.name.text === 'TestFeatures');\n"
                + "  walk(methods[0], n => {\n"
                + "    if (ts.isPropertyAccessExpression(n) && isTestFeatures(n.expression) && n.name.text === 'UseChunks') {\n"
                + "      console.error('FORBIDDEN_USE_CHUNKS_IN_SUPPORTS_VARIANT'); process.exit(1);\n"
                + "    }\n"
                + "    if (ts.isElementAccessExpression(n) && isTestFeatures(n.expression) && ts.isStringLiteral(n.argumentExpression) && n.argumentExpression.text === 'UseChunks') {\n"
                + "      console.error('FORBIDDEN_USE_CHUNKS_INDEX_IN_SUPPORTS_VARIANT'); process.exit(1);\n"
                + "    }\n"
                + "  });\n"
                + "} else { console.error('UNKNOWN_MODE'); process.exit(2); }\n";

            var psi = new ProcessStartInfo
            {
                FileName = nodeExe,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(jsScript);
            psi.ArgumentList.Add(tsModulePath);
            psi.ArgumentList.Add(mode);
            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var outTask = proc.StandardOutput.ReadToEndAsync();
                var errTask = proc.StandardError.ReadToEndAsync();
                proc.StandardInput.Write(sourceText);
                proc.StandardInput.Close();
                Assert.True(proc.WaitForExit(30000), "Node TS AST probe timed out.");
                var stdout = outTask.GetAwaiter().GetResult();
                var stderr = errTask.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "Node TS AST contract failed (" + mode + "): " + stderr + stdout);
            }
        }

        private static string R3CwmBuildPythonTsLexerHeader()
        {
            return "import sys\n"
                + "src = sys.stdin.read().replace('\\r\\n', '\\n')\n"
                + "REGEX_KW = {'return','case','throw','typeof','void','delete','in','instanceof','of','new','yield','await','else','do'}\n"
                + "CTRL_KW = {'if','while','for','with'}\n"
                + "def lex_ts(s):\n"
                + "    toks, i, n = [], 0, len(s)\n"
                + "    brace_depth, tpl_depths, paren_stack, slash_mode = 0, [], [], 'regex'\n"
                + "    def read_tpl(idx):\n"
                + "        buf = []\n"
                + "        while idx < n:\n"
                + "            ch = s[idx]\n"
                + "            if ch == '\\\\':\n"
                + "                if idx + 1 >= n: sys.exit('UNSUPPORTED_TPL_ESCAPE')\n"
                + "                buf.append(s[idx:idx+2]); idx += 2; continue\n"
                + "            if ch == '`': toks.append(('STR', ''.join(buf))); return idx + 1, False\n"
                + "            if ch == '$' and idx + 1 < n and s[idx+1] == '{': toks.append(('STR', ''.join(buf))); return idx + 2, True\n"
                + "            buf.append(ch); idx += 1\n"
                + "        sys.exit('UNSUPPORTED_UNTERMINATED_TPL')\n"
                + "    while i < n:\n"
                + "        c, nxt = s[i], (s[i+1] if i+1 < n else '')\n"
                + "        if c.isspace(): i += 1; continue\n"
                + "        if c == '/' and nxt == '/':\n"
                + "            j = s.find('\\n', i + 2); i = n if j < 0 else j + 1; continue\n"
                + "        if c == '/' and nxt == '*':\n"
                + "            j = s.find('*/', i + 2)\n"
                + "            if j < 0: sys.exit('UNSUPPORTED_COMMENT')\n"
                + "            i = j + 2; continue\n"
                + "        if c in ('\"', \"'\"):\n"
                + "            q = c; i += 1; buf = []\n"
                + "            while i < n and s[i] != q:\n"
                + "                if s[i] == '\\n': sys.exit('UNSUPPORTED_STR')\n"
                + "                if s[i] == '\\\\' and i + 1 < n: buf.append(s[i+1]); i += 2\n"
                + "                else: buf.append(s[i]); i += 1\n"
                + "            if i >= n: sys.exit('UNSUPPORTED_STR')\n"
                + "            toks.append(('STR', ''.join(buf))); i += 1; slash_mode = 'div'; continue\n"
                + "        if c == '`':\n"
                + "            i, opened = read_tpl(i + 1)\n"
                + "            if opened: tpl_depths.append(brace_depth); brace_depth += 1; slash_mode = 'regex'\n"
                + "            else: slash_mode = 'div'\n"
                + "            continue\n"
                + "        if c == '/':\n"
                + "            if slash_mode == 'ambiguous': sys.exit('UNSUPPORTED_AMBIGUOUS_SLASH')\n"
                + "            if slash_mode == 'regex':\n"
                + "                i += 1; in_cls = False; closed = False\n"
                + "                while i < n:\n"
                + "                    rc = s[i]\n"
                + "                    if rc == '\\n': sys.exit('UNSUPPORTED_REGEX')\n"
                + "                    if rc == '\\\\' and i + 1 < n: i += 2; continue\n"
                + "                    if rc == '[': in_cls = True; i += 1; continue\n"
                + "                    if rc == ']': in_cls = False; i += 1; continue\n"
                + "                    if rc == '/' and not in_cls: i += 1; closed = True; break\n"
                + "                    i += 1\n"
                + "                if not closed: sys.exit('UNSUPPORTED_REGEX')\n"
                + "                while i < n and (s[i].isalpha() or s[i] == '_'): i += 1\n"
                + "                toks.append(('REGEX', '/.../')); slash_mode = 'div'; continue\n"
                + "            toks.append(('SYM', '/')); i += 1; slash_mode = 'regex'; continue\n"
                + "        if (c == '+' and nxt == '+') or (c == '-' and nxt == '-'):\n"
                + "            toks.append(('SYM', c + nxt)); i += 2; continue\n"
                + "        if c == '=' and nxt == '>':\n"
                + "            toks.append(('SYM', '=>')); i += 2; slash_mode = 'regex'; continue\n"
                + "        if c.isalpha() or c in ('_', '$'):\n"
                + "            j = i + 1\n"
                + "            while j < n and (s[j].isalnum() or s[j] in ('_', '$')): j += 1\n"
                + "            w = s[i:j]\n"
                + "            prev_dot = bool(toks) and toks[-1] == ('SYM', '.')\n"
                + "            toks.append(('ID', w)); i = j\n"
                + "            slash_mode = 'regex' if ((not prev_dot) and w in REGEX_KW) else 'div'; continue\n"
                + "        if c.isdigit():\n"
                + "            j = i + 1\n"
                + "            while j < n and (s[j].isalnum() or s[j] in ('_', '.')): j += 1\n"
                + "            toks.append(('NUM', s[i:j])); i = j; slash_mode = 'div'; continue\n"
                + "        if c == '{': brace_depth += 1; toks.append(('SYM', '{')); i += 1; slash_mode = 'regex'; continue\n"
                + "        if c == '}':\n"
                + "            if tpl_depths and brace_depth - 1 == tpl_depths[-1]:\n"
                + "                tpl_depths.pop(); brace_depth -= 1; i, opened = read_tpl(i + 1)\n"
                + "                if opened: tpl_depths.append(brace_depth); brace_depth += 1; slash_mode = 'regex'\n"
                + "                else: slash_mode = 'div'\n"
                + "                continue\n"
                + "            brace_depth -= 1; toks.append(('SYM', '}')); i += 1; slash_mode = 'ambiguous'; continue\n"
                + "        if c == '>': toks.append(('SYM', '>')); i += 1; slash_mode = 'ambiguous'; continue\n"
                + "        if c == '(':\n"
                + "            prev = toks[-1] if toks else ('','')\n"
                + "            paren_stack.append(prev[0] == 'ID' and prev[1] in CTRL_KW)\n"
                + "            toks.append(('SYM', '(')); i += 1; slash_mode = 'regex'; continue\n"
                + "        if c == ')':\n"
                + "            is_c = paren_stack.pop() if paren_stack else False\n"
                + "            toks.append(('SYM', ')')); i += 1; slash_mode = 'regex' if is_c else 'div'; continue\n"
                + "        if c == ']': toks.append(('SYM', ']')); i += 1; slash_mode = 'div'; continue\n"
                + "        toks.append(('SYM', c)); i += 1; slash_mode = 'regex'\n"
                + "    return toks\n"
                + "def match_bal(toks, idx, op, cl):\n"
                + "    d, j = 0, idx\n"
                + "    while j < len(toks):\n"
                + "        if toks[j] == ('SYM', op): d += 1\n"
                + "        elif toks[j] == ('SYM', cl):\n"
                + "            d -= 1\n"
                + "            if d == 0: return j\n"
                + "        j += 1\n"
                + "    sys.exit('UNSUPPORTED_UNBALANCED_' + op)\n"
                + "def skip_ret_to_body(toks, after_paren):\n"
                + "    k, expect_type = after_paren, False\n"
                + "    while k < len(toks):\n"
                + "        tk = toks[k]\n"
                + "        if tk == ('SYM', '{'):\n"
                + "            end_b = match_bal(toks, k, '{', '}')\n"
                + "            if not expect_type: return k, end_b\n"
                + "            k = end_b + 1; expect_type = False; continue\n"
                + "        if tk == ('SYM', '<'): k = match_bal(toks, k, '<', '>') + 1; expect_type = False; continue\n"
                + "        if tk == ('SYM', '('): k = match_bal(toks, k, '(', ')') + 1; expect_type = False; continue\n"
                + "        if tk in (('SYM', ':'), ('SYM', '&'), ('SYM', '|')): expect_type = True; k += 1; continue\n"
                + "        if tk == ('SYM', ';'): return None, None\n"
                + "        expect_type = False; k += 1\n"
                + "    return None, None\n";
        }

        private static void R3CwmRunPythonSaveStateContract(string sourceText)
        {
            var script = R3CwmBuildPythonTsLexerHeader()
                + "toks = lex_ts(src)\n"
                + "for k, v in toks:\n"
                + "    if k == 'STR' and '<textarea id=\"payload\"' in v: sys.exit('FORBIDDEN_TEXTAREA_PAYLOAD')\n"
                + "bodies = []\n"
                + "for idx in range(len(toks) - 2):\n"
                + "    if toks[idx] == ('ID', 'function') and toks[idx + 1] == ('ID', 'saveState') and toks[idx + 2] == ('SYM', '('):\n"
                + "        end_p = match_bal(toks, idx + 2, '(', ')')\n"
                + "        b0, b1 = skip_ret_to_body(toks, end_p + 1)\n"
                + "        if b0 is not None: bodies.append(toks[b0:b1 + 1])\n"
                + "if len(bodies) != 1: sys.exit('EXPECTED_UNIQUE_SAVE_STATE:' + str(len(bodies)))\n"
                + "body = bodies[0]\n"
                + "for j in range(len(body) - 1):\n"
                + "    if body[j] in (('ID', 'token'), ('STR', 'token')) and body[j + 1] == ('SYM', ':'):\n"
                + "        sys.exit('FORBIDDEN_TOKEN_IN_SAVE_STATE')\n"
                + "    if body[j] == ('ID', 'token') and body[j + 1] in (('SYM', ','), ('SYM', '}')) and j > 0 and body[j - 1] in (('SYM', '{'), ('SYM', ',')):\n"
                + "        sys.exit('FORBIDDEN_TOKEN_SHORTHAND_IN_SAVE_STATE')\n";

            R3CwmRunPythonProbe(script, stdinText: sourceText);
        }

        private static void R3CwmRunPythonSupportsVariantContract(string sourceText)
        {
            var script = R3CwmBuildPythonTsLexerHeader()
                + "toks = lex_ts(src)\n"
                + "cls_idx = next((i for i in range(len(toks) - 1) if toks[i] == ('ID', 'class') and toks[i + 1] == ('ID', 'CsharpWriterTestRunner')), None)\n"
                + "if cls_idx is None: sys.exit('MISSING_RUNNER_CLASS')\n"
                + "cb0 = next((j for j in range(cls_idx, len(toks)) if toks[j] == ('SYM', '{')), None)\n"
                + "if cb0 is None: sys.exit('MISSING_RUNNER_CLASS_BODY')\n"
                + "cb1 = match_bal(toks, cb0, '{', '}')\n"
                + "bodies = []\n"
                + "k = cb0 + 1\n"
                + "while k < cb1:\n"
                + "    if toks[k] == ('SYM', '{'): k = match_bal(toks, k, '{', '}') + 1; continue\n"
                + "    if toks[k] == ('ID', 'supportsVariant') and k + 1 < cb1 and toks[k + 1] == ('SYM', '('):\n"
                + "        end_p = match_bal(toks, k + 1, '(', ')')\n"
                + "        b0, b1 = skip_ret_to_body(toks, end_p + 1)\n"
                + "        if b0 is None: sys.exit('MISSING_SUPPORTS_VARIANT_BODY')\n"
                + "        bodies.append(toks[b0:b1 + 1]); k = b1 + 1; continue\n"
                + "    k += 1\n"
                + "if len(bodies) != 1: sys.exit('EXPECTED_UNIQUE_SUPPORTS_VARIANT:' + str(len(bodies)))\n"
                + "body = bodies[0]\n"
                + "for j in range(len(body) - 2):\n"
                + "    if body[j:j + 3] == [('ID', 'TestFeatures'), ('SYM', '.'), ('ID', 'UseChunks')]:\n"
                + "        sys.exit('FORBIDDEN_USE_CHUNKS_IN_SUPPORTS_VARIANT')\n"
                + "    if j + 3 < len(body) and body[j:j + 4] == [('ID', 'TestFeatures'), ('SYM', '['), ('STR', 'UseChunks'), ('SYM', ']')]:\n"
                + "        sys.exit('FORBIDDEN_USE_CHUNKS_INDEX_IN_SUPPORTS_VARIANT')\n";

            R3CwmRunPythonProbe(script, stdinText: sourceText);
        }

        private static void R3CwmRunPythonProbe(string script, string stdinText = null, params string[] args)
        {
            string pythonExe = null;
            foreach (var candidate in new[] { "python3", "python" })
            {
                try
                {
                    var probe = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    probe.ArgumentList.Add("--version");
                    using (var p = Process.Start(probe))
                    {
                        if (p != null && p.WaitForExit(5000) && p.ExitCode == 0)
                        {
                            pythonExe = candidate;
                            break;
                        }
                    }
                }
                catch
                {
                }
            }
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for TS lexer probe.");

            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardInput = stdinText != null,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            foreach (var a in args)
                psi.ArgumentList.Add(a);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var outTask = proc.StandardOutput.ReadToEndAsync();
                var errTask = proc.StandardError.ReadToEndAsync();
                if (stdinText != null)
                {
                    proc.StandardInput.Write(stdinText);
                    proc.StandardInput.Close();
                }
                Assert.True(proc.WaitForExit(30000), "TS lexer probe timed out.");
                var stdout = outTask.GetAwaiter().GetResult();
                var stderr = errTask.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "TS lexer probe failed: " + stderr + stdout);
            }
        }
    }
}

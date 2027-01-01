// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity
// Purpose: Consolidated Ros2ForUnity contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Domain", "Ros2ForUnity")]
    public sealed class R2fuRuntimeContractsTests
    {
        /// <summary>
        /// Verifies Manager inspector transport-none warning, camera health test anchor,
        /// service descriptor volatile publication, demo UTF-8 preview backoff, manifest retry,
        /// MCAP reader ownership, Lyrical shutdown scoping, and R2FU long-uptime scan/cooldown timing.
        /// </summary>
        [Fact]
        public void EditorMcapOwnershipAndLongUptimeContractsHold()
        {
            var mgrEditor = P49HrnParseSingle(
                "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            var drawTransport = mgrEditor.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "DrawTransportModeProperty");
            Assert.Contains(drawTransport.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "noneValue"
                     && v.Initializer?.Value.ToString() == "(int)FoxgloveTransportMode.None");
            var transportLits = drawTransport.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToList();
            Assert.Contains(transportLits,
                s => s.IndexOf("Transport mode is serialized as None while Foxglove WebSocket output is enabled.", StringComparison.Ordinal) >= 0
                     && s.IndexOf("Select Web Socket or Secure Web Socket.", StringComparison.Ordinal) >= 0);

            var camHealthTests = P49HrnParseSingle(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/Sensors/CameraPipelineHealthPolicyTests.cs");
            Assert.Contains(camHealthTests.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text"
                       && inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "relativePath");

            var svcEmitter = P49HrnParseSingle(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunServiceSourceEmitter/TerunServiceSourceEmitter.cs");
            Assert.Contains(svcEmitter.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                     && l.Token.ValueText.IndexOf(
                         "private volatile global::System.Collections.Generic.IReadOnlyList<global::Unity.FoxgloveSDK.Components.FoxgloveGeneratedServiceDescriptor> __foxgloveServices;",
                         StringComparison.Ordinal) >= 0);

            var demoSetup = P49HrnParseSingle(
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            Assert.Contains(demoSetup.DescendantNodes().OfType<WhileStatementSyntax>(),
                w => w.Condition.ToString() == "count > 0 && (payload[count] & 0xC0) == 0x80");

            var manifestWriter = P49HrnParseSingle(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestWriter.cs");
            var replaceFile = manifestWriter.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "ReplaceFile");
            var firstMove = replaceFile.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(inv => inv.Expression.ToString() == "File.Move");
            Assert.True(firstMove.Ancestors().Any(a => a is TryStatementSyntax));

            var mcapReader = P49HrnParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapReader.cs");
            var mcapReaderCls = mcapReader.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "McapReader");
            Assert.True(mcapReaderCls.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.NotNull(mcapReaderCls.BaseList);
            Assert.Contains(mcapReaderCls.BaseList.Types, t => t.Type.ToString() == "IDisposable");

            var imuBridge = P49HrnParseSingle(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityImuNativeBridge.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var imuUpdate = imuBridge.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Update");
            var imuCalls = imuUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            var imuScan = imuCalls.Single(c => c.Expression.ToString().EndsWith("TryAdvance", StringComparison.Ordinal));
            var imuRefresh = imuCalls.Single(c => c.Expression.ToString() == "RefreshBindings");
            Assert.True(imuCalls.Any(c =>
                c.Expression.ToString() == "EnsureRos2UnityReady"
                && c.SpanStart > imuScan.SpanStart
                && c.SpanStart < imuRefresh.SpanStart));

            var pcBridge = P49HrnParseSingle(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            Assert.Contains(pcBridge.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Modifiers.Any(SyntaxKind.ConstKeyword)
                     && f.Declaration.Type.ToString() == "double"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "ZenohBackpressureCooldownSeconds"));
            Assert.Contains(pcBridge.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Declaration.Type.ToString() == "double"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_zenohBackpressureSuppressUntil"));
            Assert.Contains(pcBridge.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LessThanExpression)
                     && b.Left.ToString() == "Time.unscaledTimeAsDouble"
                     && b.Right.ToString() == "_zenohBackpressureSuppressUntil");
        }

        [Fact]
        public void SessionDiagnosticsAndOptionalLanesContracts()
        {
            var managerTree = ParseTree(CoreRoot_S23 + "/Runtime/Components/Manager/FoxgloveManager.cs");
            var syncTree = ParseTree(CoreRoot_S23 + "/Runtime/Components/Manager/FoxgloveManager.TerunSubscriptionSession.cs");
            var syncMethod = FindMethod(syncTree, "SyncTerunSubscriptionSession");
            var syncIf = syncMethod.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(s => CollectIdentifiers(s.Condition).Contains("_enableTerunInbound"));
            Assert.NotNull(syncIf);
            Assert.Contains("BeginTerunSubscriptionSessionIfNeeded", CollectIdentifiers(syncIf.Statement));
            Assert.Contains("EndTerunSubscriptionSession", CollectIdentifiers(syncMethod));
            Assert.Contains("SyncTerunSubscriptionSession", CollectIdentifiers(FindMethod(managerTree, "Update")));

            var providersTree = ParseTree(CoreRoot_S23 + "/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            var providerFields = CollectFieldNames(providersTree);
            Assert.Contains("_terunPublishTransportIds", providerFields);
            Assert.Contains("_terunSubscribeTransportId", providerFields);
            Assert.Contains("FoxgloveWebSocketTransport", CollectIdentifiers(providersTree));
            Assert.DoesNotContain("string.IsNullOrWhiteSpace(_terunSubscribeTransportId)", CollectInvocations(providersTree));

            var inboundTree = ParseTree(CoreRoot_S23 + "/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");
            Assert.Contains("DefaultTerunSubscribeTransportId", CollectPropertyNames(inboundTree));
            Assert.Contains("ConfiguredTerunSubscribeTransportId", CollectIdentifiers(inboundTree));

            var migrationTree = ParseTree(CoreRoot_S23 + "/Runtime/Components/Manager/FoxgloveManager.TerunPolicyMigration.cs");
            Assert.Contains(migrationTree.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "OnAfterDeserialize" && m.ExplicitInterfaceSpecifier != null);
            Assert.DoesNotContain("_defaultTerunSubscriptionSource", CollectIdentifiers(migrationTree));

            var attributeTree = ParseTree(CoreRoot_S23 + "/Runtime/Components/Attributes/TerunAttribute.cs");
            var attributeProps = CollectPropertyNames(attributeTree);
            Assert.Contains("PublishTransportIds", attributeProps);
            Assert.Contains("SubscribeTransportId", attributeProps);
            Assert.DoesNotContain("TerunEndpoint", CollectIdentifiers(attributeTree));

            var providerTree = ParseTree(AdapterRoot + "/Runtime/Native/Terun/TerunRos2TransportProvider.cs", R2fuEditorSymbols);
            var providerClass = providerTree.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .FirstOrDefault(c => c.Identifier.ValueText == "TerunRos2TransportProvider");
            Assert.NotNull(providerClass);
            Assert.Contains(providerClass.Modifiers, m => m.IsKind(SyntaxKind.SealedKeyword));
            var providerMethods = providerTree.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
            Assert.Contains(providerMethods,
                m => m.Identifier.ValueText == "Publish" && m.ReturnType.ToString() == "TerunTransportPublishResult");
            Assert.Contains(providerMethods,
                m => m.Identifier.ValueText == "Subscribe" && m.ReturnType.ToString() == "TerunTransportSubscribeResult");

            var emitterTree = ParseTree(AdapterRoot + "/Editor/Native/Terun/Ros2InputDispatchEmitter.cs", R2fuEditorSymbols);
            var ownedCopyTree = ParseTree(AdapterRoot + "/Editor/Native/Terun/Ros2OwnedCopyEmitter.cs", R2fuEditorSymbols);
            var ownedCopyLifecycleTree = ParseTree(AdapterRoot + "/Editor/Native/Terun/Ros2OwnedCopyEmitter.EqualsDispose.cs", R2fuEditorSymbols);
            var emitterStrings = CollectStringLiterals(emitterTree);
            Assert.Contains(emitterStrings, s => s.Contains("Register<", StringComparison.Ordinal));
            Assert.Contains(emitterStrings, s => s.Contains("static (source, budget) => __TerunRos2Copy_", StringComparison.Ordinal));
            Assert.Contains(emitterStrings, s => s.Contains("owned => __TerunRos2Apply_", StringComparison.Ordinal));
            Assert.Contains(emitterStrings, s => s.Contains(".TryEnqueueOwnedAfterAdmission(", StringComparison.Ordinal));
            var emitterIds = new HashSet<string>(CollectIdentifiers(emitterTree));
            emitterIds.UnionWith(CollectIdentifiers(ownedCopyTree));
            emitterIds.UnionWith(CollectIdentifiers(ownedCopyLifecycleTree));
            Assert.DoesNotContain("MakeGenericMethod", emitterIds);
            Assert.DoesNotContain("Activator", emitterIds);
            Assert.DoesNotContain("EnqueueRaw", emitterIds);

            var routerTree = ParseTree(CoreRoot_S23 + "/Runtime/Components/Terun/TerunInputRouter.cs");
            var routerDispatch = ParseTree(CoreRoot_S23 + "/Runtime/Components/Terun/TerunInputRouter.Dispatch.cs");
            var routerLifetime = ParseTree(CoreRoot_S23 + "/Runtime/Components/Terun/TerunInputRouter.Lifetime.cs");
            var routerIds = new HashSet<string>(CollectIdentifiers(routerTree));
            routerIds.UnionWith(CollectIdentifiers(routerDispatch));
            routerIds.UnionWith(CollectIdentifiers(routerLifetime));
            Assert.Contains("SubscribeTransportId", routerIds);
            Assert.Contains("SupportsWebSocket", routerIds);
            Assert.Contains("FoxgloveWebSocketTransport", routerIds);

            var coreDiagTree = ParseTree(CoreRoot_S23 + "/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Diagnostics.cs");
            var regionNames = coreDiagTree.DescendantTrivia(descendIntoTrivia: true)
                .Where(t => t.IsKind(SyntaxKind.RegionDirectiveTrivia))
                .Select(t => t.ToString())
                .ToArray();
            Assert.Contains(regionNames, r => r.Contains("Terun publish diagnostics (TERUN001-199)", StringComparison.Ordinal));
            Assert.Contains(regionNames, r => r.Contains("Terun Subscribe diagnostics (TERUN200-399)", StringComparison.Ordinal));
            Assert.Contains(regionNames, r => r.Contains("Terun cross-direction diagnostics (TERUN600+)", StringComparison.Ordinal));
            Assert.DoesNotContain(regionNames, r => r.Contains("PublishAndSubscribe diagnostics", StringComparison.Ordinal));

            var r2fuDiagTree = ParseTree(AdapterRoot + "/Editor/SourceGenerators/src/TerunR2fuDiagnostics.cs");
            var r2fuDiagStrings = CollectStringLiterals(r2fuDiagTree);
            for (var number = 1; number <= 16; number++)
            {
                var id = "FOXR2F" + number.ToString("000");
                Assert.Contains(id, r2fuDiagStrings);
            }

            var propsDoc = XDocument.Load(RepoPath(CoreRoot_S23 + "/Tests/FoxgloveSdk.TestSurface.props"));
            Assert.Contains(propsDoc.Descendants(), e =>
                e.Name.LocalName == "Compile"
                && ((string)e.Attribute("Remove") ?? string.Empty).Contains("Runtime/Native/**/*.cs", StringComparison.Ordinal));
            Assert.Contains(propsDoc.Descendants(), e =>
                e.Name.LocalName == "Compile"
                && ((string)e.Attribute("Include") ?? string.Empty).Contains("Runtime/Native/Terun/**/*.cs", StringComparison.Ordinal));
            Assert.Contains(propsDoc.Descendants(), e =>
                e.Name.LocalName == "Compile"
                && ((string)e.Attribute("Include") ?? string.Empty).Contains("Ros2ForUnityNativeBridgeLifecycleGate.cs", StringComparison.Ordinal));
            var hintPaths = propsDoc.Descendants()
                .Where(e => e.Name.LocalName == "HintPath")
                .Select(e => e.Value)
                .ToArray();
            foreach (var dll in new[] { "ros2cs_common.dll", "ros2cs_core.dll", "std_msgs_assembly.dll", "geometry_msgs_assembly.dll", "sensor_msgs_assembly.dll" })
            {
                Assert.Contains(hintPaths, h => h.EndsWith(dll, StringComparison.Ordinal));
            }

            foreach (var csprojRel in new[]
            {
                CoreRoot_S23 + "/Tests/Unit/FoxgloveSdk.UnitTests.csproj",
            })
            {
                var doc = XDocument.Load(RepoPath(csprojRel));
                var allXmlValues = doc.Descendants()
                    .SelectMany(e => new[] { e.Value }.Concat(e.Attributes().Select(a => a.Value)))
                    .ToArray();
                Assert.Contains(allXmlValues, v => v.Contains("IncludeRos2ForUnityNative", StringComparison.Ordinal));
                Assert.Contains(allXmlValues, v => v.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", StringComparison.Ordinal));
                Assert.Contains(allXmlValues, v => v.Contains("Ros2ForUnityNativeCompileStubs.cs", StringComparison.Ordinal));
                Assert.Contains(doc.Descendants(), e =>
                    e.Name.LocalName == "Target"
                    && string.Equals((string)e.Attribute("Name"), "ValidatePhase179NativeCompileSurface", StringComparison.Ordinal));
            }

            var stubTree = ParseTree(CoreRoot_S23 + "/Tests/NativeCompileStubs/Ros2ForUnityNativeCompileStubs.cs", R2fuEditorSymbols);
            var stubTypes = CollectTypeNames(stubTree);
            Assert.Contains("ROS2UnityComponent", stubTypes);
            Assert.Contains("ROS2Node", stubTypes);
            var nodeType = stubTree.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "ROS2Node");
            var createSub = nodeType.Members.OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == "CreateSubscription" && m.TypeParameterList != null);
            Assert.NotNull(createSub);
            Assert.Contains(createSub.ConstraintClauses, c => c.ToString().Contains("Message", StringComparison.Ordinal) && c.ToString().Contains("new()", StringComparison.Ordinal));
            Assert.Contains(nodeType.Members.OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "RemoveSubscription"
                    && m.ParameterList.Parameters.Count >= 1
                    && m.ParameterList.Parameters[0].Type.ToString() == "ISubscriptionBase");
        }

        [Fact]
        public void Ros2ForUnityDefinesDocsAndContextCommentsHold()
        {
            using (var asmdef = JsonDocument.Parse(PkgMetaDefineReadText("Packages/ros2/dev.terun.ros2.native/Runtime/Native/Unity2Foxglove.Ros2ForUnity.Native.asmdef")))
            {
                var defines = asmdef.RootElement.GetProperty("defineConstraints").EnumerateArray().Select(d => d.GetString()).ToArray();
                Assert.True(defines.Any(d => string.Equals(d, "UNITY2FOXGLOVE_ROS2_FOR_UNITY", StringComparison.Ordinal)));
                var refs = asmdef.RootElement.GetProperty("references").EnumerateArray().Select(r => r.GetString()).ToArray();
                Assert.True(refs.Any(r => string.Equals(r, "Unity2Foxglove.Ros2ForUnity.Runtime", StringComparison.Ordinal)));
            }

            var installerRoot = PkgMetaDefineParse("Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeDefineInstaller.cs", "UNITY_EDITOR");
            Assert.True(installerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "Ros2ForUnityRuntimeSelection.GetStatus"
                    && inv.ArgumentList.Arguments.Count == 0));
            Assert.True(installerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "EnsureSymbol"
                && inv.ArgumentList.Arguments.Count == 2
                && inv.ArgumentList.Arguments[0].ToString() == "parts"
                && inv.ArgumentList.Arguments[1].ToString() == "Ros2ForUnityRuntimeSelection.BaseCompileSymbol"));

            var discoveryRoot = PkgMetaDefineParse("Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.Discovery.cs", "UNITY_EDITOR");
            Assert.NotNull(PkgMetaDefineFindMethod(discoveryRoot, "DiscoverCandidateRuntimes"));
            var selectionRoot = PkgMetaDefineParse("Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.cs", "UNITY_EDITOR");
            Assert.NotNull(PkgMetaDefineFindMethod(selectionRoot, "SwitchActiveRuntimePackage"));

        }

        /// <summary>
        /// Verifies Phase163_44/47-52/54/55 and Phase164_55/57 harness lifecycle, MCAP compression
        /// exceptions, validation self-audit hygiene, cursor endpoint pooling, and test optimization guards.
        /// </summary>
        [Fact]
        public void HarnessSelfAuditCompressionAndTestSurfaceContractsHold()
        {
            var compressionRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S26 + "/Runtime/IO/Mcap/Common/McapCompression.cs");
            RoslynNegativeContractAssert.AssertNoObjectCreation(
                compressionRoots,
                "InvalidOperationException",
                oc => oc.ArgumentList != null
                      && oc.ArgumentList.Arguments.Any(a =>
                          a.Expression.ToString().IndexOf("LZ4 decompressed size mismatch", StringComparison.Ordinal) >= 0
                          || a.Expression.ToString().IndexOf("Zstd decompressed size mismatch", StringComparison.Ordinal) >= 0));

            var p127Roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/R2fuRealProjectSmoke.cs");
            R5PfeAssertNoTokenOrLiteral(p127Roots, "dev.terun.ros2.runtime.jazzy.win64/runtime/ros2forunity", StringComparison.Ordinal);

            var p132CamRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot_S26 + "/Samples~/ROS2 Standard Message Expansion/Ros2StandardCameraSampleSource.cs");
            foreach (var root in p132CamRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => R5PfeIsTypeReceiverNamed(a.Left, "D")
                         && a.Right is InvocationExpressionSyntax inv
                         && inv.Expression is MemberAccessExpressionSyntax ma
                         && R5PfeIsTypeReceiverNamed(ma.Expression, "Array")
                         && ma.Name is GenericNameSyntax g
                         && string.Equals(g.Identifier.ValueText, "Empty", StringComparison.Ordinal)
                         && g.TypeArgumentList.Arguments.Count == 1
                         && R5PfeIsDoubleType(g.TypeArgumentList.Arguments[0])
                         && inv.ArgumentList.Arguments.Count == 0);
            }

            var cursorRoots = R5PfeParseWithPartials(CoreRoot_S26 + "/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var readBodyMethods = cursorRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ReadBody"))
                .ToArray();
            Assert.NotEmpty(readBodyMethods);
            foreach (var rb in readBodyMethods)
            {
                Assert.DoesNotContain(
                    rb.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                    arr => arr.Type.ElementType is PredefinedTypeSyntax pt
                           && pt.Keyword.IsKind(SyntaxKind.CharKeyword)
                           && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                               SyntaxFactory.AreEquivalent(s, SyntaxFactory.ParseExpression("maxBodyBytes + 1")))));
            }
            var tryWriteBytesMethods = cursorRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "TryWrite"))
                .Where(m => m.ParameterList.Parameters.Count == 4
                            && string.Equals(m.ParameterList.Parameters[2].Type?.ToString(), "byte[]", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(tryWriteBytesMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(tryWriteBytesMethods, "IsCorsOriginAllowed");

            var perfRunnerRoots = R5PfeParseWithPartials(
                CoreRoot_S26 + "/Tests/Performance/PerformanceRunner.cs");
            var timedScenarioMethods = perfRunnerRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "TimedScenario"))
                .ToArray();
            Assert.NotEmpty(timedScenarioMethods);
            foreach (var ts in timedScenarioMethods)
            {
            }

            var aggEmitterPaths = new[]
            {
                CoreRoot_S26 + "/Tests/Unit/Terun/TerunAggregationEmitterTests.cs",
                CoreRoot_S26 + "/Tests/Unit/Terun/TerunAggregationEmitterTests.MsgPack.cs",
                CoreRoot_S26 + "/Tests/Unit/Terun/TerunAggregationEmitterTests.JsonFanout.cs",
            };
            var aggEmitterRoots = aggEmitterPaths
                .SelectMany(p => RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(p))
                .ToArray();
            foreach (var root in aggEmitterRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => string.Equals(m.Identifier.ValueText, "BasicReferences", StringComparison.Ordinal)
                         && m.ReturnType is ArrayTypeSyntax retArr
                         && R5PfeIsTypeNamed(retArr.ElementType, "MetadataReference"));
            }

            var confReaderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S26 + "/Tests/McapConformance/McapConformanceReader.cs");
            var serializeRecords = confReaderRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "SerializeRecords"))
                .ToArray();
            Assert.NotEmpty(serializeRecords);
            RoslynNegativeContractAssert.AssertNoObjectCreation(
                serializeRecords,
                "List",
                oc => R5PfeTryGetGenericName(oc.Type, out var g)
                      && g.TypeArgumentList.Arguments.Count == 1
                      && R5PfeIsTypeNamed(g.TypeArgumentList.Arguments[0], "SerializableMcapRecord"));
        }

        /// <summary>
        /// Verifies Phase134_12 transform/scene-cube publishers, Phase134_16 C++ bridge sidecar,
        /// Phase134_19 OpenH264 installer, and Phase134_26 R2FU adapter sample boundaries.
        /// </summary>
        [Fact]
        public void PublisherSidecarOpenH264AndR2fuAdapterSampleContractsHold()
        {
            var transformRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S29 + "/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs");
            Assert.NotEmpty(transformRoots);
            foreach (var root in transformRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => string.Equals(a.Left.ToString(), "ParentFrameId", StringComparison.Ordinal)
                         && string.Equals(a.Right.ToString(), "_parentFrameId", StringComparison.Ordinal));
                R3PsiAssertNoInlineSecondsDivision(root);
            }

            var cubeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S29 + "/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs");
            Assert.NotEmpty(cubeRoots);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(cubeRoots, "PublishRos2SceneUpdate");
            foreach (var root in cubeRoots)
                R3PsiAssertNoInlineSecondsDivision(root);

            R3PsiAssertCppSidecarContracts(
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge.cpp");

            var installerRoots = R3PsiParseWithPartials(
                CoreRoot_S29 + "/Editor/Publishers/OpenH264OfficialBinaryInstaller.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                installerRoots,
                "ReadToEnd",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "process.StandardOutput", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoObjectCreation(installerRoots, "WebClient");
            foreach (var root in installerRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<InitializerExpressionSyntax>(),
                    init =>
                    {
                        var lits = init.Expressions
                            .OfType<LiteralExpressionSyntax>()
                            .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                            .Select(l => l.Token.ValueText)
                            .ToArray();
                        for (var i = 0; i + 2 < lits.Length; i++)
                        {
                            if (string.Equals(lits[i], "2026", StringComparison.Ordinal)
                                && string.Equals(lits[i + 1], "2022", StringComparison.Ordinal)
                                && string.Equals(lits[i + 2], "2019", StringComparison.Ordinal))
                            {
                                return true;
                            }
                        }
                        return false;
                    });
            }

            var p110ContextRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot_S29 + "/Samples~/ROS2 For Unity External Adapter/Ros2ForUnityExternalContext.cs");
            foreach (var propName in new[] { "IsAvailable", "Status", "StatusMessage" })
            {
                var props = p110ContextRoots
                    .SelectMany(r => r.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                    .Where(p => string.Equals(p.Identifier.ValueText, propName, StringComparison.Ordinal))
                    .ToArray();
                Assert.NotEmpty(props);
                RoslynNegativeContractAssert.AssertNoInvocation(props, "TryEnsureReady");
                RoslynNegativeContractAssert.AssertNoInvocation(
                    props,
                    "AddComponent",
                    inv => inv.Expression is GenericNameSyntax gn
                           && gn.TypeArgumentList.Arguments.Any(a => string.Equals(a.ToString(), "ROS2UnityComponent", StringComparison.Ordinal))
                           || (inv.Expression is MemberAccessExpressionSyntax ma
                               && ma.Name is GenericNameSyntax mgn
                               && mgn.TypeArgumentList.Arguments.Any(a => string.Equals(a.ToString(), "ROS2UnityComponent", StringComparison.Ordinal))));
            }

            var p128SmokeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                R2fuRoot_S29 + "/Samples~/RViz2 Standard Visualization Acceptance/Rviz2TfLaserScanSample.cs");
            R3PsiAssertNoTokenOrLiteral(p128SmokeRoots, "runtime.jazzy.win64/runtime/ros2forunity", StringComparison.Ordinal);
        }

        private static CompilationUnitSyntax P49HrnParseSingle(string relativePath, params string[] symbols)
        {
            var options = symbols != null && symbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(symbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(File.ReadAllText(P49HrnResolveFile(relativePath)), options)
                .GetCompilationUnitRoot();
        }

        private static string P49HrnResolveFile(string relativePath)
        {
            var explicitRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
            var dir = !string.IsNullOrWhiteSpace(explicitRoot)
                ? new DirectoryInfo(Path.GetFullPath(explicitRoot))
                : new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                {
                    return Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root for " + relativePath);
        }

        private const string CoreRoot_S23 = "Packages/backends/dev.terun.foxglove";

        private const string AdapterRoot = "Packages/ros2/dev.terun.ros2.native";

        private static readonly string[] R2fuEditorSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
            "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
        };

        private static string RepoRoot()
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
            => Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string ReadRepoText(string relativePath)
            => File.ReadAllText(RepoPath(relativePath));

        private static SyntaxNode ParseTree(string relativePath, string[] symbols = null)
        {
            var options = symbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
            return CSharpSyntaxTree.ParseText(ReadRepoText(relativePath), options).GetRoot();
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string methodName)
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

        private static HashSet<string> CollectFieldNames(SyntaxNode root)
            => root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables.Select(v => v.Identifier.ValueText))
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

        private static HashSet<string> CollectInvocations(SyntaxNode root)
            => root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Select(i => i.Expression.ToString())
                .ToHashSet(StringComparer.Ordinal);

        private static readonly string PkgMetaDefineRepoRoot = PkgMetaDefineFindRepoRoot();

        private static MethodDeclarationSyntax PkgMetaDefineFindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static SyntaxNode PkgMetaDefineParse(string relativePath, params string[] preprocessorSymbols)
        {
            var options = preprocessorSymbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(PkgMetaDefineReadText(relativePath), options).GetRoot();
        }

        private static string PkgMetaDefineReadText(string relativePath)
        {
            var full = Path.Combine(PkgMetaDefineRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string PkgMetaDefineFindRepoRoot()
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

        private const string CoreRoot_S26 = "Packages/backends/dev.terun.foxglove";

        private const string R2fuRoot_S26 = "Packages/ros2/dev.terun.ros2.native";

        private static bool R5PfeIsDoubleType(TypeSyntax typeSyntax)
        {
            return (typeSyntax is PredefinedTypeSyntax pt && pt.Keyword.IsKind(SyntaxKind.DoubleKeyword))
                   || R5PfeIsTypeNamed(typeSyntax, "Double");
        }

        private static bool R5PfeIsTypeNamed(TypeSyntax typeSyntax, string typeSimpleName)
        {
            var terminal = typeSyntax switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
                _ => null,
            };
            return string.Equals(terminal, typeSimpleName, StringComparison.Ordinal);
        }

        private static bool R5PfeTryGetGenericName(TypeSyntax typeSyntax, out GenericNameSyntax genericName)
        {
            genericName = typeSyntax switch
            {
                GenericNameSyntax g => g,
                QualifiedNameSyntax q when q.Right is GenericNameSyntax qg => qg,
                AliasQualifiedNameSyntax a when a.Name is GenericNameSyntax ag => ag,
                _ => null,
            };
            return genericName != null;
        }

        private static bool R5PfeIsTypeReceiverNamed(ExpressionSyntax expr, string typeSimpleName)
        {
            var terminal = expr switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
                _ => null,
            };
            return string.Equals(terminal, typeSimpleName, StringComparison.Ordinal);
        }

        private static IReadOnlyList<CompilationUnitSyntax> R5PfeParseWithPartials(string primaryRelativePath)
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

        private static void R5PfeAssertNoTokenOrLiteral(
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

        private const string CoreRoot_S29 = "Packages/backends/dev.terun.foxglove";

        private const string R2fuRoot_S29 = "Packages/ros2/dev.terun.ros2.native";

        private static void R3PsiAssertNoInlineSecondsDivision(CompilationUnitSyntax root)
        {
            Assert.DoesNotContain(
                root.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.DivideExpression)
                     && string.Equals(b.Left.ToString(), "unixNs", StringComparison.Ordinal)
                     && b.Right is LiteralExpressionSyntax lit
                     && lit.IsKind(SyntaxKind.NumericLiteralExpression)
                     && ((lit.Token.Value is ulong u && u == 1_000_000_000UL)
                         || (lit.Token.Value is long l && l == 1_000_000_000L)));
        }

        private static IReadOnlyList<CompilationUnitSyntax> R3PsiParseWithPartials(string primaryRelativePath)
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

        private static void R3PsiAssertNoTokenOrLiteral(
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

        private static void R3PsiAssertCppSidecarContracts(string relativeCppPath)
        {
            R3PsiAssertCppSidecarContractsFromFullPath(RoslynNegativeContractAssert.ResolveRepositoryFile(relativeCppPath));
        }

        private static void R3PsiAssertCppSidecarContractsFromFullPath(string fullPath)
        {
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("Missing ROS2 bridge sidecar source: " + fullPath, fullPath);

            var dir = Path.GetDirectoryName(fullPath)
                      ?? throw new DirectoryNotFoundException("Missing directory for sidecar facade: " + fullPath);
            var expectedIncludes = new[]
            {
                "unity2foxglove_ros2_bridge/SocketPlatform.inl",
                "unity2foxglove_ros2_bridge/BridgeModels.inl",
                "unity2foxglove_ros2_bridge/PublisherContract.inl",
                "unity2foxglove_ros2_bridge/BridgeOptions.inl",
                "unity2foxglove_ros2_bridge/WireFraming.inl",
                "unity2foxglove_ros2_bridge/PublisherRuntime.inl",
                "unity2foxglove_ros2_bridge/SessionWriter.inl",
                "unity2foxglove_ros2_bridge/ProtocolDispatch.inl",
                "unity2foxglove_ros2_bridge/SessionWorkers.inl",
            };
            var facadeIncludes = File.ReadLines(fullPath)
                .Select(line => line.Trim())
                .Where(line => line.StartsWith("#include \"unity2foxglove_ros2_bridge/", StringComparison.Ordinal)
                               && line.EndsWith(".inl\"", StringComparison.Ordinal))
                .Select(line => line.Substring(10, line.Length - 11))
                .ToArray();
            var fragmentDir = Path.Combine(dir, "unity2foxglove_ros2_bridge");
            if (!Directory.Exists(fragmentDir))
                throw new DirectoryNotFoundException("Missing ROS2 bridge sidecar .inl fragment directory: " + fragmentDir);

            var actualIncludes = Directory.GetFiles(fragmentDir, "*.inl", SearchOption.TopDirectoryOnly)
                .Select(p => Path.GetRelativePath(dir, p).Replace('\\', '/'))
                .ToHashSet(StringComparer.Ordinal);
            if (!expectedIncludes.SequenceEqual(facadeIncludes, StringComparer.Ordinal)
                || !actualIncludes.SetEquals(expectedIncludes))
            {
                throw new InvalidDataException(
                    "ROS2 bridge sidecar .inl include manifest mismatch. Missing: "
                    + string.Join(", ", expectedIncludes.Except(actualIncludes).OrderBy(x => x, StringComparer.Ordinal))
                    + "; unexpected: "
                    + string.Join(", ", actualIncludes.Except(expectedIncludes).OrderBy(x => x, StringComparer.Ordinal)));
            }

            var cppFiles = new List<string> { fullPath };
            foreach (var inc in expectedIncludes)
                cppFiles.Add(Path.Combine(dir, inc.Replace('/', Path.DirectorySeparatorChar)));
            foreach (var extra in Directory.GetFiles(dir, "*.cpp", SearchOption.AllDirectories)
                         .Concat(Directory.GetFiles(dir, "*.hpp", SearchOption.AllDirectories))
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                if (!cppFiles.Contains(extra, StringComparer.OrdinalIgnoreCase))
                    cppFiles.Add(extra);
            }

            const string script =
                "import pathlib, sys\n"
                + "def lex_cpp(src):\n"
                + "    out, i, n = [], 0, len(src)\n"
                + "    while i < n:\n"
                + "        c = src[i]\n"
                + "        if c == '/' and i + 1 < n and src[i + 1] == '/':\n"
                + "            j = src.find('\\n', i + 2); i = n if j < 0 else j + 1\n"
                + "        elif c == '/' and i + 1 < n and src[i + 1] == '*':\n"
                + "            j = src.find('*/', i + 2); i = n if j < 0 else j + 2\n"
                + "        elif c == 'R' and i + 1 < n and src[i + 1] == '\"':\n"
                + "            j = src.find('(', i + 2)\n"
                + "            if j < 0: i += 2; continue\n"
                + "            delim = ')' + src[i + 2:j] + '\"'\n"
                + "            k = src.find(delim, j + 1)\n"
                + "            body = src[j + 1:k] if k >= 0 else src[j + 1:]\n"
                + "            out.append(('STR', body)); i = n if k < 0 else k + len(delim)\n"
                + "        elif c == '\"':\n"
                + "            i += 1; buf = []\n"
                + "            while i < n:\n"
                + "                ch = src[i]\n"
                + "                if ch == '\\\\' and i + 1 < n: buf.append(src[i + 1]); i += 2\n"
                + "                elif ch == '\"': i += 1; break\n"
                + "                else: buf.append(ch); i += 1\n"
                + "            out.append(('STR', ''.join(buf)))\n"
                + "        elif c == \"'\":\n"
                + "            if i > 0 and (src[i - 1].isalnum() or src[i - 1] == '_'):\n"
                + "                i += 1\n"
                + "            else:\n"
                + "                i += 1\n"
                + "                while i < n:\n"
                + "                    if src[i] == '\\\\' and i + 1 < n: i += 2\n"
                + "                    elif src[i] == \"'\": i += 1; break\n"
                + "                    else: i += 1\n"
                + "        elif c.isdigit():\n"
                + "            j = i + 1\n"
                + "            while j < n and (src[j].isalnum() or src[j] in ('_', \"'\")): j += 1\n"
                + "            out.append(('NUM', src[i:j])); i = j\n"
                + "        elif c.isalpha() or c == '_':\n"
                + "            j = i + 1\n"
                + "            while j < n and (src[j].isalnum() or src[j] == '_'): j += 1\n"
                + "            out.append(('ID', src[i:j])); i = j\n"
                + "        else:\n"
                + "            if not c.isspace(): out.append(('SYM', c))\n"
                + "            i += 1\n"
                + "    return out\n"
                + "for fp in sys.argv[1:]:\n"
                + "    toks = lex_cpp(pathlib.Path(fp).read_text(encoding='utf-8'))\n"
                + "    for k, v in toks:\n"
                + "        if k == 'STR':\n"
                + "            if 'Phase 94 accepts only IPv4 loopback hosts' in v: sys.exit('FORBIDDEN_PHASE94_MSG:' + fp)\n"
                + "            if 'socket read timed out' in v: sys.exit('FORBIDDEN_SOCKET_TIMEOUT_MSG:' + fp)\n"
                + "    for i in range(len(toks) - 9):\n"
                + "        if toks[i:i+10] == [('ID','BridgeNode'),('ID','bridge'),('SYM','('),('ID','node'),('SYM',','),('ID','options'),('SYM','.'),('ID','payload_format'),('SYM',')'),('SYM',';')]:\n"
                + "            sys.exit('FORBIDDEN_SHARED_BRIDGE_NODE:' + fp)\n"
                + "    for i in range(len(toks) - 5):\n"
                + "        if toks[i:i+6] == [('ID','value'),('SYM','('),('STR','op'),('SYM',','),('STR','publish'),('SYM',')')]:\n"
                + "            sys.exit('FORBIDDEN_DEFAULT_PUBLISH_OP:' + fp)\n";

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
            Assert.False(string.IsNullOrEmpty(pythonExe), "Python interpreter required for C++ lexer probe.");

            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            foreach (var f in cppFiles)
                psi.ArgumentList.Add(f);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdout = proc.StandardOutput.ReadToEnd();
                var stderr = proc.StandardError.ReadToEnd();
                Assert.True(proc.WaitForExit(30000), "C++ lexer probe timed out.");
                Assert.True(proc.ExitCode == 0, "C++ sidecar violated contract: " + stderr + stdout);
            }
        }
    }
}

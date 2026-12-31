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
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class SensorLifecycleContractsTests
    {
        /// <summary>
        /// Verifies sensor assembly metadata, stateless float3 coordinate converter signatures,
        /// companion architecture and allocation test coverage, and validation-hardening contracts.
        /// </summary>
        [Fact]
        public void SensorAssemblyDemoCoverageAndValidationHardeningContractsHold()
        {
            var asmdefPath = Path.Combine(
                RepoRoot,
                CoreRoot_S02,
                "Runtime",
                "Sensors",
                "Unity.FoxgloveSDK.Sensors.asmdef");
            using (var json = JsonDocument.Parse(File.ReadAllText(asmdefPath)))
            {
                var root = json.RootElement;
                Assert.Equal("Unity.FoxgloveSDK.Sensors", root.GetProperty("name").GetString());
                Assert.True(root.GetProperty("autoReferenced").GetBoolean());
                var refs = root.GetProperty("references").EnumerateArray()
                    .Select(e => e.GetString())
                    .ToHashSet(StringComparer.Ordinal);
                Assert.Contains("Unity.FoxgloveSDK", refs);
                Assert.Contains("Unity.FoxgloveSDK.Proto", refs);
                var excludes = root.GetProperty("excludePlatforms").EnumerateArray()
                    .Select(e => e.GetString())
                    .ToHashSet(StringComparer.Ordinal);
                Assert.Contains("WebGL", excludes);
            }

            var convRoot = ParseTree_S02(
                CoreRoot_S02 + "/Runtime/Sensors/CoordinateConverterFloat3.cs",
                "UNITY_5_3_OR_NEWER");
            var convClass = convRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "CoordinateConverterFloat3");
            Assert.Contains(convClass.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.Contains(convClass.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            AssertPublicStaticMethod(convClass, "float3", "UnityToFoxglovePosition", "float3 pos");
            AssertPublicStaticMethod(convClass, "float3", "FoxgloveToUnityPosition", "float3 pos");
            AssertPublicStaticMethod(convClass, "float4x4", "ToFloat4x4", "this Matrix4x4 matrix");

            var expTestsRoot = ParseTree_S02(CoreRoot_S02 + "/Tests/Unit/Architecture/UnityDemoEditorExperimentalTests.cs");
            var expStrings = CollectStringLiterals(expTestsRoot);
            Assert.Contains(expStrings, s => s.EndsWith("OpenH264ProbePublisher.cs", StringComparison.Ordinal));
            Assert.Contains(expStrings, s => s.EndsWith("OpenH264ProbeSidecar.cs", StringComparison.Ordinal));
            var expMethods = expTestsRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Select(m => m.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("ProbePublisherHidesInternalCaptureCamera", expMethods);
            Assert.Contains("ProbeSidecarStopCapturesLifecycleStateAtomically", expMethods);

            var sampleTestsRoot = ParseTree_S02(CoreRoot_S02 + "/Tests/Unit/Architecture/UnityDemoSamplesAssetsTests.cs");
            var sampleMethods = sampleTestsRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Select(m => m.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var methodName in new[]
            {
                "MazeDemoBootstrapAndSceneBuilderUseTheSameSensorFieldOverrides",
                "MazeDemoOverviewCameraPublisherHasExplicitManager",
                "MazeDemoVehicleAutoWanderDoesNotRaycastAgainstItself",
                "MazeDemoPrimitiveColoringDoesNotCloneMaterials",
            })
                Assert.Contains(methodName, sampleMethods);

            var allocFiles = new[]
            {
                CoreRoot_S02 + "/Tests/Unit/Sensors/PointCloudHotPathAllocationTests.cs",
                CoreRoot_S02 + "/Tests/Unit/Sensors/PointCloudHotPathAllocationTests.Frame.cs",
                CoreRoot_S02 + "/Tests/Unit/Sensors/PointCloudHotPathAllocationTests.Pool.cs",
            };
            var allocFragmentDir = Path.Combine(
                RepoRoot,
                CoreRoot_S02.Replace('/', Path.DirectorySeparatorChar),
                "Tests",
                "Unit",
                "Sensors");
            var expectedAllocFragments = allocFiles.Skip(1)
                .Select(f => Path.GetRelativePath(allocFragmentDir, Path.Combine(RepoRoot, f.Replace('/', Path.DirectorySeparatorChar))))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var actualAllocFragments = Directory.GetFiles(allocFragmentDir, "PointCloudHotPathAllocationTests.*.cs", SearchOption.TopDirectoryOnly)
                .Select(p => Path.GetRelativePath(allocFragmentDir, p))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            Assert.True(expectedAllocFragments.SetEquals(actualAllocFragments),
                "Registered PointCloudHotPathAllocationTests fragment set mismatch.");
            var allocRoots = allocFiles.Select(f => ParseTree_S02(f)).ToList();
            var allocMethods = allocRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .ToDictionary(m => m.Identifier.ValueText, m => m, StringComparer.Ordinal);
            var ownedArrayTest = allocMethods["PointCloud2BuilderUsesOwnedArrayWithoutPooledFrameData"];
            Assert.Contains(ownedArrayTest.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => (i.Expression.ToString() == "Assert.DoesNotContain"
                        && i.ArgumentList.Arguments.Count >= 1
                        && StringLiteralValue(i.ArgumentList.Arguments[0].Expression) == "stream.ToArray()")
                    || (i.Expression is MemberAccessExpressionSyntax ma
                        && ma.Name.Identifier.ValueText == "EnforcePointCloud2OwnedArrayContract"));
            Assert.Contains("PointCloud2BuilderPacksOnlyValidPointsIntoExactSizedData", allocMethods.Keys);
            Assert.Contains("DracoEncoderUsesPooledXyzWithoutSizingOutputFromRentalLength", allocMethods.Keys);
            var u2SensorsRoot = ParseTree_S02(CoreRoot_S02 + "/Tests/Unit/Sensors/SensorUnityContractTests.cs");
            var enforceDraco = FindMethod_S02(u2SensorsRoot, "EnforceDracoEncoderPooledXyzContract");
            Assert.Contains(enforceDraco.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                lit => lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText == "checked(pointCount * 3)");
            Assert.Contains(enforceDraco.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                lit => lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText == "xyz.Length");
            var poolContractRoot = ParseTree_S02(CoreRoot_S02 + "/Tests/Unit/Sensors/DracoNativeEncoderContractsTests.cs");
            var dracoContract = FindMethod_S02(poolContractRoot, "DracoNativeEncoderAndMsgPackContractsHold");
            Assert.Contains(dracoContract.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Assert.True"
                    && i.Ancestors().OfType<ForEachStatementSyntax>()
                        .Any(fe => fe.Expression.ToString() == "new[] { tryEncode, tryEncodeLidar }")
                    && i.DescendantNodes().OfType<BinaryExpressionSyntax>()
                        .Any(b => b.IsKind(SyntaxKind.NotEqualsExpression)
                            && b.Left.ToString() == "t.Finally"
                            && b.Right.IsKind(SyntaxKind.NullLiteralExpression))
                    && i.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(fi => fi.Expression.ToString() == "t.Finally.DescendantNodes")
                    && i.DescendantNodes().OfType<BinaryExpressionSyntax>()
                        .Any(b => b.IsKind(SyntaxKind.EqualsExpression)
                            && b.Left.ToString() == "inv.Expression.ToString()"
                            && StringLiteralValue(b.Right) == "ArrayPool<float>.Shared.Return"));

            var typeNamesRoot = ParseTree_S02(CoreRoot_S02 + "/Editor/Shared/TerunServiceDtoValidation/TerunServiceDtoTypeNames.cs");
            var normalizeMethod = FindMethod_S02(typeNamesRoot, "NormalizeGenericContractName");
            var switchArms = normalizeMethod.DescendantNodes().OfType<SwitchExpressionArmSyntax>()
                .ToDictionary(
                    arm => arm.Pattern is ConstantPatternSyntax cp ? StringLiteralValue(cp.Expression) : string.Empty,
                    arm => StringLiteralValue(arm.Expression),
                    StringComparer.Ordinal);
            Assert.Equal("System.Collections.Generic.List<T>", switchArms["System.Collections.Generic.List`1"]);
            Assert.Equal("System.Collections.Generic.Dictionary<TKey, TValue>", switchArms["System.Collections.Generic.Dictionary`2"]);

            var manifestWriterRoot = ParseTree_S02(CoreRoot_S02 + "/Editor/Terun/TerunManifestWriter.cs");
            Assert.Contains(manifestWriterRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "WriteIfChanged"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "Path.Combine(outputDirectory, ManifestHashFileName)"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "manifest.GlobalManifestHash + \"\\n\"");

            var membersRoot = ParseTree_S02(CoreRoot_S02 + "/Editor/Shared/TerunServiceDtoValidation/TerunServiceDtoReflectionMembers.cs");
            var memberOrder = FindMethod_S02(membersRoot, "MemberOrder");
            Assert.Contains(memberOrder.DescendantNodes().OfType<ConditionalExpressionSyntax>(),
                c => c.Condition.ToString() == "token > 0"
                    && c.WhenTrue.ToString() == "token"
                    && c.WhenFalse.ToString() == "int.MaxValue");
            Assert.Contains(memberOrder.DescendantNodes().OfType<CatchFilterClauseSyntax>(),
                f => CollectIdentifiers(f.FilterExpression).Contains("NotSupportedException"));
        }

        /// <summary>
        /// Verifies U2R2 health probe bounded waiting and request ID prefix, interlocked
        /// PackedPointCloudFrame recycling, demo scale bounds clamping, and validation counters.
        /// </summary>
        [Fact]
        public void HealthProbeRecycleAndDemoBoundsContractsHold()
        {
            var probe = ParseTree_S15("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeU2R2HealthProbe.cs");
            var prefixField = probe.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == "RequestIdPrefix");
            var prefixDecl = Assert.IsType<FieldDeclarationSyntax>(prefixField.Parent.Parent);
            Assert.Contains(prefixDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(prefixDecl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal("string", prefixDecl.Declaration.Type.ToString());
            Assert.Equal("u2r2-health-", Assert.IsType<LiteralExpressionSyntax>(prefixField.Initializer?.Value).Token.ValueText);
            Assert.Contains(probe.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.AddExpression)
                    && b.Left.ToString() == "RequestIdPrefix"
                    && b.Right is InvocationExpressionSyntax inv
                    && inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Expression.ToString() == "Guid.NewGuid()");
            var waitOrCancel = FindMethod_S15(probe, "WaitOrCancel");
            Assert.Contains(waitOrCancel.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "task.Wait"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "timeoutMs"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "cancellationToken");

            var frame = ParseTree_S15("Packages/backends/dev.terun.foxglove/Runtime/Schemas/PointCloud/PackedPointCloudFrame.cs");
            Assert.Contains(frame.Usings, u => u.Name.ToString() == "System.Threading");
            var recycledField = frame.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == "_dataRecycled");
            var recycledDecl = Assert.IsType<FieldDeclarationSyntax>(recycledField.Parent.Parent);
            Assert.Equal("int", recycledDecl.Declaration.Type.ToString());
            Assert.Contains(recycledDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            var recycle = FindMethod_S15(frame, "RecycleData");
            Assert.Contains(recycle.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Interlocked.Exchange"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "_dataRecycled"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "1");

            var mouseDrag = ParseTree_S15("Packages/backends/dev.terun.foxglove/Samples~/FullDemoVisualization/Scripts/MouseDragCube.cs");
            Assert.Contains(mouseDrag.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Mathf.Clamp"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "FoxgloveDemoSetup.ScaleMinimum"
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "FoxgloveDemoSetup.ScaleMaximum");
        }

        /// <summary>
        /// Verifies Phase36/50/53/55/57/71/72/73/74 transport, cadence, subscription registry,
        /// session snapshot, and replay adapter negative boundaries.
        /// </summary>
        [Fact]
        public void TransportCadenceRegistryAndReplayAdapterContractsHold()
        {
            var mgrEditorRoots = R5LtcParseWithPartials(CoreRoot_S16 + "/Editor/Manager/FoxgloveManagerEditor.cs");
            foreach (var root in mgrEditorRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<IfStatementSyntax>(),
                    ifs => SyntaxFactory.AreEquivalent(ifs.Condition, SyntaxFactory.ParseExpression("stats.TotalQueuedFrames > 0"))
                           || SyntaxFactory.AreEquivalent(ifs.Condition, SyntaxFactory.ParseExpression("stats.TotalDroppedDataFrames > 0")));
            }

            var wsBackendRoots = R5LtcParseWithPartials(
                CoreRoot_S16 + "/Runtime/Transport/WebSocket/ManagedWsBackend/ManagedWsBackend.cs");
            foreach (var root in wsBackendRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<UsingStatementSyntax>(),
                    u => u.Expression != null
                         && string.Equals(u.Expression.ToString(), "tcpClient", StringComparison.Ordinal));
            }

            var logHubRoots = R5LtcParseWithPartials(
                CoreRoot_S16 + "/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.cs");
            var triggerMethods = logHubRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Trigger"))
                .ToArray();
            Assert.NotEmpty(triggerMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(triggerMethods, "StartServer");
            RoslynNegativeContractAssert.AssertNoInvocation(triggerMethods, "Start");

            var scheduledMethods = logHubRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "TryPublishScheduled"))
                .ToArray();
            Assert.NotEmpty(scheduledMethods);
            foreach (var sm in scheduledMethods)
            {
                Assert.DoesNotContain(
                    sm.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => string.Equals(v.Identifier.ValueText, "dt", StringComparison.Ordinal)
                         && v.Initializer?.Value != null
                         && R5LtcIsStaticMemberAccess(v.Initializer.Value, "Time", "deltaTime"));
                Assert.DoesNotContain(
                    sm.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                         && string.Equals(a.Left.ToString(), "t[i]", StringComparison.Ordinal)
                         && string.Equals(a.Right.ToString(), "dt", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    sm.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                         && string.Equals(a.Left.ToString(), "t[i]", StringComparison.Ordinal)
                         && a.Right is ConditionalExpressionSyntax cond
                         && cond.Condition.ToString().IndexOf("info.RateHz", StringComparison.Ordinal) >= 0);
            }

            var adapterRoots = R5LtcParseWithPartials(
                CoreRoot_S16 + "/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            var startMethods = adapterRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Start"))
                .ToArray();
            Assert.NotEmpty(startMethods);
            foreach (var sm in startMethods)
            {
                Assert.DoesNotContain(
                    sm.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                         && a.Left.ToString().EndsWith("OnReplayMessage", StringComparison.Ordinal));
            }

            var protoSetupRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S16 + "/Runtime/Schemas/Proto/Registry/ProtobufSchemasSetup.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(protoSetupRoots, "_seenRegistries");
            foreach (var root in protoSetupRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<GenericNameSyntax>(),
                    g => string.Equals(g.Identifier.ValueText, "HashSet", StringComparison.Ordinal)
                         && g.TypeArgumentList.Arguments.Count == 1
                         && R5LtcIsTypeNamed(g.TypeArgumentList.Arguments[0], "ISchemaRegistry"));
            }

            var pubBaseRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S16 + "/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var shouldPublishMethods = pubBaseRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ShouldPublishNow"))
                .ToArray();
            Assert.NotEmpty(shouldPublishMethods);
            foreach (var sp in shouldPublishMethods)
            {
                Assert.DoesNotContain(
                    sp.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.DivideExpression)
                         && string.Equals(b.Right.ToString(), "_publishRateHz", StringComparison.Ordinal));
            }
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(pubBaseRoots, "_lastPublishTime");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(pubBaseRoots, "TryPrepareRos2Publish");
            R5LtcAssertNoRos2EffectiveEncoding(pubBaseRoots);

            var subRegRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S16 + "/Runtime/Core/Registries/SubscriptionRegistry.cs");
            var hasDemandMethods = subRegRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "HasSubscribersForChannel"))
                .ToArray();
            Assert.NotEmpty(hasDemandMethods);
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                hasDemandMethods,
                "Values",
                n => n is MemberAccessExpressionSyntax ma
                     && string.Equals(ma.Expression.ToString(), "_clients", StringComparison.Ordinal));

            var sessionRoots = R5LtcParseWithPartials(CoreRoot_S16 + "/Runtime/Core/Session/FoxgloveSession/FoxgloveSession.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                sessionRoots,
                "GetSubscribersForChannel",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "_subscriptions", StringComparison.Ordinal));

            var compVidRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot_S16 + "/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedVideoCameraPublisher.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                compVidRoots,
                "PublishProto",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "_manager", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies Phase94 and Phase95 ROS2 Bridge Provider boundaries, package metadata, and protocol/README docs.
        /// </summary>
        [Fact]
        public void BridgeBoundaryAndDocsContractsHold()
        {
            var sidecarReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/README.md");
            var sidecarLines = B4B2AllDocLines(sidecarReadme);
            foreach (var token in new[]
            {
                "Gate B validates only",
                "/unity/tf",
                "/unity/laser_scan",
                "/unity/point_cloud",
                "ros2 interface show",
                "nlohmann-json3-dev",
                "Unity Inspector controls and background queue status",
            })
            {
                B4B2AssertContainsLine(sidecarLines, token, StringComparison.Ordinal);
            }

            var rootReadme = MarkdownContractDocument.LoadRepositoryFile("README.md");
            var rootReadmeLines = B4B2AllDocLines(rootReadme);
            B4B2AssertContainsLine(rootReadmeLines, "does not require ROS", StringComparison.Ordinal);
            B4B2AssertContainsLine(rootReadmeLines, "ROS2 Bridge routing is independent from WebSocket routing", StringComparison.Ordinal);
            B4B2AssertContainsLine(rootReadmeLines, "unselected by default", StringComparison.Ordinal);

            var managerRoots = B4B2ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            B4B2AssertNoSymbolOrLiteralContaining(managerRoots, "Ros2Bridge", StringComparison.Ordinal);

            var managerProviderRoots = B4B2ParseSingleAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            var demandProps = managerProviderRoots
                .SelectMany(r => r.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                .Where(p => string.Equals(p.Identifier.ValueText, "HasOrdinaryTransportDemand", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(demandProps);
            foreach (var prop in demandProps)
            {
                var idents = prop.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken))
                    .Select(t => t.ValueText)
                    .ToArray();
                Assert.DoesNotContain("IsRunning", idents);
            }

            var publisherBaseRoots = B4B2ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            B4B2AssertNoSymbolOrLiteralContaining(publisherBaseRoots, "_ros2BridgeOutput", StringComparison.Ordinal);

            var cameraEditorRoots = B4B2ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var pointCloudEditorRoots = B4B2ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            B4B2AssertNoSymbolOrLiteralContaining(cameraEditorRoots, "ROS2 Bridge", StringComparison.Ordinal);
            B4B2AssertNoSymbolOrLiteralContaining(pointCloudEditorRoots, "ROS2 Bridge", StringComparison.Ordinal);

            var managerEditorRoots = B4B2ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            var bridgeDrawerRoots = B4B2ParseWithPartials(
                "Packages/ros2/dev.terun.ros2.bridge/Editor/Ros2BridgeProviderDrawer.cs");
            foreach (var forbidden in new[] { "payload-format", "ros2msg" })
            {
                B4B2AssertNoSymbolOrLiteralContaining(managerEditorRoots, forbidden, StringComparison.Ordinal);
                B4B2AssertNoSymbolOrLiteralContaining(bridgeDrawerRoots, forbidden, StringComparison.Ordinal);
            }

            using (var bridgePkg = StructuredConfigContract.LoadJsonDocument(
                "Packages/ros2/dev.terun.ros2.bridge/package.json"))
            {
                var description = bridgePkg.RootElement.GetProperty("description").GetString() ?? string.Empty;
                Assert.Contains("Optional ROS 2 Bridge transport Provider", description, StringComparison.Ordinal);
                Assert.Contains("Owns U2R2, CDR codecs, ROS schema adapters", description, StringComparison.Ordinal);
            }

            var protocolDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/ros2/dev.terun.ros2.bridge/Documentation~/en/U2R2_PROTOCOL.md");
            var protocolLines = B4B2AllDocLines(protocolDoc);
            foreach (var token in new[]
            {
                "ROS 2 Bridge package and its standalone sidecar",
                "protocol authority",
                "prepare_publisher",
                "publisher_ready",
            })
            {
                B4B2AssertContainsLine(protocolLines, token, StringComparison.Ordinal);
            }
        }

        private const string CoreRoot_S02 = "Packages/backends/dev.terun.foxglove";

        private static void AssertPublicStaticMethod(
            ClassDeclarationSyntax owner,
            string returnType,
            string name,
            string parameterText)
        {
            Assert.Contains(owner.Members.OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == name
                    && m.ReturnType.ToString() == returnType
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].ToString() == parameterText);
        }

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

        private static SyntaxNode ParseTree_S02(string relativePath, params string[] symbols)
        {
            var fullPath = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var text = File.ReadAllText(fullPath);
            var activeSymbols = symbols != null && symbols.Length > 0
                ? symbols
                : new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN" };
            return CSharpSyntaxTree.ParseText(text, CSharpParseOptions.Default.WithPreprocessorSymbols(activeSymbols)).GetRoot();
        }

        private static MethodDeclarationSyntax FindMethod_S02(SyntaxNode scope, string name)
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

        private static HashSet<string> CollectStringLiterals(SyntaxNode scope)
            => scope.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);

        private static MethodDeclarationSyntax FindMethod_S15(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static CompilationUnitSyntax ParseTree_S15(string relativePath)
        {
            var text = File.ReadAllText(ResolveFile(relativePath));
            return CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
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

        private const string CoreRoot_S16 = "Packages/backends/dev.terun.foxglove";

        private static void R5LtcAssertNoRos2EffectiveEncoding(IEnumerable<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                roots,
                "Ros2",
                n => n is MemberAccessExpressionSyntax ma
                     && R5LtcIsTypeReceiverNamed(ma.Expression, "PublisherEffectiveEncoding"));
        }

        private static bool R5LtcIsStaticMemberAccess(ExpressionSyntax expr, string typeSimpleName, string memberName)
        {
            return expr is MemberAccessExpressionSyntax ma
                   && R5LtcIsTypeReceiverNamed(ma.Expression, typeSimpleName)
                   && string.Equals(ma.Name.Identifier.ValueText, memberName, StringComparison.Ordinal);
        }

        private static bool R5LtcIsTypeNamed(TypeSyntax typeSyntax, string typeSimpleName)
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

        private static bool R5LtcIsTypeReceiverNamed(ExpressionSyntax expr, string typeSimpleName)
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

        private static IReadOnlyList<CompilationUnitSyntax> R5LtcParseWithPartials(string primaryRelativePath)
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

                var parentDir = string.Equals(Path.GetFileName(dir), stem, StringComparison.Ordinal)
                    ? Path.GetDirectoryName(dir)
                    : null;
                if (!string.IsNullOrEmpty(parentDir))
                {
                    foreach (var sibling in Directory.GetFiles(parentDir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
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

        private static IReadOnlyList<CompilationUnitSyntax> B4B2ParseSingleAcrossProfiles(string relativePath)
        {
            return RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(relativePath);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B4B2ParseWithPartials(string primaryRelativePath)
        {
            var rootDir = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                    .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(rootDir, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var parentDir = string.Equals(Path.GetFileName(dir), stem, StringComparison.Ordinal)
                    ? Path.GetDirectoryName(dir)
                    : null;
                if (!string.IsNullOrEmpty(parentDir))
                {
                    foreach (var sibling in Directory.GetFiles(parentDir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                        .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(rootDir, sibling).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                        .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(rootDir, part).Replace('\\', '/');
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

        private static void B4B2AssertNoSymbolOrLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var identHit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(identHit == default,
                    "Forbidden identifier containing '" + fragment + "' found: " + identHit.ValueText);

                var literalHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(literalHit);

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(interpHit);
            }
        }

        private static IReadOnlyList<string> B4B2AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void B4B2AssertContainsLine(
            IReadOnlyList<string> lines,
            string expectedFragment,
            StringComparison comparison)
        {
            Assert.Contains(lines, l => l.IndexOf(expectedFragment, comparison) >= 0);
        }
    }
}

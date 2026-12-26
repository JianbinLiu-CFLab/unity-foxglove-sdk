// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-B1b Roslyn AST and registry contracts covering Phase 140H2 through Phase 140-17.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies Plan 233-B1b Roslyn AST negative boundaries and reflection registry contracts
    /// migrated from Phase 140H2, 140H, 140J, and 140-11 through 140-17 runtime validations.
    /// </summary>
    public sealed class RuntimeCadenceMcapAndSensorContractsTests
    {
        private const string VirtualImuPath = "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs";
        private const string VirtualLidarPath = "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs";
        private const string VirtualLidarEditorPath = "Packages/dev.unity2foxglove.sdk/Editor/Sensors/VirtualLidarEditor.cs";
        private const string VirtualLidarScanFramePublisherPath = "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanFramePublisher.cs";
        private const string WsSendQueuePath = "Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsSendQueue.cs";
        private const string PackedPointCloudPublisherPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.PackedPointCloud.cs";
        private const string BackgroundEncodePipelinePath = "Packages/dev.unity2foxglove.sdk/Runtime/Utilities/BackgroundEncodePipeline.cs";
        private const string ManagerPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs";
        private const string ManagerDiagnosticsPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Diagnostics.cs";
        private const string ManagerPublishingPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Publishing.cs";
        private const string ManagerPublishingMessagePackPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Publishing.MessagePack.cs";
        private const string ManagerFoxRunPublishingPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunPublishing.cs";
        private const string ManagerProvidersPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs";
        private const string RemoteMcapRangeWriterPath = "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Remote/RemoteMcapRangeWriter.cs";
        private const string RemoteMcapHttpServerPath = "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Remote/RemoteMcapHttpServer.cs";
        private const string McapDecodeRegistryPath = "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDecodeRegistry.cs";
        private const string RemoteMcapHttpRouterPath = "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Remote/RemoteMcapHttpRouter.cs";
        private const string McapDataLoaderPath = "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs";
        private const string PointCloudPackedDataBuilderPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/PointCloudPackedDataBuilder.cs";
        private const string SchemaRegistryPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Registry/ISchemaRegistry.cs";
        private const string ProtobufSchemaRegistryPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Registry/ProtobufSchemaRegistry.cs";
        private const string CameraJpegPublisherPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs";
        private const string CameraPublisherPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs";
        private const string CameraVideoPublisherPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs";
        private const string CameraVideoPipelinePath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs";
        private const string LaserScanBuilderPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Builders/LaserScanMessageBuilder.cs";
        private const string CameraCalibrationBuilderPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Builders/CameraCalibrationMessageBuilder.cs";
        private const string ImuBuilderPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Builders/ImuMessageBuilder.cs";

        /// <summary>
        /// Verifies Phase 140H2 IMU burst boundary, point-cloud error logging, and warm background worker contracts.
        /// </summary>
        [Fact]
        public void Phase140H2ImuBurstTransportAndWarmWorkerContractsHold()
        {
            var imuRoots = B1bCadParseAcrossProfiles(VirtualImuPath);
            var defaultCapConsts = imuRoots
                .SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>())
                .Where(f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword)))
                .SelectMany(f => f.Declaration.Variables)
                .Where(v => string.Equals(v.Identifier.ValueText, "DefaultMaxWebSocketSamplesPerFrame", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(defaultCapConsts);
            foreach (var c in defaultCapConsts)
            {
                Assert.True(B1bCadTryGetIntLiteral(c.Initializer?.Value, out var defaultVal) && defaultVal > 1,
                    "DefaultMaxWebSocketSamplesPerFrame must remain greater than 1.");
            }

            foreach (var root in imuRoots)
            {
                var fieldVars = root.DescendantNodes()
                    .OfType<VariableDeclaratorSyntax>()
                    .Where(v => string.Equals(v.Identifier.ValueText, "_maxWebSocketSamplesPerFrame", StringComparison.Ordinal))
                    .ToArray();
                foreach (var variable in fieldVars)
                {
                    Assert.False(B1bCadTryGetIntLiteral(variable.Initializer?.Value, out var initVal) && initVal == 1,
                        "VirtualImu._maxWebSocketSamplesPerFrame must not default to 1.");
                }

                var clampAssignments = root.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                                && a.Left is IdentifierNameSyntax id
                                && string.Equals(id.Identifier.ValueText, "_maxWebSocketSamplesPerFrame", StringComparison.Ordinal)
                                && B1bCadTryGetIntLiteral(a.Right, out var rhs) && rhs == 1)
                    .ToArray();
                Assert.Empty(clampAssignments);
            }

            var dropLogMethods = B1bCadFindMethods(imuRoots, "LogDroppedSamplesIfNeeded");
            Assert.NotEmpty(dropLogMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(dropLogMethods, "Log",
                call => B1bCadIsDebugReceiver(call));
            RoslynNegativeContractAssert.AssertNoInvocation(dropLogMethods, "LogWarning",
                call => B1bCadIsDebugReceiver(call));

            RoslynNegativeContractAssert.AssertNoInvocation(imuRoots, "ShouldPublishNow");
            RoslynNegativeContractAssert.AssertNoInvocation(imuRoots, "ShouldPublishNowFixed");

            B1bCadAssertWsSendQueueTopicAgnostic();

            var packedRoots = B1bCadParseAcrossProfiles(PackedPointCloudPublisherPath);
            foreach (var root in packedRoots)
            {
                var truncatedExceptionLogs = root.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .Where(b => b.IsKind(SyntaxKind.AddExpression)
                                && b.Left is LiteralExpressionSyntax lit
                                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                                && lit.Token.ValueText.Contains("PointCloud2 native frame subscriber failed:", StringComparison.Ordinal)
                                && b.Right is MemberAccessExpressionSyntax ma
                                && string.Equals(ma.Name.Identifier.ValueText, "Message", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(truncatedExceptionLogs);
            }

            var pipelineRoots = B1bCadParseAcrossProfiles(BackgroundEncodePipelinePath);
            var runWorkers = B1bCadFindMethods(pipelineRoots, "RunWorker");
            Assert.NotEmpty(runWorkers);
            foreach (var worker in runWorkers)
            {
                var whileLoop = worker.DescendantNodes().OfType<WhileStatementSyntax>().FirstOrDefault();
                Assert.NotNull(whileLoop);

                var waitBlock = whileLoop.DescendantNodes()
                    .OfType<IfStatementSyntax>()
                    .FirstOrDefault(i => i.Condition is BinaryExpressionSyntax bin
                                         && bin.IsKind(SyntaxKind.EqualsExpression)
                                         && bin.Left is IdentifierNameSyntax id
                                         && string.Equals(id.Identifier.ValueText, "request", StringComparison.Ordinal)
                                         && bin.Right.IsKind(SyntaxKind.NullLiteralExpression));
                Assert.NotNull(waitBlock);
                Assert.Contains(waitBlock.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    c => c.Expression is MemberAccessExpressionSyntax m
                         && string.Equals(m.Name.Identifier.ValueText, "WaitOne", StringComparison.Ordinal));
                Assert.Contains(waitBlock.Statement.DescendantNodes().OfType<ContinueStatementSyntax>(), _ => true);

                var markStoppedCalls = whileLoop.DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(c => c.Expression is MemberAccessExpressionSyntax m
                                && string.Equals(m.Name.Identifier.ValueText, "MarkStoppedIfCurrentLocked", StringComparison.Ordinal))
                    .ToArray();
                Assert.NotEmpty(markStoppedCalls);
                foreach (var call in markStoppedCalls)
                {
                    var enclosingIf = call.Ancestors().OfType<IfStatementSyntax>().FirstOrDefault();
                    Assert.NotNull(enclosingIf);
                    Assert.Contains(enclosingIf.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>(),
                        condCall => condCall.Expression is MemberAccessExpressionSyntax cm
                                    && string.Equals(cm.Name.Identifier.ValueText, "ShouldStopLocked", StringComparison.Ordinal));
                }
            }
        }

        /// <summary>
        /// Verifies Phase 140H publish cadence diagnostics, provider boundary, and transport neutrality contracts.
        /// </summary>
        [Fact]
        public void Phase140HCadenceDiagnosticsAndTransportContractsHold()
        {
            var managerRoots = B1bCadParseAcrossProfiles(ManagerPath);
            var diagnosticsRoots = B1bCadParseAcrossProfiles(ManagerDiagnosticsPath);
            foreach (var root in managerRoots.Concat(diagnosticsRoots))
            {
                var nestedCadence = root.DescendantNodes()
                    .OfType<ClassDeclarationSyntax>()
                    .Where(c => string.Equals(c.Identifier.ValueText, "PublishCadenceDiagnostics", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(nestedCadence);
            }

            RoslynNegativeContractAssert.AssertNoInvocation(diagnosticsRoots, "SetStackTraceLogType",
                call => call.Expression is MemberAccessExpressionSyntax m
                        && string.Equals(m.Expression.ToString(), "Application", StringComparison.Ordinal));

            var publishingRoots = B1bCadParseAcrossProfiles(ManagerPublishingPath)
                .Concat(B1bCadParseAcrossProfiles(ManagerPublishingMessagePackPath))
                .Concat(B1bCadParseAcrossProfiles(ManagerFoxRunPublishingPath))
                .ToArray();
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(publishingRoots, "PublishRos2");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(publishingRoots, "PublishRos2BridgeCdr");

            var providerRoots = B1bCadParseAcrossProfiles(ManagerProvidersPath);
            RoslynNegativeContractAssert.AssertNoInvocation(providerRoots, "RecordPublishCadence");

            B1bCadAssertWsSendQueueTopicAgnostic();

            var imuRoots = B1bCadParseAcrossProfiles(VirtualImuPath);
            RoslynNegativeContractAssert.AssertNoInvocation(imuRoots, "ShouldPublishNow");
            RoslynNegativeContractAssert.AssertNoInvocation(imuRoots, "ShouldPublishNowFixed");
        }

        /// <summary>
        /// Verifies Phase 140-11 MCAP DataLoader and remote HTTP non-materializing and pooled-buffer contracts.
        /// </summary>
        [Fact]
        public void Phase14011McapDataLoaderAndRemoteHttpContractsHold()
        {
            var rangeWriterRoots = B1bCadParseAcrossProfiles(RemoteMcapRangeWriterPath);
            RoslynNegativeContractAssert.AssertNoInvocation(rangeWriterRoots, "ToList");

            var serverRoots = B1bCadParseAcrossProfiles(RemoteMcapHttpServerPath);
            RoslynNegativeContractAssert.AssertNoInvocation(serverRoots, "FromSeconds",
                call => call.Expression is MemberAccessExpressionSyntax m
                        && string.Equals(m.Expression.ToString(), "TimeSpan", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 1
                        && B1bCadTryGetNumericLiteral(call.ArgumentList.Arguments[0].Expression, out var secs)
                        && Math.Abs(secs - 2.0) < 1e-9);

            var decodeRoots = B1bCadParseAcrossProfiles(McapDecodeRegistryPath);
            var decodeMethods = decodeRoots
                .SelectMany(r => r.DescendantNodes().OfType<ClassDeclarationSyntax>())
                .Where(c => string.Equals(c.Identifier.ValueText, "McapDecodeRegistry", StringComparison.Ordinal))
                .SelectMany(c => c.Members.OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "Decode", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(decodeMethods);
            B1bCadAssertNoEagerRawPayloadInDecode(decodeMethods);

            var routerRoots = B1bCadParseAcrossProfiles(RemoteMcapHttpRouterPath);
            var copyMethods = B1bCadFindMethods(routerRoots, "CopyAndCloseAsync");
            Assert.NotEmpty(copyMethods);
            foreach (var method in copyMethods)
            {
                var unpooledByteArrays = method.DescendantNodes()
                    .OfType<ArrayCreationExpressionSyntax>()
                    .Where(arr => arr.Type.ElementType is PredefinedTypeSyntax pt
                                  && pt.Keyword.IsKind(SyntaxKind.ByteKeyword))
                    .ToArray();
                Assert.Empty(unpooledByteArrays);
            }

            RoslynNegativeContractAssert.AssertNoInvocation(routerRoots, "Serialize",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "RemoteMcapOfficialManifestSerializer", StringComparison.Ordinal));

            var loaderRoots = B1bCadParseAcrossProfiles(McapDataLoaderPath);
            foreach (var root in loaderRoots)
            {
                var emptyListReturns = root.DescendantNodes()
                    .OfType<ReturnStatementSyntax>()
                    .Where(r => r.Expression is ObjectCreationExpressionSyntax obj
                                && (obj.ArgumentList == null || obj.ArgumentList.Arguments.Count == 0)
                                && obj.Type is GenericNameSyntax gn
                                && string.Equals(gn.Identifier.ValueText, "List", StringComparison.Ordinal)
                                && gn.TypeArgumentList.Arguments.Count == 1
                                && string.Equals(gn.TypeArgumentList.Arguments[0].ToString(), "McapDataLoaderMessage", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(emptyListReturns);
            }
        }

        /// <summary>
        /// Verifies Phase 140-12 and 140-13 schema registry, protobuf builder, and camera publisher contracts.
        /// </summary>
        [Fact]
        public void Phase14012And14013SchemaAndBuilderAllocationContractsHold()
        {
            var pcBuilderRoots = B1bCadParseAcrossProfiles(PointCloudPackedDataBuilderPath);
            var layoutTypes = pcBuilderRoots
                .SelectMany(r => r.DescendantNodes().OfType<TypeDeclarationSyntax>())
                .Where(t => string.Equals(t.Identifier.ValueText, "PointCloudLayout", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(layoutTypes);
            foreach (var layoutType in layoutTypes)
            {
                var listAllocs = layoutType.DescendantNodes()
                    .OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => o.Type is GenericNameSyntax gn
                                && string.Equals(gn.Identifier.ValueText, "List", StringComparison.Ordinal)
                                && gn.TypeArgumentList.Arguments.Any(a => string.Equals(a.ToString(), "PointCloudPackedField", StringComparison.Ordinal)))
                    .ToArray();
                Assert.Empty(listAllocs);
            }
            RoslynNegativeContractAssert.AssertNoInvocation(layoutTypes, "ToArray",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "fields", StringComparison.Ordinal));

            var schemaRegRoots = B1bCadParseAcrossProfiles(SchemaRegistryPath);
            var makeKeyMethods = B1bCadFindMethods(schemaRegRoots, "MakeKey");
            Assert.NotEmpty(makeKeyMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(makeKeyMethods, "NormalizeEncoding");

            var protoRegRoots = B1bCadParseAcrossProfiles(ProtobufSchemaRegistryPath);
            RoslynNegativeContractAssert.AssertNoInvocation(protoRegRoots, "OrderBy",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "neededFiles", StringComparison.Ordinal));

            var jpegRoots = B1bCadParseAcrossProfiles(CameraJpegPublisherPath);
            B1bCadAssertNoIdentifier(jpegRoots, "EnsureJpegQueues");

            var packMethods = pcBuilderRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "Pack", StringComparison.Ordinal)
                            && m.ParameterList.Parameters.Count == 3)
                .ToArray();
            Assert.NotEmpty(packMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(packMethods, "ToArray");

            var laserMethods = B1bCadFindMethods(B1bCadParseAcrossProfiles(LaserScanBuilderPath), "CreateProtobuf");
            Assert.NotEmpty(laserMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(laserMethods, "ToRequiredList");
            RoslynNegativeContractAssert.AssertNoInvocation(laserMethods, "ToListOrEmpty");

            var calMethods = B1bCadFindMethods(B1bCadParseAcrossProfiles(CameraCalibrationBuilderPath), "CreateProtobuf");
            Assert.NotEmpty(calMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(calMethods, "ToListOrEmpty");

            var imuBuilderRoots = B1bCadParseAcrossProfiles(ImuBuilderPath);
            RoslynNegativeContractAssert.AssertNoInvocation(imuBuilderRoots, "WriteLength",
                call => call.ArgumentList.Arguments.Count == 1
                        && B1bCadTryGetIntLiteral(call.ArgumentList.Arguments[0].Expression, out var len)
                        && (len == 27 || len == 36));
        }

        /// <summary>
        /// Verifies Phase 140-14 camera publisher property getter and zero-closure video submit contracts.
        /// </summary>
        [Fact]
        public void Phase14014CameraPublisherAndVideoSubmitContractsHold()
        {
            var camRoots = B1bCadParseAcrossProfiles(CameraPublisherPath);
            var resolvedProps = camRoots
                .SelectMany(r => r.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                .Where(p => string.Equals(p.Identifier.ValueText, "ResolvedOutputMode", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(resolvedProps);
            RoslynNegativeContractAssert.AssertNoInvocation(resolvedProps, "LogWarning",
                call => B1bCadIsDebugReceiver(call));

            var videoPipelineRoots = B1bCadParseAcrossProfiles(CameraVideoPipelinePath);
            var submitPipelineMethods = B1bCadFindMethods(videoPipelineRoots, "SubmitVideoFrame");
            Assert.NotEmpty(submitPipelineMethods);
            foreach (var method in submitPipelineMethods)
            {
                var funcByteArrayTypes = method.DescendantNodes()
                    .OfType<GenericNameSyntax>()
                    .Where(g => string.Equals(g.Identifier.ValueText, "Func", StringComparison.Ordinal)
                                && g.TypeArgumentList.Arguments.Count == 1
                                && g.TypeArgumentList.Arguments[0] is ArrayTypeSyntax arr
                                && arr.ElementType is PredefinedTypeSyntax pt
                                && pt.Keyword.IsKind(SyntaxKind.ByteKeyword))
                    .ToArray();
                Assert.Empty(funcByteArrayTypes);
            }

            var camVideoRoots = B1bCadParseAcrossProfiles(CameraVideoPublisherPath);
            var submitVideoMethods = B1bCadFindMethods(camVideoRoots, "SubmitVideoFrame");
            Assert.NotEmpty(submitVideoMethods);
            foreach (var method in submitVideoMethods)
            {
                var toArrayLambdas = method.DescendantNodes()
                    .OfType<LambdaExpressionSyntax>()
                    .Where(l => l.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(c => c.Expression is MemberAccessExpressionSyntax ma
                                  && string.Equals(ma.Name.Identifier.ValueText, "ToArray", StringComparison.Ordinal)))
                    .ToArray();
                Assert.Empty(toArrayLambdas);
            }

            RoslynNegativeContractAssert.AssertNoInvocation(camVideoRoots, "CopyTo",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_data", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "destination", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies Phase 140-17 VirtualImu local rate ownership, dead sensor field removal, and clean usings.
        /// </summary>
        [Fact]
        public void Phase14017VirtualLidarAndImuLifecycleContractsHold()
        {
            var imuRoots = B1bCadParseAcrossProfiles(VirtualImuPath);
            foreach (var root in imuRoots)
            {
                var fixedDeltaWrites = root.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(a => a.Left is MemberAccessExpressionSyntax ma
                                && string.Equals(ma.Expression.ToString(), "Time", StringComparison.Ordinal)
                                && string.Equals(ma.Name.Identifier.ValueText, "fixedDeltaTime", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(fixedDeltaWrites);
            }

            B1bCadAssertNoIdentifierOrString(imuRoots, "ResetStaticPhysicsOverrideState");
            B1bCadAssertNoIdentifierOrString(imuRoots, "_fixedDeltaOverrideUsers");
            B1bCadAssertNoIdentifierOrString(imuRoots, "_publishOnStart");
            B1bCadAssertNoIdentifierOrString(imuRoots, "_enableNoise");

            var onEnableMethods = B1bCadFindMethods(imuRoots, "OnEnable");
            Assert.NotEmpty(onEnableMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(onEnableMethods, "ApplyGlobalPhysicsRateOverride");

            var lidarRoots = B1bCadParseAcrossProfiles(VirtualLidarPath);
            var lidarEditorRoots = B1bCadParseAcrossProfiles(VirtualLidarEditorPath);
            B1bCadAssertNoIdentifierOrString(lidarRoots, "_scanSubSteps");
            B1bCadAssertNoIdentifierOrString(lidarEditorRoots, "_scanSubSteps");

            var scanFramePubRoots = B1bCadParseAcrossProfiles(VirtualLidarScanFramePublisherPath);
            foreach (var root in scanFramePubRoots)
            {
                var selfUsings = root.DescendantNodes()
                    .OfType<UsingDirectiveSyntax>()
                    .Where(u => u.Alias == null
                                && string.Equals(u.Name?.ToString(), "Unity.FoxgloveSDK.Components", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(selfUsings);
            }
        }

        /// <summary>
        /// Verifies PhaseValidationRegistry wiring for Phase 140H2 through Phase 140-17.
        /// </summary>
        [Fact]
        public void Phase140HTo14017RegistryWiringContractsHold()
        {
            var entries = PhaseRegistryReflectionContract.LoadAllKnownEntries();
            PhaseRegistryReflectionContract.AssertNoDuplicateFlags(entries);

            B1bCadAssertRegistryEntry(entries, "--phase140h2", "Phase140H2Validation.Validate",
                "Phase 140H2: IMU WebSocket visualization burst boundary validation");
            B1bCadAssertRegistryEntry(entries, "--phase140h", "Phase140HValidation.Validate",
                "Phase 140H: publish cadence diagnostics and fixed-time scheduler boundary validation");
            B1bCadAssertRegistryEntry(entries, "--phase140j", "Phase140JValidation.Validate",
                "Phase 140J: replay enable-failure diagnostics and cursor gate validation");
            B1bCadAssertRegistryEntry(entries, "--phase140-11", "Phase140_11Validation.Validate", null);
            B1bCadAssertRegistryEntry(entries, "--phase140-12", "Phase140_12Validation.Validate", null);
            B1bCadAssertRegistryEntry(entries, "--phase140-13", "Phase140_13Validation.Validate", null);
            B1bCadAssertRegistryEntry(entries, "--phase140-14", "Phase140_14Validation.Validate", null);
            B1bCadAssertRegistryEntry(entries, "--phase140-16", "Phase140_16Validation.Validate", null);
            B1bCadAssertRegistryEntry(entries, "--phase140-17", "Phase140_17Validation.Validate",
                "Phase 140-17: regression coverage for virtual LiDAR and IMU sensor lifecycle fixes");
        }

        /// <summary>
        /// Verifies that the eager raw-payload Decode guard rejects both member-access and initializer regressions.
        /// </summary>
        [Fact]
        public void DecodeRawPayloadGuardRejectsMemberAccessAndInitializerRegressions()
        {
            var validTree = CSharpSyntaxTree.ParseText(
                "class C { object Decode(object raw) { var d = new M { Raw = raw }; var dec = ResolveDecoder(raw); d.Payload = dec.Decode(raw) ?? McapDecodedPayload.Raw(raw.Data); return d; } }");
            B1bCadAssertNoEagerRawPayloadInDecode(validTree.GetCompilationUnitRoot().DescendantNodes().OfType<MethodDeclarationSyntax>());

            var memberAccessRegression = CSharpSyntaxTree.ParseText(
                "class C { object Decode(object raw) { var d = new M { Raw = raw }; d.Payload = McapDecodedPayload.Raw(raw.Data); var dec = ResolveDecoder(raw); return d; } }");
            Assert.ThrowsAny<Exception>(() =>
                B1bCadAssertNoEagerRawPayloadInDecode(memberAccessRegression.GetCompilationUnitRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()));

            var initializerRegression = CSharpSyntaxTree.ParseText(
                "class C { object Decode(object raw) { var d = new M { Raw = raw, Payload = McapDecodedPayload.Raw(raw.Data) }; var dec = ResolveDecoder(raw); return d; } }");
            Assert.ThrowsAny<Exception>(() =>
                B1bCadAssertNoEagerRawPayloadInDecode(initializerRegression.GetCompilationUnitRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()));
        }

        private static void B1bCadAssertNoEagerRawPayloadInDecode(IEnumerable<MethodDeclarationSyntax> decodeMethods)
        {
            foreach (var method in decodeMethods)
            {
                var eagerRawAssignments = method.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(a => B1bCadIsPayloadTarget(a.Left) && B1bCadIsMcapRawInvocation(B1bCadUnwrapParens(a.Right)))
                    .ToArray();
                Assert.Empty(eagerRawAssignments);

                var resolveCalls = method.DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(inv => B1bCadIsResolveDecoderInvocation(inv))
                    .OrderBy(inv => inv.SpanStart)
                    .ToArray();
                Assert.NotEmpty(resolveCalls);

                var firstResolveStart = resolveCalls[0].SpanStart;
                var rawBeforeResolve = method.DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(inv => B1bCadIsMcapRawInvocation(inv) && inv.SpanStart < firstResolveStart)
                    .ToArray();
                Assert.Empty(rawBeforeResolve);
            }
        }

        private static bool B1bCadIsPayloadTarget(ExpressionSyntax left)
        {
            var expr = B1bCadUnwrapParens(left);
            if (expr is IdentifierNameSyntax id)
                return string.Equals(id.Identifier.ValueText, "Payload", StringComparison.Ordinal);
            if (expr is MemberAccessExpressionSyntax ma)
                return string.Equals(ma.Name.Identifier.ValueText, "Payload", StringComparison.Ordinal);
            return false;
        }

        private static bool B1bCadIsMcapRawInvocation(ExpressionSyntax expr)
        {
            return expr is InvocationExpressionSyntax inv
                   && inv.Expression is MemberAccessExpressionSyntax ma
                   && string.Equals(ma.Expression.ToString(), "McapDecodedPayload", StringComparison.Ordinal)
                   && string.Equals(ma.Name.Identifier.ValueText, "Raw", StringComparison.Ordinal);
        }

        private static bool B1bCadIsResolveDecoderInvocation(InvocationExpressionSyntax inv)
        {
            if (inv.Expression is IdentifierNameSyntax id)
                return string.Equals(id.Identifier.ValueText, "ResolveDecoder", StringComparison.Ordinal);
            if (inv.Expression is MemberAccessExpressionSyntax ma)
                return string.Equals(ma.Name.Identifier.ValueText, "ResolveDecoder", StringComparison.Ordinal);
            return false;
        }

        private static ExpressionSyntax B1bCadUnwrapParens(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;
            return expr;
        }

        private static void B1bCadAssertWsSendQueueTopicAgnostic()
        {
            var queueRoots = B1bCadParseAcrossProfiles(WsSendQueuePath);
            foreach (var root in queueRoots)
            {
                var publicTopicMembers = root.DescendantNodes()
                    .OfType<MemberDeclarationSyntax>()
                    .Where(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword)))
                    .Where(m =>
                        (m is PropertyDeclarationSyntax p
                         && ((string.Equals(p.Identifier.ValueText, "Topic", StringComparison.Ordinal)
                              && string.Equals(p.Type.ToString(), "string", StringComparison.Ordinal))
                             || (string.Equals(p.Identifier.ValueText, "ChannelId", StringComparison.Ordinal)
                                 && string.Equals(p.Type.ToString(), "uint", StringComparison.Ordinal))))
                        || (m is FieldDeclarationSyntax f
                            && ((string.Equals(f.Declaration.Type.ToString(), "string", StringComparison.Ordinal)
                                 && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "Topic", StringComparison.Ordinal)))
                                || (string.Equals(f.Declaration.Type.ToString(), "uint", StringComparison.Ordinal)
                                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "ChannelId", StringComparison.Ordinal))))))
                    .ToArray();
                Assert.Empty(publicTopicMembers);

                var cadenceIdentifiers = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && t.ValueText.Contains("PublishCadence", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(cadenceIdentifiers);

                var cadenceOrTopicStrings = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    .Where(t => t.ValueText.Contains("PublishCadence", StringComparison.Ordinal)
                                || t.ValueText.Contains("topic=", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(cadenceOrTopicStrings);
            }
        }

        private static void B1bCadAssertRegistryEntry(
            IReadOnlyList<PhaseRegistryEntry> entries,
            string flag,
            string expectedTarget,
            string expectedDescription)
        {
            var entry = PhaseRegistryReflectionContract.RequireFlagEntry(entries, flag);
            Assert.Equal("Ci", entry.Kind);
            Assert.Equal(expectedTarget, entry.TargetMethodExpression);
            if (expectedDescription != null)
                Assert.Equal(expectedDescription, entry.Description);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B1bCadParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in B1bCadCollectSourceSet(relativePath))
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }

        private static IReadOnlyList<string> B1bCadCollectSourceSet(string relativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var results = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var dir = Path.GetDirectoryName(fullPath);
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            var decomposedDir = Path.Combine(dir, "Decomposed", stem);
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    results.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }
            return results;
        }

        private static MethodDeclarationSyntax[] B1bCadFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }

        private static bool B1bCadIsDebugReceiver(InvocationExpressionSyntax call)
        {
            if (!(call.Expression is MemberAccessExpressionSyntax ma))
                return false;
            var receiver = ma.Expression.ToString();
            return string.Equals(receiver, "Debug", StringComparison.Ordinal)
                   || string.Equals(receiver, "UnityEngine.Debug", StringComparison.Ordinal);
        }

        private static bool B1bCadTryGetIntLiteral(ExpressionSyntax expr, out int value)
        {
            value = 0;
            if (expr is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.NumericLiteralExpression)
                && lit.Token.Value is int intVal)
            {
                value = intVal;
                return true;
            }
            return false;
        }

        private static bool B1bCadTryGetNumericLiteral(ExpressionSyntax expr, out double value)
        {
            value = 0;
            if (expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.NumericLiteralExpression))
            {
                if (lit.Token.Value is int i) { value = i; return true; }
                if (lit.Token.Value is long l) { value = l; return true; }
                if (lit.Token.Value is double d) { value = d; return true; }
                if (lit.Token.Value is float f) { value = f; return true; }
            }
            return false;
        }

        private static void B1bCadAssertNoIdentifier(IEnumerable<SyntaxNode> scopes, string identifier)
        {
            foreach (var scope in scopes)
            {
                var matches = scope.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && string.Equals(t.ValueText, identifier, StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(matches);
            }
        }

        private static void B1bCadAssertNoIdentifierOrString(IEnumerable<SyntaxNode> scopes, string symbol)
        {
            foreach (var scope in scopes)
            {
                var idMatches = scope.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && string.Equals(t.ValueText, symbol, StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(idMatches);

                var strMatches = scope.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    .Where(t => t.ValueText.Contains(symbol, StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(strMatches);
            }
        }
    }
}

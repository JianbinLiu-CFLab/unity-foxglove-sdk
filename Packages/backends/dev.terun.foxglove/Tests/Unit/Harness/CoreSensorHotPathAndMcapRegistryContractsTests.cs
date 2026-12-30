// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row Roslyn AST negative contracts for Plan 233-R1 (Phases 51, 134_17, 138P, and 138Q core/sensor hot-path and decomposition boundaries).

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
    /// Enforces multi-profile Roslyn AST negative contracts replacing source-text assertions in
    /// Phase134_17Validation, Phase138PValidation, Phase138QValidation, and Phase51Validation (Wave 233-R1).
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class CoreSensorHotPathAndMcapRegistryContractsTests
    {
        /// <summary>
        /// Verifies Phase134_17 Terun descriptor/manifest guards, Phase138P sensor/worker/registry
        /// hot-path guards, and Phase138Q Manager/VirtualLidar/Camera decomposition guards.
        /// </summary>
        [Fact]
        public void Phase13417And138SensorDecompositionAndHotPathContractsHold()
        {
            var manifestBuilderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestBuilder.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(manifestBuilderRoots, "SupportsRos2");
            R1P51AssertNoLiteral(manifestBuilderRoots, "SupportsRos2");

            var validatorRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationModelValidator.cs");
            Assert.Contains(validatorRoots, r => r.SyntaxTree.FilePath.EndsWith("ValidationRules.cs", StringComparison.Ordinal));
            Assert.Contains(validatorRoots, r => r.SyntaxTree.FilePath.EndsWith("ValidationTopology.cs", StringComparison.Ordinal));
            R1P51AssertTerunValidatorContracts(validatorRoots);

            var descWriterRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationDescriptorJsonWriter.cs");
            RoslynNegativeContractAssert.AssertNoObjectCreation(descWriterRoots, "ArgumentOutOfRangeException");

            var identRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/IdentifierUtils.cs");
            foreach (var root in identRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ConditionalExpressionSyntax>(),
                    c => SyntaxFactory.AreEquivalent(c.Condition, SyntaxFactory.ParseExpression("sb.Length == 0"))
                         && c.WhenTrue is LiteralExpressionSyntax lit
                         && lit.IsKind(SyntaxKind.StringLiteralExpression)
                         && string.Equals(lit.Token.ValueText, "TerunSource", StringComparison.Ordinal));
            }

            var modelRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationModel.cs");
            Assert.Contains(modelRoots, r => r.SyntaxTree.FilePath.EndsWith("GenerationMember.cs", StringComparison.Ordinal));
            R1P51AssertTerunModelConstructorContracts(modelRoots);

            var imuRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs");
            var createSamples = imuRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "CreateSample"))
                .ToArray();
            Assert.NotEmpty(createSamples);
            RoslynNegativeContractAssert.AssertNoInvocation(
                createSamples,
                "UnityToFoxglovePosition",
                inv => inv.ArgumentList.Arguments.Count == 1
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "angularBody", StringComparison.Ordinal));

            var packedRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/PointCloud/PointCloudPackedDataBuilder.cs");
            var nsMethods = packedRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "TimeOffsetSecondsToNanoseconds"))
                .ToArray();
            Assert.NotEmpty(nsMethods);
            foreach (var method in nsMethods)
            {
                Assert.DoesNotContain(method.DescendantTokens(), t =>
                    t.IsKind(SyntaxKind.DecimalKeyword)
                    || (t.IsKind(SyntaxKind.IdentifierToken) && string.Equals(t.ValueText, "Decimal", StringComparison.Ordinal)));
            }

            var subRegRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Registries/SubscriptionRegistry.cs");
            RoslynNegativeContractAssert.AssertNoObjectCreation(
                subRegRoots,
                "HashSet",
                creation => creation.Type is GenericNameSyntax g
                            && g.TypeArgumentList.Arguments.Count == 1
                            && g.TypeArgumentList.Arguments[0] is TupleTypeSyntax tup
                            && tup.Elements.Count == 2
                            && tup.Elements.All(e => e.Identifier.IsKind(SyntaxKind.None)
                                                     && e.Type is PredefinedTypeSyntax pt
                                                     && pt.Keyword.IsKind(SyntaxKind.UIntKeyword)));
            var copyAndGetSubMethods = subRegRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "CopySubscribersForChannel")
                    .Concat(RoslynNegativeContractAssert.FindMethodsByName(r, "GetSubscribersForChannel")))
                .ToArray();
            Assert.NotEmpty(copyAndGetSubMethods);
            RoslynNegativeContractAssert.AssertNoObjectCreation(copyAndGetSubMethods, "HashSet");
            RoslynNegativeContractAssert.AssertNoInvocation(
                subRegRoots,
                "Contains",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "subscribers", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].Expression is TupleExpressionSyntax tup
                       && tup.Arguments.Count == 2
                       && string.Equals(tup.Arguments[0].Expression.ToString(), "clientId", StringComparison.Ordinal)
                       && string.Equals(tup.Arguments[1].Expression.ToString(), "subscriptionId", StringComparison.Ordinal));

            var pcPubRoots = R1P51ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            foreach (var retiredField in new[]
            {
                "_dracoEncodeWorkerGeneration",
                "_packedPointCloudWorkerGeneration",
                "_dracoEncodeWorkerRunning",
                "_packedPointCloudWorkerRunning",
            })
            {
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(pcPubRoots, retiredField);
            }

            var pipelineRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraJpegPipeline.cs");
            var workerLoops = pipelineRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "EncodeJpegWorkerLoop"))
                .ToArray();
            Assert.NotEmpty(workerLoops);
            foreach (var loop in workerLoops)
            {
                Assert.DoesNotContain(
                    loop.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                    ca => string.Equals(ca.Expression.ToString(), "_workerSignal", StringComparison.Ordinal)
                          && ca.WhenNotNull is InvocationExpressionSyntax inv
                          && inv.Expression is MemberBindingExpressionSyntax mb
                          && string.Equals(mb.Name.Identifier.ValueText, "WaitOne", StringComparison.Ordinal));
            }

            var camJpegRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs");
            var stopWorkers = camJpegRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "StopJpegWorker"))
                .ToArray();
            Assert.NotEmpty(stopWorkers);
            RoslynNegativeContractAssert.AssertNoInvocation(
                stopWorkers,
                "Dispose",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "_workerSignal", StringComparison.Ordinal));

            var timingRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraReadbackTiming.cs");
            foreach (var root in timingRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<GenericNameSyntax>(),
                    g => string.Equals(g.Identifier.ValueText, "Dictionary", StringComparison.Ordinal)
                         && g.TypeArgumentList.Arguments.Count == 2
                         && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "ulong", StringComparison.Ordinal)
                         && string.Equals(g.TypeArgumentList.Arguments[1].ToString(), "long", StringComparison.Ordinal));
            }

            var managerRoots = R1P51ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            foreach (var retiredClock in new[] { "_sensorClockInitialized", "_sensorClockEpochUnixNs", "_sensorClockEpochPhysSeconds" })
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(managerRoots, retiredClock);

            var lidarRoots = R1P51ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidar.cs");
            foreach (var retiredLidar in new[]
            {
                "_diagnosticScans", "_diagnosticCompleteMsTotal", "_diagnosticBuildMsTotal", "_diagnosticAppendMsTotal",
                "_scanClockInitialized", "_scanEpochUnixNs", "_scanEpochPhysSeconds", "ComputeScanStartUnixNs",
                "_commands", "_results", "_rayTimeOffsets", "_rayRings", "_pointData",
            })
            {
                RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(lidarRoots, retiredLidar);
            }
            foreach (var root in lidarRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => string.Equals(v.Identifier.ValueText, "columnCounts", StringComparison.Ordinal)
                         && v.Initializer?.Value is ArrayCreationExpressionSyntax);
                Assert.DoesNotContain(root.DescendantTrivia(), tr =>
                    (tr.IsKind(SyntaxKind.SingleLineCommentTrivia) || tr.IsKind(SyntaxKind.MultiLineCommentTrivia))
                    && tr.ToFullString().IndexOf("Bucket ray indices by column once", StringComparison.Ordinal) >= 0);
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                    c => c.Type.ToString().EndsWith("System.Numerics.Vector3", StringComparison.Ordinal)
                         && c.ArgumentList != null
                         && c.ArgumentList.Arguments.Count == 3
                         && string.Equals(c.ArgumentList.Arguments[0].Expression.ToString(), "value.x", StringComparison.Ordinal)
                         && string.Equals(c.ArgumentList.Arguments[1].Expression.ToString(), "value.y", StringComparison.Ordinal)
                         && string.Equals(c.ArgumentList.Arguments[2].Expression.ToString(), "value.z", StringComparison.Ordinal));
            }

            var sensorUnitRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/SensorUnitProfile.cs");
            Assert.Empty(sensorUnitRoots.SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "CleanNearZero")));
        }

        /// <summary>
        /// Verifies Phase51 MCAP writer/replay, service registry/session, asset registry lock-IO,
        /// runtime start rollback, WebSocket client-ID allocation, graph flush, and registry hot-path guards.
        /// </summary>
        [Fact]
        public void Phase51CoreTransportMcapSessionAndRegistryContractsHold()
        {
            var mcapWriterRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Writer/McapWriter.cs");
            foreach (var root in mcapWriterRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                    f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                         && f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                         && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                         && string.Equals(f.Declaration.Type.ToString(), "byte[]", StringComparison.Ordinal)
                         && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "Magic", StringComparison.Ordinal)));
            }
            foreach (var methodName in new[]
            {
                "WriteHeader", "WriteSchema", "WriteChannel", "WriteMessage",
                "WriteMetadata", "WriteDataEnd", "WriteFooter", "WriteSummaryOffset",
            })
            {
                var methods = mcapWriterRoots
                    .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, methodName))
                    .Where(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword)))
                    .ToArray();
                Assert.NotEmpty(methods);
                RoslynNegativeContractAssert.AssertNoObjectCreation(methods, "MemoryStream");
                RoslynNegativeContractAssert.AssertNoInvocation(methods, "ToArray");
            }

            var serviceRegRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Services/FoxgloveServiceRegistry.cs");
            var drainCompleted = serviceRegRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "DrainCompleted"))
                .ToArray();
            Assert.NotEmpty(drainCompleted);
            RoslynNegativeContractAssert.AssertNoInvocation(
                drainCompleted,
                "ToList",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "_pending", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                serviceRegRoots,
                "Count",
                node => node is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_pending.Keys", StringComparison.Ordinal));

            var sessionSvcRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.Services.cs");
            var drainCalls = sessionSvcRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "DrainServiceCalls"))
                .ToArray();
            Assert.NotEmpty(drainCalls);
            RoslynNegativeContractAssert.AssertNoInvocation(
                drainCalls,
                "GetString",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "Encoding.UTF8", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 1
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "call.Payload", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(
                drainCalls,
                "Parse",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "JToken", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 1
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "payloadStr", StringComparison.Ordinal));

            var assetRegRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Assets/FoxgloveAssetRegistry.cs");
            var lockStatements = assetRegRoots
                .SelectMany(r => r.DescendantNodes().OfType<LockStatementSyntax>())
                .Where(l => string.Equals(l.Expression.ToString(), "_lock", StringComparison.Ordinal))
                .Select(l => l.Statement)
                .ToArray();
            Assert.NotEmpty(lockStatements);
            RoslynNegativeContractAssert.AssertNoInvocation(lockStatements, "Exists",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && (string.Equals(ma.Expression.ToString(), "File", StringComparison.Ordinal)
                           || string.Equals(ma.Expression.ToString(), "Directory", StringComparison.Ordinal)));
            RoslynNegativeContractAssert.AssertNoObjectCreation(lockStatements, "FileInfo");
            RoslynNegativeContractAssert.AssertNoInvocation(lockStatements, "ReadAllBytes");

            var runtimeRoots = R1P51ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.cs");
            var startMethods = runtimeRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Start"))
                .Where(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword)))
                .ToArray();
            Assert.NotEmpty(startMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(
                startMethods,
                "Throw",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && ma.Expression is InvocationExpressionSyntax cap
                       && cap.Expression is MemberAccessExpressionSyntax capMa
                       && string.Equals(capMa.Expression.ToString(), "ExceptionDispatchInfo", StringComparison.Ordinal)
                       && string.Equals(capMa.Name.Identifier.ValueText, "Capture", StringComparison.Ordinal));

            var wsBackendRoots = R1P51ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/ManagedWsBackend.cs");
            foreach (var root in wsBackendRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<CastExpressionSyntax>(),
                    c => string.Equals(c.Type.ToString(), "uint", StringComparison.Ordinal)
                         && c.Expression is InvocationExpressionSyntax inv
                         && inv.Expression is MemberAccessExpressionSyntax ma
                         && string.Equals(ma.Expression.ToString(), "Interlocked", StringComparison.Ordinal)
                         && string.Equals(ma.Name.Identifier.ValueText, "Increment", StringComparison.Ordinal)
                         && inv.ArgumentList.Arguments.Count == 1
                         && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "_nextClientId", StringComparison.Ordinal));
            }

            var graphHandlerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionGraphHandler.cs");
            var flushMethods = graphHandlerRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "FlushClaimedMetadataSnapshot"))
                .ToArray();
            Assert.NotEmpty(flushMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(
                flushMethods,
                "SendText",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "_transport", StringComparison.Ordinal));

            var replayRoots = R1P51ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Replay/McapReplayEngine.cs");
            var pendingQueueRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Replay/McapReplayPendingQueue.cs");
            var tickMethods = replayRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Tick"))
                .Where(m => m.ParameterList.Parameters.Count == 2)
                .ToArray();
            var popPendingMethods = replayRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "PopPending"))
                .ToArray();
            Assert.NotEmpty(tickMethods);
            Assert.NotEmpty(popPendingMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(tickMethods, "RemoveAt",
                inv => inv.ArgumentList.Arguments.Count == 1 && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "0", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(popPendingMethods, "RemoveAt",
                inv => inv.ArgumentList.Arguments.Count == 1 && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "0", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(pendingQueueRoots, "RemoveAt",
                inv => inv.ArgumentList.Arguments.Count == 1 && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "0", StringComparison.Ordinal));

            var seekMethods = replayRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "Seek"))
                .ToArray();
            Assert.NotEmpty(seekMethods);
            foreach (var seek in seekMethods)
            {
                Assert.DoesNotContain(
                    seek.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.IsKind(SyntaxKind.LessThanExpression)
                         && string.Equals(b.Left.ToString(), "_currentChunkIdx", StringComparison.Ordinal)
                         && string.Equals(b.Right.ToString(), "-1", StringComparison.Ordinal));
            }
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(replayRoots, "AddHistoryMessage");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(replayRoots, "FindHistoryInsertIndex");
            RoslynNegativeContractAssert.AssertNoInvocation(
                replayRoots,
                "WriteLine",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "Console.Error", StringComparison.Ordinal));

            var connGraphRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Registries/ConnectionGraphRegistry.cs");
            var snapshotMethods = connGraphRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "GetSnapshot"))
                .ToArray();
            Assert.NotEmpty(snapshotMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(snapshotMethods, "Select");
            RoslynNegativeContractAssert.AssertNoInvocation(snapshotMethods, "ToList");

            var subRegRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Registries/SubscriptionRegistry.cs");
            var removeChannelMethods = subRegRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "RemoveChannel"))
                .ToArray();
            Assert.NotEmpty(removeChannelMethods);
            RoslynNegativeContractAssert.AssertNoObjectCreation(
                removeChannelMethods,
                "List",
                creation => creation.Type is GenericNameSyntax g
                            && g.TypeArgumentList.Arguments.Count == 1
                            && g.TypeArgumentList.Arguments[0] is PredefinedTypeSyntax pt
                            && pt.Keyword.IsKind(SyntaxKind.UIntKeyword));
            foreach (var method in removeChannelMethods)
            {
                Assert.DoesNotContain(
                    method.DescendantNodes().OfType<GenericNameSyntax>(),
                    g => string.Equals(g.Identifier.ValueText, "List", StringComparison.Ordinal)
                         && g.TypeArgumentList.Arguments.Count == 1
                         && g.TypeArgumentList.Arguments[0] is PredefinedTypeSyntax pt
                         && pt.Keyword.IsKind(SyntaxKind.UIntKeyword));
                Assert.DoesNotContain(
                    method.DescendantNodes().OfType<ForEachVariableStatementSyntax>(),
                    fe => string.Equals(fe.Expression.ToString(), "_clients", StringComparison.Ordinal)
                          && fe.Variable.DescendantNodesAndSelf().OfType<SingleVariableDesignationSyntax>()
                              .Select(v => v.Identifier.ValueText)
                              .SequenceEqual(new[] { "clientId", "subs" }, StringComparer.Ordinal));
            }
        }

        /// <summary>
        /// Verifies that the Phase134_17 decomposed validator and generation-model negative contracts catch
        /// regressions injected into decomposed implementation sections (134-17-D1, 134-17-D4, and 134-17-E4).
        /// </summary>
        [Fact]
        public void Phase13417DecomposedValidatorAndModelContractsCatchMutations()
        {
            var cleanValidator = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class V { static readonly string[] Prefixes = { \"NativeArray\" }; void Check(object diagnostics, object member) { AddError(diagnostics, \"TERUN008\", member, \"bad\"); foreach (var prefix in Prefixes) { } } }",
                "Decomposed/TerunGenerationModelValidator/ValidationTopology.cs");
            R1P51AssertTerunValidatorContracts(cleanValidator);

            var badDiagValidator = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class V { void Check(object diagnostics, object member) { AddError(diagnostics, \"TERUN001\", member, \"bad\"); } }",
                "Decomposed/TerunGenerationModelValidator/ValidationRules.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R1P51AssertTerunValidatorContracts(badDiagValidator));

            var badPrefixAllocValidator = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class V { void Check() { foreach (var prefix in new[] { \"NativeArray\", \"NativeSlice\" }) { } } }",
                "Decomposed/TerunGenerationModelValidator/ValidationTopology.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R1P51AssertTerunValidatorContracts(badPrefixAllocValidator));

            var cleanModel = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class M { public M(string rawTypeName) : this(rawTypeName, null) {} public M(string rawTypeName, string normalized) { var x = TerunEmissionTypeNameFormatter.NormalizeCSharpTypeName(rawTypeName); } }",
                "Decomposed/TerunGenerationModel/GenerationMember.cs");
            R1P51AssertTerunModelConstructorContracts(cleanModel);

            var badModelChaining = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class M { public M(string rawTypeName) : this(rawTypeName, TerunEmissionTypeNameFormatter.NormalizeCSharpTypeName(rawTypeName)) {} public M(string rawTypeName, string normalized) {} }",
                "Decomposed/TerunGenerationModel/GenerationMember.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R1P51AssertTerunModelConstructorContracts(badModelChaining));

            var badQualifiedModelChaining = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class M { public M(string rawTypeName) : this(rawTypeName, Unity.FoxgloveSDK.Editor.TerunEmissionTypeNameFormatter.NormalizeCSharpTypeName(rawTypeName)) {} public M(string rawTypeName, string normalized) {} }",
                "Decomposed/TerunGenerationModel/GenerationMember.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => R1P51AssertTerunModelConstructorContracts(badQualifiedModelChaining));
        }

        private static void R1P51AssertTerunValidatorContracts(IReadOnlyList<CompilationUnitSyntax> validatorRoots)
        {
            RoslynNegativeContractAssert.AssertNoInvocation(
                validatorRoots,
                "AddError",
                inv => inv.ArgumentList.Arguments.Count >= 3
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "diagnostics", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax lit
                       && lit.IsKind(SyntaxKind.StringLiteralExpression)
                       && string.Equals(lit.Token.ValueText, "TERUN001", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments[2].Expression.ToString().StartsWith("member", StringComparison.Ordinal));
            foreach (var root in validatorRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ForEachStatementSyntax>(),
                    fe => string.Equals(fe.Identifier.ValueText, "prefix", StringComparison.Ordinal)
                          && (fe.Expression is ImplicitArrayCreationExpressionSyntax
                              || fe.Expression is ArrayCreationExpressionSyntax));
            }
        }

        private static void R1P51AssertTerunModelConstructorContracts(IReadOnlyList<CompilationUnitSyntax> modelRoots)
        {
            RoslynNegativeContractAssert.AssertNoInvocation(
                modelRoots,
                "NormalizeCSharpTypeName",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(R1P51ExtractTerminalIdentifier(ma.Expression), "TerunEmissionTypeNameFormatter", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 1
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "rawTypeName", StringComparison.Ordinal)
                       && inv.Ancestors().OfType<ConstructorInitializerSyntax>().Any());
        }

        private static string R1P51ExtractTerminalIdentifier(ExpressionSyntax expr)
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

        private static IReadOnlyList<CompilationUnitSyntax> R1P51ParseWithPartials(string primaryRelativePath)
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

        private static void R1P51AssertNoLiteral(IEnumerable<SyntaxNode> nodes, string fragment)
        {
            foreach (var node in nodes)
            {
                foreach (var token in node.DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.StringLiteralToken) || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    {
                        Assert.False(
                            token.ValueText.IndexOf(fragment, StringComparison.Ordinal) >= 0,
                            "Forbidden literal containing '" + fragment + "': " + token.ValueText);
                    }
                }
            }
        }
    }
}

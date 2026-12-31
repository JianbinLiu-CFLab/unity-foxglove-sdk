// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Architecture
// Purpose: Check Bridge worker and Unity provider wiring in their active compilation contexts.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity2Foxglove.Ros2Bridge.UnitTests.Harness;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Architecture
{
    public sealed class BridgeProviderWiringTests
    {
        private const string RuntimePath = "Packages/ros2/dev.terun.ros2.bridge/Runtime/";
        private const string WorkerPath = RuntimePath + "Ros2Bridge/Ros2BridgeWorkerLease/";
        private const string ProviderPath = RuntimePath + "Ros2Bridge/Ros2BridgeTransportProvider/";
        private const string ProviderParts = ProviderPath;
        private const string GeneratedCodecPath = RuntimePath + "Schemas/Ros2Msg/Generated/Ros2BridgeGeneratedMessageCodec.cs";
        private const string NativePath = "Packages/ros2/dev.terun.ros2.native/Runtime/Native/";

        [Fact]
        public void WorkerEntryForwardsTheLeaseGenerationAndUsesBoundedAutoResetWaits()
        {
            var signal = typeof(Ros2BridgeWorkerLease).GetField("_signal",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.Equal(typeof(AutoResetEvent), signal.FieldType);
            var entry = BridgeContractMethod(WorkerPath + "Ros2BridgeWorkerLease.Control.cs", "WorkerEntry");
            AssertBridgeInvocation(entry, "start.Lease.WorkerLoop(start.Generation)");
            var loop = BridgeContractMethod(WorkerPath + "Ros2BridgeWorkerLease.WorkerLoop.cs", "WorkerLoop");
            AssertBridgeInvocation(loop, "_signal.WaitOne(_reconnectIntervalMs)");
            AssertBridgeInvocation(loop, "_signal.WaitOne(50)");
            Assert.DoesNotContain(loop.DescendantNodes().OfType<IdentifierNameSyntax>(),
                identifier => identifier.Identifier.ValueText == "ManualResetEventSlim");
        }

        [Fact]
        public void WorkerSnapshotsItsDestinationUnderLockBeforeSending()
        {
            var loop = BridgeContractMethod(WorkerPath + "Ros2BridgeWorkerLease.WorkerLoop.cs", "WorkerLoop");
            var snapshot = Assert.Single(loop.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                assignment => SyntaxFactory.AreEquivalent(assignment, SyntaxFactory.ParseExpression("sink = _sink")));
            var gate = snapshot.Ancestors().OfType<LockStatementSyntax>().First();
            Assert.True(SyntaxFactory.AreEquivalent(gate.Expression, SyntaxFactory.ParseExpression("_gate")));
            var wire = AssertBridgeInvocation(loop, "rawWireSink.SendWire(outboundLease.EncodeV1WithoutPayload(), outboundLease.Payload, _sendTimeoutMs)");
            var frame = AssertBridgeInvocation(loop, "sink.Send(outboundLease.SourceFrame, _sendTimeoutMs)");
            var route = wire.Ancestors().OfType<IfStatementSyntax>().First();
            Assert.True(SyntaxFactory.AreEquivalent(route.Condition,
                SyntaxFactory.ParseExpression("sink is IRos2BridgeRawWireSink rawWireSink")));
            Assert.True(gate.Span.End < route.SpanStart);
            Assert.True(route.Else.Statement.Span.Contains(frame.Span));
        }

        [Theory]
        [InlineData(false, "UNITY_5_3_OR_NEWER")]
        [InlineData(true, "UNITY_EDITOR")]
        [InlineData(true, "UNITY_STANDALONE_WIN")]
        [InlineData(true, "UNITY_STANDALONE_LINUX")]
        [InlineData(true, "UNITY_STANDALONE_OSX")]
        public void CommandLaunchFollowsDesktopPlatformSupport(bool expected, string platform)
        {
            var root = BridgeContractTree(RuntimePath + "Ros2Bridge/Diagnostics/IRos2BridgeCommandRunner.cs",
                "UNITY_5_3_OR_NEWER", platform);
            var property = root.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Single(item => item.Identifier.ValueText == "ProcessLaunchSupported");
            Assert.True(property.ExpressionBody.Expression.IsKind(expected
                ? SyntaxKind.TrueLiteralExpression : SyntaxKind.FalseLiteralExpression));
            var run = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(item => item.Identifier.ValueText == "Run" && item.Body != null);
            var rejection = run.Body.Statements.OfType<IfStatementSyntax>().Single(item =>
                SyntaxFactory.AreEquivalent(item.Condition, SyntaxFactory.ParseExpression("!ProcessLaunchSupported")));
            Assert.Single(rejection.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>());
            Assert.True(rejection.Span.End < AssertBridgeInvocation(run, "process.Start()").SpanStart);
        }

        [Fact]
        public void OrdinaryProtobufUsesRegistrySerializerAfterLogicalSchemaValidation()
        {
            var mapping = BridgeContractMethod(ProviderParts + "Ros2BridgeTransportProvider.Mapping.cs", "TryMapOrdinary");
            var delegateCall = AssertBridgeInvocation(mapping,
                "Ros2BridgeMessageCodec.TryEncodeProtobuf(request.LogicalSchemaName, message, out schemaName, out var encodedPayload, out reason)");
            var delegateGuard = Assert.IsType<IfStatementSyntax>(delegateCall.Parent.Parent);
            Assert.True(delegateCall.Parent.IsKind(SyntaxKind.LogicalNotExpression));
            Assert.Contains(delegateGuard.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(),
                item => item.Expression.IsKind(SyntaxKind.FalseLiteralExpression));

            var method = BridgeContractMethod(GeneratedCodecPath, "TryEncodeProtobuf");
            var registry = AssertBridgeInvocation(method,
                "Ros2CdrSerializerRegistry.TryGetByClrType(message.GetType(), out var serializer)");
            var schema = AssertBridgeInvocation(method,
                "Ros2BridgeOrdinaryLogicalSchema.Matches(logicalSchemaName, message)");
            var body = registry.Ancestors().OfType<BlockSyntax>().First();
            var assignments = body.Statements.OfType<ExpressionStatementSyntax>().ToArray();
            Assert.Contains(assignments, item => SyntaxFactory.AreEquivalent(item.Expression,
                SyntaxFactory.ParseExpression("schemaName = serializer.SchemaName")));
            var serialize = Assert.Single(assignments, item => SyntaxFactory.AreEquivalent(item.Expression,
                SyntaxFactory.ParseExpression("payload = serializer.Serialize(message)")));
            Assert.True(registry.SpanStart < schema.SpanStart && schema.SpanStart < serialize.SpanStart);
            var registryGuard = Assert.IsType<IfStatementSyntax>(registry.Parent.Parent.Parent);
            Assert.True(registry.Parent.IsKind(SyntaxKind.LogicalNotExpression));
            Assert.Contains(registryGuard.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(),
                item => item.Expression.IsKind(SyntaxKind.FalseLiteralExpression));
            var schemaGuard = Assert.IsType<IfStatementSyntax>(schema.Parent.Parent);
            Assert.True(schema.Parent.IsKind(SyntaxKind.LogicalNotExpression));
            Assert.Contains(schemaGuard.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(),
                item => item.Expression.IsKind(SyntaxKind.FalseLiteralExpression));
        }

        [Fact]
        public void PublisherQueuesTheFirstFrameUnlessPreparationWasRejected()
        {
            var method = BridgeContractTree(ProviderParts + "Ros2BridgeTransportProvider.Session.cs", "UNITY_5_3_OR_NEWER")
                .DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(item => item.Identifier.ValueText == "Publish" &&
                    item.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(call =>
                        SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression("runtime.PreparePublisher"))));
            var enqueue = AssertBridgeInvocation(method, "runtime.TryEnqueue(frame, out reason)");
            var block = enqueue.Ancestors().OfType<TryStatementSyntax>().First().Block;
            var readiness = block.Statements.OfType<LocalDeclarationStatementSyntax>()
                .Single(item => item.Declaration.Variables.Any(variable => variable.Identifier.ValueText == "readiness"));
            var guard = Assert.Single(block.Statements.OfType<IfStatementSyntax>(),
                item => item.SpanStart > readiness.SpanStart && item.SpanStart < enqueue.SpanStart);
            Assert.True(SyntaxFactory.AreEquivalent(guard.Condition,
                SyntaxFactory.ParseExpression("readiness == Ros2BridgePublisherReadiness.Rejected")));
            Assert.IsType<ReturnStatementSyntax>(guard.Statement);
            Assert.Contains(block.Statements.OfType<ReturnStatementSyntax>(), statement => statement.Span.Contains(enqueue.Span));
            Assert.DoesNotContain(method.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                member => member.Name.Identifier.ValueText == "TryEnqueuePrepared");
        }

        [Theory]
        [InlineData(ProviderPath + "Ros2BridgeTransportProvider.cs", "_nextGeneratedSourceScanTime", "Ros2BridgeGeneratedSourceScanGate")]
        [InlineData(NativePath + "Ros2ForUnityCameraNativeBridge.cs", "_nextScanAt", "Ros2ForUnityNativeScanGate")]
        [InlineData(NativePath + "Ros2ForUnityImuNativeBridge.cs", "_nextScanAt", "Ros2ForUnityNativeScanGate")]
        [InlineData(NativePath + "Ros2ForUnityPackedPointCloudBridge.cs", "_nextScanAt", "Ros2ForUnityNativeScanGate")]
        [InlineData(NativePath + "Ros2ForUnityTransformNativeBridge.cs", "_nextScanAt", "Ros2ForUnityNativeScanGate")]
        public void ProductionScannersPassDoubleUnscaledTimeAndDeadlineByReference(string path, string field, string gate)
        {
            var root = BridgeContractTree(path, "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var deadline = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(item => item.Declaration.Variables.Any(variable => variable.Identifier.ValueText == field));
            Assert.True(deadline.Modifiers.Any(SyntaxKind.PrivateKeyword));
            Assert.True(Assert.IsType<PredefinedTypeSyntax>(deadline.Declaration.Type).Keyword.IsKind(SyntaxKind.DoubleKeyword));
            var type = Assert.IsType<ClassDeclarationSyntax>(deadline.Parent);
            var advance = AssertBridgeInvocation(type, $"{gate}.TryAdvance(Time.unscaledTimeAsDouble, ref {field})");
            Assert.True(advance.Parent.IsKind(SyntaxKind.LogicalNotExpression));
            Assert.IsType<ReturnStatementSyntax>(Assert.IsType<IfStatementSyntax>(advance.Parent.Parent).Statement);
            Assert.DoesNotContain(type.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                comparison => comparison.IsKind(SyntaxKind.LessThanExpression) &&
                    SyntaxFactory.AreEquivalent(comparison.Left, SyntaxFactory.ParseExpression("Time.unscaledTime")));
        }

        [Fact]
        public void DracoQueueUsesCachedRateInsteadOfRoundingEachSample()
        {
            var method = BridgeContractMethod(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Draco.cs",
                "ShouldQueueVirtualLidarDracoFrame");
            var call = AssertBridgeInvocation(method, "ResolveNativeDracoPublishIntervalNs(rateHz)");
            Assert.Equal("intervalNs", Assert.IsType<VariableDeclaratorSyntax>(call.Parent.Parent).Identifier.ValueText);
            AssertBridgeInvocation(method, "PointCloudPublishRateGate.ShouldPublish(ref _lastNativeDracoPublishUnixNs, timestampNs, intervalNs)");
            Assert.DoesNotContain(method.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                item => SyntaxFactory.AreEquivalent(item.Expression, SyntaxFactory.ParseExpression("Math.Round")));
        }

        [Fact]
        public void SidecarParsesOpOnceInProcessClientInsteadOfParsePublishFrame()
        {
            var framing = TestSources.Text(
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/WireFraming.inl");
            var dispatch = TestSources.Text(
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/SessionWorkers.inl");
            var parsePublishBody = ExtractBraceBody(framing, @"BridgeFrame\s+parse_publish_frame\s*\([^)]*\)");
            var processClientBody = ExtractBraceBody(dispatch, @"void\s+process_client\s*\([^)]*BridgeNode\s*&[^)]*\)");
            const string opReadPattern = @"const\s+auto\s+op\s*=\s*raw\.header\.at\(""op""\)\.get<std::string>\(\)";
            Assert.DoesNotMatch(opReadPattern, parsePublishBody);
            Assert.Matches(opReadPattern, processClientBody);
        }

        private static string ExtractBraceBody(string source, string signaturePattern)
        {
            var match = Regex.Match(source, signaturePattern, RegexOptions.Singleline);
            Assert.True(match.Success, "Missing C++ signature: " + signaturePattern);
            var brace = -1;
            for (var i = match.Index + match.Length; i < source.Length; i++)
            {
                if (source[i] == '{')
                {
                    brace = i;
                    break;
                }
            }
            Assert.True(brace >= 0, "Missing opening brace after: " + signaturePattern);
            var depth = 0;
            for (var i = brace; i < source.Length; i++)
            {
                if (source[i] == '{')
                    depth++;
                else if (source[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return source.Substring(brace, i - brace + 1);
                }
            }
            throw new InvalidOperationException("Unbalanced braces for: " + signaturePattern);
        }

        private static CompilationUnitSyntax BridgeContractTree(string path, params string[] symbols)
            => CSharpSyntaxTree.ParseText(TestSources.Text(path),
                CSharpParseOptions.Default.WithPreprocessorSymbols(symbols)).GetCompilationUnitRoot();

        private static MethodDeclarationSyntax BridgeContractMethod(string path, string name)
            => BridgeContractTree(path, "UNITY_5_3_OR_NEWER").DescendantNodes()
                .OfType<MethodDeclarationSyntax>().Single(method => method.Identifier.ValueText == name);

        private static InvocationExpressionSyntax AssertBridgeInvocation(SyntaxNode owner, string expression)
        {
            var expected = SyntaxFactory.ParseExpression(expression);
            return Assert.Single(owner.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call, expected));
        }
    }
}

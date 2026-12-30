// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2Bridge.Tests/Unit/Harness
// Purpose: Roslyn AST, isolated Python AST, and structured C++ contracts for point-cloud/LiDAR reuse, CDR writer capacity and span serialization, ROS2 bridge payload ownership, request deadlines, and health drawer lifecycle.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for point-cloud/LaserScan reuse, VirtualLidar and
    /// LidarModelRegistry caching, Ros2CdrWriter buffer reuse, generated/manual CDR span builders,
    /// Ros2Bridge payload ownership and sidecar runtime, request deadlines, and health drawer
    /// cancellation safety.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class SensorCdrAndBridgeContractsTests
    {
        /// <summary>
        /// Verifies point-cloud voxel index reuse, source-layout propagation, pooled CDR builders,
        /// native Draco rate caching, and LaserScan cached angle radians.
        /// </summary>
        [Fact]
        public void PointCloudAndLaserScanReuseContractsHold()
        {
            var qos = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Utilities/PointCloudQoS.cs");
            var buildVoxel = qos.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "BuildVoxelSampleIndices"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.InternalKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ReturnType.ToString() == "void");
            Assert.True(HasCall(buildVoxel, "indices.Clear"));
            Assert.True(HasCall(buildVoxel, "seen.Clear"));

            var reducer = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudQoSReducer.cs");
            VerifyInstanceField(reducer, "_voxelSampleIndices", "List<int>", SyntaxKind.PrivateKeyword, SyntaxKind.ReadOnlyKeyword);
            VerifyInstanceField(reducer, "_voxelKeys", "HashSet<PointCloudQoS.VoxelKey>", SyntaxKind.PrivateKeyword, SyntaxKind.ReadOnlyKeyword);
            var prepare = reducer.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "PrepareFrameForQoS"
                    && m.ParameterList.Parameters.Any(p =>
                        p.Modifiers.Any(mod => mod.IsKind(SyntaxKind.OutKeyword))
                        && p.Type?.ToString() == "PointCloudPackedDataBuilder.PointCloudLayout"
                        && p.Identifier.ValueText == "packedLayout"));
            Assert.True(HasCall(prepare, "PointCloudQoS.BuildVoxelSampleIndices", "frame", "voxelSizeMeters", "_voxelSampleIndices", "_voxelKeys"));
            Assert.Contains(prepare.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "sourceLayout"
                    && v.Initializer != null
                    && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("PointCloudPackedDataBuilder.BuildLayout(frame)")));
            Assert.Contains(prepare.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "packedLayout"
                    && a.Right.ToString() == "sourceLayout");

            var pubRaw = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Raw.cs");
            Assert.True(HasCall(pubRaw, "PointCloudMessageBuilder.CreateProtobuf", "frame", "packedLayout"));
            var pubPacked = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.PackedPointCloud.cs");
            Assert.True(HasCall(pubPacked, "PointCloudPackedDataBuilder.Build", "frame", "packedLayout"));
            var pubDraco = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Draco.cs");
            Assert.Contains(pubDraco.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "_cachedNativeDracoMaxPublishRateHz");
            Assert.Contains(pubDraco.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "_cachedNativeDracoPublishIntervalNs");

            var mapping = ParseTree(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Decomposed/Ros2BridgeTransportProvider/Mapping.cs",
                "UNITY_5_3_OR_NEWER");
            var serializeCall = mapping.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "Ros2CdrSensorPointCloud2Builder.SerializeOwned");
            Assert.Contains(serializeCall.ArgumentList.Arguments, a => a.ToString() == "pointCloud2.Fields");
            Assert.Contains(serializeCall.ArgumentList.Arguments, a => a.ToString() == "pointCloud2.Data");

            var rosPc = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrPointCloudBuilder.cs");
            Assert.True(HasCall(rosPc, "PointCloudPackedDataBuilder.BuildPooled", "frame", "layout"));
            var rosPc2 = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrSensorPointCloud2Builder.cs");
            Assert.True(HasCall(rosPc2, "PointCloudPackedDataBuilder.BuildPooled", "frame", "layout"));

            var laser = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveLaserScanPublisher.cs");
            VerifyInstanceField(laser, "_cachedStartAngleRadians", "double", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(laser, "_cachedEndAngleRadians", "double", SyntaxKind.PrivateKeyword);
            var laserUpdate = FindMethod(laser, "Update");
            Assert.True(HasCall(laserUpdate, "RefreshCachedAngles"));
        }

        /// <summary>
        /// Verifies VirtualLidar caches its scan-boundary callback delegate and LidarModelRegistry
        /// exposes cached read-only views and dictionary lookups.
        /// </summary>
        [Fact]
        public void VirtualLidarAndRegistryCachingContractsHold()
        {
            var lidar = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs");
            VerifyInstanceField(lidar, "_onScanBoundary", "LidarScanBoundaryHandler", SyntaxKind.PrivateKeyword);
            Assert.Contains(lidar.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                    && !p.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && p.Type.ToString() == "LidarScanBoundaryHandler"
                    && p.Identifier.ValueText == "OnScanBoundaryAction");
            var onScanBoundary = FindMethod(lidar, "OnScanBoundary");
            Assert.Contains(onScanBoundary.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal("void", onScanBoundary.ReturnType.ToString());
            Assert.Single(onScanBoundary.ParameterList.Parameters);
            Assert.True(onScanBoundary.ParameterList.Parameters[0].Modifiers.Any(m => m.IsKind(SyntaxKind.RefKeyword)));
            Assert.Equal("LidarScanBoundaryTimings", onScanBoundary.ParameterList.Parameters[0].Type?.ToString());
            Assert.Equal("timings", onScanBoundary.ParameterList.Parameters[0].Identifier.ValueText);

            var fixedUpdate = FindMethod(lidar, "FixedUpdate");
            Assert.Contains(fixedUpdate.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "OnScanBoundaryAction");
            Assert.True(HasCall(fixedUpdate, "StartNewScan", "Time.fixedTimeAsDouble"));

            var registry = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/LidarModelRegistry.cs");
            var allRo = FindFieldDeclarator(registry, "_allReadOnly");
            var allRoDecl = Assert.IsType<FieldDeclarationSyntax>(allRo.Parent.Parent);
            Assert.Contains(allRoDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(allRoDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Contains(allRoDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.Equal("IReadOnlyList<LidarModelSpec>", allRoDecl.Declaration.Type.ToString());
            Assert.NotNull(allRo.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(allRo.Initializer.Value, SyntaxFactory.ParseExpression("_all.AsReadOnly()")));
            Assert.Contains(registry.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && p.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && p.Type.ToString() == "IReadOnlyList<LidarModelSpec>"
                    && p.Identifier.ValueText == "All"
                    && p.ExpressionBody != null
                    && p.ExpressionBody.Expression.ToString() == "_allReadOnly");
            Assert.True(HasCall(registry, "_byVendor.TryGetValue", "v", "out var specs"));
            Assert.True(HasCall(registry, "_byModel.TryGetValue", "(v, model)", "out spec"));
        }

        /// <summary>
        /// Verifies Ros2CdrWriter buffer reuse, overflow-safe growth, span writes, and generated
        /// and manual CDR builder capacity hints and array-reuse helpers.
        /// </summary>
        [Fact]
        public void CdrWriterAndBuilderSpanContractsHold()
        {
            var writer = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Cdr/Ros2CdrWriter.cs");
            VerifyInstanceField(writer, "_buffer", "byte[]", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(writer, "_position", "int", SyntaxKind.PrivateKeyword);
            Assert.NotNull(FindMethod(writer, "EnsureCapacity"));
            Assert.Contains(writer.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "BinaryPrimitives.WriteInt32LittleEndian");
            Assert.Contains(writer.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "BinaryPrimitives.WriteInt64LittleEndian");
            Assert.Contains(writer.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "BitConverter.SingleToInt32Bits");
            Assert.Contains(writer.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "BitConverter.DoubleToInt64Bits");
            Assert.True(HasCall(writer, "Encoding.UTF8.GetByteCount", "value"));
            Assert.True(HasCall(writer, "Encoding.UTF8.GetBytes", "value", "0", "value.Length", "_buffer", "_position"));
            Assert.Contains(writer.DescendantNodes().OfType<ConditionalExpressionSyntax>(),
                c => SyntaxFactory.AreEquivalent(
                    c,
                    SyntaxFactory.ParseExpression("_buffer.Length <= int.MaxValue / 2 ? _buffer.Length * 2 : int.MaxValue")));
            var writeSpan = writer.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "WriteByteArray"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                    && m.ReturnType.ToString() == "void"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "ReadOnlySpan<byte>"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "value");
            Assert.NotNull(writeSpan);

            var generated = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2CdrGeneratedSerializers.g.cs");
            Assert.Contains(generated.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString().EndsWith(".Data.Span", StringComparison.Ordinal));
            Assert.Contains(generated.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "Ros2CdrWriter" && o.ArgumentList?.Arguments.Count == 1 && o.ArgumentList.Arguments[0].ToString() == "240");
            Assert.Contains(generated.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "Ros2CdrWriter" && o.ArgumentList?.Arguments.Count == 1 && o.ArgumentList.Arguments[0].ToString() == "9488");

            var helpersPath = ResolveFile("Scripts/schema/generate_ros2_cdr_serializers/generation_helpers.py");
            var serPath = ResolveFile("Scripts/schema/generate_ros2_cdr_serializers/serialization.py");
            var testPath = ResolveFile("Scripts/schema/regression_checks/test_schema_tooling/schema_tests.py");
            const string pyProbe = @"
import ast, pathlib, sys
helpers_src = pathlib.Path(sys.argv[1]).read_text(encoding='utf-8')
helpers_tree = ast.parse(helpers_src)
assert any(
    isinstance(n, ast.Constant) and isinstance(n.value, str) and '.Span' in n.value
    for n in ast.walk(helpers_tree)
), 'missing .Span emission in generation_helpers.py'
assert any(
    isinstance(n, ast.FunctionDef) and n.name == 'capacity_hint_for_schema'
    for n in helpers_tree.body
), 'missing capacity_hint_for_schema in generation_helpers.py'
ser_src = pathlib.Path(sys.argv[2]).read_text(encoding='utf-8')
ser_tree = ast.parse(ser_src)
assert any(
    isinstance(n, ast.Call) and isinstance(n.func, ast.Name) and n.func.id == 'capacity_hint_for_schema'
    for n in ast.walk(ser_tree)
), 'missing capacity_hint_for_schema call in serialization.py'
test_src = pathlib.Path(sys.argv[3]).read_text(encoding='utf-8')
test_tree = ast.parse(test_src)
assert any(
    isinstance(n, ast.Constant) and n.value == 'writer.WriteByteArray(message.Data.Span);'
    for n in ast.walk(test_tree)
), 'missing span assertion in schema_tests.py'
print('OK')
";
            var (exitCode, stdout, stderr) = RunPythonProbe(pyProbe, helpersPath, serPath, testPath);
            Assert.True(exitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"CDR generator Python AST probe failed (exit={exitCode}): stdout={stdout} stderr={stderr}");

            var frame = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrFrameTransformBuilder.cs");
            Assert.Contains(frame.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "Ros2CdrWriter" && o.ArgumentList?.Arguments.Count == 1 && o.ArgumentList.Arguments[0].ToString() == "128");
            var scene = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrSceneUpdateBuilder.cs");
            Assert.Contains(scene.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "Ros2CdrWriter" && o.ArgumentList?.Arguments.Count == 1 && o.ArgumentList.Arguments[0].ToString() == "EstimateCapacity(message)");
            var camera = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrCameraCalibrationBuilder.cs");
            var toListOrEmpty = camera.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "ToListOrEmpty"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ReturnType.ToString() == "IReadOnlyList<double>");
            Assert.Contains(toListOrEmpty.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null && SyntaxFactory.AreEquivalent(r.Expression, SyntaxFactory.ParseExpression("Array.Empty<double>()")));
            var validateMatrices = FindMethod(camera, "ValidateMatrices");
            Assert.Contains(validateMatrices.ParameterList.Parameters,
                p => p.Type?.ToString() == "IReadOnlyCollection<double>" && p.Identifier.ValueText == "k");
        }

        /// <summary>
        /// Verifies bridge frame owned payload construction, streaming TCP writer, native C++
        /// PayloadView/contract registry usage, request deadline settlement, health drawer cleanup,
        /// and fail-closed decomposed source reader checks.
        /// </summary>
        [Fact]
        public void BridgePayloadStreamingDeadlineAndHealthContractsHold()
        {
            var bridgeFrame = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeFrame.cs");
            var createOwned = bridgeFrame.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "CreateOwned"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.InternalKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ReturnType.ToString() == "Ros2BridgeFrame");
            Assert.Contains(createOwned.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon?.Name.Identifier.ValueText == "clonePayload" && a.Expression.ToString() == "false");
            Assert.Contains(bridgeFrame.DescendantNodes().OfType<ConditionalExpressionSyntax>(),
                c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("clonePayload ? (byte[])payload.Clone() : payload")));

            var publisher = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgePublisher.cs");
            Assert.Contains(publisher.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Ros2BridgeFrame.CreateOwned");

            var frameWriter = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeFrameWriter.cs");
            var writeMethod = frameWriter.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "Write"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.InternalKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ReturnType.ToString() == "void"
                    && m.ParameterList.Parameters.Count == 2
                    && m.ParameterList.Parameters[0].Type?.ToString() == "Ros2BridgeFrame"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "frame"
                    && m.ParameterList.Parameters[1].Type?.ToString() == "Stream"
                    && m.ParameterList.Parameters[1].Identifier.ValueText == "destination");
            Assert.NotNull(writeMethod);
            Assert.True(HasCall(frameWriter, "destination.Write", "headerBytes", "0", "headerBytes.Length"));
            Assert.True(HasCall(frameWriter, "frame.WritePayloadTo", "destination"));

            var tcp = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeTcpClient.cs");
            VerifyInstanceField(tcp, "_sendTimeoutMs", "int", SyntaxKind.PrivateKeyword);
            Assert.Contains(tcp.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "socket.SendTimeout"
                    && a.Right.ToString() == "timeoutMs");
            Assert.Contains(tcp.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression)
                    && b.Left.ToString() == "_sendTimeoutMs"
                    && b.Right.ToString() == "timeoutMs");
            Assert.True(HasCall(tcp, "Ros2BridgeFrameWriter.Write", "frame", "stream"));

            var modelsInl = StripCppCommentsAndStrings(File.ReadAllText(ResolveFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/ModelsAndBinding.inl")));
            Assert.Contains("struct PayloadView", modelsInl, StringComparison.Ordinal);
            var runtimeInl = StripCppCommentsAndStrings(File.ReadAllText(ResolveFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/PublisherRuntime.inl")));
            var payloadFn = ExtractCppBlock(runtimeInl, "PayloadView payload_for_publish(");
            Assert.Contains("std::vector<uint8_t> & scratch", payloadFn, StringComparison.Ordinal);
            Assert.Contains("scratch.insert(scratch.end(), frame.payload.begin(), frame.payload.end());", payloadFn, StringComparison.Ordinal);
            Assert.Contains("publisher_contracts_.register_or_validate(frame)", runtimeInl, StringComparison.Ordinal);
            Assert.Contains("publisher_contracts_.rollback_create(frame.topic)", runtimeInl, StringComparison.Ordinal);
            Assert.Contains("publishers_.find(frame.topic)", runtimeInl, StringComparison.Ordinal);

            var sessionLifecycle = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Decomposed/Ros2BridgeConnection/SessionLifecycle.cs");
            var waitMethod = FindMethod(sessionLifecycle, "WaitForResponse");
            var failIf = waitMethod.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => SyntaxFactory.AreEquivalent(s.Condition, SyntaxFactory.ParseExpression("pending.TryFail(timeout)")));
            var faultCall = waitMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "Fault" && i.ArgumentList.Arguments.Count == 1 && i.ArgumentList.Arguments[0].ToString() == "timeout");
            Assert.True(failIf.SpanStart < faultCall.SpanStart);
            Assert.Contains(waitMethod.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null && SyntaxFactory.AreEquivalent(r.Expression, SyntaxFactory.ParseExpression("pending.GetResponse()")));

            var health = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Editor/Ros2Bridge/Ros2BridgeHealthDrawer.cs");
            var draw = FindMethod(health, "Draw");
            var completeCall = draw.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "CompleteTaskIfReady" && i.ArgumentList.Arguments.Count == 0);
            var runningVar = draw.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "running");
            Assert.True(completeCall.SpanStart < runningVar.SpanStart);
            var relinquish = FindMethod(health, "RelinquishHealthCheck");
            Assert.Contains(relinquish.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(health.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "TaskContinuationOptions.ExecuteSynchronously");
            Assert.Contains(health.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "TaskScheduler.Default");

            var testSources = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Tests/Unit/Harness/TestSources.cs");
            Assert.Contains(testSources.DescendantNodes().OfType<ThrowStatementSyntax>(),
                t => t.Expression is ObjectCreationExpressionSyntax oc && oc.Type.ToString() == "InvalidDataException");
            Assert.Contains(testSources.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression) && b.Left.ToString() == "marker" && b.Right.ToString() == "null");
        }

        private static string StripCppCommentsAndStrings(string source)
        {
            var sb = new StringBuilder(source.Length);
            for (var i = 0; i < source.Length; i++)
            {
                if (i + 1 < source.Length && source[i] == '/' && source[i + 1] == '/')
                {
                    while (i < source.Length && source[i] != '\n')
                        i++;
                    sb.Append('\n');
                }
                else if (i + 1 < source.Length && source[i] == '/' && source[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/'))
                        i++;
                    i++;
                }
                else if (source[i] == '"' || source[i] == '\'')
                {
                    var quote = source[i++];
                    while (i < source.Length)
                    {
                        if (source[i] == '\\')
                        {
                            i += 2;
                            continue;
                        }
                        if (source[i] == quote)
                            break;
                        i++;
                    }
                    sb.Append(quote).Append(quote);
                }
                else
                {
                    sb.Append(source[i]);
                }
            }

            return sb.ToString();
        }

        private static string ExtractCppBlock(string strippedSource, string signature)
        {
            var start = strippedSource.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, $"Missing C++ signature '{signature}'.");
            var open = strippedSource.IndexOf('{', start);
            Assert.True(open >= 0, $"Missing opening brace for '{signature}'.");
            var depth = 0;
            for (var i = open; i < strippedSource.Length; i++)
            {
                if (strippedSource[i] == '{')
                    depth++;
                else if (strippedSource[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return strippedSource.Substring(start, i - start + 1);
                }
            }

            throw new InvalidOperationException($"Unclosed brace block for '{signature}'.");
        }

        private static void VerifyInstanceField(SyntaxNode root, string fieldName, string expectedType, params SyntaxKind[] requiredModifiers)
        {
            var declarator = FindFieldDeclarator(root, fieldName);
            var decl = Assert.IsType<FieldDeclarationSyntax>(declarator.Parent.Parent);
            Assert.Equal(expectedType, decl.Declaration.Type.ToString());
            Assert.DoesNotContain(decl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            foreach (var modifier in requiredModifiers)
                Assert.Contains(decl.Modifiers, m => m.IsKind(modifier));
        }

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && i.ArgumentList.Arguments.Count == expectedArgs.Length
                    && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok));
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);
        }

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(ResolveFile(relativePath)), options).GetCompilationUnitRoot();
        }

        private static (int ExitCode, string Stdout, string Stderr) RunPythonProbe(string code, params string[] scriptPaths)
        {
            var candidates = OperatingSystem.IsWindows()
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            (int ExitCode, string Stdout, string Stderr)? lastResult = null;
            Exception lastError = null;
            foreach (var candidate in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("-I");
                    psi.ArgumentList.Add("-c");
                    psi.ArgumentList.Add(code);
                    foreach (var path in scriptPaths)
                        psi.ArgumentList.Add(path);
                    using var proc = Process.Start(psi);
                    if (proc == null)
                        continue;
                    var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                    var stderrTask = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(30000))
                    {
                        try { proc.Kill(entireProcessTree: true); } catch { }
                        Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 5000);
                        return (-1, stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty,
                            "Timed out waiting for " + candidate);
                    }

                    Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 5000);
                    var stdout = stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty;
                    var stderr = stderrTask.IsCompletedSuccessfully ? stderrTask.Result : string.Empty;
                    if (proc.ExitCode == 9009)
                    {
                        lastResult = (proc.ExitCode, stdout, stderr);
                        continue;
                    }

                    return (proc.ExitCode, stdout, stderr);
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            if (lastResult.HasValue)
                return lastResult.Value;
            throw new InvalidOperationException("Could not launch python/python3 for structural contract probe.", lastError);
        }

        private static string ResolveFile(string relativePath)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            throw new FileNotFoundException($"Could not locate repository file '{relativePath}'.");
        }
    }
}

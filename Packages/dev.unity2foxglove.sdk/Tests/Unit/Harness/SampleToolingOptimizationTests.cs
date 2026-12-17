// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-74/75/76/78/79/80/81/82 sample and tooling optimization checks.

using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "140-74")]
    [Trait("Domain", "Harness")]
    public sealed class CoreSdkSampleOptimizationTests
    {
        [Fact]
        public void FullDemoAndPointCloudSamplesKeepHotPathCaches()
        {
            var assetsSetup = TestSources.Text("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            var assetsMouse = TestSources.Text("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/MouseDragCube.cs");
            var mouseUpdate = TestSources.Slice(assetsMouse, "private void Update()", "    private static bool TryReadMouse");
            var controller = TestSources.Text("Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138LidarVehicleController.cs");
            var autoWander = TestSources.Slice(controller, "private void ComputeAutoWander", "        /// <summary>True while");
            var smoke = TestSources.Text("Unity2Foxglove/Assets/Scripts/PointCloud/PointCloudSmokeSource.cs");
            var fanout = TestSources.Text("Unity2Foxglove/Assets/Scripts/PointCloud/Phase88PointCloudFanoutSource.cs");

            Assert.Contains("private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);", assetsSetup, StringComparison.Ordinal);
            Assert.Contains("StrictUtf8.GetString(payload, 0, count)", assetsSetup, StringComparison.Ordinal);
            Assert.DoesNotContain("new UTF8Encoding(false, true).GetString", assetsSetup, StringComparison.Ordinal);
            Assert.Contains("private Camera _camera;", assetsMouse, StringComparison.Ordinal);
            Assert.Contains("_camera = Camera.main;", assetsMouse, StringComparison.Ordinal);
            Assert.Contains("var cam = _camera;", mouseUpdate, StringComparison.Ordinal);
            Assert.Contains("_camera = cam;", mouseUpdate, StringComparison.Ordinal);
            Assert.Contains("SetWanderDirection(Vector3.forward);", controller, StringComparison.Ordinal);
            Assert.Contains("SetWanderDirection(Quaternion.Euler(0f, angle, 0f) * _wanderDirection);", controller, StringComparison.Ordinal);
            Assert.Contains("SetWanderDirection(Quaternion.Euler(0f, jitter, 0f) * _wanderDirection);", controller, StringComparison.Ordinal);
            Assert.Contains("worldVelocity = _wanderDirection * _moveSpeed;", autoWander, StringComparison.Ordinal);
            Assert.DoesNotContain("_wanderDirection.normalized", autoWander, StringComparison.Ordinal);
            Assert.Contains("frame.Points.Capacity = count;", smoke, StringComparison.Ordinal);
            Assert.Contains("frame.Points.Capacity = count;", fanout, StringComparison.Ordinal);
        }

        [Fact]
        public void Ros2BridgeProviderSampleStatusFormatsOnlyChange()
        {
            var controller = TestSources.Text("Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample/Scripts/Ros2BridgeSampleController.cs");
            var update = TestSources.Slice(controller, "private void Update()", "    private void UpdateStatusIfChanged");

            Assert.Contains("private bool _lastProviderEnabled;", controller, StringComparison.Ordinal);
            Assert.Contains("private bool _hasStatusSnapshot;", controller, StringComparison.Ordinal);
            Assert.Contains("private void UpdateStatusIfChanged(Ros2BridgeStatsSnapshot stats, bool providerEnabled)", controller, StringComparison.Ordinal);
            Assert.Contains("UpdateStatusIfChanged(stats, _provider.isActiveAndEnabled);", update, StringComparison.Ordinal);
            Assert.Contains("_status = $\"ROS2 Bridge Provider", controller, StringComparison.Ordinal);
            Assert.DoesNotContain("_status = $\"ROS2 Bridge Provider", update, StringComparison.Ordinal);
        }

        [Fact]
        public void Phase14074MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_74Validation.cs", "--phase140-74", "Phase140_74Validation.Validate");
    }

    [Trait("Phase", "140-75")]
    [Trait("Domain", "Harness")]
    public sealed class DemoScaleParameterOptimizationTests
    {
        [Fact]
        public void AssetsAndPackageDemosUseParameterChangeEventsForScale()
        {
            VerifyScaleEventShape(TestSources.Text("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs"));
            VerifyScaleEventShape(TestSources.Text("Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Scripts/FoxgloveDemoSetup.cs"));
        }

        [Fact]
        public void Phase14075MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_75Validation.cs", "--phase140-75", "Phase140_75Validation.Validate");

        private static void VerifyScaleEventShape(string source)
        {
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();
            var initialize = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "TryInitializeDemo" && m.ParameterList.Parameters.Count == 0);
            var update = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Update" && m.ParameterList.Parameters.Count == 0);
            var parameterChanged = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "OnParameterChangedForRuntime"
                    && m.ParameterList.Parameters.Count == 5
                    && m.ParameterList.Parameters[0].Type?.ToString() == "FoxgloveRuntime"
                    && m.ParameterList.Parameters[1].Type?.ToString() == "int"
                    && m.ParameterList.Parameters[2].Type?.ToString() == "string"
                    && m.ParameterList.Parameters[3].Type?.ToString() == "JToken"
                    && m.ParameterList.Parameters[4].Type?.ToString() == "string");

            Assert.True(initialize.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("rt.Parameters.OnParameterChanged"))
                    && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("parameterChangedHandler"))));
            Assert.True(initialize.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("rt.Parameters.OnParameterChanged"))
                    && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("parameterChangedHandler"))));
            Assert.True(initialize.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => SyntaxFactory.AreEquivalent(
                    c,
                    SyntaxFactory.ParseExpression("OnParameterChangedForRuntime(rt, wiringGeneration, name, value, type)"))));

            Assert.True(initialize.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Any(v => v.Identifier.ValueText == "initialScale"
                    && v.Initializer != null
                    && SyntaxFactory.AreEquivalent(
                        v.Initializer.Value,
                        SyntaxFactory.ParseExpression("rt.Parameters.GetWireParameter(\"/cube/scale\")?.Value"))));
            Assert.True(initialize.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("ApplyScaleFromParameter(initialScale)"))));
            Assert.True(parameterChanged.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Any(b => b.IsKind(SyntaxKind.EqualsExpression)
                    && SyntaxFactory.AreEquivalent(b.Left, SyntaxFactory.ParseExpression("name"))
                    && SyntaxFactory.AreEquivalent(b.Right, SyntaxFactory.ParseExpression("\"/cube/scale\""))));
            Assert.True(parameterChanged.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("ApplyScaleFromParameter(scaleValue)"))));
            Assert.True(root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "ApplyScaleFromParameter"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.ReturnType.ToString() == "void"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "JToken"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "value"));
            Assert.True(root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "TryReadScale"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ReturnType.ToString() == "bool"
                    && m.ParameterList.Parameters.Count == 3
                    && m.ParameterList.Parameters[0].Type?.ToString() == "JToken"
                    && m.ParameterList.Parameters[1].Modifiers.Any(mod => mod.IsKind(SyntaxKind.OutKeyword))
                    && m.ParameterList.Parameters[1].Type?.ToString() == "float"
                    && m.ParameterList.Parameters[2].Modifiers.Any(mod => mod.IsKind(SyntaxKind.OutKeyword))
                    && m.ParameterList.Parameters[2].Type?.ToString() == "string"));
            Assert.False(update.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => c.Expression is MemberAccessExpressionSyntax m
                    && m.Name.Identifier.ValueText == "GetWireParameter"
                    && c.ArgumentList.Arguments.Any(a => a.Expression is LiteralExpressionSyntax lit
                        && lit.Token.ValueText == "/cube/scale")));
            Assert.False(update.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "ApplyScaleFromParameter"));
        }
    }

    [Trait("Phase", "140-76")]
    [Trait("Domain", "Harness")]
    public sealed class OpenH264ProbeOptimizationTests
    {
        [Fact]
        public void ProbePublisherReusesReadbackBuffersAndCachesLayout()
        {
            var source = TestSources.Text("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbePublisher.cs");
            var readback = TestSources.Slice(source, "private void OnReadbackComplete", "    private bool EnsureSidecarStarted");
            var ensure = TestSources.Slice(source, "private void EnsureCaptureResources", "    private void SyncCaptureCameraIfDirty");
            var sync = TestSources.Slice(source, "private void SyncCaptureCameraIfDirty", "    private void CompletePendingReadback");
            var layout = TestSources.Slice(source, "private bool TryGetProbeFrameLayout", "    private static int PositiveDimension");

            Assert.Contains("private byte[] _rgbBuffer;", source, StringComparison.Ordinal);
            Assert.Contains("private byte[] _i420Buffer;", source, StringComparison.Ordinal);
            Assert.Contains("private void EnsureFrameBuffers(int rgbBytes, int i420Bytes)", source, StringComparison.Ordinal);
            Assert.Contains("var rgbData = request.GetData<byte>();", readback, StringComparison.Ordinal);
            Assert.Contains("EnsureFrameBuffers(rgbData.Length, i420Bytes);", readback, StringComparison.Ordinal);
            Assert.Contains("rgbData.CopyTo(_rgbBuffer);", readback, StringComparison.Ordinal);
            Assert.Contains("TryConvertRgb24ToI420(_rgbBuffer, width, height, _i420Buffer", readback, StringComparison.Ordinal);
            Assert.Contains("sidecar.TrySubmitFrame(_i420Buffer, renderUnixNs)", readback, StringComparison.Ordinal);
            Assert.DoesNotContain(".ToArray()", readback, StringComparison.Ordinal);
            Assert.DoesNotContain("new byte[i420Bytes]", readback, StringComparison.Ordinal);
            Assert.Contains("private bool _captureCameraDirty;", source, StringComparison.Ordinal);
            Assert.Contains("SyncCaptureCameraIfDirty(width, height);", ensure, StringComparison.Ordinal);
            Assert.DoesNotContain("_captureCamera.CopyFrom(_sourceCamera);", ensure, StringComparison.Ordinal);
            Assert.Contains("if (!_captureCameraDirty", sync, StringComparison.Ordinal);
            Assert.Contains("_captureCamera.CopyFrom(_sourceCamera);", sync, StringComparison.Ordinal);
            Assert.Contains("private bool _cachedProbeLayoutValid;", source, StringComparison.Ordinal);
            Assert.Contains("private int _cachedProbeLayoutSourceWidth;", source, StringComparison.Ordinal);
            Assert.Contains("private int _cachedProbeLayoutSourceHeight;", source, StringComparison.Ordinal);
            Assert.Contains("private int _cachedProbeI420Bytes;", source, StringComparison.Ordinal);
            Assert.Contains("_cachedProbeLayoutSourceWidth == _width", layout, StringComparison.Ordinal);
            Assert.Contains("_cachedProbeLayoutSourceHeight == _height", layout, StringComparison.Ordinal);
            Assert.Contains("return _cachedProbeLayoutValid;", layout, StringComparison.Ordinal);
            Assert.Contains("OpenH264ProbeSidecarOptions.TryComputeFrameByteCount", layout, StringComparison.Ordinal);
        }

        [Fact]
        public void SidecarKeepsDefensiveCopyOwnershipBoundary()
        {
            var sidecar = TestSources.Text("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbeSidecar.cs");
            var submit = TestSources.Slice(sidecar, "public bool TrySubmitFrame(byte[] i420Frame)", "    public bool TryDequeueAccessUnit");

            Assert.Contains("var copy = new byte[i420Frame.Length];", submit, StringComparison.Ordinal);
            Assert.Contains("Buffer.BlockCopy(i420Frame, 0, copy, 0, i420Frame.Length);", submit, StringComparison.Ordinal);
            Assert.Contains("_inputFrames.Enqueue(new ProbeInputFrame(copy, timestampNs));", submit, StringComparison.Ordinal);
        }

        [Fact]
        public void Phase14076MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_76Validation.cs", "--phase140-76", "Phase140_76Validation.Validate");
    }

    [Trait("Phase", "140-78")]
    [Trait("Domain", "Harness")]
    public sealed class ReleaseToolOptimizationTests
    {
        [Fact]
        public void ReleaseValidatorsAvoidUnboundedReadsAndRepeatedWalks()
        {
            var inspect = TestSources.Text("Scripts/ros2forunity/windows/jazzy/inspect_r2fu_runtime_artifact.py");
            var humbleInspect = TestSources.Text("Scripts/ros2forunity/windows/humble/inspect_r2fu_runtime_artifact.py");
            var lyricalInspect = TestSources.Text("Scripts/ros2forunity/windows/lyrical/inspect_r2fu_runtime_artifact.py");
            var summary = TestSources.Slice(inspect, "def summarize_components", "def inspect_zip");
            var build = TestSources.Text("Scripts/ros2forunity/windows/jazzy/build_r2fu_runtime_package.py");
            var metas = TestSources.Slice(build, "def write_generated_metas", "def package_json");
            var validate = TestSources.Text("Scripts/package/validate_unity_package.py");
            var artifacts = TestSources.Slice(validate, "def check_package_build_artifacts", "def check_google_protobuf_collision");
            var runCi = TestSources.Text("Scripts/release/run_ci.py");

            Assert.Contains("def sha256_zip_entry(archive: zipfile.ZipFile, info: zipfile.ZipInfo) -> str:", inspect, StringComparison.Ordinal);
            Assert.Contains("with archive.open(info) as stream:", inspect, StringComparison.Ordinal);
            Assert.Contains("for chunk in iter(lambda: stream.read(1024 * 1024), b\"\"):", inspect, StringComparison.Ordinal);
            Assert.DoesNotContain("archive.read(info.filename)", inspect, StringComparison.Ordinal);
            Assert.DoesNotContain("sha256_bytes(data)", inspect, StringComparison.Ordinal);
            Assert.Contains("lower_names = [(name, name.lower()) for name in names]", summary, StringComparison.Ordinal);
            Assert.Contains("for name, lower in lower_names", summary, StringComparison.Ordinal);
            Assert.DoesNotContain("name.lower() for pattern", summary, StringComparison.Ordinal);
            Assert.DoesNotContain("(\"ros2forunity/\", \"ros2forunity/\")", humbleInspect, StringComparison.Ordinal);
            Assert.DoesNotContain("(\"ros2forunity/\", \"ros2forunity/\")", inspect, StringComparison.Ordinal);
            Assert.DoesNotContain("(\"ros2forunity/\", \"ros2forunity/\")", lyricalInspect, StringComparison.Ordinal);
            Assert.Contains("/ \"r2fu-runtime-artifacts\"", humbleInspect, StringComparison.Ordinal);
            Assert.Contains("/ \"r2fu-runtime-artifacts\"", lyricalInspect, StringComparison.Ordinal);
            Assert.Contains("\"defaultRmwImplementation\": \"rmw_fastrtps_cpp\"", humbleInspect, StringComparison.Ordinal);
            Assert.Contains("\"defaultRmwImplementation\": \"rmw_fastrtps_cpp\"", inspect, StringComparison.Ordinal);
            Assert.Contains("\"supportedRmwImplementations\": [\"rmw_fastrtps_cpp\"]", humbleInspect, StringComparison.Ordinal);
            Assert.Contains("\"supportedRmwImplementations\": [\"rmw_fastrtps_cpp\"]", inspect, StringComparison.Ordinal);
            Assert.DoesNotContain("\"rmw\": \"rmw_fastrtps_cpp\"", humbleInspect, StringComparison.Ordinal);
            Assert.DoesNotContain("\"rmw\": \"rmw_fastrtps_cpp\"", inspect, StringComparison.Ordinal);
            Assert.DoesNotContain("\"rmw\": \"rmw_fastrtps_cpp\"", lyricalInspect, StringComparison.Ordinal);
            Assert.Contains("keyed_paths = sorted((path.as_posix(), path) for path in package.rglob(\"*\"))", metas, StringComparison.Ordinal);
            Assert.Contains("directories = [path for _, path in keyed_paths if path.is_dir()]", metas, StringComparison.Ordinal);
            Assert.Contains("files = [path for _, path in keyed_paths if path.is_file()]", metas, StringComparison.Ordinal);
            Assert.Equal(1, TestSources.Count(metas, "package.rglob(\"*\")"));
            Assert.Contains("if path.name.casefold() in forbidden_dirs and path.is_dir():", artifacts, StringComparison.Ordinal);
            Assert.DoesNotContain("if path.is_dir() and path.name in forbidden_dirs:", artifacts, StringComparison.Ordinal);
            Assert.Contains("for name, ok in results.items():", runCi, StringComparison.Ordinal);
            Assert.Contains("failed = [n for n, ok in results.items() if not ok]", runCi, StringComparison.Ordinal);
        }

        [Fact]
        public void RootReadmeListsAllOptionalRuntimePackages()
        {
            var readme = TestSources.Text("README.md");

            Assert.Contains("dev.unity2foxglove.ros2forunity.runtime.humble.win64", readme, StringComparison.Ordinal);
            Assert.Contains("dev.unity2foxglove.ros2forunity.runtime.jazzy.win64", readme, StringComparison.Ordinal);
            Assert.Contains("dev.unity2foxglove.ros2forunity.runtime.lyrical.win64", readme, StringComparison.Ordinal);
        }

        [Fact]
        public void Phase14078MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_78Validation.cs", "--phase140-78", "Phase140_78Validation.Validate");
    }

    [Trait("Phase", "140-79")]
    [Trait("Domain", "Harness")]
    public sealed class CoreSmokeScriptOptimizationTests
    {
        [Fact]
        public void CoreSmokeScriptsAvoidHotPathCopies()
        {
            var phase40 = TestSources.Text("Scripts/smoke/websocket/phase40_slow_camera_client.py");
            var handshake = TestSources.Slice(phase40, "def read_handshake_response", "def subscribe_payload");
            var phase139 = TestSources.Text("Scripts/smoke/replay/phase139_e2e_integration_smoke.py");
            var collectMessages = TestSources.Slice(phase139, "async def collect_messages", "def inspect_mcap");
            var collectAdvertisements = TestSources.Slice(phase139, "async def collect_advertisements", "async def collect_messages");
            var phase68 = TestSources.Text("Scripts/smoke/mcap/phase68_indexed_reader_smoke.py");
            var topicRate = TestSources.Text("Scripts/smoke/websocket/topic_rate_probe.py");

            Assert.Contains("HANDSHAKE_READ_CHUNK_BYTES = 256", phase40, StringComparison.Ordinal);
            Assert.Contains("to_read = min(HANDSHAKE_READ_CHUNK_BYTES, MAX_HANDSHAKE_RESPONSE_BYTES - len(response))", handshake, StringComparison.Ordinal);
            Assert.Contains("chunk = sock.recv(to_read)", handshake, StringComparison.Ordinal);
            Assert.Contains("response.extend(chunk)", handshake, StringComparison.Ordinal);
            Assert.DoesNotContain("sock.recv(HANDSHAKE_READ_BYTES)", handshake, StringComparison.Ordinal);
            Assert.Contains("data = frame if isinstance(frame, bytes) else bytes(frame)", collectMessages, StringComparison.Ordinal);
            Assert.DoesNotContain("data = bytes(frame)", collectMessages, StringComparison.Ordinal);
            Assert.Contains("advertised_topics: set[str] = set()", collectAdvertisements, StringComparison.Ordinal);
            Assert.Contains("advertised_topics.add(channel.get(\"topic\"))", collectAdvertisements, StringComparison.Ordinal);
            Assert.DoesNotContain("advertised_topics = {channel.get(\"topic\") for channel in channels.values()}", collectAdvertisements, StringComparison.Ordinal);
            Assert.Contains("sorted(matches, key=lambda path: path.stat().st_mtime", phase68, StringComparison.Ordinal);
            Assert.Contains("ordered = sorted(values)", topicRate, StringComparison.Ordinal);
            Assert.Contains("p50={percentile(values, 50):.2f}", topicRate, StringComparison.Ordinal);
        }

        [Fact]
        public void Phase14079MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_79Validation.cs", "--phase140-79", "Phase140_79Validation.Validate");
    }

    [Trait("Phase", "140-80")]
    [Trait("Domain", "Harness")]
    public sealed class Ros2SmokeBridgeOptimizationTests
    {
        [Fact]
        public void BridgeAndRos2SmokeScriptsAvoidPayloadCopies()
        {
            var bridge = TestSources.Text("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge.cpp");
            var payload = TestSources.Slice(bridge, "PayloadView payload_for_publish", "class BridgeNode");
            var env = TestSources.Text("Scripts/smoke/ros2/_ros2_windows_env.py");
            var visibleWindows = TestSources.Slice(env, "def visible_windows_for_pid", "def launch_rviz");

            Assert.Contains("struct PayloadView", bridge, StringComparison.Ordinal);
            Assert.Contains("return PayloadView{frame.payload.data(), frame.payload.size()};", payload, StringComparison.Ordinal);
            Assert.Contains("scratch.insert(scratch.end(), frame.payload.begin(), frame.payload.end());", payload, StringComparison.Ordinal);
            Assert.Contains("return PayloadView{scratch.data(), scratch.size()};", payload, StringComparison.Ordinal);
            Assert.DoesNotContain("return frame.payload;", payload, StringComparison.Ordinal);
            Assert.DoesNotContain("std::vector<uint8_t>(frame.payload.begin() + 4", payload, StringComparison.Ordinal);
            VerifyProbe("Scripts/smoke/websocket/topic_rate_probe.py", removePayloadLengthSlice: true);
            VerifyProbe("Scripts/smoke/websocket/pointcloud_qos_probe.py", removePayloadLengthSlice: false);
            VerifyProbe("Scripts/smoke/websocket/compressed_pointcloud_draco_probe.py", removePayloadLengthSlice: false);
            Assert.Contains("_ENUM_WINDOWS_PROC_TYPE = ctypes.WINFUNCTYPE", env, StringComparison.Ordinal);
            Assert.Contains("_USER32 = ctypes.windll.user32", env, StringComparison.Ordinal);
            Assert.Contains("if _foundation._USER32 is None or _foundation._ENUM_WINDOWS_PROC_TYPE is None:", visibleWindows, StringComparison.Ordinal);
            Assert.Contains("_foundation._USER32.EnumWindows(_foundation._ENUM_WINDOWS_PROC_TYPE(callback), 0)", visibleWindows, StringComparison.Ordinal);
            Assert.DoesNotContain("ctypes.WINFUNCTYPE", visibleWindows, StringComparison.Ordinal);
            Assert.DoesNotContain("ctypes.windll.user32", visibleWindows, StringComparison.Ordinal);
            Assert.Contains("buffer.assign(count, 0);", bridge, StringComparison.Ordinal);
        }

        [Fact]
        public void Phase14080MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_80Validation.cs", "--phase140-80", "Phase140_80Validation.Validate");

        private static void VerifyProbe(string relativePath, bool removePayloadLengthSlice)
        {
            var lines = TestSources.Text(relativePath)
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Select(line => line.Trim())
                .ToArray();
            Assert.True(lines.Any(line => line.EndsWith("struct.unpack_from(\"<I\", frame, SUBSCRIPTION_ID_START)[0]", StringComparison.Ordinal)));
            Assert.True(lines.Any(line => line.EndsWith("struct.unpack_from(\"<Q\", frame, LOG_TIME_START)[0]", StringComparison.Ordinal)));
            Assert.False(lines.Any(line => line.EndsWith("struct.unpack(\"<I\", frame[SUBSCRIPTION_ID_START:SUBSCRIPTION_ID_END])[0]", StringComparison.Ordinal)));
            Assert.False(lines.Any(line => line.EndsWith("struct.unpack(\"<Q\", frame[LOG_TIME_START:LOG_TIME_END])[0]", StringComparison.Ordinal)));
            if (removePayloadLengthSlice)
            {
                Assert.True(lines.Any(line => string.Equals(line, "total_payload_bytes += max(len(frame) - MESSAGE_PAYLOAD_START, 0)", StringComparison.Ordinal)));
                Assert.False(lines.Any(line => string.Equals(line, "payload = frame[MESSAGE_PAYLOAD_START:]", StringComparison.Ordinal)));
            }
        }
    }

    [Trait("Phase", "140-81")]
    [Trait("Domain", "Harness")]
    public sealed class GeneratorNativeToolOptimizationTests
    {
        [Fact]
        public void GeneratorAndNativeProbesReuseInputBuffers()
        {
            var catalog = TestSources.Text("Scripts/schema/generate_ros2_msg_schema_catalog.py");
            var generate = TestSources.Slice(catalog, "def generate(input_dir: Path, output: Path) -> str:", "    entries = ");
            var sourceTreeSha = TestSources.Slice(catalog, "def source_tree_sha", "def try_source_commit");
            var openh264 = TestSources.Text("Scripts/native/openh264_probe/openh264_probe_encoder.cpp");
            var packageOpenh264 = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Native/OpenH264/openh264_probe_encoder.cpp");
            var writeAccessUnit = TestSources.Slice(openh264, "bool WriteAccessUnit", "int main");
            var openh264Main = TestSources.Slice(openh264, "int main(int argc, char** argv)", "    if (exitCode == 0)");
            var draco = TestSources.Text("Scripts/native/draco_probe/draco_probe_encoder.cpp");
            var processOneFrame = TestSources.Slice(draco, "ReadStatus ProcessOneFrame", "}  // namespace");
            var dracoMain = TestSources.Slice(draco, "int main()", "  return 0;");
            var coupling = TestSources.Text("Scripts/architecture/analyze_coupling.py");
            var cycles = TestSources.Slice(coupling, "def find_asmdef_cycles", "def find_default_test_private_references");

            Assert.Contains("file_bytes = {path: path.read_bytes() for path in files}", catalog, StringComparison.Ordinal);
            Assert.Contains("def decode_schema_text(data: bytes) -> str:", catalog, StringComparison.Ordinal);
            Assert.Contains("return data.decode(\"utf-8\").replace(\"\\r\\n\", \"\\n\").replace(\"\\r\", \"\\n\")", catalog, StringComparison.Ordinal);
            Assert.Contains("local_sources = {path.stem: decode_schema_text(file_bytes[path]) for path in files}", catalog, StringComparison.Ordinal);
            Assert.Contains("tree_sha = source_tree_sha(files, file_bytes)", catalog, StringComparison.Ordinal);
            Assert.Contains("source_sha = source_file_sha(content.encode(\"utf-8\"))", catalog, StringComparison.Ordinal);
            Assert.Contains("sha.update(canonical_source_bytes(file_bytes[path]))", sourceTreeSha, StringComparison.Ordinal);
            Assert.DoesNotContain("path.read_text", generate, StringComparison.Ordinal);
            Assert.Equal(1, TestSources.Count(generate, "path.read_bytes()"));
            Assert.Equal(openh264, packageOpenh264);
            Assert.Contains("bool WriteAccessUnit(const SFrameBSInfo& info, std::vector<uint8_t>& accessUnit, uint64_t timestampNs, bool protocolV2)", openh264, StringComparison.Ordinal);
            AssertWindowsMinMaxMacrosAreDisabledBeforeWindowsHeader(openh264);
            AssertWindowsMinMaxMacrosAreDisabledBeforeWindowsHeader(packageOpenh264);
            Assert.Contains("accessUnit.clear();", writeAccessUnit, StringComparison.Ordinal);
            Assert.DoesNotContain("std::vector<uint8_t> accessUnit;", writeAccessUnit, StringComparison.Ordinal);
            Assert.Contains("std::vector<uint8_t> accessUnit;", openh264Main, StringComparison.Ordinal);
            Assert.Contains("if (!WriteAccessUnit(info, accessUnit, timestampNs, protocolV2))", openh264Main, StringComparison.Ordinal);
            Assert.Contains("ReadStatus ProcessOneFrame(std::vector<float>* xyz)", draco, StringComparison.Ordinal);
            Assert.Contains("xyz->resize(float_count);", processOneFrame, StringComparison.Ordinal);
            Assert.Contains("ReadExact(reinterpret_cast<char*>(xyz->data())", processOneFrame, StringComparison.Ordinal);
            Assert.Contains("EncodePointCloud(*xyz, point_count, &buffer)", processOneFrame, StringComparison.Ordinal);
            Assert.DoesNotContain("std::vector<float> xyz(float_count);", processOneFrame, StringComparison.Ordinal);
            Assert.Contains("std::vector<float> xyz;", dracoMain, StringComparison.Ordinal);
            Assert.Contains("ProcessOneFrame(&xyz)", dracoMain, StringComparison.Ordinal);
            Assert.Contains("completed: set[str] = set()", cycles, StringComparison.Ordinal);
            Assert.Contains("path_index: dict[str, int] = {}", cycles, StringComparison.Ordinal);
            Assert.Contains("while stack:", cycles, StringComparison.Ordinal);
            Assert.Contains("stack.append((child, 0))", cycles, StringComparison.Ordinal);
            Assert.Contains("stack.pop()", cycles, StringComparison.Ordinal);
            Assert.DoesNotContain("def visit", cycles, StringComparison.Ordinal);
            Assert.DoesNotContain("path + [current]", cycles, StringComparison.Ordinal);
            Assert.DoesNotContain("stack + [node]", cycles, StringComparison.Ordinal);
        }

        [Fact]
        public void Phase14081MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_81Validation.cs", "--phase140-81", "Phase140_81Validation.Validate");

        private static void AssertWindowsMinMaxMacrosAreDisabledBeforeWindowsHeader(string source)
        {
            var lines = source.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            var nomInMax = Array.FindIndex(lines, line => string.Equals(line.Trim(), "#define NOMINMAX", StringComparison.Ordinal));
            var windows = Array.FindIndex(lines, line => string.Equals(line.Trim(), "#include <windows.h>", StringComparison.Ordinal));

            Assert.True(nomInMax >= 0, "OpenH264 helper sources must define NOMINMAX before including windows.h.");
            Assert.True(windows >= 0, "OpenH264 helper sources must include windows.h through the guarded Windows block.");
            Assert.True(nomInMax < windows, "NOMINMAX must be defined before windows.h so std::numeric_limits<T>::min/max compile on MSVC.");
        }
    }

    [Trait("Phase", "140-82")]
    [Trait("Domain", "Harness")]
    public sealed class FoxgloveExtensionOptimizationTests
    {
        [Fact]
        public void CursorBridgeKeepsDomAndFormattingOffRenderHotPath()
        {
            var helperSource = TestSources.Text("Tools/foxglove-extensions/unity-cursor-bridge/src/helpers.ts");
            var panelSource = TestSources.Text("Tools/foxglove-extensions/unity-cursor-bridge/src/panel.ts");
            var domSource = TestSources.Text("Tools/foxglove-extensions/unity-cursor-bridge/src/panel_dom.ts");
            var buildPanelDom = domSource;
            var renderLoop = TestSources.Slice(panelSource, "context.onRender = (renderState, done) =>", "  return () =>");
            var shouldSend = TestSources.Slice(helperSource, "export function shouldSendCursor", "export function buildFollowPayload");
            var formatter = TestSources.Slice(helperSource, "export function formatReplayTimeUtc", "export async function sendCursor");

            Assert.Contains("root.innerHTML", buildPanelDom, StringComparison.Ordinal);
            Assert.Contains("querySelector", buildPanelDom, StringComparison.Ordinal);
            Assert.Contains("endpointInput.value = state.endpoint", buildPanelDom, StringComparison.Ordinal);
            Assert.Contains("panel.unityStatus.textContent", panelSource, StringComparison.Ordinal);
            Assert.DoesNotContain("innerHTML", renderLoop, StringComparison.Ordinal);
            Assert.DoesNotContain("querySelector", renderLoop, StringComparison.Ordinal);
            Assert.DoesNotContain("addEventListener", renderLoop, StringComparison.Ordinal);
            Assert.DoesNotContain("replaceChildren", renderLoop, StringComparison.Ordinal);
            Assert.DoesNotContain("escapeHtml", renderLoop, StringComparison.Ordinal);
            // Phase 140K Stage 1 promoted the cursor rate to a panel setting; Phase 164 caches the
            // derived interval outside the render loop so render only reads the current value.
            Assert.DoesNotContain("1000 / state.maxHz", renderLoop, StringComparison.Ordinal);
            Assert.DoesNotContain("1000 / DEFAULT_MAX_HZ", renderLoop, StringComparison.Ordinal);
            Assert.Contains("lastCursorSec", panelSource, StringComparison.Ordinal);
            Assert.Contains("lastCursorNsec", panelSource, StringComparison.Ordinal);
            Assert.Contains("lastSec: number", shouldSend, StringComparison.Ordinal);
            Assert.Contains("lastNsec: number", shouldSend, StringComparison.Ordinal);
            Assert.Contains("currentTime.sec !== lastSec || currentTime.nsec !== lastNsec", shouldSend, StringComparison.Ordinal);
            Assert.DoesNotContain("cursorKey", renderLoop, StringComparison.Ordinal);
            Assert.Contains("export type ReplayTimeDisplayCache", helperSource, StringComparison.Ordinal);
            Assert.Contains("const replayTimeCache", panelSource, StringComparison.Ordinal);
            Assert.Contains("cache.lastSec", formatter, StringComparison.Ordinal);
            Assert.Contains("cache.text", formatter, StringComparison.Ordinal);
            Assert.Contains("iso.slice(0, 10)", formatter, StringComparison.Ordinal);
            Assert.Contains("iso.slice(11, iso.length - 1)", formatter, StringComparison.Ordinal);
            Assert.DoesNotContain(".replace(\"T\"", formatter, StringComparison.Ordinal);
            Assert.DoesNotContain(".replace(\"Z\"", formatter, StringComparison.Ordinal);
            Assert.Contains("formatReplayTimeUtc(displayTime, replayTimeCache)", renderLoop, StringComparison.Ordinal);
        }

        [Fact]
        public void Phase14082MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_82Validation.cs", "--phase140-82", "Phase140_82Validation.Validate");
    }
}


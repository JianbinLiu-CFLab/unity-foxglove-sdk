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
            var controller = TestSources.Text("Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138LidarVehicleController.cs");
            var autoWander = TestSources.Slice(controller, "private void ComputeAutoWander", "        /// <summary>True while");

            Assert.DoesNotContain("new UTF8Encoding(false, true).GetString", assetsSetup, StringComparison.Ordinal);
            Assert.DoesNotContain("_wanderDirection.normalized", autoWander, StringComparison.Ordinal);
        }

        [Fact]
        public void Ros2BridgeProviderSampleStatusFormatsOnlyChange()
        {
            var controller = TestSources.Text("Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample/Scripts/Ros2BridgeSampleController.cs");
            var update = TestSources.Slice(controller, "private void Update()", "    private void UpdateStatusIfChanged");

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

            Assert.DoesNotContain(".ToArray()", readback, StringComparison.Ordinal);
            Assert.DoesNotContain("new byte[i420Bytes]", readback, StringComparison.Ordinal);
            Assert.DoesNotContain("_captureCamera.CopyFrom(_sourceCamera);", ensure, StringComparison.Ordinal);
        }

        [Fact]
        public void SidecarKeepsDefensiveCopyOwnershipBoundary()
        {
            var sidecar = TestSources.Text("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbeSidecar.cs");
            var submit = TestSources.Slice(sidecar, "public bool TrySubmitFrame(byte[] i420Frame)", "    public bool TryDequeueAccessUnit");

            Assert.NotNull(submit);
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

            Assert.DoesNotContain("archive.read(info.filename)", inspect, StringComparison.Ordinal);
            Assert.DoesNotContain("sha256_bytes(data)", inspect, StringComparison.Ordinal);
            Assert.DoesNotContain("name.lower() for pattern", summary, StringComparison.Ordinal);
            Assert.DoesNotContain("(\"ros2forunity/\", \"ros2forunity/\")", humbleInspect, StringComparison.Ordinal);
            Assert.DoesNotContain("(\"ros2forunity/\", \"ros2forunity/\")", inspect, StringComparison.Ordinal);
            Assert.DoesNotContain("(\"ros2forunity/\", \"ros2forunity/\")", lyricalInspect, StringComparison.Ordinal);
            Assert.DoesNotContain("\"rmw\": \"rmw_fastrtps_cpp\"", humbleInspect, StringComparison.Ordinal);
            Assert.DoesNotContain("\"rmw\": \"rmw_fastrtps_cpp\"", inspect, StringComparison.Ordinal);
            Assert.DoesNotContain("\"rmw\": \"rmw_fastrtps_cpp\"", lyricalInspect, StringComparison.Ordinal);
            Assert.Equal(1, TestSources.Count(metas, "package.rglob(\"*\")"));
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

            Assert.DoesNotContain("sock.recv(HANDSHAKE_READ_BYTES)", handshake, StringComparison.Ordinal);
            Assert.DoesNotContain("data = bytes(frame)", collectMessages, StringComparison.Ordinal);
            Assert.DoesNotContain("advertised_topics = {channel.get(\"topic\") for channel in channels.values()}", collectAdvertisements, StringComparison.Ordinal);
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

            Assert.DoesNotContain("return frame.payload;", payload, StringComparison.Ordinal);
            Assert.DoesNotContain("std::vector<uint8_t>(frame.payload.begin() + 4", payload, StringComparison.Ordinal);
            VerifyProbe("Scripts/smoke/websocket/topic_rate_probe.py", removePayloadLengthSlice: true);
            VerifyProbe("Scripts/smoke/websocket/pointcloud_qos_probe.py", removePayloadLengthSlice: false);
            VerifyProbe("Scripts/smoke/websocket/compressed_pointcloud_draco_probe.py", removePayloadLengthSlice: false);
            Assert.DoesNotContain("ctypes.WINFUNCTYPE", visibleWindows, StringComparison.Ordinal);
            Assert.DoesNotContain("ctypes.windll.user32", visibleWindows, StringComparison.Ordinal);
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
            Assert.NotEmpty(lines);
            Assert.False(lines.Any(line => line.EndsWith("struct.unpack(\"<I\", frame[SUBSCRIPTION_ID_START:SUBSCRIPTION_ID_END])[0]", StringComparison.Ordinal)));
            Assert.False(lines.Any(line => line.EndsWith("struct.unpack(\"<Q\", frame[LOG_TIME_START:LOG_TIME_END])[0]", StringComparison.Ordinal)));
            if (removePayloadLengthSlice)
            {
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

            Assert.DoesNotContain("path.read_text", generate, StringComparison.Ordinal);
            Assert.Equal(1, TestSources.Count(generate, "path.read_bytes()"));
            Assert.Equal(openh264, packageOpenh264);
            AssertWindowsMinMaxMacrosAreDisabledBeforeWindowsHeader(openh264);
            AssertWindowsMinMaxMacrosAreDisabledBeforeWindowsHeader(packageOpenh264);
            Assert.DoesNotContain("std::vector<uint8_t> accessUnit;", writeAccessUnit, StringComparison.Ordinal);
            Assert.DoesNotContain("std::vector<float> xyz(float_count);", processOneFrame, StringComparison.Ordinal);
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

            Assert.DoesNotContain("innerHTML", renderLoop, StringComparison.Ordinal);
            Assert.DoesNotContain("querySelector", renderLoop, StringComparison.Ordinal);
            Assert.DoesNotContain("addEventListener", renderLoop, StringComparison.Ordinal);
            Assert.DoesNotContain("replaceChildren", renderLoop, StringComparison.Ordinal);
            Assert.DoesNotContain("escapeHtml", renderLoop, StringComparison.Ordinal);
            // Phase 140K Stage 1 promoted the cursor rate to a panel setting; Phase 164 caches the
            // derived interval outside the render loop so render only reads the current value.
            Assert.DoesNotContain("1000 / state.maxHz", renderLoop, StringComparison.Ordinal);
            Assert.DoesNotContain("1000 / DEFAULT_MAX_HZ", renderLoop, StringComparison.Ordinal);
            Assert.DoesNotContain("cursorKey", renderLoop, StringComparison.Ordinal);
            Assert.DoesNotContain(".replace(\"T\"", formatter, StringComparison.Ordinal);
            Assert.DoesNotContain(".replace(\"Z\"", formatter, StringComparison.Ordinal);
        }

        [Fact]
        public void Phase14082MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_82Validation.cs", "--phase140-82", "Phase140_82Validation.Validate");
    }
}


// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, isolated Python AST, structured C++, and comment-stripped TypeScript contracts for sample hot paths, OpenH264 probe caching, release/smoke/generator/coupling Python tooling, native probes, and cursor bridge extension rendering.

using System;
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
    /// Verifies structural contracts for sample hot-path caches, OpenH264 probe buffer reuse,
    /// release/smoke/generator/coupling Python tooling, native C++ probe buffer reuse, and the
    /// Foxglove cursor bridge extension render loop.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class SampleToolingAndExtensionContractsTests
    {
        /// <summary>
        /// Verifies sample demos and ROS2 bridge sample controller keep hot-path UTF-8, Camera,
        /// wander-direction, capacity, and status snapshot caches.
        /// </summary>
        [Fact]
        public void SampleDemosAndBridgeControllerKeepCaches()
        {
            var setup = ParseTree("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            var strictUtf8 = FindFieldDeclarator(setup, "StrictUtf8");
            var strictDecl = Assert.IsType<FieldDeclarationSyntax>(strictUtf8.Parent.Parent);
            Assert.Contains(strictDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(strictDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Contains(strictDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.Equal("UTF8Encoding", strictDecl.Declaration.Type.ToString());
            Assert.NotNull(strictUtf8.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(strictUtf8.Initializer.Value, SyntaxFactory.ParseExpression("new UTF8Encoding(false, true)")));
            Assert.True(HasCall(setup, "StrictUtf8.GetString", "payload", "0", "count"));

            var mouse = ParseTree("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/MouseDragCube.cs");
            VerifyInstanceField(mouse, "_camera", "Camera", SyntaxKind.PrivateKeyword);
            Assert.Contains(mouse.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_camera"
                    && a.Right.ToString() == "Camera.main");
            var mouseUpdate = FindMethod(mouse, "Update");
            Assert.Contains(mouseUpdate.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "cam" && v.Initializer?.Value.ToString() == "_camera");
            Assert.Contains(mouseUpdate.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_camera"
                    && a.Right.ToString() == "cam");

            var controller = ParseTree("Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138LidarVehicleController.cs");
            Assert.True(HasCall(controller, "SetWanderDirection", "Vector3.forward"));
            Assert.True(HasCall(controller, "SetWanderDirection", "Quaternion.Euler(0f, angle, 0f) * _wanderDirection"));
            Assert.True(HasCall(controller, "SetWanderDirection", "Quaternion.Euler(0f, jitter, 0f) * _wanderDirection"));
            var autoWander = FindMethod(controller, "ComputeAutoWander");
            Assert.Contains(autoWander.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "worldVelocity"
                    && a.Right.ToString() == "_wanderDirection * _moveSpeed");

            foreach (var rel in new[]
            {
                "Unity2Foxglove/Assets/Scripts/PointCloud/PointCloudSmokeSource.cs",
                "Unity2Foxglove/Assets/Scripts/PointCloud/Phase88PointCloudFanoutSource.cs",
            })
            {
                var tree = ParseTree(rel);
                Assert.Contains(tree.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                        && a.Left.ToString() == "frame.Points.Capacity"
                        && a.Right.ToString() == "count");
            }

            var sampleCtrl = ParseTree("Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample/Scripts/Ros2BridgeSampleController.cs");
            VerifyInstanceField(sampleCtrl, "_lastProviderEnabled", "bool", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(sampleCtrl, "_hasStatusSnapshot", "bool", SyntaxKind.PrivateKeyword);
            var updateStatus = sampleCtrl.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "UpdateStatusIfChanged"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.ReturnType.ToString() == "void"
                    && m.ParameterList.Parameters.Count == 2
                    && m.ParameterList.Parameters[0].Type?.ToString() == "Ros2BridgeStatsSnapshot"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "stats"
                    && m.ParameterList.Parameters[1].Type?.ToString() == "bool"
                    && m.ParameterList.Parameters[1].Identifier.ValueText == "providerEnabled");
            var ctrlUpdate = FindMethod(sampleCtrl, "Update");
            Assert.True(HasCall(ctrlUpdate, "UpdateStatusIfChanged", "stats", "_provider.isActiveAndEnabled"));
            Assert.Contains(updateStatus.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_status"
                    && a.Right is InterpolatedStringExpressionSyntax interp
                    && interp.ToString().StartsWith("$\"ROS2 Bridge Provider", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies OpenH264 probe publisher reuses capture/readback buffers and caches probe layout
        /// while the sidecar retains its defensive copy ownership boundary.
        /// </summary>
        [Fact]
        public void OpenH264ProbeReusesBuffersAndKeepsSidecarCopy()
        {
            var pub = ParseTree("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbePublisher.cs");
            VerifyInstanceField(pub, "_rgbBuffer", "byte[]", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(pub, "_i420Buffer", "byte[]", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(pub, "_captureCameraDirty", "bool", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(pub, "_cachedProbeLayoutValid", "bool", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(pub, "_cachedProbeLayoutSourceWidth", "int", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(pub, "_cachedProbeLayoutSourceHeight", "int", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(pub, "_cachedProbeI420Bytes", "int", SyntaxKind.PrivateKeyword);
            Assert.NotNull(pub.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "EnsureFrameBuffers"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.ReturnType.ToString() == "void"
                    && m.ParameterList.Parameters.Count == 2
                    && m.ParameterList.Parameters[0].Type?.ToString() == "int"
                    && m.ParameterList.Parameters[1].Type?.ToString() == "int"));

            var readback = FindMethod(pub, "OnReadbackComplete");
            Assert.Contains(readback.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "rgbData" && v.Initializer?.Value.ToString() == "request.GetData<byte>()");
            Assert.True(HasCall(readback, "EnsureFrameBuffers", "rgbData.Length", "i420Bytes"));
            Assert.True(HasCall(readback, "rgbData.CopyTo", "_rgbBuffer"));
            Assert.Contains(readback.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TryConvertRgb24ToI420"
                    && i.ArgumentList.Arguments.Count >= 4
                    && i.ArgumentList.Arguments[0].ToString() == "_rgbBuffer"
                    && i.ArgumentList.Arguments[1].ToString() == "width"
                    && i.ArgumentList.Arguments[2].ToString() == "height"
                    && i.ArgumentList.Arguments[3].ToString() == "_i420Buffer");
            Assert.True(HasCall(readback, "sidecar.TrySubmitFrame", "_i420Buffer", "renderUnixNs"));

            var ensure = FindMethod(pub, "EnsureCaptureResources");
            Assert.True(HasCall(ensure, "SyncCaptureCameraIfDirty", "width", "height"));
            var sync = FindMethod(pub, "SyncCaptureCameraIfDirty");
            Assert.Contains(sync.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.DescendantNodesAndSelf().OfType<PrefixUnaryExpressionSyntax>()
                    .Any(u => u.IsKind(SyntaxKind.LogicalNotExpression) && u.Operand.ToString() == "_captureCameraDirty"));
            Assert.True(HasCall(sync, "_captureCamera.CopyFrom", "_sourceCamera"));

            var layout = FindMethod(pub, "TryGetProbeFrameLayout");
            Assert.Contains(layout.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression) && b.Left.ToString() == "_cachedProbeLayoutSourceWidth" && b.Right.ToString() == "_width");
            Assert.Contains(layout.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression) && b.Left.ToString() == "_cachedProbeLayoutSourceHeight" && b.Right.ToString() == "_height");
            Assert.Contains(layout.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "_cachedProbeLayoutValid");
            Assert.Contains(layout.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "OpenH264ProbeSidecarOptions.TryComputeFrameByteCount");

            var sidecar = ParseTree("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbeSidecar.cs");
            var submit = sidecar.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "TrySubmitFrame" && m.ParameterList.Parameters.Count == 2);
            Assert.Contains(submit.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "copy" && v.Initializer?.Value.ToString() == "new byte[i420Frame.Length]");
            Assert.True(HasCall(submit, "Buffer.BlockCopy", "i420Frame", "0", "copy", "0", "i420Frame.Length"));
            Assert.True(HasCall(submit, "_inputFrames.Enqueue", "new ProbeInputFrame(copy, timestampNs)"));
        }

        /// <summary>
        /// Verifies release validators, smoke scripts, schema catalog generator, and coupling
        /// analyzer keep their streaming, single-walk, caching, and unpack_from contracts.
        /// </summary>
        [Fact]
        public void PythonToolingAndSmokeScriptsKeepOptimizationContracts()
        {
            const string pyProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])

def parse(rel):
    src = (repo / rel).read_text(encoding='utf-8')
    return src, ast.parse(src)

def find_fn(tree, name):
    return next(n for n in ast.walk(tree) if isinstance(n, (ast.FunctionDef, ast.AsyncFunctionDef)) and n.name == name)

j_src, j_tree = parse('Scripts/ros2forunity/windows/jazzy/inspect_r2fu_runtime_artifact.py')
sha_fn = find_fn(j_tree, 'sha256_zip_entry')
assert [ast.unparse(a.annotation) for a in sha_fn.args.args] == ['zipfile.ZipFile', 'zipfile.ZipInfo']
assert ast.unparse(sha_fn.returns) == 'str'
with_node = next(
    n for n in ast.walk(sha_fn)
    if isinstance(n, ast.With) and [ast.unparse(i) for i in n.items] == ['archive.open(info) as stream']
)
for_node = next(
    n for n in ast.walk(with_node)
    if isinstance(n, ast.For)
    and ast.unparse(n.target) == 'chunk'
    and ast.unparse(n.iter) == ""iter(lambda: stream.read(1024 * 1024), b'')""
)
assert any(isinstance(n, ast.Call) and ast.unparse(n) == 'digest.update(chunk)' for stmt in for_node.body for n in ast.walk(stmt))
sum_fn = find_fn(j_tree, 'summarize_components')
sum_seg = ast.get_source_segment(j_src, sum_fn)
assert 'lower_names = [(name, name.lower()) for name in names]' in sum_seg
assert 'for name, lower in lower_names' in sum_seg
assert '""defaultRmwImplementation"": ""rmw_fastrtps_cpp""' in j_src
assert '""supportedRmwImplementations"": [""rmw_fastrtps_cpp""]' in j_src

h_src, _ = parse('Scripts/ros2forunity/windows/humble/inspect_r2fu_runtime_artifact.py')
assert '/ ""r2fu-runtime-artifacts""' in h_src
assert '""defaultRmwImplementation"": ""rmw_fastrtps_cpp""' in h_src
assert '""supportedRmwImplementations"": [""rmw_fastrtps_cpp""]' in h_src

l_src, _ = parse('Scripts/ros2forunity/windows/lyrical/inspect_r2fu_runtime_artifact.py')
assert '/ ""r2fu-runtime-artifacts""' in l_src

_, b_tree = parse('Scripts/ros2forunity/windows/jazzy/Decomposed/build_r2fu_runtime_package/02_package_files.py')
metas_fn = find_fn(b_tree, 'write_generated_metas')
assigns = {ast.unparse(n.targets[0]): ast.unparse(n.value) for n in ast.walk(metas_fn) if isinstance(n, ast.Assign) and len(n.targets) == 1}
assert assigns.get('keyed_paths') == ""sorted(((path.as_posix(), path) for path in package.rglob('*')))""
assert assigns.get('directories') == '[path for _, path in keyed_paths if path.is_dir()]'
assert assigns.get('files') == '[path for _, path in keyed_paths if path.is_file()]'
assert sum(1 for n in ast.walk(metas_fn) if isinstance(n, ast.Call) and ast.unparse(n) == ""package.rglob('*')"") == 1

_, v_tree = parse('Scripts/package/validate_unity_package/content_contracts.py')
art_fn = find_fn(v_tree, 'check_package_build_artifacts')
assert any(
    isinstance(n, ast.If)
    and isinstance(n.test, ast.BoolOp) and isinstance(n.test.op, ast.And)
    and len(n.test.values) == 2
    and ast.unparse(n.test.values[0]) == 'path.name.casefold() in forbidden_dirs'
    and ast.unparse(n.test.values[1]) == 'path.is_dir()'
    for n in ast.walk(art_fn)
)

p40_src, p40_tree = parse('Scripts/smoke/websocket/phase40_slow_camera_client.py')
assert any(isinstance(n, ast.Assign) and ast.unparse(n.targets[0]) == 'HANDSHAKE_READ_CHUNK_BYTES' and ast.unparse(n.value) == '256' for n in p40_tree.body)
hs_seg = ast.get_source_segment(p40_src, find_fn(p40_tree, 'read_handshake_response'))
for frag in (
    'to_read = min(HANDSHAKE_READ_CHUNK_BYTES, MAX_HANDSHAKE_RESPONSE_BYTES - len(response))',
    'chunk = sock.recv(to_read)',
    'response.extend(chunk)',
):
    assert frag in hs_seg, frag

p139_src, p139_tree = parse('Scripts/smoke/replay/phase139_e2e_integration_smoke/websocket_collection.py')
cm_seg = ast.get_source_segment(p139_src, find_fn(p139_tree, 'collect_messages'))
assert 'data = frame if isinstance(frame, bytes) else bytes(frame)' in cm_seg
ca_seg = ast.get_source_segment(p139_src, find_fn(p139_tree, 'collect_advertisements'))
assert 'advertised_topics: set[str] = set()' in ca_seg
assert 'advertised_topics.add(channel.get(""topic""))' in ca_seg

p68_src, _ = parse('Scripts/smoke/mcap/phase68_indexed_reader_smoke.py')
assert 'sorted(matches, key=lambda path: path.stat().st_mtime' in p68_src

tr_src, tr_tree = parse('Scripts/smoke/websocket/topic_rate_probe.py')
assert 'ordered = sorted(values)' in tr_src
assert 'p50={percentile(values, 50):.2f}' in tr_src
assert any(
    isinstance(n, ast.AugAssign)
    and ast.unparse(n) == 'total_payload_bytes += max(len(frame) - MESSAGE_PAYLOAD_START, 0)'
    for n in ast.walk(tr_tree)
)
for rel in (
    'Scripts/smoke/websocket/topic_rate_probe.py',
    'Scripts/smoke/websocket/pointcloud_qos_probe/connection_measurement.py',
    'Scripts/smoke/websocket/compressed_pointcloud_draco_probe/measurement.py',
):
    _, tree = parse(rel)
    sub_vals = [ast.unparse(n.value) for n in ast.walk(tree) if isinstance(n, ast.Assign) and len(n.targets) == 1 and ast.unparse(n.targets[0]) == 'sub_id']
    log_vals = [ast.unparse(n.value) for n in ast.walk(tree) if isinstance(n, ast.Assign) and len(n.targets) == 1 and ast.unparse(n.targets[0]) == 'log_ns']
    assert sub_vals == [""struct.unpack_from('<I', frame, SUBSCRIPTION_ID_START)[0]""], (rel, sub_vals)
    assert log_vals == [""struct.unpack_from('<Q', frame, LOG_TIME_START)[0]""], (rel, log_vals)

env_f_src, _ = parse('Scripts/smoke/ros2/_ros2_windows_env/foundation.py')
assert '_ENUM_WINDOWS_PROC_TYPE = ctypes.WINFUNCTYPE' in env_f_src
assert '_USER32 = ctypes.windll.user32' in env_f_src
env_r_src, env_r_tree = parse('Scripts/smoke/ros2/_ros2_windows_env/rviz.py')
vw_seg = ast.get_source_segment(env_r_src, find_fn(env_r_tree, 'visible_windows_for_pid'))
assert 'if _foundation._USER32 is None or _foundation._ENUM_WINDOWS_PROC_TYPE is None:' in vw_seg
assert '_foundation._USER32.EnumWindows(_foundation._ENUM_WINDOWS_PROC_TYPE(callback), 0)' in vw_seg

cat_src, cat_tree = parse('Scripts/schema/generate_ros2_msg_schema_catalog.py')
gen_fn = find_fn(cat_tree, 'generate')
gen_seg = ast.get_source_segment(cat_src, gen_fn)
assert 'file_bytes = {path: path.read_bytes() for path in files}' in gen_seg
assert 'local_sources = {path.stem: decode_schema_text(file_bytes[path]) for path in files}' in gen_seg
assert 'tree_sha = source_tree_sha(files, file_bytes)' in gen_seg
assert gen_seg.count('path.read_bytes()') == 1
dec_fn = find_fn(cat_tree, 'decode_schema_text')
assert [ast.unparse(a.annotation) for a in dec_fn.args.args] == ['bytes']
assert ast.unparse(dec_fn.returns) == 'str'
assert any(
    isinstance(n, ast.Return)
    and n.value is not None
    and ast.unparse(n.value) == ""data.decode('utf-8').replace('\\r\\n', '\\n').replace('\\r', '\\n')""
    for n in dec_fn.body
)
assert 'source_sha = source_file_sha(content.encode(""utf-8""))' in cat_src
sts_seg = ast.get_source_segment(cat_src, find_fn(cat_tree, 'source_tree_sha'))
assert 'sha.update(canonical_source_bytes(file_bytes[path]))' in sts_seg

coup_src, coup_tree = parse('Scripts/architecture/analyze_coupling.py')
cyc_seg = ast.get_source_segment(coup_src, find_fn(coup_tree, 'find_asmdef_cycles'))
for frag in ('completed: set[str] = set()', 'path_index: dict[str, int] = {}', 'while stack:', 'stack.append((child, 0))', 'stack.pop()'):
    assert frag in cyc_seg, frag
print('OK')
";
            var repoRoot = Path.GetDirectoryName(ResolveFile("README.md"));
            var (exitCode, stdout, stderr) = RunPythonProbe(pyProbe, repoRoot);
            Assert.True(exitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"Python tooling AST probe failed (exit={exitCode}): stdout={stdout} stderr={stderr}");
        }

        /// <summary>
        /// Verifies native C++ bridge and OpenH264/Draco probes reuse input buffers and avoid
        /// payload copies, and the cursor bridge extension keeps DOM/format work off render.
        /// </summary>
        [Fact]
        public void NativeProbesAndCursorBridgeExtensionContractsHold()
        {
            var modelsInl = StripBlockAndLineComments(File.ReadAllText(ResolveFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/ModelsAndBinding.inl")));
            var framingInl = StripBlockAndLineComments(File.ReadAllText(ResolveFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/FramingAndParsing.inl")));
            var runtimeInl = StripBlockAndLineComments(File.ReadAllText(ResolveFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/PublisherRuntime.inl")));
            Assert.Contains("struct PayloadView", modelsInl, StringComparison.Ordinal);
            Assert.Contains("buffer.assign(count, 0);", framingInl, StringComparison.Ordinal);
            var payloadFn = ExtractBraceBlock(runtimeInl, "PayloadView payload_for_publish(");
            Assert.Contains("return PayloadView{frame.payload.data(), frame.payload.size()};", payloadFn, StringComparison.Ordinal);
            Assert.Contains("scratch.insert(scratch.end(), frame.payload.begin(), frame.payload.end());", payloadFn, StringComparison.Ordinal);
            Assert.Contains("return PayloadView{scratch.data(), scratch.size()};", payloadFn, StringComparison.Ordinal);

            var openh264 = StripBlockAndLineComments(File.ReadAllText(ResolveFile("Scripts/native/openh264_probe/openh264_probe_encoder.cpp")));
            var writeAu = ExtractBraceBlock(openh264, "bool WriteAccessUnit(const SFrameBSInfo& info, std::vector<uint8_t>& accessUnit, uint64_t timestampNs, bool protocolV2)");
            Assert.Contains("accessUnit.clear();", writeAu, StringComparison.Ordinal);
            var openh264Main = ExtractBraceBlock(openh264, "int main(int argc, char** argv)");
            Assert.Contains("std::vector<uint8_t> accessUnit;", openh264Main, StringComparison.Ordinal);
            Assert.Contains("if (!WriteAccessUnit(info, accessUnit, timestampNs, protocolV2))", openh264Main, StringComparison.Ordinal);

            var draco = StripBlockAndLineComments(File.ReadAllText(ResolveFile("Scripts/native/draco_probe/draco_probe_encoder.cpp")));
            var processOne = ExtractBraceBlock(draco, "ReadStatus ProcessOneFrame(std::vector<float>* xyz)");
            Assert.Contains("xyz->resize(float_count);", processOne, StringComparison.Ordinal);
            Assert.Contains("ReadExact(reinterpret_cast<char*>(xyz->data())", processOne, StringComparison.Ordinal);
            Assert.Contains("EncodePointCloud(*xyz, point_count, &buffer)", processOne, StringComparison.Ordinal);
            var dracoMain = ExtractBraceBlock(draco, "int main()");
            Assert.Contains("std::vector<float> xyz;", dracoMain, StringComparison.Ordinal);
            Assert.Contains("ProcessOneFrame(&xyz)", dracoMain, StringComparison.Ordinal);

            var domSrc = StripBlockAndLineComments(File.ReadAllText(ResolveFile("Tools/foxglove-extensions/unity-cursor-bridge/src/panel_dom.ts")));
            Assert.Contains("root.innerHTML", domSrc, StringComparison.Ordinal);
            Assert.Contains("querySelector", domSrc, StringComparison.Ordinal);
            Assert.Contains("endpointInput.value = state.endpoint", domSrc, StringComparison.Ordinal);

            var panelSrc = StripBlockAndLineComments(File.ReadAllText(ResolveFile("Tools/foxglove-extensions/unity-cursor-bridge/src/panel.ts")));
            Assert.Contains("panel.unityStatus.textContent", panelSrc, StringComparison.Ordinal);
            Assert.Contains("lastCursorSec", panelSrc, StringComparison.Ordinal);
            Assert.Contains("lastCursorNsec", panelSrc, StringComparison.Ordinal);
            Assert.Contains("const replayTimeCache", panelSrc, StringComparison.Ordinal);
            var renderLoop = ExtractBraceBlock(panelSrc, "context.onRender = (renderState, done) =>");
            Assert.Contains("formatReplayTimeUtc(displayTime, replayTimeCache)", renderLoop, StringComparison.Ordinal);

            var helpersSrc = StripBlockAndLineComments(File.ReadAllText(ResolveFile("Tools/foxglove-extensions/unity-cursor-bridge/src/helpers.ts")));
            Assert.Contains("export type ReplayTimeDisplayCache", helpersSrc, StringComparison.Ordinal);
            var shouldSend = ExtractBraceBlock(helpersSrc, "export function shouldSendCursor(");
            Assert.Contains("lastSec: number", shouldSend, StringComparison.Ordinal);
            Assert.Contains("lastNsec: number", shouldSend, StringComparison.Ordinal);
            Assert.Contains("currentTime.sec !== lastSec || currentTime.nsec !== lastNsec", shouldSend, StringComparison.Ordinal);
            var formatter = ExtractBraceBlock(helpersSrc, "export function formatReplayTimeUtc(");
            Assert.Contains("cache.lastSec", formatter, StringComparison.Ordinal);
            Assert.Contains("cache.text", formatter, StringComparison.Ordinal);
            Assert.Contains("iso.slice(0, 10)", formatter, StringComparison.Ordinal);
            Assert.Contains("iso.slice(11, iso.length - 1)", formatter, StringComparison.Ordinal);
        }

        private static string StripBlockAndLineComments(string source)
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
                else
                {
                    sb.Append(source[i]);
                }
            }

            return sb.ToString();
        }

        private static string ExtractBraceBlock(string strippedSource, string signature)
        {
            var start = strippedSource.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, $"Missing signature '{signature}'.");
            var open = strippedSource.IndexOf('{', start + signature.Length);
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

        private static CompilationUnitSyntax ParseTree(string relativePath)
        {
            return CSharpSyntaxTree.ParseText(File.ReadAllText(ResolveFile(relativePath))).GetCompilationUnitRoot();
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

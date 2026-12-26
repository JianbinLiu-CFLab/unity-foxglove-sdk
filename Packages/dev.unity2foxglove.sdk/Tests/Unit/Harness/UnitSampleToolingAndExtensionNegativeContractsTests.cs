// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Plan 233-U3 structured C#, Python AST, C++ lexical, TS lexical, and Markdown contracts for SampleToolingOptimizationTests.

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
    /// Structured Roslyn AST, Python <c>ast</c>, C++ lexical, TypeScript lexical, and Markdown
    /// contracts replacing all 44 source-text assertions in <c>SampleToolingOptimizationTests</c>.
    /// </summary>
    [Trait("Phase", "233-U3")]
    [Trait("Domain", "Harness")]
    public sealed class UnitSampleToolingAndExtensionNegativeContractsTests
    {
        private const string SampleToolingPythonAstScript =
            "import ast, json, pathlib, sys\n"
            + "root = pathlib.Path(sys.argv[1])\n"
            + "def parse_py(rel): return ast.parse((root / rel).read_text(encoding='utf-8'), filename=rel)\n"
            + "def qname(node):\n"
            + "    if isinstance(node, ast.Name): return node.id\n"
            + "    if isinstance(node, ast.Attribute):\n"
            + "        p = qname(node.value)\n"
            + "        return (p + '.' + node.attr) if p else node.attr\n"
            + "    return ''\n"
            + "def find_fn(tree, name):\n"
            + "    for n in ast.walk(tree):\n"
            + "        if isinstance(n, (ast.FunctionDef, ast.AsyncFunctionDef)) and n.name == name: return n\n"
            + "    return None\n"
            + "def check_inspect_common(rel):\n"
            + "    t = parse_py(rel)\n"
            + "    has_dup_prefix = False\n"
            + "    has_rmw_fastrtps = False\n"
            + "    for n in ast.walk(t):\n"
            + "        if isinstance(n, ast.Tuple) and len(n.elts) == 2:\n"
            + "            if all(isinstance(e, ast.Constant) and e.value == 'ros2forunity/' for e in n.elts):\n"
            + "                has_dup_prefix = True\n"
            + "        if isinstance(n, ast.Dict):\n"
            + "            for k, v in zip(n.keys, n.values):\n"
            + "                if isinstance(k, ast.Constant) and k.value == 'rmw' and isinstance(v, ast.Constant) and v.value == 'rmw_fastrtps_cpp':\n"
            + "                    has_rmw_fastrtps = True\n"
            + "    return {'has_dup_prefix': has_dup_prefix, 'has_rmw_fastrtps': has_rmw_fastrtps}\n"
            + "res = {}\n"
            + "jazzy = parse_py('Scripts/ros2forunity/windows/jazzy/inspect_r2fu_runtime_artifact.py')\n"
            + "res['jazzy_archive_read'] = any(isinstance(n, ast.Call) and qname(n.func) == 'archive.read' and len(n.args) == 1 and qname(n.args[0]) == 'info.filename' for n in ast.walk(jazzy))\n"
            + "res['jazzy_sha256_bytes'] = any(isinstance(n, ast.Call) and qname(n.func) == 'sha256_bytes' and len(n.args) == 1 and qname(n.args[0]) == 'data' for n in ast.walk(jazzy))\n"
            + "summ = find_fn(jazzy, 'summarize_components')\n"
            + "res['jazzy_has_summary'] = summ is not None\n"
            + "res['jazzy_summary_lower_in_comp'] = False if summ is None else any(isinstance(n, (ast.GeneratorExp, ast.ListComp, ast.SetComp)) and any(qname(g.target) == 'pattern' for g in n.generators) and any(isinstance(c, ast.Call) and qname(c.func) == 'name.lower' for c in ast.walk(n)) for n in ast.walk(summ))\n"
            + "for d in ('humble', 'jazzy', 'lyrical'):\n"
            + "    res['inspect_' + d] = check_inspect_common(f'Scripts/ros2forunity/windows/{d}/inspect_r2fu_runtime_artifact.py')\n"
            + "val_tree = parse_py('Scripts/package/validate_unity_package/content_contracts.py')\n"
            + "art_fn = find_fn(val_tree, 'check_package_build_artifacts')\n"
            + "res['val_has_artifacts_fn'] = art_fn is not None\n"
            + "res['val_has_is_dir_forbidden'] = False if art_fn is None else any(isinstance(n, ast.If) and isinstance(n.test, ast.BoolOp) and isinstance(n.test.op, ast.And) and any(isinstance(v, ast.Call) and qname(v.func) == 'path.is_dir' for v in n.test.values) and any(isinstance(v, ast.Compare) and qname(v.left) == 'path.name' and len(v.ops) == 1 and isinstance(v.ops[0], ast.In) and len(v.comparators) == 1 and qname(v.comparators[0]) == 'forbidden_dirs' for v in n.test.values) for n in ast.walk(art_fn))\n"
            + "jobs_tree = parse_py('Scripts/release/run_ci/jobs.py')\n"
            + "rep_fn = find_fn(jobs_tree, 'report_ci_job_results')\n"
            + "res['run_ci_has_report_fn'] = rep_fn is not None\n"
            + "res['run_ci_has_for_items'] = False if rep_fn is None else any(isinstance(n, ast.For) and isinstance(n.target, ast.Tuple) and [qname(e) for e in n.target.elts] == ['name', 'ok'] and isinstance(n.iter, ast.Call) and qname(n.iter.func) == 'results.items' for n in ast.walk(rep_fn))\n"
            + "def is_valid_failed_comp(node):\n"
            + "    if not (isinstance(node, ast.Assign) and any(isinstance(t, ast.Name) and t.id == 'failed' for t in node.targets) and isinstance(node.value, ast.ListComp) and len(node.value.generators) == 1):\n"
            + "        return False\n"
            + "    gen = node.value.generators[0]\n"
            + "    if not (isinstance(gen.iter, ast.Call) and qname(gen.iter.func) == 'results.items' and len(gen.iter.args) == 0 and len(gen.iter.keywords) == 0 and isinstance(gen.target, ast.Tuple) and len(gen.target.elts) == 2 and all(isinstance(e, ast.Name) for e in gen.target.elts)):\n"
            + "        return False\n"
            + "    key_id, ok_id = gen.target.elts[0].id, gen.target.elts[1].id\n"
            + "    if not (isinstance(node.value.elt, ast.Name) and node.value.elt.id == key_id):\n"
            + "        return False\n"
            + "    if len(gen.ifs) != 1:\n"
            + "        return False\n"
            + "    cond = gen.ifs[0]\n"
            + "    return isinstance(cond, ast.UnaryOp) and isinstance(cond.op, ast.Not) and isinstance(cond.operand, ast.Name) and cond.operand.id == ok_id\n"
            + "res['run_ci_has_failed_comp'] = False if rep_fn is None else any(is_valid_failed_comp(n) for n in ast.walk(rep_fn))\n"
            + "p40 = parse_py('Scripts/smoke/websocket/phase40_slow_camera_client.py')\n"
            + "hs = find_fn(p40, 'read_handshake_response')\n"
            + "res['p40_has_hs'] = hs is not None\n"
            + "res['p40_has_recv_const'] = False if hs is None else any(isinstance(n, ast.Call) and qname(n.func) == 'sock.recv' and len(n.args) == 1 and qname(n.args[0]) == 'HANDSHAKE_READ_BYTES' for n in ast.walk(hs))\n"
            + "p139 = parse_py('Scripts/smoke/replay/phase139_e2e_integration_smoke/websocket_collection.py')\n"
            + "cm = find_fn(p139, 'collect_messages')\n"
            + "ca = find_fn(p139, 'collect_advertisements')\n"
            + "res['p139_has_fns'] = cm is not None and ca is not None\n"
            + "res['p139_has_bytes_frame'] = False if cm is None else any(isinstance(n, ast.Assign) and any(isinstance(t, ast.Name) and t.id == 'data' for t in n.targets) and isinstance(n.value, ast.Call) and qname(n.value.func) == 'bytes' and len(n.value.args) == 1 and qname(n.value.args[0]) == 'frame' for n in ast.walk(cm))\n"
            + "res['p139_has_adv_topics_set'] = False if ca is None else any(isinstance(n, ast.Assign) and any(isinstance(t, ast.Name) and t.id == 'advertised_topics' for t in n.targets) and isinstance(n.value, ast.SetComp) and any(isinstance(g.iter, ast.Call) and qname(g.iter.func) == 'channels.values' for g in n.value.generators) for n in ast.walk(ca))\n"
            + "rviz = parse_py('Scripts/smoke/ros2/_ros2_windows_env/rviz.py')\n"
            + "vw = find_fn(rviz, 'visible_windows_for_pid')\n"
            + "res['rviz_has_vw'] = vw is not None\n"
            + "res['rviz_has_winfunctype'] = False if vw is None else any(isinstance(n, ast.Attribute) and qname(n) == 'ctypes.WINFUNCTYPE' for n in ast.walk(vw))\n"
            + "res['rviz_has_user32'] = False if vw is None else any(isinstance(n, ast.Attribute) and qname(n) == 'ctypes.windll.user32' for n in ast.walk(vw))\n"
            + "cat = parse_py('Scripts/schema/generate_ros2_msg_schema_catalog.py')\n"
            + "gen = find_fn(cat, 'generate')\n"
            + "res['cat_has_gen'] = gen is not None\n"
            + "res['cat_has_read_text'] = False if gen is None else any(isinstance(n, ast.Call) and qname(n.func) == 'path.read_text' for n in ast.walk(gen))\n"
            + "coup = parse_py('Scripts/architecture/analyze_coupling.py')\n"
            + "cyc = find_fn(coup, 'find_asmdef_cycles')\n"
            + "res['coup_has_cyc'] = cyc is not None\n"
            + "res['coup_has_visit'] = False if cyc is None else any(isinstance(n, ast.FunctionDef) and n.name == 'visit' for n in ast.walk(cyc))\n"
            + "res['coup_has_path_plus'] = False if cyc is None else any(isinstance(n, ast.BinOp) and isinstance(n.op, ast.Add) and qname(n.left) == 'path' and isinstance(n.right, ast.List) and len(n.right.elts) == 1 and qname(n.right.elts[0]) == 'current' for n in ast.walk(cyc))\n"
            + "res['coup_has_stack_plus'] = False if cyc is None else any(isinstance(n, ast.BinOp) and isinstance(n.op, ast.Add) and qname(n.left) == 'stack' and isinstance(n.right, ast.List) and len(n.right.elts) == 1 and qname(n.right.elts[0]) == 'node' for n in ast.walk(cyc))\n"
            + "print(json.dumps(res))\n";

        /// <summary>
        /// Verifies C# hot-path allocation and caching contracts for demo, ROS2 bridge sample,
        /// and OpenH264 probe publishers.
        /// </summary>
        [Fact]
        public void CSharpSampleAndProbeHotPathContractsHold()
        {
            var demoRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                demoRoots,
                "GetString",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Expression is ObjectCreationExpressionSyntax creation
                    && string.Equals(creation.Type.ToString(), "UTF8Encoding", StringComparison.Ordinal));

            var lidarRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138LidarVehicleController.cs");
            var autoWander = lidarRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "ComputeAutoWander"))
                .ToArray();
            Assert.NotEmpty(autoWander);
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                autoWander,
                "normalized",
                node => node is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "_wanderDirection", StringComparison.Ordinal));

            var bridgeSampleRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample/Scripts/Ros2BridgeSampleController.cs");
            var bridgeUpdates = bridgeSampleRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "Update"))
                .Where(m => m.ParameterList.Parameters.Count == 0)
                .ToArray();
            Assert.NotEmpty(bridgeUpdates);
            foreach (var update in bridgeUpdates)
            {
                Assert.False(
                    update.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(assign =>
                        string.Equals(assign.Left.ToString(), "_status", StringComparison.Ordinal)
                        && assign.Right is InterpolatedStringExpressionSyntax interp
                        && interp.Contents.Count > 0
                        && interp.Contents[0] is InterpolatedStringTextSyntax text
                        && text.TextToken.ValueText.StartsWith("ROS2 Bridge Provider", StringComparison.Ordinal)),
                    "Ros2BridgeSampleController.Update must not unconditionally format _status every frame.");
            }

            var probeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbePublisher.cs");
            var readbacks = probeRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "OnReadbackComplete"))
                .ToArray();
            Assert.NotEmpty(readbacks);
            RoslynNegativeContractAssert.AssertNoInvocation(readbacks, "ToArray");
            foreach (var method in readbacks)
            {
                Assert.False(
                    method.DescendantNodes().OfType<ArrayCreationExpressionSyntax>().Any(arr =>
                        string.Equals(arr.Type.ElementType.ToString(), "byte", StringComparison.Ordinal)
                        && arr.Type.RankSpecifiers.Any(rs =>
                            rs.Sizes.Any(s => string.Equals(s.ToString(), "i420Bytes", StringComparison.Ordinal)))),
                    "OpenH264ProbePublisher.OnReadbackComplete must reuse buffers instead of allocating new byte[i420Bytes].");
            }

            var ensures = probeRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "EnsureCaptureResources"))
                .ToArray();
            Assert.NotEmpty(ensures);
            RoslynNegativeContractAssert.AssertNoInvocation(
                ensures,
                "CopyFrom",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "_captureCamera", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies Python release, smoke, schema generator, and architecture tooling AST contracts
        /// plus root README optional runtime package documentation.
        /// </summary>
        [Fact]
        public void PythonToolingAstAndRootReadmeContractsHold()
        {
            using (var doc = U3StRunPythonAstReport(SampleToolingPythonAstScript))
            {
                var root = doc.RootElement;
                Assert.False(root.GetProperty("jazzy_archive_read").GetBoolean());
                Assert.False(root.GetProperty("jazzy_sha256_bytes").GetBoolean());
                Assert.True(root.GetProperty("jazzy_has_summary").GetBoolean());
                Assert.False(root.GetProperty("jazzy_summary_lower_in_comp").GetBoolean());

                foreach (var distro in new[] { "humble", "jazzy", "lyrical" })
                {
                    var d = root.GetProperty("inspect_" + distro);
                    Assert.False(d.GetProperty("has_dup_prefix").GetBoolean());
                    Assert.False(d.GetProperty("has_rmw_fastrtps").GetBoolean());
                }

                Assert.True(root.GetProperty("val_has_artifacts_fn").GetBoolean());
                Assert.False(root.GetProperty("val_has_is_dir_forbidden").GetBoolean());

                Assert.True(root.GetProperty("run_ci_has_report_fn").GetBoolean());
                Assert.True(root.GetProperty("run_ci_has_for_items").GetBoolean());
                Assert.True(root.GetProperty("run_ci_has_failed_comp").GetBoolean());

                Assert.True(root.GetProperty("p40_has_hs").GetBoolean());
                Assert.False(root.GetProperty("p40_has_recv_const").GetBoolean());

                Assert.True(root.GetProperty("p139_has_fns").GetBoolean());
                Assert.False(root.GetProperty("p139_has_bytes_frame").GetBoolean());
                Assert.False(root.GetProperty("p139_has_adv_topics_set").GetBoolean());

                Assert.True(root.GetProperty("rviz_has_vw").GetBoolean());
                Assert.False(root.GetProperty("rviz_has_winfunctype").GetBoolean());
                Assert.False(root.GetProperty("rviz_has_user32").GetBoolean());

                Assert.True(root.GetProperty("cat_has_gen").GetBoolean());
                Assert.False(root.GetProperty("cat_has_read_text").GetBoolean());

                Assert.True(root.GetProperty("coup_has_cyc").GetBoolean());
                Assert.False(root.GetProperty("coup_has_visit").GetBoolean());
                Assert.False(root.GetProperty("coup_has_path_plus").GetBoolean());
                Assert.False(root.GetProperty("coup_has_stack_plus").GetBoolean());
            }

            var readme = MarkdownContractDocument.LoadRepositoryFile("README.md");
            Assert.True(readme.HasInlineCodeToken("dev.unity2foxglove.ros2forunity.runtime.humble.win64"));
            Assert.True(readme.HasInlineCodeToken("dev.unity2foxglove.ros2forunity.runtime.jazzy.win64"));
            Assert.True(readme.HasInlineCodeToken("dev.unity2foxglove.ros2forunity.runtime.lyrical.win64"));
        }

        /// <summary>
        /// Verifies C++ native bridge/encoder buffer reuse and TypeScript cursor-bridge render/formatter
        /// hot-path contracts using lexical token streams.
        /// </summary>
        [Fact]
        public void NativeCppAndTypeScriptExtensionContractsHold()
        {
            var payloadTokens = U3StExtractCppFunctionTokens(
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/PublisherRuntime.inl",
                new[] { "PayloadView", "payload_for_publish" });
            Assert.NotEmpty(payloadTokens);
            Assert.False(
                UnitPublisherTimelineEvidenceAndClosureContractsTests.U3PtContainsTokenSequence(
                    payloadTokens, new[] { "return", "frame", ".", "payload", ";" }),
                "payload_for_publish must not return frame.payload by value.");
            Assert.False(
                UnitPublisherTimelineEvidenceAndClosureContractsTests.U3PtContainsTokenSequence(
                    payloadTokens, new[] { "std", "::", "vector", "<", "uint8_t", ">", "(", "frame", ".", "payload", ".", "begin", "(", ")", "+", "4" }),
                "payload_for_publish must reuse scratch instead of allocating temporary std::vector<uint8_t>.");

            var openH264Tokens = U3StExtractCppFunctionTokens(
                "Scripts/native/openh264_probe/openh264_probe_encoder.cpp",
                new[] { "bool", "WriteAccessUnit" });
            Assert.NotEmpty(openH264Tokens);
            Assert.False(
                UnitPublisherTimelineEvidenceAndClosureContractsTests.U3PtContainsTokenSequence(
                    openH264Tokens, new[] { "std", "::", "vector", "<", "uint8_t", ">", "accessUnit", ";" }),
                "WriteAccessUnit must reuse the caller-provided accessUnit buffer.");

            var dracoTokens = U3StExtractCppFunctionTokens(
                "Scripts/native/draco_probe/draco_probe_encoder.cpp",
                new[] { "ReadStatus", "ProcessOneFrame" });
            Assert.NotEmpty(dracoTokens);
            Assert.False(
                UnitPublisherTimelineEvidenceAndClosureContractsTests.U3PtContainsTokenSequence(
                    dracoTokens, new[] { "std", "::", "vector", "<", "float", ">", "xyz", "(", "float_count", ")", ";" }),
                "ProcessOneFrame must reuse the caller-provided xyz buffer.");

            var renderTokens = UnitPublisherTimelineEvidenceAndClosureContractsTests.U3PtExtractTypeScriptFunctionTokens(
                "Tools/foxglove-extensions/unity-cursor-bridge/src/panel.ts",
                new[] { "context", ".", "onRender", "=" });
            Assert.NotEmpty(renderTokens);
            foreach (var forbiddenId in new[] { "innerHTML", "querySelector", "addEventListener", "replaceChildren", "escapeHtml", "cursorKey" })
            {
                Assert.False(
                    renderTokens.Any(tok => string.Equals(tok, forbiddenId, StringComparison.Ordinal)),
                    "panel.ts context.onRender must not reference " + forbiddenId + ".");
            }
            Assert.False(
                UnitPublisherTimelineEvidenceAndClosureContractsTests.U3PtContainsTokenSequence(
                    renderTokens, new[] { "1000", "/", "state", ".", "maxHz" }),
                "panel.ts context.onRender must not recompute 1000 / state.maxHz.");
            Assert.False(
                UnitPublisherTimelineEvidenceAndClosureContractsTests.U3PtContainsTokenSequence(
                    renderTokens, new[] { "1000", "/", "DEFAULT_MAX_HZ" }),
                "panel.ts context.onRender must not recompute 1000 / DEFAULT_MAX_HZ.");

            var formatterTokens = UnitPublisherTimelineEvidenceAndClosureContractsTests.U3PtExtractTypeScriptFunctionTokens(
                "Tools/foxglove-extensions/unity-cursor-bridge/src/helpers.ts",
                new[] { "export", "function", "formatReplayTimeUtc" });
            Assert.NotEmpty(formatterTokens);
            foreach (var forbiddenSeq in new[]
                     {
                         new[] { ".", "replace", "(", "\"T\"" },
                         new[] { ".", "replace", "(", "'T'" },
                         new[] { ".", "replace", "(", "\"Z\"" },
                         new[] { ".", "replace", "(", "'Z'" },
                     })
            {
                Assert.False(
                    UnitPublisherTimelineEvidenceAndClosureContractsTests.U3PtContainsTokenSequence(
                        formatterTokens, forbiddenSeq),
                    "formatReplayTimeUtc must avoid temporary .replace(\"T\"/\"Z\") string allocations.");
            }
        }

        /// <summary>
        /// Verifies the CI failed-job comprehension AST predicate against positive/negative mutations
        /// and executes report_ci_job_results behaviorally on all-pass, all-fail, mixed, and empty maps.
        /// </summary>
        [Fact]
        public void ReportCiJobResultsAstAndBehaviorContractsHold()
        {
            const string probeScript =
                "import ast, importlib.util, io, json, pathlib, sys\n"
                + "from contextlib import redirect_stdout\n"
                + "root = pathlib.Path(sys.argv[1])\n"
                + "def qname(node):\n"
                + "    if isinstance(node, ast.Name): return node.id\n"
                + "    if isinstance(node, ast.Attribute):\n"
                + "        p = qname(node.value)\n"
                + "        return (p + '.' + node.attr) if p else node.attr\n"
                + "    return ''\n"
                + "def is_valid_failed_comp(node):\n"
                + "    if not (isinstance(node, ast.Assign) and any(isinstance(t, ast.Name) and t.id == 'failed' for t in node.targets) and isinstance(node.value, ast.ListComp) and len(node.value.generators) == 1):\n"
                + "        return False\n"
                + "    gen = node.value.generators[0]\n"
                + "    if not (isinstance(gen.iter, ast.Call) and qname(gen.iter.func) == 'results.items' and len(gen.iter.args) == 0 and len(gen.iter.keywords) == 0 and isinstance(gen.target, ast.Tuple) and len(gen.target.elts) == 2 and all(isinstance(e, ast.Name) for e in gen.target.elts)):\n"
                + "        return False\n"
                + "    key_id, ok_id = gen.target.elts[0].id, gen.target.elts[1].id\n"
                + "    if not (isinstance(node.value.elt, ast.Name) and node.value.elt.id == key_id):\n"
                + "        return False\n"
                + "    if len(gen.ifs) != 1:\n"
                + "        return False\n"
                + "    cond = gen.ifs[0]\n"
                + "    return isinstance(cond, ast.UnaryOp) and isinstance(cond.op, ast.Not) and isinstance(cond.operand, ast.Name) and cond.operand.id == ok_id\n"
                + "def check_src(src):\n"
                + "    t = ast.parse(src)\n"
                + "    return any(is_valid_failed_comp(n) for n in ast.walk(t))\n"
                + "sys.path.insert(0, str(root / 'Scripts' / 'release'))\n"
                + "import run_ci.jobs as jobs\n"
                + "buf = io.StringIO()\n"
                + "with redirect_stdout(buf):\n"
                + "    rc_all_pass = jobs.report_ci_job_results({'a': True, 'b': True})\n"
                + "    rc_all_fail = jobs.report_ci_job_results({'a': False, 'b': False})\n"
                + "    rc_mixed = jobs.report_ci_job_results({'a': True, 'b': False})\n"
                + "    rc_empty = jobs.report_ci_job_results({})\n"
                + "print(json.dumps({\n"
                + "    'ast_valid': check_src('failed = [n for n, ok in results.items() if not ok]'),\n"
                + "    'ast_inverted': check_src('failed = [n for n, ok in results.items() if ok]'),\n"
                + "    'ast_len1_bug': check_src('failed = [n for n, ok in results.items() if not ok and len(results) == 1]'),\n"
                + "    'ast_wrong_elt': check_src('failed = [ok for n, ok in results.items() if not ok]'),\n"
                + "    'rc_all_pass': rc_all_pass,\n"
                + "    'rc_all_fail': rc_all_fail,\n"
                + "    'rc_mixed': rc_mixed,\n"
                + "    'rc_empty': rc_empty,\n"
                + "}))\n";

            using (var doc = U3StRunPythonAstReport(probeScript))
            {
                var root = doc.RootElement;
                Assert.True(root.GetProperty("ast_valid").GetBoolean());
                Assert.False(root.GetProperty("ast_inverted").GetBoolean());
                Assert.False(root.GetProperty("ast_len1_bug").GetBoolean());
                Assert.False(root.GetProperty("ast_wrong_elt").GetBoolean());
                Assert.Equal(0, root.GetProperty("rc_all_pass").GetInt32());
                Assert.Equal(1, root.GetProperty("rc_all_fail").GetInt32());
                Assert.Equal(1, root.GetProperty("rc_mixed").GetInt32());
                Assert.Equal(1, root.GetProperty("rc_empty").GetInt32());
            }
        }

        private static IReadOnlyList<string> U3StExtractCppFunctionTokens(
            string relativePath,
            IReadOnlyList<string> signatureTokens)
        {
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var tokens = U3StTokenizeCpp(File.ReadAllText(fullPath));
            var matchIndex = -1;
            for (var i = 0; i <= tokens.Count - signatureTokens.Count; i++)
            {
                var matched = true;
                for (var j = 0; j < signatureTokens.Count; j++)
                {
                    if (!string.Equals(tokens[i + j], signatureTokens[j], StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched)
                {
                    matchIndex = i;
                    break;
                }
            }
            if (matchIndex < 0)
                return Array.Empty<string>();

            var braceIndex = -1;
            for (var i = matchIndex + signatureTokens.Count; i < tokens.Count; i++)
            {
                if (string.Equals(tokens[i], "{", StringComparison.Ordinal))
                {
                    braceIndex = i;
                    break;
                }
            }
            if (braceIndex < 0)
                return Array.Empty<string>();

            var depth = 0;
            var body = new List<string>();
            for (var i = braceIndex; i < tokens.Count; i++)
            {
                var tok = tokens[i];
                body.Add(tok);
                if (string.Equals(tok, "{", StringComparison.Ordinal))
                    depth++;
                else if (string.Equals(tok, "}", StringComparison.Ordinal))
                {
                    depth--;
                    if (depth == 0)
                        return body;
                }
            }
            return body;
        }

        private static List<string> U3StTokenizeCpp(string source)
        {
            var tokens = new List<string>();
            var i = 0;
            while (i < source.Length)
            {
                var ch = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';
                if (char.IsWhiteSpace(ch)) { i++; continue; }
                if (ch == '/' && next == '/')
                {
                    i += 2;
                    while (i < source.Length && source[i] != '\n') i++;
                    continue;
                }
                if (ch == '/' && next == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                    i = Math.Min(i + 2, source.Length);
                    continue;
                }
                if (ch == '"' || ch == '\'')
                {
                    var quote = ch;
                    var start = i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '\\') { i += 2; continue; }
                        if (source[i] == quote) { i++; break; }
                        i++;
                    }
                    tokens.Add(source.Substring(start, i - start));
                    continue;
                }
                if (char.IsLetterOrDigit(ch) || ch == '_')
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_'))
                        i++;
                    tokens.Add(source.Substring(start, i - start));
                    continue;
                }
                if (ch == ':' && next == ':')
                {
                    tokens.Add("::");
                    i += 2;
                    continue;
                }
                tokens.Add(ch.ToString());
                i++;
            }
            return tokens;
        }

        private static JsonDocument U3StRunPythonAstReport(string pythonScript)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var pythonExe = U3StLocatePython();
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
            psi.ArgumentList.Add(pythonScript);
            psi.ArgumentList.Add(repoRoot);

            using (var proc = Process.Start(psi))
            {
                Assert.NotNull(proc);
                var stdout = proc.StandardOutput.ReadToEndAsync();
                var stderr = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(30000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException("Sample tooling Python AST report timed out.");
                }
                var outputText = stdout.GetAwaiter().GetResult();
                var errorText = stderr.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "Sample tooling Python AST report failed: " + errorText);
                return JsonDocument.Parse(outputText);
            }
        }

        private static string U3StLocatePython()
        {
            foreach (var candidate in new[] { "python3", "python" })
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("--version");
                    using (var proc = Process.Start(psi))
                    {
                        if (proc != null && proc.WaitForExit(5000) && proc.ExitCode == 0)
                            return candidate;
                    }
                }
                catch
                {
                }
            }
            throw new InvalidOperationException("Neither python3 nor python was found on PATH.");
        }
    }
}

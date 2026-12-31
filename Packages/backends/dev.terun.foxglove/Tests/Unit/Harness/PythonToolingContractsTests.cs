// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class PythonToolingContractsTests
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
            Assert.True(readme.HasInlineCodeToken("dev.terun.ros2.runtime.humble.win64"));
            Assert.True(readme.HasInlineCodeToken("dev.terun.ros2.runtime.jazzy.win64"));
            Assert.True(readme.HasInlineCodeToken("dev.terun.ros2.runtime.lyrical.win64"));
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

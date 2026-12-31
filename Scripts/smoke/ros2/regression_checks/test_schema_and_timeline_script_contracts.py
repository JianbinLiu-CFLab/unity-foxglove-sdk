"""AST structural contract checks for tooling, schema, RViz, and timeline scripts."""

from __future__ import annotations

import ast
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[4]


def _parse_module(rel_path: str) -> ast.Module:
    """Parse a repository Python source file into an AST module."""
    return ast.parse((REPO_ROOT / rel_path).read_text(encoding="utf-8"), filename=rel_path)


def _string_constants(node: ast.AST) -> list[str]:
    """Collect string constant values within an AST subtree."""
    values: list[str] = []
    for child in ast.walk(node):
        if isinstance(child, ast.Constant) and isinstance(child.value, str):
            values.append(child.value)
    return values


def _find_func(tree: ast.Module, name: str) -> ast.FunctionDef:
    """Find a function definition by exact name."""
    for node in ast.walk(tree):
        if isinstance(node, ast.FunctionDef) and node.name == name:
            return node
    raise AssertionError(f"Missing function {name}")


def _find_class(tree: ast.Module, name: str) -> ast.ClassDef:
    """Find a class definition by exact name."""
    for node in ast.walk(tree):
        if isinstance(node, ast.ClassDef) and node.name == name:
            return node
    raise AssertionError(f"Missing class {name}")


def _call_name(call: ast.Call) -> str:
    """Return the dotted or bare callee name for an AST call node."""
    func = call.func
    if isinstance(func, ast.Name):
        return func.id
    if isinstance(func, ast.Attribute):
        if isinstance(func.value, ast.Name):
            return f"{func.value.id}.{func.attr}"
        return func.attr
    return ""


class SchemaAndTimelineScriptContractTests(unittest.TestCase):
    """Verify structural contracts for build, schema, RViz, and timeline scripts."""

    def test_rviz_launcher_keeps_probe_non_blocking_and_static_tf_opt_in(self) -> None:
        """Verify RViz launcher handles timeouts gracefully and keeps static TF opt-in."""
        tree = _parse_module("Scripts/smoke/ros2/launch_rviz2_pointcloud2_native.py")
        handled_timeout = any(
            isinstance(node, ast.ExceptHandler)
            and isinstance(node.type, ast.Attribute)
            and isinstance(node.type.value, ast.Name)
            and node.type.value.id == "subprocess"
            and node.type.attr == "TimeoutExpired"
            for node in ast.walk(tree)
        )
        self.assertTrue(handled_timeout)
        strings = _string_constants(tree)
        for token in (
            "--strict-topic-probe",
            "static_transform_publisher",
            "--static-tf",
            "--no-static-tf",
        ):
            self.assertIn(token, strings)
        self.assertTrue(any("RViz2 can still launch" in s for s in strings))
        self.assertTrue(any("Static TF fallback" in s for s in strings))

    def test_unity_il2cpp_resolver_timeout_and_logging_contracts(self) -> None:
        """Verify Unity IL2CPP build runner resolution order, timeout tree kill, and log tailing."""
        foundation = _parse_module("Scripts/unity_build/unity_il2cpp/parts/foundation.py")
        cli = _parse_module("Scripts/unity_build/unity_il2cpp/parts/cli.py")
        process = _parse_module("Scripts/unity_build/unity_il2cpp/parts/process.py")
        logging_mod = _parse_module("Scripts/unity_build/unity_il2cpp/parts/il2cpp_logging.py")

        resolver_or_found = False
        for node in ast.walk(foundation):
            if isinstance(node, ast.BoolOp) and isinstance(node.op, ast.Or):
                names = [_call_name(v) for v in node.values if isinstance(v, ast.Call)]
                if "find_unity_from_project_version" in names and "find_unity_from_hub" in names:
                    if names.index("find_unity_from_project_version") < names.index("find_unity_from_hub"):
                        resolver_or_found = True
        self.assertTrue(resolver_or_found)

        constants = {}
        for node in foundation.body:
            if isinstance(node, ast.Assign) and len(node.targets) == 1 and isinstance(node.targets[0], ast.Name):
                if isinstance(node.value, ast.Constant):
                    constants[node.targets[0].id] = node.value.value
        self.assertEqual(constants.get("EXIT_TIMEOUT"), 124)
        self.assertIn("DEFAULT_BUILD_TIMEOUT_MINUTES", constants)

        cli_timeout = any(
            isinstance(node, ast.Call)
            and _call_name(node).endswith("add_argument")
            and any(isinstance(a, ast.Constant) and a.value == "--timeout-minutes" for a in node.args)
            and any(
                kw.arg == "default"
                and isinstance(kw.value, ast.Name)
                and kw.value.id == "DEFAULT_BUILD_TIMEOUT_MINUTES"
                for kw in node.keywords
            )
            for node in ast.walk(cli)
        )
        self.assertTrue(cli_timeout)

        has_start = any(
            isinstance(node, ast.Assign)
            and len(node.targets) == 1
            and isinstance(node.targets[0], ast.Name)
            and node.targets[0].id == "process_tree"
            and isinstance(node.value, ast.Call)
            and _call_name(node.value) == "start_owned_process"
            for node in ast.walk(process)
        )
        has_term = any(
            isinstance(node, ast.Assign)
            and len(node.targets) == 1
            and isinstance(node.targets[0], ast.Name)
            and node.targets[0].id == "residual_pids"
            and isinstance(node.value, ast.Call)
            and _call_name(node.value) == "terminate_process"
            for node in ast.walk(process)
        )
        self.assertTrue(has_start)
        self.assertTrue(has_term)
        proc_strings = _string_constants(process)
        self.assertTrue(any("Unity timed out after" in s for s in proc_strings))
        self.assertTrue(any("terminating owned process tree" in s for s in proc_strings))

        _find_class(logging_mod, "_LogTailState")
        _find_func(logging_mod, "read_new_important_lines")
        _find_func(logging_mod, "finish_log_tail")

    def test_mcap_conformance_overlay_and_measurement_contracts(self) -> None:
        """Verify MCAP conformance runner injection guard, target framework lookup, and output parsing."""
        overlay = _parse_module("Scripts/mcap/conformance/run_mcap_conformance/overlay.py")
        measurement = _parse_module("Scripts/mcap/conformance/run_mcap_conformance/measurement.py")

        overlay_guard = any(
            isinstance(node, ast.If)
            and isinstance(node.test, ast.Compare)
            and any(isinstance(op, ast.NotIn) for op in node.test.ops)
            and isinstance(node.test.left, ast.Attribute)
            and isinstance(node.test.left.value, ast.Name)
            and node.test.left.value.id == "_configuration"
            and node.test.left.attr == "RUNNER_ARRAY_DECLARATION"
            and len(node.test.comparators) == 1
            and isinstance(node.test.comparators[0], ast.Name)
            and node.test.comparators[0].id == "index"
            for node in ast.walk(overlay)
        )
        self.assertTrue(overlay_guard)
        self.assertTrue(any("overlay output is missing C# runners" in s for s in _string_constants(overlay)))

        _find_func(measurement, "read_target_framework")
        resolve_fn = _find_func(measurement, "resolve_conformance_dll_path")
        self.assertTrue(
            any(isinstance(n, ast.Call) and _call_name(n) == "read_target_framework" for n in ast.walk(resolve_fn))
        )
        self.assertFalse(any("build/McapConformance/Release/net10.0" in s for s in _string_constants(measurement)))
        meas_names = {n.id for n in ast.walk(measurement) if isinstance(n, ast.Name)}
        for sym in ("explicit_failures", "explicit_passes", "clean_text"):
            self.assertIn(sym, meas_names)

    def test_performance_baseline_runner_contracts(self) -> None:
        """Verify performance baseline runner timeouts, annotations import, and helper signatures."""
        tree = _parse_module("Scripts/performance/run_baseline.py")
        has_future_annotations = any(
            isinstance(node, ast.ImportFrom)
            and node.module == "__future__"
            and any(alias.name == "annotations" for alias in node.names)
            for node in tree.body
        )
        self.assertTrue(has_future_annotations)

        top_consts = {}
        for node in tree.body:
            if isinstance(node, ast.Assign) and len(node.targets) == 1 and isinstance(node.targets[0], ast.Name):
                if isinstance(node.value, ast.Constant):
                    top_consts[node.targets[0].id] = node.value.value
        self.assertIn("DEFAULT_QUICK_TIMEOUT_MINUTES", top_consts)
        self.assertIn("DEFAULT_FULL_TIMEOUT_MINUTES", top_consts)
        self.assertEqual(top_consts.get("EXIT_TIMEOUT"), 124)

        has_timeout_arg = any(
            isinstance(n, ast.Constant) and n.value == "--timeout-minutes"
            for n in ast.walk(tree)
        )
        self.assertTrue(has_timeout_arg)
        has_timeout_handler = any(
            isinstance(n, ast.ExceptHandler)
            and isinstance(n.type, ast.Attribute)
            and isinstance(n.type.value, ast.Name)
            and n.type.value.id == "subprocess"
            and n.type.attr == "TimeoutExpired"
            and any("dotnet process timed out" in s for s in _string_constants(n))
            for n in ast.walk(tree)
        )
        self.assertTrue(has_timeout_handler)
        has_result_prefix_pair = any(
            isinstance(n, ast.List)
            and any(
                isinstance(n.elts[i], ast.Constant)
                and n.elts[i].value == "--result-prefix"
                and i + 1 < len(n.elts)
                and isinstance(n.elts[i + 1], ast.Name)
                and n.elts[i + 1].id == "RESULT_FILE_PREFIX"
                for i in range(len(n.elts))
            )
            for n in ast.walk(tree)
        )
        self.assertTrue(has_result_prefix_pair)

        resolve_fn = _find_func(tree, "_resolve_output")
        self.assertEqual([a.arg for a in resolve_fn.args.args], ["args_output"])
        self.assertIsNotNone(resolve_fn.args.args[0].annotation)
        self.assertIsNotNone(resolve_fn.returns)

        cache_fn = _find_func(tree, "_setup_nuget_cache")
        self.assertEqual(len(cache_fn.args.args), 0)
        self.assertIsNotNone(cache_fn.returns)

    def test_architecture_analyzer_and_demo_sync_contracts(self) -> None:
        """Verify architecture cycle deduplication, phase-neutral title, and full-demo sync parity."""
        coupling = _parse_module("Scripts/architecture/analyze_coupling.py")
        canon = _find_func(coupling, "canonical_cycle")
        self.assertEqual([a.arg for a in canon.args.args], ["cycle"])
        has_seen_set = any(
            isinstance(n, ast.AnnAssign)
            and isinstance(n.target, ast.Name)
            and n.target.id == "seen"
            and "set[tuple[str, ...]]" == ast.unparse(n.annotation)
            for n in ast.walk(coupling)
        )
        self.assertTrue(has_seen_set)
        coupling_strings = _string_constants(coupling)
        self.assertIn("Unity2Foxglove Architecture Coupling Report", coupling_strings)
        self.assertFalse(any("Unity2Foxglove Phase126 Architecture Coupling Report" in s for s in coupling_strings))

        sync_tree = _parse_module("Scripts/samples/sync_full_demo.py")
        portable_fn = _find_func(sync_tree, "portable_full_demo_scene_payload")
        body_rstrip_ok = False
        for node in ast.walk(portable_fn):
            if isinstance(node, ast.Assign) and len(node.targets) == 1 and isinstance(node.targets[0], ast.Name):
                if node.targets[0].id == "body" and isinstance(node.value, ast.Call):
                    src = ast.unparse(node.value)
                    self.assertNotIn(".rstrip()", src.replace('line.rstrip(\'\\r\\n\')', "").replace('line.rstrip("\\r\\n")', ""))
                    if src in ("line.rstrip('\\r\\n')", 'line.rstrip("\\r\\n")'):
                        body_rstrip_ok = True
        self.assertTrue(body_rstrip_ok)
        sync_strings = _string_constants(sync_tree)
        self.assertTrue(any("missing destination:" in s for s in sync_strings))
        self.assertTrue(any("stale destination:" in s for s in sync_strings))
        expected_assign = any(
            isinstance(n, ast.Assign)
            and len(n.targets) == 1
            and isinstance(n.targets[0], ast.Name)
            and n.targets[0].id == "expected"
            and any(isinstance(c, ast.Call) and _call_name(c) == "portable_full_demo_scene_payload" for c in ast.walk(n.value))
            for n in ast.walk(sync_tree)
        )
        self.assertTrue(expected_assign)

        ci_cli = _parse_module("Scripts/release/run_ci/cli.py")
        sync_cmd_registered = False
        sync_result_mapped = False
        for node in ast.walk(ci_cli):
            if isinstance(node, ast.Tuple) and len(node.elts) == 2:
                label, cmd = node.elts
                if (
                    isinstance(label, ast.Constant)
                    and label.value == "sync_full_demo.py"
                    and isinstance(cmd, ast.List)
                    and [ast.unparse(elt) for elt in cmd.elts]
                    == ["sys.executable", "'Scripts/samples/sync_full_demo.py'", "'--mode'", "'validate'"]
                ):
                    sync_cmd_registered = True
            if isinstance(node, ast.Assign) and len(node.targets) == 1:
                target = node.targets[0]
                if (
                    isinstance(target, ast.Subscript)
                    and ast.unparse(target) == "results['validate-full-demo-sync']"
                    and ast.unparse(node.value) == "package_results['sync_full_demo.py']"
                ):
                    sync_result_mapped = True
        self.assertTrue(sync_cmd_registered, "run_ci must register sync_full_demo.py --mode validate")
        self.assertTrue(sync_result_mapped, "run_ci must map validate-full-demo-sync to sync_full_demo.py")

    def test_ros2_schema_generator_contracts(self) -> None:
        """Verify ROS2 CDR serializer sample factory and schema catalog map generator contracts."""
        registry = _parse_module("Scripts/schema/generate_ros2_cdr_serializers/registry.py")
        reg_strings = _string_constants(registry)
        self.assertTrue(any("_sampleFactory = sampleFactory;" in s for s in reg_strings))
        self.assertTrue(any("does not have a deterministic sample factory" in s for s in reg_strings))

        catalog = _parse_module("Scripts/schema/generate_ros2_msg_schema_catalog.py")
        self.assertTrue(any("BuildSchemaNameMap" in s for s in _string_constants(catalog)))

    def test_dataloader_cursor_smoke_contract(self) -> None:
        """Verify Remote Data Loader curve-only smoke script contract and optional cursor boundary."""
        tree = _parse_module("Scripts/smoke/replay/phase139c_dataloader_cursor_acceptance.py")
        strings = _string_constants(tree)
        for token in (
            "--mode",
            "curve-only",
            "--mcap",
            "--base-url",
            "--json-out",
            "Range",
            "bytes=0-7",
            "cursor_bridge",
        ):
            self.assertIn(token, strings)
        self.assertTrue(any(".mcap" in s for s in strings))
        self.assertTrue(any("optional" in s.lower() for s in strings))
        self.assertTrue(any("PHASE139B_SERVER_READY" in s for s in strings))
        calls = {_call_name(n) for n in ast.walk(tree) if isinstance(n, ast.Call)}
        self.assertIn("phase139b.build_remote_file_url", calls)
        has_range_header = any(
            isinstance(n, ast.Dict)
            and any(
                isinstance(k, ast.Constant)
                and k.value == "Range"
                and isinstance(v, ast.Constant)
                and v.value == "bytes=0-7"
                for k, v in zip(n.keys, n.values)
            )
            for n in ast.walk(tree)
        )
        self.assertTrue(has_range_header)

# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
"""AST structural contracts for schema freshness, sample sync, smoke waits, and R2FU builders."""

import ast
import importlib.util
import os
import pathlib
import sys
import tempfile
import unittest

REPO_ROOT = pathlib.Path(__file__).resolve().parents[4]


def _parse_python(relative_path: str) -> ast.Module:
    """Parse a repository-relative Python file into an AST module."""
    path = REPO_ROOT / relative_path
    return ast.parse(path.read_text(encoding="utf-8"), filename=relative_path)


def _assignments(module: ast.Module) -> dict[str, ast.expr]:
    """Collect simple variable assignments and annotated assignments by name."""
    result: dict[str, ast.expr] = {}
    for node in ast.walk(module):
        if isinstance(node, ast.Assign):
            for target in node.targets:
                if isinstance(target, ast.Name):
                    result[target.id] = node.value
        elif isinstance(node, ast.AnnAssign) and isinstance(node.target, ast.Name) and node.value is not None:
            result[node.target.id] = node.value
    return result


def _find_function(module: ast.Module, name: str) -> ast.FunctionDef | None:
    """Return the first function definition matching the given name."""
    for node in ast.walk(module):
        if isinstance(node, ast.FunctionDef) and node.name == name:
            return node
    return None


def _all_string_constants(node: ast.AST) -> set[str]:
    """Collect all string literal constant values inside an AST subtree."""
    return {
        n.value
        for n in ast.walk(node)
        if isinstance(n, ast.Constant) and isinstance(n.value, str)
    }


def _call_name(node: ast.Call) -> str:
    """Extract the invoked function or attribute name from an AST call node."""
    if isinstance(node.func, ast.Name):
        return node.func.id
    if isinstance(node.func, ast.Attribute):
        return node.func.attr
    return ""


class SchemaSampleAndR2fuBuilderContractTests(unittest.TestCase):
    """AST checks replacing Phase 163-24, 134-27, 163-30, 164-52, and 134-28 Python checks."""

    def test_schema_and_source_generator_freshness_contracts(self) -> None:
        """Verify schema, source-generator, and IL2CPP preflight freshness contracts."""
        schema_val = _parse_python("Scripts/schema/validate_schema_generated_outputs.py")
        schema_strings = _all_string_constants(schema_val)
        self.assertTrue(any("generate_ros2_msg_schema_catalog.py" in s for s in schema_strings))
        self.assertTrue(any("generate_ros2_cdr_serializers.py" in s for s in schema_strings))
        self.assertIn(
            "committed.read_bytes() != fresh.read_bytes()",
            [ast.unparse(n.test) for n in ast.walk(schema_val) if isinstance(n, ast.If)],
        )

        schema_tests = _parse_python("Scripts/schema/regression_checks/test_schema_tooling/schema_tests.py")
        stale_test = _find_function(schema_tests, "test_generated_output_validator_reports_stale_committed_files")
        self.assertIsNotNone(stale_test)
        self.assertTrue(any("stale generated output" in s for s in _all_string_constants(stale_test)))

        sg_art = _parse_python("Scripts/package/validate_source_generator_dll/artifact_validation.py")
        sg_build = _find_function(sg_art, "run_build")
        self.assertIsNotNone(sg_build)
        sg_build_strings = _all_string_constants(sg_build)
        self.assertIn("dotnet", sg_build_strings)
        self.assertIn("build", sg_build_strings)
        self.assertIn("CHECKED_IN_ARTIFACTS", {n.id for n in ast.walk(sg_art) if isinstance(n, ast.Name)})

        sg_cli = _parse_python("Scripts/package/validate_source_generator_dll/cli.py")
        sg_assign = _assignments(sg_cli)
        self.assertEqual("sha256(built_artifacts[name])", ast.unparse(sg_assign["built_hash"]))
        self.assertEqual("sha256(checked_in)", ast.unparse(sg_assign["checked_hash"]))
        self.assertIn(
            "built_hash != checked_hash",
            [ast.unparse(n.test) for n in ast.walk(sg_cli) if isinstance(n, ast.If)],
        )

        il2cpp_found = _parse_python("Scripts/unity_build/unity_il2cpp/parts/foundation.py")
        req_node = _assignments(il2cpp_found).get("REQUIRED_GENERATED_ARTIFACTS")
        self.assertIsNotNone(req_node)
        req_strings = _all_string_constants(req_node)
        self.assertTrue(any("FoxgloveLogSourceGenerator.dll" in s for s in req_strings))
        self.assertTrue(any("FoxgloveRos2MsgSchemaCatalog.cs" in s for s in req_strings))
        self.assertTrue(any("Ros2CdrGeneratedSerializers.g.cs" in s for s in req_strings))

        il2cpp_cli = _parse_python("Scripts/unity_build/unity_il2cpp/parts/cli.py")
        preflight_calls = [
            n
            for n in ast.walk(il2cpp_cli)
            if isinstance(n, ast.Assign)
            and any(isinstance(t, ast.Name) and t.id == "generated_failures" for t in n.targets)
            and isinstance(n.value, ast.Call)
            and _call_name(n.value) == "validate_generated_artifacts"
        ]
        dry_run_ifs = [
            n.lineno
            for n in ast.walk(il2cpp_cli)
            if isinstance(n, ast.If) and ast.unparse(n.test) == "args.dry_run"
        ]
        self.assertTrue(preflight_calls and dry_run_ifs)
        self.assertTrue(
            any(
                len(n.value.args) == 1
                and not n.value.keywords
                and ast.unparse(n.value.args[0]) == "root"
                for n in preflight_calls
            ),
            "validate_generated_artifacts must receive the repo root argument",
        )
        self.assertLess(min(n.lineno for n in preflight_calls), min(dry_run_ifs))

        rel_tests = _parse_python("Scripts/release/regression_checks/test_release_tooling/unity_il2cpp_tests_part_1.py")
        self.assertIsNotNone(_find_function(rel_tests, "test_generated_artifact_preflight_reports_missing_files"))

    def test_sample_sync_and_humble_env_contracts(self) -> None:
        """Verify sample sync and Humble ROS2 environment helper contracts."""
        sync = _parse_python("Scripts/samples/sync_ros2_samples.py")
        sync_assign = _assignments(sync)
        self.assertIn("DEFAULT_PACKAGE_ROOT", sync_assign)
        self.assertIsNotNone(_find_function(sync, "default_imported_root"))
        sync_strings = _all_string_constants(sync)
        self.assertIn("--apply", sync_strings)
        self.assertIn("--dry-run", sync_strings)
        self.assertIn("ALLOWLISTED_RELATIVE_FILES", sync_assign)
        allowlist = sync_assign["ALLOWLISTED_RELATIVE_FILES"]
        self.assertEqual("set()", ast.unparse(allowlist))
        self.assertFalse(any("Ros2ForUnityStringPublishSample.cs" in s for s in sync_strings))
        self.assertIn(".meta", _all_string_constants(sync_assign["IGNORED_SUFFIXES"]))

        humble_sync = _parse_python("Scripts/ros2forunity/windows/humble/sync_r2fu_artifact_to_unity2foxglove.py")
        self.assertTrue(
            any(
                isinstance(n, ast.Dict)
                and any(
                    isinstance(k, ast.Constant)
                    and k.value == "version"
                    and isinstance(v, ast.Name)
                    and v.id == "runtime_ref"
                    for k, v in zip(n.keys, n.values)
                )
                for n in ast.walk(humble_sync)
            )
        )

        env_mod = _parse_python("Scripts/smoke/ros2/_ros2_windows_env/foundation.py")
        env_assign = _assignments(env_mod)
        self.assertEqual("default_ros2_root('jazzy')", ast.unparse(env_assign["DEFAULT_JAZZY_ROS2_ROOT"]))
        self.assertEqual("default_ros2_root('humble')", ast.unparse(env_assign["DEFAULT_HUMBLE_ROS2_ROOT"]))
        self.assertEqual("default_ros2_root('lyrical')", ast.unparse(env_assign["DEFAULT_LYRICAL_ROS2_ROOT"]))
        self.assertEqual("DEFAULT_JAZZY_ROS2_ROOT", ast.unparse(env_assign["DEFAULT_ROS2_ROOT"]))
        infer_fn = _find_function(env_mod, "infer_ros_distro")
        self.assertIsNotNone(infer_fn)
        self.assertTrue(
            any(
                isinstance(n, ast.Raise)
                and any("Cannot infer ROS_DISTRO from ROS2 root path" in s for s in _all_string_constants(n))
                for n in ast.walk(infer_fn)
            )
        )

    def test_smoke_waits_and_humble_cache_contracts(self) -> None:
        """Verify smoke polling waits and Humble validator cache contracts."""
        smoke = _parse_python("Scripts/smoke/ros2/phase127_r2fu_real_project_acceptance.py")
        self.assertIn("--echo-retry-sleep", _all_string_constants(smoke))
        default_vals = [
            ast.unparse(kw.value)
            for n in ast.walk(smoke)
            if isinstance(n, ast.Call)
            for kw in n.keywords
            if kw.arg == "default"
        ]
        self.assertIn("45.0", default_vals)
        self.assertIn("10.0", default_vals)

        wait_fn = _find_function(smoke, "wait_for_subscription")
        self.assertIsNotNone(wait_fn)
        self.assertEqual("deadline - time.monotonic()", ast.unparse(_assignments(wait_fn)["remaining"]))
        self.assertIn(
            "time.sleep(min(2.0, remaining))",
            [ast.unparse(n) for n in ast.walk(wait_fn) if isinstance(n, ast.Call)],
        )

        echo_fn = _find_function(smoke, "echo_unity_tick")
        self.assertIsNotNone(echo_fn)
        self.assertIn("retry_sleep_seconds", [a.arg for a in echo_fn.args.args + echo_fn.args.kwonlyargs])
        self.assertTrue(
            any(
                "retry_sleep_seconds > 0.0" in ast.unparse(n.test)
                for n in ast.walk(echo_fn)
                if isinstance(n, ast.If)
            )
        )
        self.assertIn(
            "time.sleep(retry_sleep_seconds)",
            [ast.unparse(n) for n in ast.walk(echo_fn) if isinstance(n, ast.Call)],
        )

        humble_core = _parse_python("Scripts/ros2forunity/windows/humble/validate_ros2forunity_package/core.py")
        self.assertIn("TEXT_CACHE", _assignments(humble_core))
        self.assertIsNotNone(_find_function(humble_core, "read_text_cached"))
        self.assertIsNotNone(_find_function(humble_core, "any_text_contains"))

        humble_tb = _parse_python("Scripts/ros2forunity/windows/humble/validate_ros2forunity_package/text_boundaries.py")
        tb_fn = _find_function(humble_tb, "check_text_boundaries")
        self.assertIsNotNone(tb_fn)
        tb_assign = _assignments(tb_fn)
        self.assertIn("boundary_texts", tb_assign)
        self.assertEqual("read_text_cached(MANIFEST)", ast.unparse(tb_assign["manifest_text"]))
        tb_calls = [ast.unparse(n) for n in ast.walk(tb_fn) if isinstance(n, ast.Call)]
        self.assertIn("read_text_cached(PACKAGE / 'README.md')", tb_calls)
        self.assertIn("any_text_contains(boundary_texts, 'complete transitive inventory')", tb_calls)

    def test_jazzy_builder_safety_and_validator_contracts(self) -> None:
        """Verify Jazzy package builder write stability, zip-slip, and validator contracts."""
        pkg_files = _parse_python("Scripts/ros2forunity/windows/jazzy/Decomposed/build_r2fu_runtime_package/02_package_files.py")
        write_fn = _find_function(pkg_files, "write_text")
        self.assertIsNotNone(write_fn)
        self.assertEqual("content.rstrip() + '\\n'", ast.unparse(_assignments(write_fn)["normalized"]))
        self.assertIn(
            "existing == normalized",
            [ast.unparse(n.test) for n in ast.walk(write_fn) if isinstance(n, ast.If)],
        )
        self.assertIn(
            "path.read_text(encoding='utf-8', errors='replace')",
            [ast.unparse(n) for n in ast.walk(write_fn) if isinstance(n, ast.Call)],
        )
        self.assertTrue(any(isinstance(n, ast.Return) for n in ast.walk(write_fn)))

        builder_path = REPO_ROOT / "Scripts/ros2forunity/windows/jazzy/build_r2fu_runtime_package.py"
        spec = importlib.util.spec_from_file_location("_p9_jazzy_builder_check", builder_path)
        self.assertIsNotNone(spec)
        self.assertIsNotNone(spec.loader)
        builder = importlib.util.module_from_spec(spec)
        sys.modules["_p9_jazzy_builder_check"] = builder
        try:
            spec.loader.exec_module(builder)
        finally:
            sys.modules.pop("_p9_jazzy_builder_check", None)
        with tempfile.TemporaryDirectory() as temp_dir:
            target = pathlib.Path(temp_dir) / "sample.txt"
            target.write_text("alpha\n", encoding="utf-8", newline="\n")
            old_ns = target.stat().st_mtime_ns - 10_000_000_000
            os.utime(target, ns=(old_ns, old_ns))
            builder.write_text(target, "alpha")
            self.assertEqual(old_ns, target.stat().st_mtime_ns)
            builder.write_text(target, "beta")
            self.assertEqual("beta\n", target.read_text(encoding="utf-8"))

        self.assertTrue(
            any(
                isinstance(n, ast.Call)
                and ast.unparse(n.func) == "hashlib.md5"
                and any(kw.arg == "usedforsecurity" and ast.unparse(kw.value) == "False" for kw in n.keywords)
                for n in ast.walk(pkg_files)
            )
        )
        rm_fn = _find_function(pkg_files, "rmtree_with_writable_retry")
        self.assertIsNotNone(rm_fn)
        rm_calls = [ast.unparse(n) for n in ast.walk(rm_fn) if isinstance(n, ast.Call)]
        self.assertIn("shutil.rmtree(raw_path, onexc=make_writable_onexc)", rm_calls)
        self.assertIn("shutil.rmtree(raw_path, onerror=make_writable_onerror)", rm_calls)
        self.assertIn(
            "'onexc' in inspect.signature(shutil.rmtree).parameters",
            [ast.unparse(n.test) for n in ast.walk(rm_fn) if isinstance(n, ast.If)],
        )
        self.assertTrue(
            any(
                isinstance(n, ast.Dict)
                and any(
                    isinstance(k, ast.Constant)
                    and k.value == "includePlatforms"
                    and ast.unparse(v) == "['Editor', 'WindowsStandalone64']"
                    for k, v in zip(n.keys, n.values)
                )
                for n in ast.walk(pkg_files)
            )
        )

        extract_mod = _parse_python(
            "Scripts/ros2forunity/windows/jazzy/Decomposed/build_r2fu_runtime_package/03_runtime_extraction_and_patching.py"
        )
        safe_fn = _find_function(extract_mod, "safe_runtime_zip_relative_path")
        self.assertIsNotNone(safe_fn)
        self.assertTrue(any(isinstance(n, ast.Call) and _call_name(n) == "PurePosixPath" for n in ast.walk(safe_fn)))
        self.assertIn("zip_path.is_absolute()", [ast.unparse(n.test) for n in ast.walk(safe_fn) if isinstance(n, ast.If)])
        self.assertIn("..", _all_string_constants(safe_fn))
        self.assertTrue(any("Rejected unsafe runtime zip entry" in s for s in _all_string_constants(safe_fn)))

        extract_fn = _find_function(extract_mod, "extract_runtime")
        self.assertIsNotNone(extract_fn)
        self.assertIn(
            "relative = safe_runtime_zip_relative_path(name)",
            [ast.unparse(n) for n in ast.walk(extract_fn) if isinstance(n, ast.Assign)],
        )
        self.assertIn(
            "target.relative_to(runtime_root_resolved)",
            [ast.unparse(n) for n in ast.walk(extract_fn) if isinstance(n, ast.Call)],
        )
        self.assertTrue(any("outside package root" in s for s in _all_string_constants(extract_fn)))
        patch_fn = _find_function(extract_mod, "patch_ros2_for_unity")
        self.assertIsNotNone(patch_fn)
        self.assertIn("write_text(source, text)", [ast.unparse(n) for n in ast.walk(patch_fn) if isinstance(n, ast.Call)])

        builder_tests = _parse_python("Scripts/ros2forunity/windows/jazzy/regression_checks/test_build_r2fu_runtime_package.py")
        slip_fn = _find_function(builder_tests, "test_extract_runtime_rejects_zip_slip_entries")
        self.assertIsNotNone(slip_fn)
        self.assertIn("Ros2ForUnity/../escape.txt", _all_string_constants(slip_fn))
        self.assertIn("escape.txt", _all_string_constants(slip_fn))
        self.assertTrue(
            any(
                isinstance(n, ast.With)
                and any(ast.unparse(item.context_expr) == "self.assertRaises(ValueError)" for item in n.items)
                and any(
                    isinstance(inner, ast.Call) and ast.unparse(inner) == "self.builder.extract_runtime(paths)"
                    for stmt in n.body
                    for inner in ast.walk(stmt)
                )
                for n in ast.walk(slip_fn)
            ),
            "test_extract_runtime_rejects_zip_slip_entries must assert ValueError around extract_runtime(paths)",
        )
        self.assertIn(
            "self.assertFalse((root / 'escape.txt').exists())",
            [ast.unparse(n) for n in ast.walk(slip_fn) if isinstance(n, ast.Call)],
        )
        valid_fn = _find_function(builder_tests, "test_extract_runtime_keeps_valid_entries_under_runtime_root")
        self.assertIsNotNone(valid_fn)
        self.assertIn("Ros2ForUnity/Scripts/ROS2ForUnity.cs", _all_string_constants(valid_fn))

        jazzy_found = _parse_python("Scripts/ros2forunity/windows/jazzy/validate_r2fu_runtime_package/sections/checks_foundation.py")
        self.assertIsNotNone(_find_function(jazzy_found, "read_optional_text"))
        jazzy_rt = _parse_python("Scripts/ros2forunity/windows/jazzy/validate_r2fu_runtime_package/sections/checks_runtime.py")
        rt_assign = _assignments(jazzy_rt)
        self.assertEqual("read_optional_text(scripts / 'ROS2Node.cs')", ast.unparse(rt_assign["node"]))
        self.assertEqual("read_optional_text(scripts / 'Sensor.cs')", ast.unparse(rt_assign["sensor"]))

        jazzy_tb = _parse_python("Scripts/ros2forunity/windows/jazzy/validate_ros2forunity_package/text_boundaries.py")
        self.assertEqual(
            "MANIFEST.read_text(encoding='utf-8', errors='replace') if MANIFEST.exists() else ''",
            ast.unparse(_assignments(jazzy_tb)["manifest_text"]),
        )


if __name__ == "__main__":
    unittest.main()

#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Regression tests for R2FU runtime package validation gates.

from __future__ import annotations

import importlib.util
import contextlib
import io
import runpy
import subprocess
import sys
import tempfile
import unittest

from Scripts.validation.source_decomposition.source_layout import read_split_csharp_source
from pathlib import Path
from unittest import mock


ROOT = Path(__file__).resolve().parents[5]
VALIDATOR_PATH = ROOT / "Scripts" / "ros2forunity" / "windows" / "humble" / "validate_r2fu_runtime_package.py"


def load_validator_module():
    """Load the runtime package validator module under test."""
    spec = importlib.util.spec_from_file_location("validate_r2fu_runtime_package", VALIDATOR_PATH)
    module = importlib.util.module_from_spec(spec)
    assert spec.loader is not None
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


class RuntimePackageValidatorTests(unittest.TestCase):
    """Regression coverage for release and public-doc validation."""

    def setUp(self) -> None:
        """Load a fresh validator module for each test."""
        self.validator = load_validator_module()

    def test_validator_facades_isolate_sequential_runpy_execution(self) -> None:
        """Humble, Jazzy, and Lyrical runpy loads must not reuse package state."""
        facades = [
            (
                distro,
                ROOT / "Scripts" / "ros2forunity" / "windows" / distro
                / "validate_r2fu_runtime_package.py",
            )
            for distro in ("humble", "jazzy", "lyrical")
        ]
        original_path = list(sys.path)
        try:
            for run_name in ("__main__", None):
                for module_name in tuple(sys.modules):
                    if module_name == "validate_r2fu_runtime_package" or module_name.startswith(
                        "validate_r2fu_runtime_package."
                    ):
                        sys.modules.pop(module_name, None)
                previous = None
                for distro, facade in facades:
                    with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
                        if run_name is None:
                            try:
                                runpy.run_path(str(facade))
                            except SystemExit as exc:
                                self.fail(f"default runpy unexpectedly exited: {exc}")
                        else:
                            original_argv = sys.argv
                            sys.argv = [str(facade)]
                            with self.assertRaises(SystemExit) as raised:
                                try:
                                    runpy.run_path(str(facade), run_name=run_name)
                                finally:
                                    sys.argv = original_argv
                            self.assertEqual(raised.exception.code, 0)
                    loaded = sys.modules["validate_r2fu_runtime_package"]
                    self.assertEqual(Path(loaded.__file__).resolve(), facade.resolve())
                    self.assertEqual(loaded.PACKAGE_NAME, f"dev.unity2foxglove.ros2forunity.runtime.{distro}.win64")
                    if previous is not None:
                        self.assertIsNot(previous, loaded)
                    previous = loaded
        finally:
            sys.path[:] = original_path

    def test_runpy_sequence_does_not_pollute_package_validator_imports(self) -> None:
        """Runpy isolation must leave the Humble package validator resolvable."""
        original_path = list(sys.path)
        try:
            facades = [
                ROOT / "Scripts" / "ros2forunity" / "windows" / distro
                / "validate_r2fu_runtime_package.py"
                for distro in ("humble", "jazzy", "lyrical")
            ]
            for run_name in ("__main__", None):
                for facade in facades:
                    for module_name in tuple(sys.modules):
                        if module_name == "validate_r2fu_runtime_package" or module_name.startswith(
                            "validate_r2fu_runtime_package."
                        ):
                            sys.modules.pop(module_name, None)
                    with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
                        if run_name is None:
                            runpy.run_path(str(facade))
                        else:
                            original_argv = sys.argv
                            sys.argv = [str(facade)]
                            try:
                                with self.assertRaises(SystemExit) as raised:
                                    runpy.run_path(str(facade), run_name=run_name)
                                self.assertEqual(raised.exception.code, 0)
                            finally:
                                sys.argv = original_argv
            sys.path.insert(
                0,
                str(ROOT / "Scripts" / "ros2forunity" / "windows" / "lyrical"),
            )
            from Scripts.validation.source_decomposition.source_layout import load_fresh_module

            validator = load_fresh_module(
                "validate_ros2forunity_package",
                ROOT / "Scripts" / "ros2forunity" / "windows" / "humble"
                / "validate_ros2forunity_package.py",
            )
            self.assertEqual("dev.unity2foxglove.ros2forunity.runtime.humble.win64", validator.RUNTIME_PACKAGE_NAME)
            self.assertIsInstance(validator.TEXT_CACHE, dict)
        finally:
            sys.path[:] = original_path

    def test_runtime_facades_clear_bare_package_for_runpy_execution(self) -> None:
        """Sequential runpy execution must not retain a prior distro package."""
        for distro in ("humble", "jazzy", "lyrical"):
            facade = ROOT / "Scripts" / "ros2forunity" / "windows" / distro / "validate_r2fu_runtime_package.py"
            source = facade.read_text(encoding="utf-8")
            self.assertIn(
                '_phase192_sys.modules.pop("validate_r2fu_runtime_package", None) if __name__ in {"__main__", "<run_path>"} else None',
                source,
            )
            self.assertIn('if __name__ == "validate_r2fu_runtime_package"', source)

    def test_validator_facade_uses_repository_root_depth(self) -> None:
        """The split Humble validator resolves its repository root from the section path."""
        self.assertEqual(5, self.validator.REPO_ROOT_PARENT_DEPTH)
        self.assertEqual(ROOT, self.validator.ROOT)

    def test_humble_implementation_loads_without_repository_root_on_sys_path(self) -> None:
        """The implementation facade loads directly from an external cwd."""
        implementation = ROOT / "Scripts" / "ros2forunity" / "windows" / "humble" / "validate_r2fu_runtime_package" / "implementation_humble.py"
        code = (
            "import importlib.util, pathlib, sys\n"
            f"path = r'{implementation}'\n"
            f"repository = pathlib.Path(r'{ROOT}').resolve()\n"
            "sys.path = [entry for entry in sys.path if entry and pathlib.Path(entry).resolve() != repository and repository not in pathlib.Path(entry).resolve().parents]\n"
            "spec = importlib.util.spec_from_file_location('phase192_standalone_humble', path)\n"
            "module = importlib.util.module_from_spec(spec)\n"
            "sys.modules[spec.name] = module\n"
            "spec.loader.exec_module(module)\n"
            "assert module.REPO_ROOT_PARENT_DEPTH == 5\n"
            "assert module.ROOT == repository\n"
        )
        completed = subprocess.run(
            [sys.executable, "-c", code],
            cwd=Path(tempfile.gettempdir()),
            check=False,
            capture_output=True,
            text=True,
        )
        self.assertEqual(0, completed.returncode, completed.stderr)

    def test_inventory_category_counts_must_match_file_entries(self) -> None:
        """A declared native count cannot be satisfied by DLLs from other categories."""
        files = [
            {"path": "Ros2ForUnity/native.dll", "category": "native_libraries"},
            {"path": "Ros2ForUnity/generated.dll", "category": "generated_message_assemblies"},
        ]

        self.assertFalse(
            self.validator.inventory_category_counts_match(
                {"native_libraries": 2},
                files,
            )
        )
        self.assertTrue(
            self.validator.inventory_category_counts_match(
                {"native_libraries": 1, "generated_message_assemblies": 1},
                files,
            )
        )

    def test_ros2cs_plugin_metadata_requires_portable_roots(self) -> None:
        """Both packaged plugin inventories must use a package-relative root."""
        with tempfile.TemporaryDirectory() as temp:
            runtime_root = Path(temp) / "Runtime" / "Ros2ForUnity"
            plugin_root = runtime_root / "Plugins" / "Windows" / "x86_64"
            metadata_files = (
                runtime_root / "Plugins" / "metadata_ros2cs.xml",
                plugin_root / "metadata_ros2cs.xml",
            )
            for path in metadata_files:
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text('<ros2cs><plugins root="D:\\producer\\plugins" /></ros2cs>', encoding="utf-8")
            self.validator.RUNTIME_ROOT = runtime_root
            self.validator.PLUGIN_ROOT = plugin_root
            results = []

            self.validator.check_ros2cs_metadata_portability(results)

            self.assertEqual(2, len(results))
            self.assertTrue(all(not result.ok for result in results))

    def test_release_gate_blocks_candidate_runtime_inventory(self) -> None:
        """Release gate fails while redistributionStatus is candidate_not_published."""
        exit_code = self.validator.main(["--release-gate"])

        self.assertEqual(self.validator.EXIT_FAILURE, exit_code)

    def test_release_gate_requires_fresh_project_acceptance(self) -> None:
        """Published runtime cannot pass while fresh-project acceptance is deferred."""
        self.assertFalse(self.validator.fresh_project_acceptance_passed({"freshProjectAcceptance": {"status": "deferred"}}))
        self.assertTrue(self.validator.fresh_project_acceptance_passed({"freshProjectAcceptance": {"status": "passed"}}))
        self.assertTrue(self.validator.fresh_project_acceptance_passed({"freshProjectAcceptance": "passed"}))

    def test_release_gate_requires_exact_candidate_acceptance_binding(self) -> None:
        """A passed acceptance record must identify the published candidate lineage."""
        manifest = {
            "runtimeId": "r2fu-humble-win64",
            "packageName": "dev.unity2foxglove.ros2forunity.runtime.humble.win64",
            "packageVersion": "0.1.0-preview.1",
            "rosDistro": "humble",
            "artifactName": "Ros2ForUnity_humble_standalone_windows_x86_64.zip",
            "artifactSha256": "a" * 64,
            "artifactSize": 123,
            "inventoryFileCount": 7,
            "unityVersion": "6000.3.14f1",
            "freshProjectAcceptance": {
                "status": "passed",
                "runtimeId": "r2fu-humble-win64",
                "packageName": "dev.unity2foxglove.ros2forunity.runtime.humble.win64",
                "packageVersion": "0.1.0-preview.1",
                "rosDistro": "humble",
                "artifactName": "Ros2ForUnity_humble_standalone_windows_x86_64.zip",
                "artifactSha256": "a" * 64,
                "artifactSize": 123,
                "inventoryFileCount": 7,
                "unityVersion": "6000.3.14f1",
                "commitSha": "b" * 40,
                "workflowRunId": 42,
            },
        }
        self.assertTrue(self.validator.fresh_project_acceptance_binding_matches_manifest(manifest))
        self.assertTrue(self.validator.fresh_project_acceptance_record_is_valid(manifest))
        with mock.patch.dict(self.validator.os.environ, {"R2FU_EXPECTED_COMMIT_SHA": "c" * 40}, clear=False):
            self.assertFalse(self.validator.fresh_project_acceptance_binding_matches_manifest(manifest))
        with mock.patch.dict(self.validator.os.environ, {"R2FU_EXPECTED_COMMIT_SHA": "b" * 40}, clear=False):
            with mock.patch.object(self.validator, "acceptance_commit_is_ancestor_and_package_unchanged", return_value=True):
                self.assertTrue(self.validator.fresh_project_acceptance_binding_matches_manifest(manifest))
        manifest.pop("unityVersion")
        self.assertFalse(self.validator.fresh_project_acceptance_binding_matches_manifest(manifest))
        manifest["unityVersion"] = "6000.3.14f1"
        manifest["freshProjectAcceptance"]["artifactSha256"] = "c" * 64
        self.assertFalse(self.validator.fresh_project_acceptance_binding_matches_manifest(manifest))
        manifest["freshProjectAcceptance"]["artifactSha256"] = manifest["artifactSha256"]
        manifest["freshProjectAcceptance"]["inventoryFileCount"] = 8
        self.assertFalse(self.validator.fresh_project_acceptance_binding_matches_manifest(manifest))
        self.assertFalse(self.validator.fresh_project_acceptance_record_is_valid(manifest))

    def test_release_gate_accepts_unchanged_runtime_from_ancestor_acceptance(self) -> None:
        """A published package may reuse acceptance from an ancestor while its payload is unchanged."""
        manifest = {
            "runtimeId": "r2fu-humble-win64",
            "packageName": "dev.unity2foxglove.ros2forunity.runtime.humble.win64",
            "packageVersion": "0.1.0-preview.1",
            "rosDistro": "humble",
            "artifactName": "Ros2ForUnity_humble_standalone_windows_x86_64.zip",
            "artifactSha256": "a" * 64,
            "artifactSize": 123,
            "inventoryFileCount": 7,
            "unityVersion": "6000.3.14f1",
            "freshProjectAcceptance": {
                "status": "passed",
                "runtimeId": "r2fu-humble-win64",
                "packageName": "dev.unity2foxglove.ros2forunity.runtime.humble.win64",
                "packageVersion": "0.1.0-preview.1",
                "rosDistro": "humble",
                "artifactName": "Ros2ForUnity_humble_standalone_windows_x86_64.zip",
                "artifactSha256": "a" * 64,
                "artifactSize": 123,
                "inventoryFileCount": 7,
                "unityVersion": "6000.3.14f1",
                "commitSha": "b" * 40,
                "workflowRunId": 42,
            },
        }
        with mock.patch.dict(self.validator.os.environ, {"R2FU_EXPECTED_COMMIT_SHA": "c" * 40}, clear=False):
            with mock.patch.object(self.validator, "acceptance_commit_is_ancestor_and_package_unchanged", return_value=True):
                self.assertTrue(self.validator.fresh_project_acceptance_binding_matches_manifest(manifest))
            with mock.patch.object(self.validator, "acceptance_commit_is_ancestor_and_package_unchanged", return_value=False):
                self.assertFalse(self.validator.fresh_project_acceptance_binding_matches_manifest(manifest))

    def test_ancestor_acceptance_helper_checks_real_git_history_and_package_delta(self) -> None:
        """The ancestor acceptance rule must reject a changed runtime package."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            package = root / "Packages" / "runtime"
            package.mkdir(parents=True)

            def git(*args: str) -> str:
                """Run a git command in the temporary repository."""
                result = subprocess.run(
                    ["git", *args],
                    cwd=root,
                    check=True,
                    text=True,
                    capture_output=True,
                )
                return result.stdout.strip()

            git("init", "-q")
            git("config", "user.name", "validator-test")
            git("config", "user.email", "validator-test@example.invalid")
            (package / "payload.txt").write_text("accepted\n", encoding="utf-8")
            (package / "RuntimeSupport").mkdir()
            (package / "RuntimeSupport/runtime-manifest.json").write_text(
                '{"payloadVersion":1}\n', encoding="utf-8"
            )
            git("add", ".")
            git("commit", "-q", "-m", "acceptance")
            acceptance_sha = git("rev-parse", "HEAD")
            (root / "README.md").write_text("unrelated\n", encoding="utf-8")
            git("add", ".")
            git("commit", "-q", "-m", "unrelated")
            unchanged_candidate_sha = git("rev-parse", "HEAD")

            self.validator.ROOT = root
            self.validator.PACKAGE = package
            self.assertTrue(
                self.validator.acceptance_commit_is_ancestor_and_package_unchanged(
                    acceptance_sha,
                    unchanged_candidate_sha,
                )
            )

            (package / "RuntimeSupport/runtime-manifest.json").write_text(
                '{"payloadVersion":1,"freshProjectAcceptance":{"status":"passed"}}\n',
                encoding="utf-8",
            )
            git("add", ".")
            git("commit", "-q", "-m", "record-acceptance")
            acceptance_record_candidate_sha = git("rev-parse", "HEAD")
            self.assertTrue(
                self.validator.acceptance_commit_is_ancestor_and_package_unchanged(
                    acceptance_sha,
                    acceptance_record_candidate_sha,
                )
            )

            (package / "payload.txt").write_text("changed\n", encoding="utf-8")
            git("add", ".")
            git("commit", "-q", "-m", "runtime-change")
            changed_candidate_sha = git("rev-parse", "HEAD")
            self.assertFalse(
                self.validator.acceptance_commit_is_ancestor_and_package_unchanged(
                    acceptance_sha,
                    changed_candidate_sha,
                )
            )

    def test_runtime_dll_metas_use_plugin_importer_in_both_plugin_roots(self) -> None:
        """Managed and native DLL metadata must be Unity plugin metadata."""
        metas = list((self.validator.RUNTIME_ROOT / "Plugins").glob("*.dll.meta"))
        metas.extend(self.validator.PLUGIN_ROOT.glob("*.dll.meta"))
        self.assertGreater(len(metas), 0)
        failures = [path for path in metas if "PluginImporter:" not in path.read_text(encoding="utf-8")]
        self.assertEqual([], failures)

    def test_player_runtime_paths_use_streaming_assets_and_plugin_root(self) -> None:
        """Player metadata and native plugins must resolve from their build outputs."""
        source = read_split_csharp_source(self.validator.RUNTIME_ROOT / "Scripts" / "ROS2ForUnity.cs")
        self.assertIn("Application.streamingAssetsPath", source)
        self.assertIn("Application.dataPath", source)
        self.assertIn("StreamingAssets", source)

    def test_release_gate_rejects_prototype_distribution(self) -> None:
        """Release gate rejects Prototype and records missing-field behavior."""
        self.assertFalse(self.validator.published_runtime_is_not_prototype({"distributionLevel": "Prototype"}))
        self.assertTrue(self.validator.published_runtime_is_not_prototype({"distributionLevel": "Release"}))
        self.assertTrue(self.validator.published_runtime_is_not_prototype({}))

    def test_public_docs_must_include_artifact_hash(self) -> None:
        """Public docs validation rejects README/notices that omit the artifact hash."""
        with tempfile.TemporaryDirectory() as temp:
            package = Path(temp)
            readme = package / "README.md"
            notices = package / "THIRD_PARTY_NOTICES.md"
            package_json = package / "package.json"
            manifest = package / "runtime-manifest.json"
            artifact_sha = "a" * 64

            readme.write_text(
                "runtime.humble.win64 adapter combined Unity2Foxglove workflow\n"
                "Install only one runtime.* package\n",
                encoding="utf-8",
            )
            notices.write_text(artifact_sha, encoding="utf-8")
            package_json.write_text("{}", encoding="utf-8")
            manifest.write_text(f'{{"artifactSha256":"{artifact_sha}"}}', encoding="utf-8")

            self.validator.PACKAGE = package
            self.validator.PUBLIC_DOCS = (readme, notices, package_json, manifest)
            results = []

            self.validator.check_public_docs(results, {"artifactSha256": artifact_sha})

        failed = [result.name for result in results if not result.ok]
        self.assertIn("README documents artifact SHA-256", failed)

    def test_runtime_validator_detects_missing_post_init_rmw_check(self) -> None:
        """Remove the native middleware check and require the package validator to detect it."""
        scripts = self.validator.RUNTIME_ROOT / "Scripts"
        relative = Path("Decomposed/ROS2ForUnity/ROS2ForUnity.Lifecycle.cs")
        with tempfile.TemporaryDirectory() as temp:
            target = Path(temp) / "Scripts"
            (target / relative.parent).mkdir(parents=True)
            (target / "ROS2ForUnity.cs").write_bytes((scripts / "ROS2ForUnity.cs").read_bytes())
            lifecycle = (scripts / relative).read_text(encoding="utf-8")
            for expected in (True, False):
                with self.subTest(post_init_check=expected):
                    candidate = lifecycle if expected else lifecycle.replace("ValidateStandaloneRmw(rmwImpl);", "")
                    (target / relative).write_text(candidate, encoding="utf-8")
                    self.validator.RUNTIME_ROOT = target.parent
                    results = []
                    self.validator.check_runtime_source_patches(results)
                    check, = [result for result in results if result.name == "Standalone runtime checks requested and reported RMW"]
                    self.assertEqual(expected, check.ok)

    def test_runtime_asmdef_is_windows_constrained(self) -> None:
        """The packaged runtime assembly must not compile in unsupported editors."""
        data = self.validator.load_json(
            self.validator.RUNTIME_ROOT
            / "Scripts"
            / "Unity2Foxglove.Ros2ForUnity.Runtime.HumbleWin64.asmdef",
            [],
            "runtime asmdef",
        )
        self.assertEqual(
            ["UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN"],
            data.get("defineConstraints"),
        )

    def test_runtime_source_retains_windows_ucrt_environment_helper(self) -> None:
        """The regenerated Windows runtime must keep the native environment bridge."""
        source = read_split_csharp_source(
            self.validator.RUNTIME_ROOT / "Scripts" / "ROS2ForUnity.cs"
        )

        self.assertEqual(1, source.count("private static extern int _wputenv_s"))
        self.assertIn("_wputenv_s(name, value)", source)

    def test_generator_alignment_reports_missing_generator_as_failed_check(self) -> None:
        """Missing generator source should produce a structured failed result."""
        with tempfile.TemporaryDirectory() as temp:
            self.validator.ROOT = Path(temp)
            results = []

            self.validator.check_generator_alignment(results)

        self.assertFalse(results[0].ok)
        self.assertIn("generator script readable", results[0].name)


if __name__ == "__main__":
    unittest.main()

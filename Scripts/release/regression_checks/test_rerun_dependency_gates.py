"""Regression tests for Route A shared Rerun/Foxglove dependency consistency and activation."""

from __future__ import annotations

import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import unittest
from unittest import mock

from Scripts.release.regression_checks.test_release_tooling import (
    rerun_dependency_uniqueness_tests as gate,
)


_REPO_ROOT = Path(__file__).resolve().parents[3]
_FOXGLOVE_PACKAGE = _REPO_ROOT / "Packages/dev.unity2foxglove.sdk"
_RERUN_ADAPTER_PACKAGE = _REPO_ROOT / "Packages/dev.unity2foxglove.rerun"
_EXTERNAL_DEPS_DEFINE = "UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS"
_DISABLED_ALL_META = (
    "fileFormatVersion: 2\n"
    "PluginImporter:\n"
    "  serializedVersion: 3\n"
    "  platformData:\n"
    "    Any:\n"
    "      enabled: 0\n"
    "      settings: {}\n"
    "    Editor:\n"
    "      enabled: 0\n"
    "      settings: {}\n"
)


class RerunDependencyGateTests(unittest.TestCase):
    """Behavioral tests for Route A shared dependency identity, ownership, and per-target activation."""

    def _real_package_pair(self) -> tuple[Path, dict[str, Path]]:
        """Return the Unity2Rerun repo root and the real Foxglove/Rerun package roots."""
        rerun_root = gate.default_rerun_root()
        rerun_package = rerun_root / "Packages/dev.unity2rerun.sdk"
        self.assertTrue(
            rerun_package.is_dir(),
            f"Unity2Rerun checkout is required for the dependency gate: {rerun_package}",
        )
        return rerun_root, {
            "foxglove": _FOXGLOVE_PACKAGE,
            "rerun": rerun_package,
        }

    def test_dependency_lock_matches_both_package_owners(self) -> None:
        """Locked PE assembly identity, SHA-256, and XML NuGet versions match both real packages."""
        _, roots = self._real_package_pair()
        gate.validate_dependency_consistency(roots)

    def test_workflow_and_actual_checkout_match_dependency_lock_commit(self) -> None:
        """Both CI workflows and the actual checked-out Unity2Rerun Git HEAD match the lock."""
        rerun_root, _ = self._real_package_pair()
        lock = gate.load_dependency_lock()
        expected_commit = lock["rerun_repository"]["commit"]
        for workflow_path in (
            ".github/workflows/dotnet-tests.yml",
            ".github/workflows/unity-compile.yml",
        ):
            workflow = (_REPO_ROOT / workflow_path).read_text(encoding="utf-8")
            match = re.search(
                r"repository:\s*JianbinLiu-CFLab/unity-rerun-sdk\s*\n\s*ref:\s*([0-9a-f]{40})\b",
                workflow,
            )
            self.assertIsNotNone(match, f"{workflow_path} must pin JianbinLiu-CFLab/unity-rerun-sdk")
            self.assertEqual(expected_commit, match.group(1), workflow_path)
        actual_commit = gate.validate_rerun_checkout_commit(rerun_root)
        if os.environ.get("UNITY2RERUN_ALLOW_UNLOCKED_CHECKOUT") != "1":
            self.assertEqual(expected_commit, actual_commit)

    def test_mismatched_checkout_commit_fails_in_strict_mode(self) -> None:
        """Strict mode rejects an unpinned Unity2Rerun HEAD while non-strict local mode permits it."""
        rerun_root, _ = self._real_package_pair()
        stale_sha = "0" * 40
        with mock.patch.object(gate, "resolve_git_head", return_value=stale_sha):
            with self.assertRaisesRegex(AssertionError, stale_sha):
                gate.validate_rerun_checkout_commit(rerun_root, strict=True)
            self.assertEqual(
                stale_sha,
                gate.validate_rerun_checkout_commit(rerun_root, strict=False),
            )

    def test_real_route_a_owner_matrix_across_editor_and_player_targets(self) -> None:
        """Real packages satisfy exact-owner Route A rules on Editor, Win64, and Linux64."""
        _, roots = self._real_package_pair()
        # 1. Standalone Foxglove Only -> exactly 1 active Foxglove owner per shared assembly.
        gate.validate_required_assembly_owners(
            {"foxglove": roots["foxglove"]},
            expected_owner="foxglove",
            defines=(),
        )
        # 2. Standalone Rerun Only -> exactly 1 active Rerun owner per shared assembly.
        gate.validate_required_assembly_owners(
            {"rerun": roots["rerun"]},
            expected_owner="rerun",
            defines=(),
        )
        # 3. Combined + Define (with optional Rerun adapter) -> exactly 1 active Foxglove owner per shared assembly.
        combined_with_adapter = dict(roots)
        if _RERUN_ADAPTER_PACKAGE.is_dir():
            combined_with_adapter["rerun_adapter"] = _RERUN_ADAPTER_PACKAGE
        gate.validate_required_assembly_owners(
            combined_with_adapter,
            expected_owner="foxglove",
            defines=(_EXTERNAL_DEPS_DEFINE,),
        )
        # 4. Combined without Define -> duplicate conflict on all 3 shared managed assemblies.
        with self.assertRaises(AssertionError) as dup_ctx:
            gate.validate_required_assembly_owners(
                roots,
                expected_owner="foxglove",
                defines=(),
            )
        dup_message = str(dup_ctx.exception)
        self.assertIn("managed:Google.Protobuf", dup_message)
        self.assertIn("managed:K4os.Compression.LZ4", dup_message)
        self.assertIn("managed:K4os.Hash.xxHash", dup_message)
        # 5. Rerun Only + Define -> missing active owner for all 3 shared assemblies.
        with self.assertRaises(AssertionError) as missing_ctx:
            gate.validate_required_assembly_owners(
                {"rerun": roots["rerun"]},
                expected_owner="rerun",
                defines=(_EXTERNAL_DEPS_DEFINE,),
            )
        missing_message = str(missing_ctx.exception)
        self.assertIn("Google.Protobuf: expected exactly 1 active owner", missing_message)
        self.assertIn("K4os.Compression.LZ4: expected exactly 1 active owner", missing_message)
        self.assertIn("K4os.Hash.xxHash: expected exactly 1 active owner", missing_message)

    def test_combined_with_both_owners_disabled_fails_required_owner_gate(self) -> None:
        """Zero active owners in Combined mode is rejected instead of passing as at-most-one."""
        with tempfile.TemporaryDirectory() as directory:
            roots = self._make_shared_package_pair(Path(directory), rerun_constrained=True)
            fox_protobuf = roots["foxglove"] / "Plugins/Google.Protobuf/Google.Protobuf.dll"
            Path(str(fox_protobuf) + ".meta").write_text(_DISABLED_ALL_META, encoding="utf-8")
            with self.assertRaisesRegex(AssertionError, "Google\\.Protobuf: expected exactly 1 active owner"):
                gate.validate_required_assembly_owners(
                    roots,
                    expected_owner="foxglove",
                    defines=(_EXTERNAL_DEPS_DEFINE,),
                )

    def test_combined_with_wrong_owner_active_fails_required_owner_gate(self) -> None:
        """Combined mode rejects when Foxglove is disabled and Rerun unexpectedly owns a shared assembly."""
        with tempfile.TemporaryDirectory() as directory:
            roots = self._make_shared_package_pair(Path(directory), rerun_constrained=True)
            fox_protobuf = roots["foxglove"] / "Plugins/Google.Protobuf/Google.Protobuf.dll"
            rerun_protobuf_meta = roots["rerun"] / "Runtime/Plugins/Google.Protobuf.dll.meta"
            Path(str(fox_protobuf) + ".meta").write_text(_DISABLED_ALL_META, encoding="utf-8")
            rerun_protobuf_meta.unlink()
            with self.assertRaisesRegex(
                AssertionError,
                r"wrong active owner 'rerun' \(.+\), expected 'foxglove'",
            ):
                gate.validate_required_assembly_owners(
                    roots,
                    expected_owner="foxglove",
                    defines=(_EXTERNAL_DEPS_DEFINE,),
                )

    def test_editor_duplicate_active_shared_dll_fails_uniqueness_gate(self) -> None:
        """An Editor-only duplicate DLL collides under the Editor target even when disabled on Players."""
        with tempfile.TemporaryDirectory() as directory:
            roots = self._make_shared_package_pair(Path(directory), rerun_constrained=True)
            rerun_protobuf = roots["rerun"] / "Runtime/Plugins/Google.Protobuf.dll"
            Path(str(rerun_protobuf) + ".meta").write_text(
                "fileFormatVersion: 2\n"
                "PluginImporter:\n"
                "  serializedVersion: 3\n"
                "  platformData:\n"
                "    Any:\n"
                "      enabled: 0\n"
                "      settings: {}\n"
                "    Editor:\n"
                "      enabled: 1\n"
                "      settings: {}\n",
                encoding="utf-8",
            )
            with self.assertRaisesRegex(AssertionError, r"\[Editor\] duplicate active managed:Google\.Protobuf"):
                gate.validate_active_assembly_uniqueness(roots, defines=(_EXTERNAL_DEPS_DEFINE,))
            # Player targets remain clean because the duplicate is Editor-only.
            gate.validate_active_assembly_uniqueness(
                roots,
                defines=(_EXTERNAL_DEPS_DEFINE,),
                targets=("Win64", "Linux64"),
            )

    def test_mutually_exclusive_platform_plugins_pass_per_target_uniqueness(self) -> None:
        """Win64-only and Linux64-only copies of an assembly do not collide across disjoint targets."""
        with tempfile.TemporaryDirectory() as directory:
            roots = self._make_shared_package_pair(Path(directory), rerun_constrained=True)
            win_copy = roots["foxglove"] / "Plugins/Google.Protobuf/Google.Protobuf.dll"
            linux_copy = roots["rerun"] / "Runtime/Plugins/Google.Protobuf.dll"
            Path(str(win_copy) + ".meta").write_text(
                "fileFormatVersion: 2\n"
                "PluginImporter:\n"
                "  serializedVersion: 3\n"
                "  platformData:\n"
                "    Any:\n"
                "      enabled: 0\n"
                "      settings: {}\n"
                "    Win64:\n"
                "      enabled: 1\n"
                "      settings: {}\n",
                encoding="utf-8",
            )
            Path(str(linux_copy) + ".meta").write_text(
                "fileFormatVersion: 2\n"
                "PluginImporter:\n"
                "  serializedVersion: 3\n"
                "  platformData:\n"
                "    Any:\n"
                "      enabled: 0\n"
                "      settings: {}\n"
                "    Linux64:\n"
                "      enabled: 1\n"
                "      settings: {}\n",
                encoding="utf-8",
            )
            gate.validate_active_assembly_uniqueness(roots, defines=(_EXTERNAL_DEPS_DEFINE,))

    def test_different_filenames_and_version_mismatch_with_same_managed_assembly_identity_fail(self) -> None:
        """Managed uniqueness keys on PE Assembly Name, catching renamed copies and mismatched versions."""
        with tempfile.TemporaryDirectory() as directory:
            roots = self._make_shared_package_pair(Path(directory), rerun_constrained=True)
            renamed = roots["rerun"] / "Runtime/Plugins/RenamedProtobufCopy.dll"
            shutil.copyfile(_FOXGLOVE_PACKAGE / "Plugins/Google.Protobuf/Google.Protobuf.dll", renamed)
            with self.assertRaisesRegex(AssertionError, r"duplicate active managed:Google\.Protobuf"):
                gate.validate_active_assembly_uniqueness(roots, defines=(_EXTERNAL_DEPS_DEFINE,))

            # Simulate same assembly simple name with a different AssemblyVersion.
            real_inspect = gate.inspect_plugin_binary

            def fake_version_inspect(path: Path, owner_label: str = "package") -> gate.PluginBinaryInfo:
                """Return a synthetic older AssemblyVersion for the renamed DLL copy."""
                info = real_inspect(path, owner_label=owner_label)
                if path == renamed:
                    return gate.PluginBinaryInfo(
                        path=info.path,
                        owner_label=info.owner_label,
                        is_managed=True,
                        key=info.key,
                        assembly_name=info.assembly_name,
                        assembly_version="3.28.3.0",
                        public_key_token=info.public_key_token,
                        sha256="A" * 64,
                    )
                return info

            with mock.patch.object(gate, "inspect_plugin_binary", side_effect=fake_version_inspect):
                with self.assertRaises(AssertionError) as ver_ctx:
                    gate.validate_active_assembly_uniqueness(roots, defines=(_EXTERNAL_DEPS_DEFINE,))
            msg = str(ver_ctx.exception)
            self.assertIn("version=3.29.3.0", msg)
            self.assertIn("version=3.28.3.0", msg)

    def test_any_platform_exclude_rules_and_unsupported_meta_syntax(self) -> None:
        """Any-platform Exclude flags are respected; unsupported meta syntax fails closed."""
        meta_exclude_win64 = (
            "fileFormatVersion: 2\n"
            "PluginImporter:\n"
            "  serializedVersion: 3\n"
            "  platformData:\n"
            "    Any:\n"
            "      enabled: 1\n"
            "      settings:\n"
            "        Exclude Win64: 1\n"
        )
        parsed = gate._parse_platform_data(meta_exclude_win64)
        self.assertTrue(gate._platform_enabled_for_target(parsed, "Editor"))
        self.assertFalse(gate._platform_enabled_for_target(parsed, "Win64"))
        self.assertTrue(gate._platform_enabled_for_target(parsed, "Linux64"))

        legacy_meta = (
            "fileFormatVersion: 2\n"
            "PluginImporter:\n"
            "  platformData:\n"
            "  - first:\n"
            "      Any:\n"
            "    second:\n"
            "      enabled: 1\n"
        )
        with self.assertRaises(ValueError):
            gate._parse_platform_data(legacy_meta)

        complex_define_meta = (
            "fileFormatVersion: 2\n"
            "PluginImporter:\n"
            "  defineConstraints:\n"
            "  - 'FOO && BAR'\n"
        )
        with self.assertRaises(ValueError):
            gate._define_constraints(complex_define_meta)

    def test_invalid_package_root_is_rejected(self) -> None:
        """Missing directories, files, and non-package directories fail closed with ValueError."""
        with tempfile.TemporaryDirectory() as directory:
            with self.assertRaises(ValueError):
                gate.validate_active_assembly_uniqueness([Path(directory) / "missing"])
            invalid_file = Path(directory) / "file"
            invalid_file.write_bytes(b"not a package")
            with self.assertRaises(ValueError):
                gate.validate_active_assembly_uniqueness([invalid_file])
            empty_dir = Path(directory) / "not-a-package"
            empty_dir.mkdir()
            with self.assertRaises(ValueError):
                gate.validate_active_assembly_uniqueness([empty_dir])

    def test_single_package_duplicate_is_rejected(self) -> None:
        """Duplicate active managed assemblies within a single package are rejected."""
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory) / "package"
            root.mkdir(parents=True)
            (root / "package.json").write_text("{}", encoding="utf-8")
            first = root / "Runtime/Plugins"
            second = root / "Plugins"
            first.mkdir(parents=True)
            second.mkdir(parents=True)
            source = _FOXGLOVE_PACKAGE / "Plugins/Google.Protobuf/Google.Protobuf.dll"
            shutil.copyfile(source, first / "Google.Protobuf.dll")
            shutil.copyfile(source, second / "Google.Protobuf.dll")
            with self.assertRaisesRegex(AssertionError, r"managed:Google\.Protobuf"):
                gate.validate_active_assembly_uniqueness({"package": root})

    def test_define_constraints_parser_stops_at_sibling_yaml_keys(self) -> None:
        """YAML list entries under sibling keys after defineConstraints are ignored."""
        meta_text = (
            "fileFormatVersion: 2\n"
            "PluginImporter:\n"
            "  serializedVersion: 3\n"
            "  defineConstraints:\n"
            "  - '!UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS'\n"
            "  isPreloaded: 0\n"
            "  customLabels:\n"
            "  - 'UNRELATED_LABEL'\n"
        )
        self.assertEqual(
            ["!UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS"],
            gate._define_constraints(meta_text),
        )

    def test_xml_child_element_mixed_and_malformed_nuget_project_files_fail_closed(self) -> None:
        """XML child <Version> drift, mixed versions, and malformed MSBuild XML all fail closed."""
        with tempfile.TemporaryDirectory() as directory:
            roots = self._make_shared_package_pair(Path(directory), rerun_constrained=True)
            tests_dir = roots["rerun"] / "Tests"
            tests_dir.mkdir(parents=True)
            (tests_dir / "Good.csproj").write_text(
                '<Project><ItemGroup><PackageReference Include="Google.Protobuf" Version="3.29.3" /></ItemGroup></Project>',
                encoding="utf-8",
            )
            child_drift = tests_dir / "ChildDrift.csproj"
            child_drift.write_text(
                '<Project><ItemGroup><PackageReference Include="Google.Protobuf"><Version>3.28.3</Version></PackageReference></ItemGroup></Project>',
                encoding="utf-8",
            )
            with self.assertRaisesRegex(AssertionError, "3\\.28\\.3"):
                gate.validate_dependency_consistency(roots)

            child_drift.write_text("<Project><BrokenXml>", encoding="utf-8")
            with self.assertRaisesRegex(AssertionError, "Unable to parse MSBuild project file"):
                gate.validate_dependency_consistency(roots)

    def test_rerun_adapter_package_manifest_uses_semver_dependencies(self) -> None:
        """The optional Rerun adapter package.json must declare pure SemVer dependencies without Git URLs."""
        _, roots = self._real_package_pair()
        adapter_manifest = json.loads((_RERUN_ADAPTER_PACKAGE / "package.json").read_text(encoding="utf-8"))
        sdk_manifest = json.loads((roots["foxglove"] / "package.json").read_text(encoding="utf-8"))
        rerun_manifest = json.loads((roots["rerun"] / "package.json").read_text(encoding="utf-8"))
        dependencies = adapter_manifest.get("dependencies", {})
        semver_re = re.compile(r"^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$")
        self.assertEqual(sdk_manifest["version"], dependencies.get("dev.unity2foxglove.sdk"))
        self.assertEqual(rerun_manifest["version"], dependencies.get("dev.unity2rerun.sdk"))
        for package_name, spec in dependencies.items():
            self.assertNotIn("git", spec.lower(), f"{package_name} must not use a Git URL in package.json")
            self.assertNotIn("://", spec, f"{package_name} must not use a URL in package.json")
            self.assertRegex(spec, semver_re, f"{package_name} must declare a SemVer version")

    def test_integration_validation_script_uses_locked_rerun_commit(self) -> None:
        """The Unity integration matrix script must resolve RERUN_COMMIT from the dependency lock."""
        from Scripts.release import run_rerun_integration_validation as runner

        expected_commit = gate.load_dependency_lock()["rerun_repository"]["commit"]
        self.assertEqual(expected_commit, runner.RERUN_COMMIT)

    def test_integration_validation_builds_only_the_requested_players(self) -> None:
        """Every mode runs in the Editor while IL2CPP follows the requested selection."""
        from Scripts.release import run_rerun_integration_validation as runner

        modes = ("foxglove-only", "rerun-only", "combined-negative", "combined-positive")
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            unity = root / "Unity.exe"
            unity.touch()
            manifest = root / "rerun/Packages/dev.unity2rerun.sdk/package.json"
            manifest.parent.mkdir(parents=True)
            manifest.write_text("{}", encoding="utf-8")
            for arguments, expected in (
                ([], modes),
                (["--il2cpp", "all"], modes),
                (["--il2cpp", "combined-positive"], ("combined-positive",)),
                (["--il2cpp", "none"], ()),
                (["--skip-il2cpp"], ()),
            ):
                with self.subTest(arguments), \
                        mock.patch.object(runner, "validate_three_package_dependency_gates", return_value="c"), \
                        mock.patch.object(runner, "create_project"), \
                        mock.patch.object(runner, "run_mode", return_value={}) as run_mode, \
                        mock.patch("builtins.print"):
                    self.assertEqual(0, runner.main([
                        "--unity", str(unity), "--rerun-sdk-path", str(root / "rerun"),
                        "--output", str(root / "out"), *arguments,
                    ]))
                    self.assertEqual(modes, tuple(call.args[2] for call in run_mode.call_args_list))
                    self.assertEqual(
                        expected, tuple(call.args[2] for call in run_mode.call_args_list if call.args[3]))

    def test_integration_validation_ownership_assertions_fail_closed(self) -> None:
        """Negative and positive PluginImporter ownership checks must fail closed on incomplete evidence."""
        from Scripts.release.rerun_integration import checks

        self.assertEqual(
            "unity_compile_collision",
            checks.assert_negative("error CS1704: Google.Protobuf already imported", exit_code=1),
        )
        duplicate_lines = ["UNITY_SHARED_PLUGIN_OWNERSHIP_RESULT: FAIL"]
        for target in ("Editor", "StandaloneWindows64"):
            for name in checks.LOCKED_SHARED_ASSEMBLIES:
                duplicate_lines.append(
                    f"DUPLICATE_ACTIVE_SHARED_PLUGIN[{target}]: {name}.dll -> "
                    f"Packages/dev.unity2foxglove.sdk/Plugins/{name}.dll, "
                    f"Packages/dev.unity2rerun.sdk/Runtime/Plugins/{name}.dll"
                )
        self.assertEqual(
            "unity_plugin_importer_duplicate_active",
            checks.assert_negative("\n".join(duplicate_lines), exit_code=1),
        )
        with self.assertRaises(RuntimeError):
            checks.assert_negative("\n".join(duplicate_lines), exit_code=0)
        with self.assertRaises(RuntimeError):
            checks.assert_negative("\n".join(duplicate_lines[:-1]), exit_code=1)

        positive_lines = ["UNITY_SHARED_PLUGIN_OWNERSHIP_RESULT: PASS"]
        for target in ("Editor", "StandaloneWindows64"):
            for name in checks.LOCKED_SHARED_ASSEMBLIES:
                positive_lines.append(
                    f"UNITY_PLUGIN_OWNER[{target}] {name}.dll count=1 "
                    f"paths=Packages/dev.unity2foxglove.sdk/Plugins/{name}.dll"
                )
        checks.assert_positive_ownership("\n".join(positive_lines), "Packages/dev.unity2foxglove.sdk/")
        with self.assertRaises(RuntimeError):
            checks.assert_positive_ownership("\n".join(positive_lines), "Packages/dev.unity2rerun.sdk/")

    def test_integration_validation_requires_the_pinned_rerun_cli(self) -> None:
        """Player RRD verification must fail closed unless the resolved CLI reports the pinned version."""
        from Scripts.release.rerun_integration import checks

        pinned = checks.RERUN_CLI_VERSION
        with mock.patch.dict(os.environ, {"RERUN_CLI": "pinned-rerun"}):
            for reported, code, accepted in (
                (f"rerun-cli {pinned} (base web_viewer) [rustc 1.92.0]", 0, True),
                (f"rerun-cli {pinned}0 (base)", 0, False),
                ("rerun-cli 0.46.1 (base)", 0, False),
                (f"rerun-cli {pinned} (base)", 1, False),
                ("", 0, False),
            ):
                completed = subprocess.CompletedProcess(["pinned-rerun"], code, reported, "")
                with self.subTest(reported=reported, code=code), \
                        mock.patch.object(checks, "_run_cli", return_value=completed) as run_cli:
                    if accepted:
                        self.assertEqual("pinned-rerun", checks.resolve_rerun_cli())
                    else:
                        with self.assertRaises(RuntimeError):
                            checks.resolve_rerun_cli()
                    run_cli.assert_called_once_with("pinned-rerun", "--version", timeout=60)

    def test_rerun_workflow_pins_the_cli_and_uploads_nested_evidence(self) -> None:
        """The CI job installs the pinned CLI and its upload globs cover every evidence file the gate writes."""
        from Scripts.release.rerun_integration import common

        workflow = (_REPO_ROOT / ".github/workflows/unity-compile.yml").read_text(encoding="utf-8")
        job = workflow.split("\n  unity_rerun_integration:\n", 1)[1].split("\n  unity_required:\n", 1)[0]
        self.assertIn(f" rerun-sdk=={common.RERUN_CLI_VERSION}", job)
        upload = job.split("uses: actions/upload-artifact@", 1)[1]
        block = upload.split("path: |\n", 1)[1].split("if-no-files-found:", 1)[0]
        patterns = [line.strip() for line in block.splitlines() if line.strip()]
        output = "build/226b/rerun-integration"
        samples = f"combined-positive/{common.SAMPLES_PREFIX}a1"
        evidence = {
            "summary.json",
            "combined-positive/compile.log",
            "combined-positive/editmode-results.xml",
            "combined-positive/player.log",
            f"{samples}/manager-scalars.0.rrd",
            f"{samples}/{common.CAPTURE_PREFIX}b2/session.rrd",
            f"{samples}/{common.CAPTURE_PREFIX}b2/session.mcap",
            f"combined-positive/{common.CAPTURE_PREFIX}c3/player.rrd",
        }
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            for name in evidence:
                path = root / output / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(b"x")
            uploaded = {
                path.relative_to(root / output).as_posix()
                for pattern in patterns
                for path in root.glob(pattern)
                if path.is_file()
            }
        self.assertEqual(evidence, uploaded)

    def _make_shared_package_pair(self, directory: Path, rerun_constrained: bool) -> dict[str, Path]:
        """Build a synthetic two-package fixture copying the real shared DLL binaries."""
        foxglove = directory / "foxglove"
        rerun = directory / "rerun"
        for root in (foxglove, rerun):
            root.mkdir(parents=True)
            (root / "package.json").write_text("{}", encoding="utf-8")
        pairs = (
            ("Plugins/Google.Protobuf/Google.Protobuf.dll", "Runtime/Plugins/Google.Protobuf.dll"),
            (
                "Runtime/Plugins/compression/K4os.Compression.LZ4.dll",
                "Runtime/Plugins/compression/K4os.Compression.LZ4.dll",
            ),
            (
                "Runtime/Plugins/compression/K4os.Hash.xxHash.dll",
                "Runtime/Plugins/compression/K4os.Hash.xxHash.dll",
            ),
        )
        for fox_relative, rerun_relative in pairs:
            fox_path = foxglove / fox_relative
            rerun_path = rerun / rerun_relative
            fox_path.parent.mkdir(parents=True, exist_ok=True)
            rerun_path.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(_FOXGLOVE_PACKAGE / fox_relative, fox_path)
            shutil.copyfile(_FOXGLOVE_PACKAGE / fox_relative, rerun_path)
            if rerun_constrained:
                Path(str(rerun_path) + ".meta").write_text(
                    "fileFormatVersion: 2\n"
                    "PluginImporter:\n"
                    "  serializedVersion: 3\n"
                    "  defineConstraints:\n"
                    "  - '!UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS'\n"
                    "  platformData:\n"
                    "    Any:\n"
                    "      enabled: 1\n"
                    "      settings: {}\n"
                    "    Editor:\n"
                    "      enabled: 1\n"
                    "      settings:\n"
                    "        DefaultValueInitialized: true\n",
                    encoding="utf-8",
                )
        return {"foxglove": foxglove, "rerun": rerun}


if __name__ == "__main__":
    unittest.main()

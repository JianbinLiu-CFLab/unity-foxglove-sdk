"""Regression tests for the standalone Rerun package release validator."""

from __future__ import annotations

import importlib.util
import json
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

ROOT = Path(__file__).resolve().parents[3]
VALIDATOR_PATH = ROOT / "Scripts/package/validate_rerun_package.py"


def load_validator():
    """Load the validator as an isolated module."""
    spec = importlib.util.spec_from_file_location("validate_rerun_package_under_test", VALIDATOR_PATH)
    module = importlib.util.module_from_spec(spec)
    assert spec.loader is not None
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


def write_json(path: Path, value: object) -> None:
    """Write one JSON fixture and create its parent directories."""
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value), encoding="utf-8")


class ValidateRerunPackageTests(unittest.TestCase):
    """Keep the standalone package release contract fail-closed."""

    def test_current_package_passes_all_release_checks(self) -> None:
        """The checked-in package satisfies its release boundary."""
        validator = load_validator()
        self.assertEqual([], [(name, detail) for name, ok, detail in validator.validate() if not ok])

    def test_manifest_dependency_drift_is_rejected(self) -> None:
        """The package cannot depend on the Foxglove SDK again."""
        validator = load_validator()
        tested = {"com.unity.collections": "2.5.7", "com.unity.modules.physics": "1.0.0"}
        for dependencies, accepted in (
            (tested, True),
            ({**tested, "dev.terun.foxglove": "1.0.0"}, False),
            ({"com.unity.collections": "2.5.7"}, False),
            ({}, False),
        ):
            with self.subTest(dependencies=dependencies):
                results: list[tuple[str, bool, str]] = []
                validator._check_dependencies(results, {"dependencies": dependencies})
                self.assertEqual(accepted, results[-1][1])

    def test_missing_sample_sidecar_is_rejected(self) -> None:
        """A Unity sample asset without its meta sidecar is a release failure."""
        validator = load_validator()
        with tempfile.TemporaryDirectory() as temporary:
            package = Path(temporary) / "dev.terun.rerun"
            sample = package / "Samples~" / "BasicRrdRecording"
            sample.mkdir(parents=True)
            (sample / "Probe.cs").write_text("class Probe {}", encoding="utf-8")
            results: list[tuple[str, bool, str]] = []
            with mock.patch.object(validator, "PACKAGE", package):
                validator._check_meta_files(results)
        self.assertFalse(results[-1][1])
        self.assertIn("Probe.cs", results[-1][2])

    def test_missing_exclusivity_guard_is_rejected(self) -> None:
        """Both the compile guard and the composer conflict must name the Foxglove SDK."""
        validator = load_validator()
        define = {"name": "dev.terun.foxglove", "expression": "", "define": "TERUN_FOXGLOVE_BACKEND_INSTALLED"}
        former = {**define, "name": "dev.unity2foxglove.sdk"}
        conflicts = ["dev.terun.foxglove"]
        for version_defines, declared, accepted in (
            ([define, former], conflicts, True),
            ([], conflicts, False),
            ([define], conflicts, False),
            ([former], conflicts, False),
            ([{**define, "expression": "[2.0,3.0)"}, former], conflicts, False),
            ([define, {**former, "define": "UNUSED"}], conflicts, False),
            ([define, former], [], False),
        ):
            with self.subTest(version_defines=version_defines, declared=declared), \
                    tempfile.TemporaryDirectory() as temporary:
                package = Path(temporary) / "dev.terun.rerun"
                write_json(package / "Runtime/Unity.RerunSDK.asmdef", {"versionDefines": version_defines})
                results: list[tuple[str, bool, str]] = []
                with mock.patch.object(validator, "PACKAGE", package):
                    validator._check_exclusivity(results, {"terunConflicts": declared})
                self.assertEqual(accepted, results[-1][1])

    def test_stale_source_generator_is_rejected_until_updated(self) -> None:
        """Unity loads the checked-in DLL, so it must equal a fresh build of its sources."""
        validator = load_validator()
        with tempfile.TemporaryDirectory() as temporary:
            checked_in = Path(temporary) / "TerunSourceGenerator.dll"
            checked_in.write_bytes(b"old")

            def build(command: list[str], **_options: object) -> None:
                """Write the fresh generator where the real build would."""
                (Path(command[command.index("-o") + 1]) / checked_in.name).write_bytes(b"new")

            with mock.patch.object(validator, "GENERATOR", checked_in), \
                    mock.patch.object(validator.subprocess, "run", side_effect=build), \
                    mock.patch("builtins.print"):
                self.assertEqual(1, validator.main(["--generator", "check"]))
                self.assertEqual(b"old", checked_in.read_bytes())
                self.assertEqual(0, validator.main(["--generator", "update"]))
                self.assertEqual(b"new", checked_in.read_bytes())
                self.assertEqual(0, validator.main(["--generator", "check"]))

    def test_cross_references_are_reported(self) -> None:
        """References in either direction are found by name, GUID, and package dependency."""
        validator = load_validator()
        with tempfile.TemporaryDirectory() as temporary:
            packages = Path(temporary)
            rerun = packages / "dev.terun.rerun"
            sdk = packages / "dev.terun.foxglove"
            bridge = packages / "dev.terun.ros2.bridge"
            write_json(rerun / "package.json", {
                "dependencies": {"com.unity.collections": "2.5.7"},
                "terunConflicts": ["dev.terun.foxglove"],
            })
            write_json(rerun / "Runtime/Unity.RerunSDK.asmdef", {
                "name": "Unity.RerunSDK", "references": ["Google.Protobuf"],
                "versionDefines": [{"name": "dev.terun.foxglove", "expression": "", "define": "X"}],
            })
            (rerun / "Runtime/Unity.RerunSDK.asmdef.meta").write_text(
                "fileFormatVersion: 2\nguid: 0123456789abcdef0123456789abcdef\n", encoding="utf-8")
            write_json(rerun / "Editor/Unity.RerunSDK.Editor.asmdef", {
                "name": "Unity.RerunSDK.Editor", "references": ["Unity.RerunSDK"]})
            write_json(sdk / "package.json", {"dependencies": {}})
            write_json(sdk / "Runtime/Unity.FoxgloveSDK.asmdef", {"name": "Unity.FoxgloveSDK", "references": []})
            write_json(bridge / "package.json", {"dependencies": {"dev.terun.foxglove": "1.0.0"}})
            self.assertEqual([], validator.find_cross_references(packages))

            write_json(rerun / "Editor/Unity.RerunSDK.Editor.asmdef", {
                "name": "Unity.RerunSDK.Editor", "references": ["Unity.RerunSDK", "Unity.FoxgloveSDK"]})
            write_json(sdk / "Runtime/Unity.FoxgloveSDK.asmdef", {
                "name": "Unity.FoxgloveSDK", "references": ["GUID:0123456789ABCDEF0123456789abcdef"]})
            write_json(sdk / "Tests/Rerun.asmref", {"reference": "Unity.RerunSDK"})
            write_json(bridge / "package.json", {"dependencies": {"dev.terun.rerun": "0.4.0"}})
            self.assertEqual([
                "dev.terun.foxglove/Runtime/Unity.FoxgloveSDK.asmdef -> Unity.RerunSDK",
                "dev.terun.foxglove/Tests/Rerun.asmref -> Unity.RerunSDK",
                "dev.terun.rerun/Editor/Unity.RerunSDK.Editor.asmdef -> Unity.FoxgloveSDK",
                "dev.terun.ros2.bridge/package.json -> dev.terun.rerun",
            ], validator.find_cross_references(packages))

    def test_cross_references_are_reported_across_layer_folders(self) -> None:
        """A package in another layer folder is part of the isolation check."""
        validator = load_validator()
        with tempfile.TemporaryDirectory() as temporary:
            packages = Path(temporary) / "Packages"
            rerun = packages / "backends/dev.terun.rerun"
            write_json(rerun / "package.json", {})
            write_json(packages / "ros2/dev.terun.ros2.bridge/package.json", {
                "dependencies": {"dev.terun.rerun": "0.4.0"}})
            self.assertEqual([
                "ros2/dev.terun.ros2.bridge/package.json -> dev.terun.rerun",
            ], validator.find_cross_references(packages))

    def test_release_check_scans_every_layer_folder(self) -> None:
        """The release check starts at the packages folder, not at the layer of the Rerun package."""
        validator = load_validator()
        with mock.patch.object(validator, "find_cross_references", return_value=[]) as scan:
            validator.validate()
        scan.assert_called_once_with(ROOT / "Packages")


if __name__ == "__main__":
    unittest.main()

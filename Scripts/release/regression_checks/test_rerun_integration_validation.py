"""Regression tests for the per-product Unity integration gate."""

from __future__ import annotations

import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import unittest
from unittest import mock

from Scripts.release import run_rerun_integration_validation as runner
from Scripts.release.rerun_integration import checks, common, modes, project_files


_REPO_ROOT = Path(__file__).resolve().parents[3]
_FOXGLOVE = "dev.terun.foxglove"
_RERUN = "dev.terun.rerun"


def _manifest(project: Path) -> dict:
    """Read the generated Unity package manifest."""
    return json.loads((project / "Packages/manifest.json").read_text(encoding="utf-8"))


class RerunIntegrationValidationTests(unittest.TestCase):
    """Behavioral tests for mode selection, generated projects, and recording checks."""

    def test_validation_builds_only_the_requested_players(self) -> None:
        """Selected modes run in the Editor and share one IL2CPP switch."""
        both = ("foxglove-only", "rerun-only")
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            unity = root / "Unity.exe"
            unity.touch()
            for arguments, expected_modes, expected_players in (
                ([], both, both),
                (["--il2cpp", "all"], both, both),
                (["--il2cpp", "none"], both, ()),
                (["--modes", "rerun-only"], ("rerun-only",), ("rerun-only",)),
                (["--modes", "rerun-only,foxglove-only", "--il2cpp", "none"], both, ()),
                (["--modes", "foxglove-only", "--il2cpp", "all"], ("foxglove-only",), ("foxglove-only",)),
            ):
                with self.subTest(arguments), \
                        mock.patch.object(runner, "create_project"), \
                        mock.patch.object(runner, "write_il2cpp_builder"), \
                        mock.patch.object(runner, "write_integration_tests"), \
                        mock.patch.object(runner, "run_mode", return_value={}) as run_mode, \
                        mock.patch("builtins.print"):
                    self.assertEqual(0, runner.main([
                        "--unity", str(unity), "--output", str(root / "out"), *arguments]))
                    calls = [call.args for call in run_mode.call_args_list]
                    self.assertEqual(expected_modes, tuple(call[2] for call in calls))
                    self.assertEqual(expected_players, tuple(call[2] for call in calls if call[3]))

    def test_unknown_mode_is_rejected_before_unity_starts(self) -> None:
        """A misspelled mode cannot pass as an empty selection."""
        with tempfile.TemporaryDirectory() as temp:
            unity = Path(temp) / "Unity.exe"
            unity.touch()
            with mock.patch.object(runner, "run_mode") as run_mode, mock.patch("builtins.print"):
                self.assertEqual(1, runner.main([
                    "--unity", str(unity), "--output", temp, "--modes", "combined-positive"]))
            run_mode.assert_not_called()

    def test_each_mode_installs_exactly_one_product(self) -> None:
        """The two mutually exclusive packages never share a generated project."""
        installed = {}
        for mode in modes.MODES:
            with tempfile.TemporaryDirectory() as temp:
                project = Path(temp) / "project"
                project_files.create_project(project, mode.package)
                dependencies = _manifest(project)["dependencies"]
                products = [name for name in dependencies if name.startswith("dev.terun.")]
                self.assertEqual([mode.package], products)
                source = Path(dependencies[mode.package].removeprefix("file:"))
                self.assertEqual(
                    mode.package, json.loads((source / "package.json").read_text(encoding="utf-8"))["name"])
                installed[mode.name] = products[0]
        self.assertEqual({"foxglove-only": _FOXGLOVE, "rerun-only": _RERUN}, installed)

    def test_rerun_project_relies_on_the_package_dependencies(self) -> None:
        """The project must not add a Unity package that the Rerun package forgot to declare."""
        with tempfile.TemporaryDirectory() as temp:
            project = Path(temp) / "project"
            project_files.create_project(project, _RERUN)
            manifest = _manifest(project)
        declared = json.loads(
            (_REPO_ROOT / "Packages" / "backends" / _RERUN / "package.json").read_text(encoding="utf-8"))["dependencies"]
        self.assertTrue(declared)
        self.assertEqual(set(), set(declared) & set(manifest["dependencies"]))
        self.assertNotIn("com.unity.burst", manifest["dependencies"])
        self.assertNotIn("scopedRegistries", manifest)
        self.assertEqual([_RERUN], manifest["testables"])

    def test_create_project_adds_live_transport_and_samples(self) -> None:
        """The persistent development project has every sample and the live-view packages."""
        with tempfile.TemporaryDirectory() as temp:
            project = Path(temp) / "rerun-dev"
            with mock.patch.object(runner, "run_mode") as run_mode, mock.patch("builtins.print"):
                self.assertEqual(0, runner.main([
                    "--unity", str(Path(temp) / "missing.exe"), "--create-project", str(project)]))
            run_mode.assert_not_called()
            manifest = _manifest(project)
            self.assertEqual([["org.nuget"]], [registry["scopes"] for registry in manifest["scopedRegistries"]])
            self.assertEqual("https://unitynuget-registry.openupm.com", manifest["scopedRegistries"][0]["url"])
            dependencies = manifest["dependencies"]
            for name in ("com.cysharp.yetanotherhttphandler", "com.cysharp.yetanotherhttphandler.dependencies"):
                self.assertTrue(dependencies[name].endswith("#1.11.5"), dependencies[name])
            shipped = {path.name for path in (_REPO_ROOT / "Packages" / "backends" / _RERUN / "Samples~").iterdir() if path.is_dir()}
            copied = {path.name for path in (project / "Assets/Samples/Rerun").iterdir() if path.is_dir()}
            self.assertEqual(6, len(shipped))
            self.assertEqual(shipped, copied)
            self.assertTrue((project / "ProjectSettings/ProjectVersion.txt").is_file())

    def test_create_project_keeps_an_existing_folder(self) -> None:
        """A wrong path must never delete or overwrite user files."""
        with tempfile.TemporaryDirectory() as temp:
            project = Path(temp) / "existing"
            project.mkdir()
            (project / "notes.txt").write_text("keep", encoding="utf-8")
            with mock.patch("builtins.print"):
                self.assertEqual(1, runner.main(["--create-project", str(project)]))
            self.assertEqual(["notes.txt"], [path.name for path in project.iterdir()])
            self.assertEqual("keep", (project / "notes.txt").read_text(encoding="utf-8"))

    def test_full_rerun_validation_rejects_the_foxglove_sdk(self) -> None:
        """The packages fail together with one clear error, and removing the SDK repairs the project."""
        guard = ("Packages/backends/dev.terun.rerun/Runtime/PackageExclusivity.cs(8,8): error CS1029: #error: "
                 f"'Unity2Foxglove SDK ({_FOXGLOVE}) and Unity2Rerun SDK ({_RERUN}) cannot be installed in the "
                 "same project. Remove one of them in Window > Package Manager.'\n")
        other = "Packages/A.cs(1,1): error CS0433: The type 'B' exists in both 'C' and 'D'\n"
        for rejected, repaired, accepted in (
            ((1, guard * 3), (0, ""), True),
            ((0, ""), (0, ""), False),
            ((1, other), (0, ""), False),
            ((1, guard + other), (0, ""), False),
            ((1, guard), (1, other), False),
        ):
            with self.subTest(rejected=rejected, repaired=repaired), tempfile.TemporaryDirectory() as temp:
                project = Path(temp) / "project"
                project_files.create_project(project, _RERUN)
                original = _manifest(project)
                installed = []

                def compile_project(*_arguments: object) -> tuple[int, str]:
                    """Record the installed packages and return the next Unity result."""
                    installed.append(_manifest(project)["dependencies"])
                    return (rejected, repaired)[len(installed) - 1]

                with mock.patch.object(modes, "run_logged", side_effect=compile_project):
                    if accepted:
                        modes.verify_exclusivity(Path("Unity.exe"), project, {}, 60, Path(temp) / "out")
                    else:
                        with self.assertRaises(RuntimeError):
                            modes.verify_exclusivity(Path("Unity.exe"), project, {}, 60, Path(temp) / "out")
                self.assertTrue({_FOXGLOVE, _RERUN} <= set(installed[0]))
                for dependencies in installed[1:]:
                    self.assertEqual(original["dependencies"], dependencies)

    def test_exclusivity_runs_only_with_the_rerun_player_build(self) -> None:
        """Editor-only and Foxglove runs do not pay for the two extra compilations."""
        for mode, il2cpp, expected in (
            ("rerun-only", True, 1), ("rerun-only", False, 0), ("foxglove-only", True, 0),
        ):
            with self.subTest(mode=mode, il2cpp=il2cpp), \
                    mock.patch.object(modes, "run_logged", return_value=(0, "")), \
                    mock.patch.object(modes, "_run_editmode_tests", return_value=(Path("results.xml"), {})), \
                    mock.patch.object(modes, "_build_and_capture_player", return_value={}), \
                    mock.patch.object(modes, "verify_exclusivity") as verify:
                result = modes.run_mode(Path("Unity.exe"), Path("project"), mode, il2cpp, 60, Path("out"))
                self.assertEqual(expected, verify.call_count)
                self.assertEqual("PASS" if expected else None, result.get("exclusivity"))

    def test_test_results_fail_closed(self) -> None:
        """Skipped, failed, empty, or missing tests cannot count as a pass."""
        with tempfile.TemporaryDirectory() as temp:
            results = Path(temp) / "results.xml"
            for attributes, marker, accepted in (
                ('total="1" passed="1" failed="0" inconclusive="0" skipped="0"', "Expected", True),
                ('total="1" passed="1" failed="0" inconclusive="0" skipped="0"', "Missing", False),
                ('total="1" passed="0" failed="0" inconclusive="0" skipped="1"', "Expected", False),
                ('total="1" passed="0" failed="1" inconclusive="0" skipped="0"', "Expected", False),
                ('total="0" passed="0" failed="0" inconclusive="0" skipped="0"', "Expected", False),
            ):
                results.write_text(
                    f'<test-run {attributes}><test-case fullname="Suite.Expected" /></test-run>', encoding="utf-8")
                with self.subTest(attributes=attributes, marker=marker):
                    if accepted:
                        self.assertEqual(1, checks.parse_nunit_results(results, (marker,))["passed"])
                    else:
                        with self.assertRaises(RuntimeError):
                            checks.parse_nunit_results(results, (marker,))

    def test_player_recording_requires_the_pinned_rerun_cli(self) -> None:
        """Player RRD verification must fail closed unless the resolved CLI reports the pinned version."""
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

    def test_player_recording_needs_every_expected_value(self) -> None:
        """A Player recording that lacks one expected value is rejected, and entity and value are named."""
        printed = {
            "/telemetry/player/value": (
                "2023-11-14T22:13:20.000000123", "[1.0]",
                "index_name: log_tick", "index_name: log_time", "index_name: source_time"),
            "/world/Arm": ("[[1.0, 2.0, -3.0]]",),
            "/logs/player": ("generated in the player",),
            "/metrics/player": ("[42.0]",),
            "/metrics/asmdef": ("[7.0]",),
            "/world/terun_member": ("[[1.0, 2.0, -3.0]]",),
            "/world/terun": ("[[4.0, 5.0, -6.0]]",),
            "/world/Camera": ("[[255, 216, 255, ", "[image/jpeg]"),
        }
        self.assertEqual(printed, checks.PLAYER_ROWS)
        cases = [(None, None), *((entity, value) for entity, values in printed.items() for value in values)]
        for missing_entity, missing_value in cases:
            def run_cli(_cli: str, _group: str, command: str, *arguments: str) -> subprocess.CompletedProcess[str]:
                """Print the rows of the requested entity without the missing value."""
                entity = arguments[arguments.index("--entity") + 1] if command == "print" else None
                values = [f"entity_path: {entity}", *printed.get(entity, ())]
                if entity == missing_entity and missing_value:
                    values.remove(missing_value)
                return subprocess.CompletedProcess(["rerun"], 0, "\n".join(values), "")
            with self.subTest(entity=missing_entity, value=missing_value), \
                    mock.patch.object(checks, "resolve_rerun_cli", return_value="rerun"), \
                    mock.patch.object(checks, "_run_cli", side_effect=run_cli):
                if missing_entity is None:
                    self.assertEqual(list(printed), checks.verify_player_rrd(Path("player.rrd"))["entities"])
                else:
                    with self.assertRaisesRegex(RuntimeError, re.escape(f"{missing_entity}: {missing_value}")):
                        checks.verify_player_rrd(Path("player.rrd"))

    def test_rerun_workflow_pins_the_cli_and_uploads_nested_evidence(self) -> None:
        """The CI job installs the pinned CLI and its upload globs cover every evidence file the gate writes."""
        workflow = (_REPO_ROOT / ".github/workflows/unity-compile.yml").read_text(encoding="utf-8")
        job = workflow.split("\n  unity_rerun_integration:\n", 1)[1].split("\n  unity_required:\n", 1)[0]
        self.assertIn(f" rerun-sdk=={common.RERUN_CLI_VERSION}", job)
        upload = job.split("uses: actions/upload-artifact@", 1)[1]
        block = upload.split("path: |\n", 1)[1].split("if-no-files-found:", 1)[0]
        patterns = [line.strip() for line in block.splitlines() if line.strip()]
        output = "build/226b/rerun-integration"
        evidence = {
            "summary.json",
            "rerun-only/compile.log",
            "rerun-only/editmode-results.xml",
            "rerun-only/player.log",
            f"rerun-only/{common.CAPTURE_PREFIX}c3/player.rrd",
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


if __name__ == "__main__":
    unittest.main()

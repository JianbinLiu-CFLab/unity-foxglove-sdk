# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Mode matrix and per-mode Unity execution for the per-product integration gate."""

from __future__ import annotations

from dataclasses import dataclass
import json
import os
from pathlib import Path
import tempfile

from Scripts.package.package_catalog import PACKAGES

from .checks import parse_nunit_results, verify_exclusivity_error, verify_player_rrd
from .common import CAPTURE_PREFIX, FOXGLOVE_PACKAGE, REPO_ROOT, RERUN_PACKAGE, run_logged, unity_command, write_json


@dataclass(frozen=True)
class ValidationMode:
    """One product, its temporary project folder code, and its Unity package."""

    name: str
    short_code: str
    package: str


MODES = (
    ValidationMode("foxglove-only", "fo", FOXGLOVE_PACKAGE),
    ValidationMode("rerun-only", "ro", RERUN_PACKAGE),
)

_REQUIRED_TEST_MARKERS = {
    "foxglove-only": ("FoxgloveManagerCapturesBuiltInTransportWithoutRerunPackage",),
    "rerun-only": (
        "RerunOutputSessionWritesAndReleasesRrdWithoutFoxglovePackage",
        "RerunInspectorDiagnosticsTests",
    ),
}


def select_modes(selected: tuple[str, ...] | None) -> tuple[ValidationMode, ...]:
    """Return the requested modes in matrix order, rejecting unknown names."""
    if not selected:
        return MODES
    valid = {mode.name for mode in MODES}
    unknown = [name for name in selected if name not in valid]
    if unknown:
        raise ValueError(f"Unknown validation mode(s): {', '.join(unknown)}")
    return tuple(mode for mode in MODES if mode.name in selected)


def _run_editmode_tests(
    unity: Path, project: Path, mode: str, environment: dict[str, str], timeout: int, output: Path,
) -> tuple[Path, dict[str, object]]:
    """Run the temporary project's EditMode suite and return its results path and summary.

    Camera images need a graphics device, and a skipped test fails the gate.
    """
    tests = output / "editmode-results.xml"
    test_log = output / "editmode.log"
    test_command = [
        str(unity),
        "-batchmode",
        "-runTests",
        "-testPlatform",
        "EditMode",
        "-testResults",
        str(tests),
        "-projectPath",
        str(project),
        "-logFile",
        str(test_log),
    ]
    test_code, _ = run_logged(test_command, test_log, environment, timeout)
    if test_code != 0 or not tests.is_file():
        raise RuntimeError(f"{mode} Unity EditMode tests failed, see {test_log}")
    return tests, parse_nunit_results(tests, required_markers=_REQUIRED_TEST_MARKERS.get(mode, ()))


def _build_and_capture_player(
    unity: Path, project: Path, mode: str, environment: dict[str, str], timeout: int, output: Path,
) -> dict[str, object]:
    """Build the Windows IL2CPP Player and, for Rerun, verify the recording it writes and replays."""
    il2cpp_log = output / "il2cpp.log"
    il2cpp_output = output / "Player" / "RerunValidation.exe"
    environment["RERUN_IL2CPP_OUTPUT"] = str(il2cpp_output)
    capture_dir = None
    if mode == "rerun-only":
        capture_dir = Path(tempfile.mkdtemp(prefix=CAPTURE_PREFIX, dir=output))
        environment["RERUN_CAPTURE_FOLDER"] = str(capture_dir)
    il2cpp_code, _ = run_logged(
        unity_command(unity, project, il2cpp_log, "-executeMethod", "RerunIl2CppValidation.Build"),
        il2cpp_log,
        environment,
        timeout,
    )
    if il2cpp_code != 0 or not il2cpp_output.exists():
        raise RuntimeError(f"{mode} Windows IL2CPP build failed, see {il2cpp_log}")
    result: dict[str, object] = {"il2cpp": "PASS", "il2cpp_log": str(il2cpp_log)}
    if capture_dir is None:
        return result
    player_log = output / "player.log"
    player_code, log_text = run_logged(
        [str(il2cpp_output), "-batchmode", "-logFile", str(player_log)],
        player_log, environment, min(timeout, 120),
    )
    files = list(capture_dir.glob("*.rrd"))
    if (player_code != 0 or "RERUN_PLAYER_CAPTURE_OK" not in log_text
            or len(files) != 1 or files[0].stat().st_size == 0):
        raise RuntimeError(f"Player recording failed, see {player_log}")
    if "RERUN_PLAYER_REPLAY_OK" not in log_text:
        raise RuntimeError(f"The Player did not replay its recording, see {player_log}")
    validation = verify_player_rrd(files[0])
    result["player_capture"] = "PASS"
    result["player_replay"] = "PASS"
    result["player_rrd"] = str(files[0])
    result["player_rrd_validation"] = validation
    return result


def verify_exclusivity(
    unity: Path, project: Path, environment: dict[str, str], timeout: int, output: Path,
) -> str:
    """Add the Foxglove SDK, require the conflict error, and require a clean compile after its removal."""
    manifest = project / "Packages" / "manifest.json"
    original = manifest.read_bytes()
    value = json.loads(original)
    value["dependencies"][FOXGLOVE_PACKAGE] = "file:" + (REPO_ROOT / PACKAGES[FOXGLOVE_PACKAGE].directory).as_posix()
    write_json(manifest, value)
    log = output / "both-installed.log"
    code, text = run_logged(unity_command(unity, project, log), log, environment, timeout)
    if code == 0:
        raise RuntimeError(f"Unity accepted both products in one project, see {log}")
    error = verify_exclusivity_error(text)
    manifest.write_bytes(original)
    log = output / "foxglove-removed.log"
    code, _ = run_logged(unity_command(unity, project, log), log, environment, timeout)
    if code != 0:
        raise RuntimeError(f"The project did not recover after removing {FOXGLOVE_PACKAGE}, see {log}")
    return error


def run_mode(unity: Path, project: Path, mode: str, run_il2cpp: bool, timeout: int, output: Path) -> dict:
    """Execute Unity compile, EditMode tests, and the optional IL2CPP build for one mode."""
    log = output / "compile.log"
    environment = os.environ.copy()
    compile_code, compile_log = run_logged(unity_command(unity, project, log), log, environment, timeout)
    if compile_code != 0 or "will not be loaded due to errors:" in compile_log:
        raise RuntimeError(f"{mode} Unity compile or plugin loading failed, see {log}")
    tests, test_summary = _run_editmode_tests(unity, project, mode, environment, timeout, output)
    result: dict[str, object] = {
        "compile": "PASS",
        "tests": "PASS",
        "test_summary": test_summary,
        "log": str(log),
        "test_results": str(tests),
    }
    if run_il2cpp:
        result.update(_build_and_capture_player(unity, project, mode, environment, timeout, output))
        if mode == "rerun-only":
            result["exclusivity_error"] = verify_exclusivity(unity, project, environment, timeout, output)
            result["exclusivity"] = "PASS"
    return result

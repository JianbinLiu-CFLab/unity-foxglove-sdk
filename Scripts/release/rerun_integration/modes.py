# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Mode matrix and per-mode Unity execution for the Rerun integration gate."""

from __future__ import annotations

from dataclasses import dataclass
import os
from pathlib import Path
import tempfile

from .checks import (
    assert_negative,
    assert_positive_ownership,
    parse_nunit_results,
    verify_player_rrd,
    verify_sensor_rrds,
)
from .common import CAPTURE_PREFIX, MACRO, SAMPLES_PREFIX, run_logged, unity_command
from .project_files import enable_sensor_bridge


@dataclass(frozen=True)
class ValidationMode:
    """One package combination, its temporary project folder code, and its scripting defines."""

    name: str
    short_code: str
    include_sdk: bool
    include_rerun: bool
    include_adapter: bool
    defines: tuple[str, ...] = ()


MODES = (
    ValidationMode("foxglove-only", "fo", True, False, False),
    ValidationMode("rerun-only", "ro", False, True, False),
    ValidationMode("combined-negative", "cn", True, True, True),
    ValidationMode("combined-positive", "cp", True, True, True, (MACRO,)),
)

_EXPECTED_OWNER_PREFIX = {
    "rerun-only": "Packages/dev.unity2rerun.sdk/",
    "foxglove-only": "Packages/dev.unity2foxglove.sdk/",
    "combined-positive": "Packages/dev.unity2foxglove.sdk/",
}

_REQUIRED_TEST_MARKERS = {
    "foxglove-only": ("FoxgloveManagerCapturesBuiltInTransportWithoutRerunPackage",),
    "rerun-only": (
        "RerunOutputSessionWritesAndReleasesRrdWithoutFoxglovePackage",
        "RerunInspectorDiagnosticsTests",
    ),
    "combined-positive": (
        "ManagerRerunOnlyScalarPublishWritesVerifiableRrdAndReleasesHandle",
        "GeneratedEndpointsShareOneCapture",
        "WebSocketDisabledManagerOwnsIngressUntilProviderDisableOrShutdown",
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
    """Run the temporary project's EditMode suite and return its results path and summary."""
    tests = output / "editmode-results.xml"
    test_log = output / "editmode.log"
    test_command = [
        str(unity),
        "-batchmode",
        "-nographics",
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


def run_sensor_playmode(
    unity: Path, project: Path, environment: dict[str, str], timeout: int, output: Path,
) -> dict[str, object]:
    """Require hardware-backed sensor tests and fresh recordings for each sensor scenario."""
    capture = Path(tempfile.mkdtemp(prefix="sensors-", dir=output))
    tests = capture / "playmode-results.xml"
    log = output / "sensor-playmode.log"
    command = [
        str(unity), "-batchmode", "-runTests", "-testPlatform", "PlayMode",
        "-assemblyNames", "Unity.FoxgloveSDK.Rerun.PlayModeTests",
        "-testResults", str(tests), "-projectPath", str(project), "-logFile", str(log),
    ]
    code, _ = run_logged(command, log, dict(environment, RERUN_SENSOR_CAPTURE_DIR=str(capture)), timeout)
    if code != 0 or not tests.is_file():
        raise RuntimeError(f"Unity sensor PlayMode tests failed, see {log}")
    summary = parse_nunit_results(tests, required_markers=(
        "DualOutputSharesOneSensorCapture", "RerunOnlyCapturesWithoutSubscribers",
        "PackedLidarSharesNativeReturns", "SourceDrivenPackedLidarNeedsNoNativeSubscriber",
        "ReplaceOutputUsesScanEndWithoutNativeListener", "ReplaceOutputSharesDeskewedFrameWithNativeListener",
        "UnselectedSensorsStayIdle",
    ))
    recordings = []
    for label, expected_rrd, expected_mcap in (
        ("paired", 1, 1), ("solo", 1, 0), ("packed", 1, 0), ("source", 1, 0),
        ("replace", 1, 0), ("shared", 1, 0), ("idle", 0, 0),
    ):
        folders = list(capture.glob(label + "-*"))
        rrd = list(capture.glob(label + "-*/*.rrd"))
        mcap = list(capture.glob(label + "-*/*.mcap"))
        cdr = list(capture.glob(label + "-*/points.cdr"))
        if (len(folders) != 1 or len(rrd) != expected_rrd or len(mcap) != expected_mcap
                or len(cdr) != expected_mcap or any(item.stat().st_size == 0 for item in rrd + mcap + cdr)):
            raise RuntimeError(f"Unexpected {label} sensor evidence in {capture}")
        recordings.extend(rrd)
    verify_sensor_rrds(recordings)
    return {"sensor_tests": summary, "sensor_test_results": str(tests), "sensor_captures": str(capture)}


def _collect_sample_evidence(evidence: Path) -> dict[str, object]:
    """Require one scalar RRD and two paired RRD/MCAP captures from the combined EditMode run."""
    samples = list(evidence.glob("manager-scalars.*.rrd"))
    pairs = [p for p in evidence.glob(CAPTURE_PREFIX + "*") if list(p.glob("*.rrd")) and list(p.glob("*.mcap"))]
    if len(samples) != 1 or len(pairs) != 2:
        raise RuntimeError(f"Missing scalar or paired capture evidence in {evidence}")
    return {"scalar_rrd": str(samples[0]), "paired_captures": [str(p) for p in pairs]}


def _build_and_capture_player(
    unity: Path, project: Path, mode: str, environment: dict[str, str], timeout: int, output: Path,
) -> dict[str, object]:
    """Build the Windows IL2CPP Player and, for combined-positive, verify its Rerun capture."""
    il2cpp_log = output / "il2cpp.log"
    il2cpp_output = output / "Player" / "RerunValidation.exe"
    environment["RERUN_IL2CPP_OUTPUT"] = str(il2cpp_output)
    capture_dir = None
    if mode == "combined-positive":
        capture_dir = Path(tempfile.mkdtemp(prefix=CAPTURE_PREFIX, dir=output))
        environment["RERUN_CAPTURE_PATH"] = str(capture_dir / "player.rrd")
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
        [str(il2cpp_output), "-batchmode", "-nographics", "-logFile", str(player_log)],
        player_log, environment, min(timeout, 120),
    )
    files = list(capture_dir.glob("*.rrd"))
    if (player_code != 0 or "RERUN_PLAYER_CAPTURE_OK" not in log_text
            or len(files) != 1 or files[0].stat().st_size == 0):
        raise RuntimeError(f"Generated Player capture failed, see {player_log}")
    validation = verify_player_rrd(files[0])
    result["player_capture"] = "PASS"
    result["player_rrd"] = str(files[0])
    result["player_rrd_validation"] = validation
    return result


def run_mode(unity: Path, project: Path, mode: str, run_il2cpp: bool, timeout: int, output: Path) -> dict:
    """Execute Unity compile, PluginImporter ownership, EditMode tests, and optional IL2CPP build for one mode."""
    log = output / "compile.log"
    environment = os.environ.copy()
    expected_prefix = _EXPECTED_OWNER_PREFIX.get(mode, "")
    if expected_prefix:
        environment["RERUN_EXPECTED_OWNER_PREFIX"] = expected_prefix
    else:
        environment.pop("RERUN_EXPECTED_OWNER_PREFIX", None)

    compile_code, compile_log = run_logged(
        unity_command(unity, project, log, "-executeMethod", "RerunIl2CppValidation.VerifySharedPluginOwnership"),
        log,
        environment,
        timeout,
    )
    if mode == "combined-negative":
        mechanism = assert_negative(compile_log, compile_code)
        return {"compile": "PASS_NEGATIVE_CONTROL", "mechanism": mechanism, "log": str(log)}
    if compile_code != 0 or "will not be loaded due to errors:" in compile_log:
        raise RuntimeError(f"{mode} Unity compile or PluginImporter verification failed, see {log}")
    assert_positive_ownership(compile_log, expected_prefix)

    if mode == "combined-positive":
        environment["RERUN_VALIDATION_OUTPUT"] = str(Path(tempfile.mkdtemp(prefix=SAMPLES_PREFIX, dir=output)))
    tests, test_summary = _run_editmode_tests(unity, project, mode, environment, timeout, output)
    result: dict[str, object] = {
        "compile": "PASS",
        "plugin_ownership": "PASS",
        "tests": "PASS",
        "test_summary": test_summary,
        "log": str(log),
        "test_results": str(tests),
    }
    if mode == "combined-positive":
        result.update(_collect_sample_evidence(Path(environment["RERUN_VALIDATION_OUTPUT"])))
    if run_il2cpp:
        result.update(_build_and_capture_player(unity, project, mode, environment, timeout, output))
    if mode == "combined-positive":
        enable_sensor_bridge(project)
        result.update(run_sensor_playmode(unity, project, environment, timeout, output))
    return result

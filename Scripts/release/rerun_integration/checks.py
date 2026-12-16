# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Fail-closed evidence checks for the Unity Rerun integration gate."""

from __future__ import annotations

import datetime as _datetime
import os
from pathlib import Path
import re
import shutil
import subprocess
import sysconfig
import xml.etree.ElementTree as ET

from .common import LOCKED_SHARED_ASSEMBLIES, MACRO, REPO_ROOT, RERUN_CLI_VERSION, dep_gate

PLAYER_ENTITY_PATH = "/telemetry/player/value"
PLAYER_SOURCE_TIME_NS = 1_700_000_000_000_000_123


def has_duplicate_plugin_ownership_failure(log: str) -> bool:
    """Return True when Unity PluginImporter verification flagged every locked shared DLL as duplicate."""
    if "UNITY_SHARED_PLUGIN_OWNERSHIP_RESULT: FAIL" not in log:
        return False
    for target in ("Editor", "StandaloneWindows64"):
        for assembly_name in LOCKED_SHARED_ASSEMBLIES:
            prefix = f"DUPLICATE_ACTIVE_SHARED_PLUGIN[{target}]: {assembly_name}.dll -> "
            matching = [line for line in log.splitlines() if prefix in line]
            if not matching:
                return False
            if not any(
                "Packages/dev.unity2foxglove.sdk/" in line and "Packages/dev.unity2rerun.sdk/" in line
                for line in matching
            ):
                return False
    return True


def assert_negative(log: str, exit_code: int) -> str:
    """Assert that combined mode without the Route A define fails closed on shared duplicate assemblies."""
    markers = (
        "CS1704",
        "same simple name",
        "already been imported",
        "Multiple precompiled assemblies",
        "duplicate assembly",
    )
    lowered = log.lower()
    has_duplicate_marker = any(marker.lower() in lowered for marker in markers)
    has_shared_assembly = any(name.lower() in lowered for name in LOCKED_SHARED_ASSEMBLIES)
    if exit_code != 0 and has_duplicate_marker and has_shared_assembly:
        return "unity_compile_collision"
    if exit_code != 0 and has_duplicate_plugin_ownership_failure(log):
        return "unity_plugin_importer_duplicate_active"
    raise RuntimeError(
        "Combined mode without the external-dependency define did not fail closed on locked shared duplicate assemblies"
    )


def assert_positive_ownership(log: str, expected_prefix: str) -> None:
    """Assert Unity PluginImporter reports exactly one active owner matching expected_prefix for all shared DLLs."""
    if "UNITY_SHARED_PLUGIN_OWNERSHIP_RESULT: PASS" not in log:
        raise RuntimeError("Unity PluginImporter shared-ownership check did not report PASS")
    for target in ("Editor", "StandaloneWindows64"):
        for assembly_name in LOCKED_SHARED_ASSEMBLIES:
            marker = f"UNITY_PLUGIN_OWNER[{target}] {assembly_name}.dll count=1 paths={expected_prefix}"
            if marker not in log:
                raise RuntimeError(f"Missing expected Unity PluginImporter ownership line: {marker}")


def parse_nunit_results(results_path: Path, required_markers: tuple[str, ...] = ()) -> dict[str, object]:
    """Parse Unity NUnit XML results and fail closed on zero or non-passing cases."""
    tree = ET.parse(results_path)
    root = tree.getroot()
    total = int(root.attrib.get("total", "0"))
    passed = int(root.attrib.get("passed", "0"))
    failed = int(root.attrib.get("failed", "0"))
    inconclusive = int(root.attrib.get("inconclusive", "0"))
    skipped = int(root.attrib.get("skipped", "0"))
    cases = [elem.attrib.get("fullname", elem.attrib.get("name", "")) for elem in root.iter("test-case")]
    if total <= 0 or failed != 0 or inconclusive != 0 or skipped != 0 or passed != total:
        raise RuntimeError(
            f"Unexpected Unity test summary in {results_path}: "
            f"total={total}, passed={passed}, failed={failed}, inconclusive={inconclusive}, skipped={skipped}"
        )
    for marker in required_markers:
        if not any(marker in name for name in cases):
            raise RuntimeError(f"Expected test marker {marker!r} did not run in {results_path}: {cases}")
    return {
        "total": total,
        "passed": passed,
        "failed": failed,
        "inconclusive": inconclusive,
        "skipped": skipped,
        "cases": cases,
    }


def _run_cli(cli: str, *arguments: str, timeout: int = 120) -> subprocess.CompletedProcess[str]:
    """Run one Rerun CLI command and capture its decoded output."""
    return subprocess.run(
        [cli, *arguments],
        cwd=REPO_ROOT,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        timeout=timeout,
        check=False,
    )


def resolve_rerun_cli() -> str:
    """Return the Rerun CLI pinned for RRD verification, failing closed on any other version."""
    scripts = Path(sysconfig.get_path("scripts"))
    bundled = next((scripts / name for name in ("rerun.exe", "rerun") if (scripts / name).is_file()), None)
    cli = os.environ.get("RERUN_CLI") or (str(bundled) if bundled else None) or shutil.which("rerun")
    if not cli:
        raise RuntimeError(f"Rerun CLI {RERUN_CLI_VERSION} is required to verify the IL2CPP Player recording")
    version = _run_cli(cli, "--version", timeout=60)
    reported = (version.stdout + version.stderr).strip()
    if version.returncode != 0 or not re.match(rf"rerun-cli {re.escape(RERUN_CLI_VERSION)}(?![\w.])", reported):
        first_line = reported.splitlines()[0] if reported else "no version output"
        raise RuntimeError(f"Rerun CLI {cli} reported {first_line!r}; expected rerun-cli {RERUN_CLI_VERSION}")
    return cli


def verify_sensor_rrds(paths: list[Path]) -> None:
    """Check both graphics captures with the same pinned CLI used by the Player gate."""
    cli = resolve_rerun_cli()
    for path in paths:
        verified = _run_cli(cli, "rrd", "verify", str(path))
        if verified.returncode != 0:
            raise RuntimeError(f"Invalid sensor recording {path}: " + (verified.stdout + verified.stderr).strip())


def verify_player_rrd(path: Path) -> dict[str, object]:
    """Verify the Player recording format and the expected scalar timelines."""
    cli = resolve_rerun_cli()
    verify = _run_cli(cli, "rrd", "verify", str(path))
    if verify.returncode != 0:
        raise RuntimeError(
            "Rerun CLI rejected the IL2CPP Player recording: "
            + (verify.stdout + verify.stderr).strip())
    printed = _run_cli(cli, "rrd", "print", "-vvv", "--entity", PLAYER_ENTITY_PATH, str(path))
    if printed.returncode != 0:
        raise RuntimeError(
            "Rerun CLI could not decode the IL2CPP Player recording: "
            + (printed.stdout + printed.stderr).strip())
    text = (printed.stdout or "") + (printed.stderr or "")
    seconds, nanos = divmod(PLAYER_SOURCE_TIME_NS, 1_000_000_000)
    expected_time = (
        _datetime.datetime.fromtimestamp(seconds, _datetime.timezone.utc)
        .strftime("%Y-%m-%dT%H:%M:%S.")
        + f"{nanos:09d}"
    )
    required = (
        f"entity_path: {PLAYER_ENTITY_PATH}",
        expected_time,
        "[1.0]",
    )
    missing = [marker for marker in required if marker not in text]
    if not re.search(r"row_[^\r\n]*\s0\s+[^\r\n]*\[1(?:\.0)?\]", text):
        missing.append("log_tick=0")
    if missing:
        raise RuntimeError(
            "IL2CPP Player RRD did not contain the expected scalar/timeline data: "
            + ", ".join(missing))
    return {
        "format": "PASS",
        "entity_path": PLAYER_ENTITY_PATH,
        "source_time_ns": PLAYER_SOURCE_TIME_NS,
        "log_tick": 0,
        "scalar": 1.0,
        "cli": cli,
        "cli_version": RERUN_CLI_VERSION,
    }


def validate_three_package_dependency_gates(rerun_sdk: Path, strict_commit: bool) -> str:
    """Verify Route A dependency identity, commit pin, and 3-package owner activation before Unity."""
    actual_commit = dep_gate.validate_rerun_checkout_commit(rerun_sdk, strict=strict_commit)
    roots = {
        "foxglove": REPO_ROOT / "Packages" / "dev.unity2foxglove.sdk",
        "rerun": rerun_sdk / "Packages" / "dev.unity2rerun.sdk",
        "rerun_adapter": REPO_ROOT / "Packages" / "dev.unity2foxglove.rerun",
    }
    dep_gate.validate_dependency_consistency({"foxglove": roots["foxglove"], "rerun": roots["rerun"]})
    dep_gate.validate_required_assembly_owners(roots, expected_owner="foxglove", defines=(MACRO,))
    try:
        dep_gate.validate_required_assembly_owners(roots, expected_owner="foxglove", defines=())
    except AssertionError as exc:
        missing = [name for name in LOCKED_SHARED_ASSEMBLIES if name not in str(exc)]
        if missing:
            raise RuntimeError(
                f"Negative Route A metadata gate did not report all locked shared assemblies: {missing}"
            ) from exc
    else:
        raise RuntimeError("Negative Route A metadata gate unexpectedly passed without external-dependency define")
    return actual_commit

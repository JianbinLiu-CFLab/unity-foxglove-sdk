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

from .common import FOXGLOVE_PACKAGE, REPO_ROOT, RERUN_CLI_VERSION, RERUN_PACKAGE

PLAYER_ENTITY_PATH = "/telemetry/player/value"
PLAYER_SOURCE_TIME_NS = 1_700_000_000_000_000_123
PLAYER_TIMELINES = ("log_tick", "log_time", "source_time")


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


def verify_exclusivity_error(log_text: str) -> str:
    """Require the package conflict message as the only compiler error and return it."""
    errors = sorted(set(re.findall(r"error CS\d+: .*", log_text)))
    expected = ("error CS1029:", FOXGLOVE_PACKAGE, RERUN_PACKAGE, "cannot be installed in the same project")
    if len(errors) != 1 or any(part not in errors[0] for part in expected):
        raise RuntimeError(f"Expected only the package conflict error, found: {errors}")
    return errors[0]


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
        *(f"index_name: {name}" for name in PLAYER_TIMELINES),
    )
    missing = [marker for marker in required if marker not in text]
    if missing:
        raise RuntimeError(
            "IL2CPP Player RRD did not contain the expected scalar/timeline data: "
            + ", ".join(missing))
    return {
        "format": "PASS",
        "entity_path": PLAYER_ENTITY_PATH,
        "source_time_ns": PLAYER_SOURCE_TIME_NS,
        "timelines": list(PLAYER_TIMELINES),
        "scalar": 1.0,
        "cli": cli,
        "cli_version": RERUN_CLI_VERSION,
    }

# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Shared constants and process helpers for the Unity Rerun integration gate."""

from __future__ import annotations

import json
from pathlib import Path
import subprocess

from Scripts.release.regression_checks.test_release_tooling import (
    rerun_dependency_uniqueness_tests as dep_gate,
)

REPO_ROOT = Path(__file__).resolve().parents[3]
DEFAULT_UNITY = Path(r"C:\Program Files\Unity\Hub\Editor\6000.3.14f1\Editor\Unity.exe")
MACRO = "UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS"
RERUN_COMMIT = dep_gate.load_dependency_lock()["rerun_repository"]["commit"]
LOCKED_SHARED_ASSEMBLIES = tuple(
    entry["assembly_name"] for entry in dep_gate.load_dependency_lock()["shared_assemblies"]
)
RERUN_CLI_VERSION = "0.31.4"
SAMPLES_PREFIX = "samples-"
CAPTURE_PREFIX = "capture-"

STANDARD_UNITY_MODULES = {
    "com.unity.burst": "1.8.29",
    "com.unity.collections": "2.6.5",
    "com.unity.test-framework": "1.6.0",
    "com.unity.ugui": "2.0.0",
    "com.unity.modules.imageconversion": "1.0.0",
    "com.unity.modules.imgui": "1.0.0",
    "com.unity.modules.jsonserialize": "1.0.0",
    "com.unity.modules.physics": "1.0.0",
    "com.unity.modules.ui": "1.0.0",
    "com.unity.modules.uielements": "1.0.0",
    "com.unity.modules.unitywebrequest": "1.0.0",
}


def write_json(path: Path, value: dict) -> None:
    """Write a formatted JSON object with UTF-8 encoding."""
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, indent=2) + "\n", encoding="utf-8")


def run_logged(command: list[str], log: Path, environment: dict[str, str], timeout: int) -> tuple[int, str]:
    """Execute one Unity subprocess and return its exit code and combined log text."""
    log.parent.mkdir(parents=True, exist_ok=True)
    with log.open("w", encoding="utf-8") as stream:
        result = subprocess.run(
            command,
            cwd=REPO_ROOT,
            env=environment,
            stdout=stream,
            stderr=subprocess.STDOUT,
            timeout=timeout,
            check=False,
        )
    return result.returncode, log.read_text(encoding="utf-8", errors="replace")


def unity_command(unity: Path, project: Path, log: Path, *extra: str) -> list[str]:
    """Build a batchmode Unity Editor invocation targeting StandaloneWindows64."""
    return [
        str(unity),
        "-batchmode",
        "-nographics",
        "-quit",
        "-buildTarget",
        "StandaloneWindows64",
        "-projectPath",
        str(project),
        "-logFile",
        str(log),
        *extra,
    ]

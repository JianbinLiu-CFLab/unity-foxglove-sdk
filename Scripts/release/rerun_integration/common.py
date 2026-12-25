# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Shared constants and process helpers for the per-product Unity integration gate."""

from __future__ import annotations

import json
from pathlib import Path
import subprocess

REPO_ROOT = Path(__file__).resolve().parents[3]
DEFAULT_UNITY = Path(r"C:\Program Files\Unity\Hub\Editor\6000.3.14f1\Editor\Unity.exe")
RERUN_CLI_VERSION = "0.31.4"
CAPTURE_PREFIX = "capture-"

FOXGLOVE_PACKAGE = "dev.unity2foxglove.sdk"
RERUN_PACKAGE = "dev.unity2foxglove.rerun"

# Only what a new Unity project already contains: a missing package dependency must fail here.
STANDARD_UNITY_PACKAGES = {
    "com.unity.inputsystem": "1.19.0",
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
LIVE_TRANSPORT_PACKAGES = {
    "com.cysharp.yetanotherhttphandler.dependencies": (
        "https://github.com/Cysharp/YetAnotherHttpHandler.git?path=src/YetAnotherHttpHandler.Dependencies#1.11.5"),
    "com.cysharp.yetanotherhttphandler": (
        "https://github.com/Cysharp/YetAnotherHttpHandler.git?path=src/YetAnotherHttpHandler#1.11.5"),
}
LIVE_TRANSPORT_REGISTRY = {
    "name": "Unity NuGet",
    "url": "https://unitynuget-registry.openupm.com",
    "scopes": ["org.nuget"],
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

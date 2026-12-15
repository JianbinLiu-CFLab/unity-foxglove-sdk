#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Run the four Unity package combinations required by the Rerun adapter."""

from __future__ import annotations

import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(errors="replace")

REPO_ROOT = Path(__file__).resolve().parents[2]
if str(REPO_ROOT) not in sys.path:
    sys.path.insert(0, str(REPO_ROOT))

from Scripts.release.rerun_integration.checks import validate_three_package_dependency_gates  # noqa: E402
from Scripts.release.rerun_integration.common import DEFAULT_UNITY, RERUN_COMMIT, write_json  # noqa: E402
from Scripts.release.rerun_integration.modes import run_mode, select_modes  # noqa: E402
from Scripts.release.rerun_integration.project_files import create_project  # noqa: E402


def run(
    unity: Path,
    rerun_sdk: Path,
    output: Path,
    timeout: int,
    il2cpp: str,
    allow_unlocked_rerun_checkout: bool = False,
    selected_modes: tuple[str, ...] | None = None,
) -> int:
    """Run the selected Unity package combinations and emit a machine-readable summary."""
    unity = unity.resolve()
    rerun_sdk = rerun_sdk.resolve()
    output = output.resolve()
    if not unity.is_file():
        raise RuntimeError(f"Unity executable not found: {unity}")
    if not (rerun_sdk / "Packages" / "dev.unity2rerun.sdk" / "package.json").is_file():
        raise RuntimeError(f"Rerun SDK package not found: {rerun_sdk}")
    actual_commit = validate_three_package_dependency_gates(
        rerun_sdk,
        strict_commit=not allow_unlocked_rerun_checkout,
    )
    output.mkdir(parents=True, exist_ok=True)
    modes = select_modes(selected_modes)
    results = {}
    workspace_root = Path(tempfile.mkdtemp(prefix="u2f-rr-"))
    try:
        for mode in modes:
            project = workspace_root / mode.short_code
            create_project(
                unity, project, rerun_sdk, mode.name,
                mode.include_sdk, mode.include_rerun, mode.include_adapter, mode.defines)
            results[mode.name] = run_mode(
                unity, project, mode.name, il2cpp in ("all", mode.name), timeout, output / mode.name)
            shutil.rmtree(project, ignore_errors=True)
    finally:
        shutil.rmtree(workspace_root, ignore_errors=True)
    write_json(
        output / "summary.json",
        {
            "locked_rerun_sdk": RERUN_COMMIT,
            "actual_rerun_sdk": actual_commit,
            "modes": results,
        },
    )
    print(json.dumps(results, indent=2))
    return 0


def main(argv: list[str] | None = None) -> int:
    """CLI entry point for the Unity Rerun adapter integration matrix."""
    parser = argparse.ArgumentParser()
    parser.add_argument("--unity", type=Path, default=DEFAULT_UNITY)
    parser.add_argument("--rerun-sdk-path", type=Path, required=True)
    parser.add_argument("--output", type=Path, default=REPO_ROOT / "build" / "226b" / "rerun-integration")
    parser.add_argument("--timeout-seconds", type=int, default=3600)
    parser.add_argument("--il2cpp", choices=("none", "combined-positive", "all"), default="all")
    parser.add_argument("--skip-il2cpp", dest="il2cpp", action="store_const", const="none")
    parser.add_argument("--allow-unlocked-rerun-checkout", action="store_true")
    parser.add_argument("--modes", default="")
    args = parser.parse_args(argv)
    selected_modes = tuple(item.strip() for item in args.modes.split(",") if item.strip()) or None
    try:
        return run(
            args.unity,
            args.rerun_sdk_path,
            args.output,
            args.timeout_seconds,
            args.il2cpp,
            allow_unlocked_rerun_checkout=args.allow_unlocked_rerun_checkout,
            selected_modes=selected_modes,
        )
    except (AssertionError, OSError, RuntimeError, subprocess.TimeoutExpired, ValueError) as exc:
        print(f"RERUN_INTEGRATION_FAIL: {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())

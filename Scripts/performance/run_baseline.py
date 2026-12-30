#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Run Phase 35 performance baseline scenarios through the .NET performance project.
# Usage: python Scripts/performance/run_baseline.py --quick
# Inputs: --quick or --full, optional --output directory.
# Outputs: Writes performance JSON results under build/performance/ by default.

"""Phase 35 performance baseline runner.

Usage:
  python Scripts/performance/run_baseline.py --quick
  python Scripts/performance/run_baseline.py --full
  python Scripts/performance/run_baseline.py --quick --output build/performance/
"""

from __future__ import annotations

import argparse
import json
import math
import os
import signal
import shutil
import subprocess
import sys

# Number of parent directories between this file and the repository root.
REPO_ROOT_PARENT_DEPTH = 3

# Process exit codes returned by this script.
EXIT_SUCCESS = 0
EXIT_FAILURE = 1

# Binary GiB conversion used for conservative disk-space checks.
BYTES_PER_GIB = 1024 * 1024 * 1024

# Decimal GB conversion used only for human-readable budget output.
BYTES_PER_DECIMAL_GB = 1_000_000_000.0

# Minimum free space warnings by benchmark mode.
QUICK_MODE_MIN_FREE_GIB = 1
FULL_MODE_MIN_FREE_GIB = 5

# Secondary hard floor for full mode. The primary abort is the projected output
# budget check below; this guard catches extremely low free-space cases first.
FULL_MODE_HARD_FLOOR_BYTES = 500_000_000

# Safety margin applied to the estimated full-mode output budget.
FULL_MODE_SAFETY_MULTIPLIER = 1.2

# Default metric value used when an older JSON summary omits an optional metric.
MISSING_METRIC_DEFAULT = 0

# The sorted result list puts the latest timestamped JSON first.
LATEST_RESULT_INDEX = 0
DEFAULT_QUICK_TIMEOUT_MINUTES = 30
DEFAULT_FULL_TIMEOUT_MINUTES = 180
SECONDS_PER_MINUTE = 60
EXIT_TIMEOUT = 124

REPO_ROOT = os.path.abspath(__file__)
for _ in range(REPO_ROOT_PARENT_DEPTH):
    REPO_ROOT = os.path.dirname(REPO_ROOT)
PROJECT = "Packages/backends/dev.terun.foxglove/Tests/Performance/FoxgloveSdk.Performance.csproj"
OUTPUT_DIR_DEFAULT = "build/performance"
RESULT_FILE_PREFIX = "phase35_performance"

# Estimated data bounds for full-mode disk-space budget checks.
FULL_MODE_ESTIMATED_BYTES = 2_000_000_000  # ~2 GB approximate upper bound for 50 topics x 50K msg


def _result_snapshot(output_dir: str) -> dict[str, tuple[int, int]]:
    """Capture identities of existing performance summaries."""
    result: dict[str, tuple[int, int]] = {}
    for name in os.listdir(output_dir):
        if not name.startswith(RESULT_FILE_PREFIX) or not name.endswith(".json"):
            continue
        stat = os.stat(os.path.join(output_dir, name))
        result[name] = (stat.st_mtime_ns, stat.st_size)
    return result


def _terminate_owned_process(process: subprocess.Popen) -> None:
    """Terminate the complete process tree owned by one benchmark run."""
    if os.name == "nt":
        try:
            subprocess.run(
                ["taskkill", "/PID", str(process.pid), "/T", "/F"],
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
                check=False,
            )
        except OSError:
            process.kill()
    else:
        try:
            os.killpg(process.pid, signal.SIGKILL)
        except ProcessLookupError:
            pass
        except OSError:
            process.kill()
    try:
        process.wait(timeout=10)
    except subprocess.TimeoutExpired:
        process.kill()
        process.wait()


def _run_owned(
    cmd: list[str],
    *,
    cwd: str,
    env: dict[str, str],
    timeout: int | None,
) -> subprocess.CompletedProcess:
    """Run dotnet in an owned process tree and preserve timeout semantics."""
    popen_kwargs: dict[str, object] = {}
    if os.name == "nt":
        popen_kwargs["creationflags"] = getattr(
            subprocess,
            "CREATE_NEW_PROCESS_GROUP",
            0x00000200,
        )
    else:
        popen_kwargs["start_new_session"] = True
    process = subprocess.Popen(
        cmd,
        cwd=cwd,
        env=env,
        **popen_kwargs,
    )
    try:
        returncode = process.wait(timeout=timeout)
    except subprocess.TimeoutExpired:
        _terminate_owned_process(process)
        raise
    return subprocess.CompletedProcess(cmd, returncode)


def _resolve_output(args_output: str | None) -> str:
    """Resolve the output directory from an optional CLI value."""
    if args_output:
        return args_output if os.path.isabs(args_output) else os.path.join(REPO_ROOT, args_output)
    return os.path.join(REPO_ROOT, OUTPUT_DIR_DEFAULT)


def _free_disk_bytes(path: str) -> int:
    """Return free bytes on the filesystem that contains the given path."""
    usage = shutil.disk_usage(path)
    return usage.free


def _setup_nuget_cache() -> dict[str, str]:
    """Reuse the user-level NuGet package cache when the environment has no cache set."""
    env = os.environ.copy()
    if "NUGET_PACKAGES" not in env:
        user_nuget = os.path.join(os.path.expanduser("~"), ".nuget", "packages")
        if os.path.isdir(user_nuget):
            env["NUGET_PACKAGES"] = user_nuget
            print(f"[perf-baseline] NuGet cache set to: {user_nuget}")
    return env


def main() -> int:
    """Run the selected performance baseline mode and print a compact summary."""
    parser = argparse.ArgumentParser(description="Phase 35 performance baseline runner")
    parser.add_argument("--quick", action="store_true", help="Quick mode (~1 minute)")
    parser.add_argument("--full", action="store_true", help="Full mode (release candidate)")
    parser.add_argument("--output", type=str, default=None, help="Output directory for JSON results")
    parser.add_argument("--thresholds", type=str, default=None, help="Threshold JSON path forwarded to the .NET harness")
    parser.add_argument(
        "--timeout-minutes",
        type=int,
        default=None,
        help="Maximum dotnet runtime before failing. Defaults are mode-specific; use 0 to disable.",
    )
    args = parser.parse_args()

    mode = "full" if args.full else "quick"
    default_timeout = DEFAULT_FULL_TIMEOUT_MINUTES if mode == "full" else DEFAULT_QUICK_TIMEOUT_MINUTES
    timeout_minutes = default_timeout if args.timeout_minutes is None else args.timeout_minutes
    timeout_seconds = timeout_minutes * SECONDS_PER_MINUTE if timeout_minutes > 0 else None
    output_dir = _resolve_output(args.output)
    os.makedirs(output_dir, exist_ok=True)

    # Disk space check
    free = _free_disk_bytes(output_dir)
    warn_gib = QUICK_MODE_MIN_FREE_GIB if mode == "quick" else FULL_MODE_MIN_FREE_GIB
    if free < warn_gib * BYTES_PER_GIB:
        print(f"[perf-baseline] WARNING: less than {warn_gib} GiB free on drive for {output_dir}")
        if mode == "full" and free < FULL_MODE_HARD_FLOOR_BYTES:
            print("[perf-baseline] ABORT: insufficient disk space for full mode.")
            return EXIT_FAILURE

    # Full mode budget estimate
    if mode == "full":
        print(f"[perf-baseline] Full mode estimated output budget: ~{FULL_MODE_ESTIMATED_BYTES / BYTES_PER_DECIMAL_GB:.1f} GB")
        if free < FULL_MODE_ESTIMATED_BYTES * FULL_MODE_SAFETY_MULTIPLIER:
            print("[perf-baseline] ABORT: projected output exceeds available disk space.")
            return EXIT_FAILURE

    # Build + run
    env = _setup_nuget_cache()
    cmd = [
        "dotnet", "run",
        "--project", os.path.join(REPO_ROOT, PROJECT),
        "--", f"--{mode}", "--output", output_dir, "--result-prefix", RESULT_FILE_PREFIX
    ]
    if args.thresholds:
        cmd.extend(["--thresholds", args.thresholds])
    print(f"[perf-baseline] Running: {' '.join(cmd)}")
    before_results = _result_snapshot(output_dir)

    try:
        result = _run_owned(
            cmd,
            cwd=REPO_ROOT,
            env=env,
            timeout=timeout_seconds,
        )
    except subprocess.TimeoutExpired:
        print(f"[perf-baseline] dotnet process timed out after {timeout_minutes} minute(s)")
        return EXIT_TIMEOUT
    if result.returncode != EXIT_SUCCESS:
        print(f"[perf-baseline] dotnet process exited with code {result.returncode}")
        return result.returncode

    # Find and print summary from the latest JSON
    after_results = _result_snapshot(output_dir)
    jsons = [
        name for name, identity in after_results.items()
        if before_results.get(name) != identity
    ]
    if not jsons:
        print("[perf-baseline] No result JSON produced by this run.")
        return EXIT_FAILURE

    jsons.sort(
        key=lambda name: (after_results[name][0], name),
        reverse=True,
    )
    result_path = os.path.join(output_dir, jsons[LATEST_RESULT_INDEX])
    try:
        with open(result_path, "r", encoding="utf-8") as f:
            data = json.load(f)
    except json.JSONDecodeError as exc:
        print(f"[perf-baseline] malformed result JSON: {result_path}: {exc}")
        return EXIT_FAILURE

    scenarios = data.get("scenarios") if isinstance(data, dict) else None
    if not isinstance(scenarios, list) or not scenarios:
        print("[perf-baseline] No scenarios produced in result JSON.")
        return EXIT_FAILURE

    def validate_metric_record(record, label):
        """Validate one scenario or component record and return an error string."""
        def finite_metric(value):
            """Return whether a report metric is finite without overflowing."""
            if isinstance(value, bool) or not isinstance(value, (int, float)):
                return False
            try:
                return math.isfinite(value)
            except OverflowError:
                return False

        if not isinstance(record, dict):
            return f"{label}: expected an object"
        if "passed" in record and type(record["passed"]) is not bool:
            return f"{label}: passed must be boolean"
        optional_numeric_fields = {"queryStartTimeNs", "queryEndTimeNs"}
        numeric_fields = (
            "warmupMessageCount", "messageCount", "elapsedMs", "elapsedSeconds", "messagesPerSecond", "bytesPerSecond", "publishBytesPerSecond", "egressBytes",
            "allocatedBytesPerMessage", "allocatedBytesTotal", "allocatedBytesCurrentThread",
            "gen0Collections", "gen1Collections", "gen2Collections", "outputBytes",
            "acceptedBytes", "droppedBytes", "queuedBytesHighWater", "dropRatio", "clientCount",
            "droppedDataFrames", "droppedDataFramesSnapshot",
            "sizeBytes", "queuedBytes", "channelCount", "schemaCount", "selectedChannelCount",
            "selectedTopicCount", "returnedMessageCount", "backfillHitCount", "fixtureBytes",
            "queryStartTimeNs", "queryEndTimeNs",
        )
        for metric in numeric_fields:
            if metric not in record:
                continue
            value = record[metric]
            if value is None and metric in optional_numeric_fields:
                continue
            if not finite_metric(value):
                return f"{label}: {metric} must be finite numeric"
        if "dropRatio" in record and not 0 <= record["dropRatio"] <= 1:
            return f"{label}: dropRatio must be between 0 and 1"
        for metric in ("warmupMessageCount", "messageCount", "elapsedMs", "elapsedSeconds", "messagesPerSecond", "bytesPerSecond", "publishBytesPerSecond", "egressBytes", "allocatedBytesPerMessage", "allocatedBytesTotal", "allocatedBytesCurrentThread", "outputBytes", "acceptedBytes", "droppedBytes", "queuedBytesHighWater", "clientCount", "droppedDataFrames", "droppedDataFramesSnapshot", "gen0Collections", "gen1Collections", "gen2Collections", "sizeBytes", "queuedBytes", "channelCount", "schemaCount", "selectedChannelCount", "selectedTopicCount", "returnedMessageCount", "backfillHitCount", "fixtureBytes", "queryStartTimeNs", "queryEndTimeNs"):
            if metric not in record or (record[metric] is None and metric in optional_numeric_fields):
                continue
            if record[metric] < 0:
                return f"{label}: {metric} must be non-negative"
        for metric in ("warmupMessageCount", "messageCount", "elapsedMs", "egressBytes", "allocatedBytesTotal", "allocatedBytesCurrentThread", "gen0Collections", "gen1Collections", "gen2Collections", "outputBytes", "acceptedBytes", "droppedBytes", "queuedBytesHighWater", "clientCount", "droppedDataFrames", "droppedDataFramesSnapshot", "sizeBytes", "queuedBytes", "channelCount", "schemaCount", "selectedChannelCount", "selectedTopicCount", "returnedMessageCount", "backfillHitCount", "fixtureBytes", "queryStartTimeNs", "queryEndTimeNs"):
            if metric not in record or (record[metric] is None and metric in optional_numeric_fields):
                continue
            if type(record[metric]) is not int:
                return f"{label}: {metric} must be an integer"
        if "sizeBytes" in record and record["sizeBytes"] <= 0:
            return f"{label}: sizeBytes must be positive"
        if "controlDequeuedFirst" in record and type(record["controlDequeuedFirst"]) is not bool:
            return f"{label}: controlDequeuedFirst must be boolean"
        components = record.get("components", [])
        if components is not None:
            if not isinstance(components, list):
                return f"{label}: components must be a list"
            for component_index, component in enumerate(components):
                error = validate_metric_record(component, f"{label}.components[{component_index}]")
                if error:
                    return error
        frames = record.get("frameEvidence", [])
        if frames is not None:
            if not isinstance(frames, list):
                return f"{label}: frameEvidence must be a list"
            for frame_index, frame in enumerate(frames):
                error = validate_metric_record(frame, f"{label}.frameEvidence[{frame_index}]")
                if error:
                    return error
        return None

    all_passed = True
    for index, s in enumerate(scenarios):
        validation_error = validate_metric_record(s, f"scenario[{index}]")
        if validation_error:
            print(f"[perf-baseline] invalid scenario: {validation_error}")
            return EXIT_FAILURE
        status = "PASS" if s.get("passed") else "FAIL"
        name = s.get("name", "?")
        msg = s.get("messageCount", MISSING_METRIC_DEFAULT)
        elapsed = s.get("elapsedMs", MISSING_METRIC_DEFAULT)
        tp = s.get("messagesPerSecond", MISSING_METRIC_DEFAULT)
        bpm = s.get("allocatedBytesPerMessage", MISSING_METRIC_DEFAULT)
        print(f"[{status}] {name} - {msg} msgs, {elapsed}ms, {tp:.0f} msg/s, {bpm:.1f} B/msg")
        if not s.get("passed"):
            all_passed = False

    if all_passed:
        print("Performance baseline complete")
        print("Result: PASS")
        return EXIT_SUCCESS
    else:
        print("Result: FAIL (see above)")
        return EXIT_FAILURE


if __name__ == "__main__":
    sys.exit(main())

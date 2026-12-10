# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Run or re-score the opt-in Plan 222 Unity scene readiness experiment."""

import argparse
import hashlib
import json
import os
import platform
import shutil
import subprocess
import sys
import uuid
from pathlib import Path
from xml.etree import ElementTree

from replay_pose_readiness_metrics import summarize


ROOT = Path(__file__).resolve().parents[3]
PROJECT = ROOT / "Unity2Foxglove"
TEST_ROOT = PROJECT / "Assets/Tests/PlayMode"
FIXTURE_DIR = TEST_ROOT / "Fixtures/ReplayPose"
EVIDENCE_ROOT = ROOT / "build/plan222/readiness"
UNITY = Path(r"C:\Program Files\Unity\Hub\Editor\6000.3.14f1\Editor\Unity.exe")
TEST = "Unity2Foxglove.Tests.PlayMode.ReplayPoseReadinessExperimentTests.MeasurePostSeekReadiness"
FIXTURE_SHA256 = "b3fbf6fd4b510e89b22a17ae6d005c450ac3afba73b8c11f806361adfc99e173"
REFERENCE_SHA256 = "708734e3758e31b3671b430a6ea5e49cf1929efc0ab394ede8a2d99ad5d809f3"

if str(ROOT) not in sys.path:
    sys.path.insert(0, str(ROOT))


def digest(path: Path) -> str:
    """Compute the SHA-256 of one input."""
    return hashlib.sha256(path.read_bytes()).hexdigest()


def write_json(path: Path, value: dict) -> None:
    """Write an inspectable evidence artifact."""
    path.write_text(json.dumps(value, indent=2, allow_nan=False) + "\n", encoding="utf-8")


def read_reference(directory: Path) -> dict:
    """Require the pinned MCAP and independently authored pose table."""
    if digest(directory / "seek.mcap.bytes") != FIXTURE_SHA256:
        raise ValueError("Expected the Plan 215 MCAP SHA-256.")
    table = directory / "seek.expected.json"
    if digest(table) != REFERENCE_SHA256:
        raise ValueError("Expected the Plan 215 reference table SHA-256.")
    return json.loads(table.read_text(encoding="utf-8-sig"))


def build_command(unity: Path, mode: str, output: Path) -> list[str]:
    """Select the Editor, batch PlayMode, or IL2CPP test player workflow."""
    command = [str(unity), "-projectPath", str(PROJECT), "-runTests", "-testFilter", TEST,
               "-testResults", str(output / "results.xml"), "-logFile", str(output / "Unity.log")]
    if mode != "editor":
        command.extend(["-batchmode", "-nographics"])
    if mode == "il2cpp":
        settings = output / "test-settings.json"
        write_json(settings, {"scriptingBackend": "IL2CPP"})
        command.extend(["-buildTarget", "StandaloneWindows64", "-standaloneBuildSubtarget", "Server",
                        "-testPlatform", "StandaloneWindows64", "-testSettingsFile", str(settings),
                        "-buildPlayerPath", str(output / "player")])
    else:
        command.extend(["-testPlatform", "PlayMode"])
    return command


def prepare(args: argparse.Namespace, output: Path) -> dict:
    """Stage immutable inputs and record the exact command before launching anything."""
    read_reference(FIXTURE_DIR)
    (output / "fixture").mkdir()
    for name in ("seek.mcap.bytes", "seek.expected.json"):
        shutil.copyfile(FIXTURE_DIR / name, output / "fixture" / name)
    environment = {
        "UNITY2FOXGLOVE_READINESS_MODE": args.mode,
        "UNITY2FOXGLOVE_READINESS_OUTPUT": str(output),
        "UNITY2FOXGLOVE_READINESS_FIXTURE": str(output / "fixture"),
        "UNITY2FOXGLOVE_READINESS_REPEATS": str(args.repeats),
    }
    sources = [Path(__file__), Path(__file__).with_name("replay_pose_readiness_metrics.py"),
               *(TEST_ROOT / "ReplayPose").glob("ReplayPose*.cs")]
    return {
        "status": "NOT_RUN",
        "mode": args.mode,
        "command": build_command(args.unity.expanduser().resolve(), args.mode, output),
        "environment": environment,
        "host": platform.platform(),
        "hostProcessorCount": os.cpu_count(),
        "gitHead": subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip(),
        "gitStatus": subprocess.check_output(["git", "status", "--short"], cwd=ROOT, text=True).splitlines(),
        "trackedDiffSha256": hashlib.sha256(
            subprocess.check_output(["git", "diff", "--binary", "HEAD"], cwd=ROOT)).hexdigest(),
        "sources": {path.relative_to(ROOT).as_posix(): digest(path) for path in sources},
        "fixtureSha256": FIXTURE_SHA256,
        "referenceSha256": REFERENCE_SHA256,
        "repeats": args.repeats,
    }


def run_unity(manifest: dict, output: Path, timeout_seconds: int) -> int:
    """Wait for the Unity invocation and verify cleanup of its owned process tree."""
    from Scripts.unity_build.unity_il2cpp import await_tree_quiescence, start_owned_process

    with (output / "stdout.log").open("w", encoding="utf-8") as stdout, (
            output / "stderr.log").open("w", encoding="utf-8") as stderr:
        child = start_owned_process(manifest["command"], ROOT, stdout=stdout, stderr=stderr,
                                    env={**os.environ, **manifest["environment"]})
        try:
            try:
                exit_status = child.process.wait(timeout=timeout_seconds)
            except subprocess.TimeoutExpired:
                remaining = child.terminate()
                if remaining:
                    raise RuntimeError(f"Unity timed out with owned processes still running: {remaining}")
                raise
            if await_tree_quiescence(child, 30):
                remaining = child.terminate()
                if remaining:
                    raise RuntimeError(f"Owned Unity processes remain after exit: {remaining}")
            return exit_status
        finally:
            child.close()


def score(output: Path, manifest: dict) -> None:
    """Require exact runtime evidence before writing the measured results."""
    xml = ElementTree.parse(output / "results.xml")
    cases = list(xml.iter("test-case"))
    if len(cases) != 1 or cases[0].get("fullname") != TEST or cases[0].get("result") != "Passed":
        raise ValueError("The focused readiness experiment did not pass in the NUnit XML.")
    runtime = json.loads((output / "runtime.json").read_text(encoding="utf-8-sig"))
    if (runtime["mode"] != manifest["mode"] or runtime["fixtureSha256"] != FIXTURE_SHA256
            or runtime["repeats"] != manifest["repeats"]):
        raise ValueError("Runtime evidence does not match the prepared run.")
    reference = read_reference(output / "fixture")
    write_json(output / "summary.json", {"runtime": runtime, "gitHead": manifest["gitHead"],
                                        "fixtureSha256": FIXTURE_SHA256,
                                        "workloads": summarize(output, reference, manifest["repeats"])})


def main() -> int:
    """Launch an explicitly requested mode or re-score an existing result directory."""
    parser = argparse.ArgumentParser(description=__doc__)
    choice = parser.add_mutually_exclusive_group(required=True)
    choice.add_argument("--mode", choices=("editor", "playmode", "il2cpp"))
    choice.add_argument("--summarize", type=Path, metavar="RUN_DIRECTORY")
    parser.add_argument("--unity", type=Path, default=UNITY)
    parser.add_argument("--repeats", type=int, default=3)
    parser.add_argument("--timeout-minutes", type=int, default=45)
    parser.add_argument("--prepare-only", action="store_true")
    args = parser.parse_args()
    if not 1 <= args.repeats <= 20 or args.timeout_minutes <= 0:
        parser.error("Repeats must be 1–20 and timeout must be positive.")
    if args.summarize:
        output = args.summarize.resolve()
        if not output.is_relative_to(EVIDENCE_ROOT.resolve()):
            parser.error(f"Use a run under {EVIDENCE_ROOT}.")
        manifest = json.loads((output / "command.json").read_text(encoding="utf-8"))
        score(output, manifest)
        print(output / "summary.json")
        return 0
    if args.mode == "il2cpp" and os.name != "nt":
        parser.error("The IL2CPP mode targets a Windows x64 test player.")

    output = EVIDENCE_ROOT / f"{args.mode}-{uuid.uuid4().hex[:12]}"
    output.mkdir(parents=True, exist_ok=False)
    manifest = prepare(args, output)
    manifest_path = output / "command.json"
    write_json(manifest_path, manifest)
    print(f"{args.mode} evidence directory {output}", flush=True)
    if args.prepare_only:
        return 0
    try:
        manifest["exitStatus"] = run_unity(manifest, output, args.timeout_minutes * 60)
        if manifest["exitStatus"] != 0:
            raise RuntimeError(f"Unity exited with status {manifest['exitStatus']}.")
        score(output, manifest)
        manifest["status"] = "PASS"
        return 0
    except (OSError, RuntimeError, ValueError, KeyError, ElementTree.ParseError, subprocess.TimeoutExpired) as error:
        manifest.update(status="FAIL", error=str(error))
        print(error, file=sys.stderr)
        return 1
    finally:
        write_json(manifest_path, manifest)


if __name__ == "__main__":
    sys.exit(main())

"""Verify execution of registered source-assertion replacements in CI results."""

from __future__ import annotations

import argparse
import json
import re
import subprocess
import xml.etree.ElementTree as ET
from pathlib import Path

REPLACEMENTS = Path("Scripts/validation/source_text_ratchet_replacements.json")
LANES = {"sdk-xunit", "bridge-xunit", "windows-ros2-native", "unity-editmode", "unity-playmode"}
METHOD = re.compile(r"\w+(?:\.\w+)+")


def approval_document(root: Path, revision: str | None = None) -> dict:
    """Read the approval catalog from the working tree or a specific Git revision."""
    if revision is None:
        raw = (root / REPLACEMENTS).read_bytes()
    else:
        raw = subprocess.check_output(["git", "show", f"{revision}:{REPLACEMENTS.as_posix()}"],
                                      cwd=root, stderr=subprocess.DEVNULL)
    data = json.loads(raw)
    if not isinstance(data, dict) or "replacements" not in data or set(data) - {"replacements", "required_behavior_runs"}:
        raise ValueError("invalid ratchet replacements document")
    return data


def registered_runs(data: dict) -> set[tuple[str, str]]:
    """Return the validated lane and method pairs enrolled for ongoing CI checks."""
    groups = data.get("required_behavior_runs", {})
    if not isinstance(groups, dict) or groups.keys() - LANES:
        raise ValueError("invalid required_behavior_runs lanes")
    runs = set()
    for lane, names in groups.items():
        if not isinstance(names, list) or any(not isinstance(name, str) or not METHOD.fullmatch(name) for name in names):
            raise ValueError(f"invalid registered test for {lane}")
        runs.update((lane, name) for name in names)
    return runs


def check_report(lane: str, path: Path, expected: set[str]) -> list[str]:
    """Find registered methods missing a passing run or containing an unsuccessful case."""
    if not expected:
        return []
    report = ET.parse(path).getroot()
    passed, unsuccessful = set(), set()
    if lane in {"sdk-xunit", "bridge-xunit", "windows-ros2-native"}:
        definitions = {}
        for case in report.findall("./{*}TestDefinitions/{*}UnitTest"):
            method = case.find("{*}TestMethod")
            if method is not None:
                definitions[case.get("id")] = f"{method.get('className')}.{method.get('name')}"
        for case in report.findall("./{*}Results/{*}UnitTestResult"):
            name = definitions.get(case.get("testId"))
            (passed if case.get("outcome") == "Passed" else unsuccessful).add(name)
    else:
        for case in report.iter("test-case"):
            name = f"{case.get('classname')}.{case.get('methodname')}"
            (passed if case.get("result") == "Passed" else unsuccessful).add(name)
    return sorted(expected - (passed - unsuccessful))


def main(argv: list[str] | None = None) -> int:
    """Check one lane against its test runner's report."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("lane", choices=sorted(LANES))
    parser.add_argument("report", type=Path)
    parser.add_argument("--root", type=Path, default=Path.cwd())
    args = parser.parse_args(argv)
    try:
        expected = {name for lane, name in registered_runs(approval_document(args.root)) if lane == args.lane}
        missing = check_report(args.lane, args.report, expected)
    except (OSError, ValueError, ET.ParseError) as error:
        print(f"Behavior test evidence error in {args.lane}: {error}")
        return 1
    if missing:
        print(f"Missing or unsuccessful behavior tests in {args.lane}: {', '.join(missing)}")
        return 1
    print(f"Verified {len(expected)} registered behavior tests in {args.lane}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

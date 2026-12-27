"""Verify execution of registered behavior tests in CI test reports."""

from __future__ import annotations

import argparse
import json
import re
import subprocess
import xml.etree.ElementTree as ET
from pathlib import Path

CATALOG = Path("Scripts/validation/required_behavior_runs.json")
LANES = frozenset({"sdk-xunit", "bridge-xunit", "windows-ros2-native", "unity-editmode", "unity-playmode"})
METHOD = re.compile(r"[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)+", re.ASCII)


def load_catalog(root: Path, revision: str | None = None) -> dict[str, list[str]]:
    """Read and validate the required behavior runs catalog from disk or a Git revision."""
    if revision is None:
        raw = (root / CATALOG).read_bytes()
    else:
        raw = subprocess.check_output(
            ["git", "show", f"{revision}:{CATALOG.as_posix()}"],
            cwd=root,
            stderr=subprocess.DEVNULL,
        )
    data = json.loads(raw)
    validate_catalog(data)
    return data


def validate_catalog(data: object) -> None:
    """Validate that the catalog maps known CI lanes to non-empty lists of unique test names."""
    if not isinstance(data, dict) or not data or set(data) - LANES:
        raise ValueError("invalid required behavior runs catalog")
    for lane, names in data.items():
        if not isinstance(names, list) or not names:
            raise ValueError(f"invalid or empty test list for {lane}")
        seen: set[str] = set()
        for name in names:
            if not isinstance(name, str) or not METHOD.fullmatch(name):
                raise ValueError(f"invalid registered test for {lane}: {name!r}")
            if name in seen:
                raise ValueError(f"duplicate registered test for {lane}: {name}")
            seen.add(name)


def registered_runs(data: dict[str, list[str]]) -> set[tuple[str, str]]:
    """Return validated (lane, fully_qualified_method) pairs enrolled for CI checks."""
    validate_catalog(data)
    return {(lane, name) for lane, names in data.items() for name in names}


def check_report(lane: str, path: Path, expected: set[str]) -> list[str]:
    """Find registered methods missing a passing run or containing an unsuccessful case."""
    if not expected:
        return []
    report = ET.parse(path).getroot()
    passed: set[str] = set()
    unsuccessful: set[str] = set()
    if lane in {"sdk-xunit", "bridge-xunit", "windows-ros2-native"}:
        definitions: dict[str, str] = {}
        for case in report.findall("./{*}TestDefinitions/{*}UnitTest"):
            method = case.find("{*}TestMethod")
            if method is not None:
                definitions[case.get("id", "")] = f"{method.get('className')}.{method.get('name')}"
        for case in report.findall("./{*}Results/{*}UnitTestResult"):
            name = definitions.get(case.get("testId", ""))
            if name is not None:
                (passed if case.get("outcome") == "Passed" else unsuccessful).add(name)
    else:
        for case in report.iter("test-case"):
            name = f"{case.get('classname')}.{case.get('methodname')}"
            (passed if case.get("result") == "Passed" else unsuccessful).add(name)
    return sorted(expected - (passed - unsuccessful))


def main(argv: list[str] | None = None) -> int:
    """Check one CI lane against its test runner's TRX or NUnit XML report."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("lane", choices=sorted(LANES))
    parser.add_argument("report", type=Path)
    parser.add_argument("--root", type=Path, default=Path.cwd())
    args = parser.parse_args(argv)
    try:
        catalog = load_catalog(args.root)
        if args.lane not in catalog:
            raise ValueError(f"missing required behavior runs lane: {args.lane}")
        expected = {name for lane, name in registered_runs(catalog) if lane == args.lane}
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

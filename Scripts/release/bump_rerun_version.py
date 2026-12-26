#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Prepare a release of the Rerun package, which has its own versions and tags.

Usage: python -B Scripts/release/bump_rerun_version.py 0.5.0 [--date 2027-01-15] [--dry-run]

Changes the package manifest, the version that the package check expects, and the changelog of the package. It does not
create commits, tags or GitHub releases.
"""

from __future__ import annotations

import argparse
import re
import sys
from datetime import date
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
PACKAGE = "Packages/dev.unity2foxglove.rerun"
MANIFEST = f"{PACKAGE}/package.json"
VALIDATOR = "Scripts/package/validate_rerun_package.py"
CHANGELOG = f"{PACKAGE}/CHANGELOG.md"
INSTALL_URL = f"https://github.com/JianbinLiu-CFLab/unity-foxglove-sdk.git?path=/{PACKAGE}"
# Numbers have no leading zeros, see semver.org.
VERSION = r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}"
VERSION_FIELDS = {
    MANIFEST: re.compile(rf'(?P<before>"version": ")(?P<version>{VERSION})(?=")'),
    VALIDATOR: re.compile(rf'(?m)(?P<before>^PACKAGE_VERSION = ")(?P<version>{VERSION})(?="\r?$)'),
}
UNRELEASED = re.compile(r"(?ms)^## Unreleased(?P<line>\r?\n)(?P<notes>.*?)(?=^## |\Z)")


def _version_argument(value: str) -> str:
    """Accept a version with three numbers."""
    if not re.fullmatch(VERSION, value):
        raise argparse.ArgumentTypeError(f"'{value}' is not a version like 0.5.0")
    return value


def _date_argument(value: str) -> str:
    """Accept a date like 2027-01-15."""
    try:
        return date.fromisoformat(value).isoformat()
    except ValueError as error:
        raise argparse.ArgumentTypeError(f"'{value}' is not a date like 2027-01-15") from error


def _numbers(version: str) -> tuple[int, ...]:
    """Return a version in a form that can be compared."""
    return tuple(int(part) for part in version.split("."))


def plan_changes(root: Path, version: str, release_date: str) -> dict[Path, str]:
    """Return the new text of every file, or raise ValueError when a file does not fit."""
    changes = {}
    for name, field in VERSION_FIELDS.items():
        text = (root / name).read_bytes().decode("utf-8")
        found = field.findall(text)
        if len(found) != 1:
            raise ValueError(f"{name}: expected one version, found {len(found)}")
        current = found[0][1]
        if _numbers(version) <= _numbers(current):
            raise ValueError(f"{name}: {version} is not newer than {current}")
        changes[root / name] = field.sub(rf"\g<before>{version}", text)
        if name == MANIFEST:
            released = current
        elif current != released:
            raise ValueError(f"{name}: has version {current}, but the package has {released}")

    text = (root / CHANGELOG).read_bytes().decode("utf-8")
    unreleased = UNRELEASED.search(text)
    if unreleased is None or not unreleased["notes"].strip():
        raise ValueError(f"{CHANGELOG}: there are no notes under '## Unreleased'")
    line = unreleased["line"]
    start = unreleased.start("notes")
    changes[root / CHANGELOG] = f"{text[:start]}{line}## {version} - {release_date}{line}{text[start:]}"
    return changes


def main(argv: list[str] | None = None, root: Path = ROOT) -> int:
    """Run the helper."""
    parser = argparse.ArgumentParser(description="Prepare a release of the Rerun package.")
    parser.add_argument("version", type=_version_argument)
    parser.add_argument("--date", type=_date_argument, default=date.today().isoformat())
    parser.add_argument("--dry-run", action="store_true", help="show the changed files without writing them")
    options = parser.parse_args(argv)
    try:
        changes = plan_changes(root, options.version, options.date)
    except (OSError, ValueError) as error:
        print(f"Nothing was changed. {error}", file=sys.stderr)
        return 1
    for path, text in changes.items():
        if not options.dry_run:
            path.write_bytes(text.encode("utf-8"))
        print(f"{'would change' if options.dry_run else 'changed'} {path.relative_to(root).as_posix()}")
    tag = f"rerun-v{options.version}"
    print(f"After the merge into main, create the tag {tag}. Users can then install {INSTALL_URL}#{tag}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

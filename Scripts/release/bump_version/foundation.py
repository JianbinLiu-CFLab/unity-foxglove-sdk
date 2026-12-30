#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Synchronize Unity2Foxglove package version references.
# Usage: python Scripts/release/bump_version.py 1.3.0 --date 2026-05-12
# Inputs: Target semantic version, optional --date, optional --dry-run, --verify, --publish.
# Outputs: Updates package metadata, changelog, README, install URLs, samples, release notes, or publishes a merged release.

"""Synchronize Unity2Foxglove package version references and publish merged releases."""

from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
import time
from contextlib import contextmanager
from dataclasses import dataclass
from datetime import date
from pathlib import Path

from pathlib import Path as _Phase192Path
_PHASE192_FACADE_FILE = _Phase192Path(__file__).resolve().parents[1] / "bump_version.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _Phase192Path, _PHASE192_FACADE_FILE

# Number of parent directories between this file and the repository root.
REPO_ROOT_PARENT_DEPTH = 2
if str(Path(__file__).resolve().parents[REPO_ROOT_PARENT_DEPTH]) not in sys.path:
    sys.path.insert(0, str(Path(__file__).resolve().parents[REPO_ROOT_PARENT_DEPTH]))

from Scripts.package.package_catalog import PACKAGES  # noqa: E402

# Semantic version grammar accepted by the release helper. Numbers have no leading zeros.
VERSION_RE = re.compile(r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}\Z")
REPO_SLUG_RE = re.compile(r"[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+\Z")
GITHUB_REMOTE_URL_PATTERNS = (
    re.compile(r"^https?://(?:[^@/\s]+@)?github\.com/(?P<slug>[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+?)(?:\.git)?/?$"),
    re.compile(r"^(?:ssh://)?git@github\.com[:/](?P<slug>[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+?)(?:\.git)?/?$"),
)
SDK_PACKAGE = PACKAGES["dev.terun.foxglove"].directory
SDK_DEPENDENT_PACKAGE_MANIFESTS = tuple(
    f"{PACKAGES[package_id].directory}/package.json"
    for package_id in (
        "dev.terun.ros2.native",
        "dev.terun.ros2.bridge",
        "dev.terun.foxglove.gateway.win64",
    )
)
SDK_GIT_URL_BASE = (
    "https://github.com/Brotarbeiter/csharp-terun-sdk.git"
    f"?path=/{SDK_PACKAGE}"
)
# Folder that the install docs name until the first release after v1.9.8.
FORMER_SDK_GIT_URL_BASE = SDK_GIT_URL_BASE.replace(SDK_PACKAGE, "Packages/dev.unity2foxglove.sdk")
SDK_INSTALL_URL_DOC_PATHS = (
    "README.md",
    f"{SDK_PACKAGE}/Documentation~/en/02_Installation_and_Quick_Start.md",
    f"{SDK_PACKAGE}/Documentation~/zh/02_安装与快速上手.md",
    f"{SDK_PACKAGE}/Documentation~/deu/02_Installation_und_Schnellstart.md",
)
IMPORTED_SDK_SAMPLE_ROOT = "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK"
REQUIRED_RELEASE_WORKFLOWS = (
    ("package-check.yml", ("check",)),
    ("dotnet-tests.yml", ("test", "analyzer-freshness")),
    ("unity-compile.yml", ("unity-required",)),
)
REQUIRED_RELEASE_CHECKS = tuple(
    job for _, jobs in REQUIRED_RELEASE_WORKFLOWS for job in jobs
)
RELEASE_NOTE_PLACEHOLDERS = (
    "Replace this summary",
    "Version prepared for the next",
    "TODO",
    "TBD",
)

# Process exit code for a successful synchronization or dry run.
EXIT_SUCCESS = 0
LOCK_WAIT_SECONDS = 30.0
LOCK_POLL_SECONDS = 0.05

# Text replacements that update a single canonical occurrence.
SINGLE_REPLACEMENT = 1

# Regex capture groups for the package.json version replacement pattern.
VERSION_PROPERTY_PREFIX_GROUP = 1
VERSION_PROPERTY_SUFFIX_GROUP = 3


def parse_release_date(value: str) -> str:
    """Return one canonical ISO release date or raise an argparse error."""
    try:
        parsed = date.fromisoformat(value)
    except ValueError as exc:
        raise argparse.ArgumentTypeError(
            f"'{value}' is not a valid YYYY-MM-DD release date"
        ) from exc
    if parsed.isoformat() != value:
        raise argparse.ArgumentTypeError(
            f"'{value}' is not a canonical YYYY-MM-DD release date"
        )
    return value


def parse_github_repo_from_remote_url(url: str) -> str | None:
    """Extract OWNER/REPO from an HTTPS or SSH GitHub remote URL, or None if unrecognized."""
    cleaned = url.strip()
    for pattern in GITHUB_REMOTE_URL_PATTERNS:
        match = pattern.match(cleaned)
        if match is not None:
            slug = match.group("slug")
            if REPO_SLUG_RE.match(slug):
                return slug
    return None


def resolve_repo_root() -> Path:
    """Return the repository root and fail loudly if the script is moved."""
    root = Path(__file__).resolve().parents[REPO_ROOT_PARENT_DEPTH]
    package_json = root / SDK_PACKAGE / "package.json"
    changelog = root / "CHANGELOG.md"
    if not package_json.exists() or not changelog.exists():
        raise SystemExit(f"Unexpected repository root for bump_version.py: {root}")
    return root


@dataclass
class PlannedChange:
    """Records one file that would be changed, or was changed, by the bump."""

    path: Path
    action: str


__all__ = [name for name in globals() if not name.startswith("__")]

# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Path-naming hygiene rules enforced by structure_guards.py."""

from __future__ import annotations

import re
from pathlib import Path
from typing import Iterable

NAMING_SUFFIXES = frozenset(
    {
        ".cs",
        ".py",
        ".md",
        ".yml",
        ".yaml",
        ".rviz",
        ".unity",
        ".msg",
        ".asmdef",
        ".ts",
        ".tsx",
        ".cpp",
        ".hpp",
        ".inl",
        ".json",
        ".txt",
    }
)
PHASE_PATTERN = re.compile(r"(?i)phase[_-]?\d+")
PLAN_PATTERN = re.compile(r"(?:^|[^A-Za-z])(?i:plan)[_-]?\d+|(?<=[a-z])Plan[_-]?\d+")
PART_SUFFIX_PATTERN = re.compile(r"(?:(?:^|[_.-])(?i:part)|(?<=[a-z])Part)[_-]?\d+\.(?:cs|py)$")
TESTS_NUM_PATTERN = re.compile(r"Tests\d+\.cs$")
EXTENSION_NUM_PATTERN = re.compile(r"_extension_\d+")
PY_NUM_PREFIX_PATTERN = re.compile(r"^\d{2}_.*\.py$")
WORKSTREAM_PATTERN = re.compile(r"(?:^|[^A-Za-z])(?i:workstream)|(?<=[a-z])Workstream")
EXCLUDED_EXACT_PATHS = frozenset({"docs/research-workstream-g-closure.md"})
IN_SCOPE_ROOTS = frozenset({"Packages", "Scripts", "Tools", "docs"})
PUBLIC_PACKAGE_SEGMENTS = frozenset({"Runtime", "Editor", "Samples~", "Documentation~", "Ros2Package~"})


def normalize_relative_path(path: str | Path) -> str:
    """Return a forward-slash repository-relative path."""
    normalized = Path(path).as_posix()
    while normalized.startswith("./"):
        normalized = normalized[2:]
    return normalized


def is_naming_in_scope(path: str | Path) -> bool:
    """Return whether a tracked path is subject to G3/G4 naming hygiene checks."""
    normalized = normalize_relative_path(path)
    if normalized in EXCLUDED_EXACT_PATHS:
        return False
    parts = Path(normalized).parts
    if not parts:
        return False
    if parts[0].lower() == "plan" or parts[:2] == ("docs", "releases"):
        return False
    if "third-party" in parts or "Generated" in parts:
        return False
    if normalized.endswith(".meta") or normalized.endswith(".g.cs"):
        return False
    if Path(normalized).suffix.lower() not in NAMING_SUFFIXES:
        return False
    return (
        parts[0] in IN_SCOPE_ROOTS
        or parts[:2] == (".github", "workflows")
        or parts[:2] == ("Unity2Foxglove", "Assets")
    )


def is_zero_exemption_path(path: str | Path) -> bool:
    """Return whether a path is a public package surface or workflow with zero baseline exemptions."""
    normalized = normalize_relative_path(path)
    parts = Path(normalized).parts
    if parts[:2] == (".github", "workflows"):
        return True
    return len(parts) >= 2 and parts[0] == "Packages" and any(
        segment in PUBLIC_PACKAGE_SEGMENTS for segment in parts[1:]
    )


def phase_prefixes(paths: Iterable[str]) -> set[str]:
    """Return matching prefixes for phase-numbered path segments in naming-guard scope."""
    prefixes: set[str] = set()
    for path in paths:
        normalized = normalize_relative_path(path)
        if not is_naming_in_scope(normalized):
            continue
        parts = Path(normalized).parts
        for index, part in enumerate(parts):
            if PHASE_PATTERN.search(part):
                prefixes.add("/".join(parts[: index + 1]))
    return prefixes


def naming_hygiene_prefixes(paths: Iterable[str]) -> set[str]:
    """Return matching prefixes for non-phase naming hygiene violations in scope."""
    prefixes: set[str] = set()
    for path in paths:
        normalized = normalize_relative_path(path)
        if not is_naming_in_scope(normalized):
            continue
        parts = Path(normalized).parts
        last_index = len(parts) - 1
        for index, part in enumerate(parts):
            if index < last_index and part.casefold() == "decomposed":
                prefixes.add("/".join(parts[: index + 1]))
            elif PLAN_PATTERN.search(part) or EXTENSION_NUM_PATTERN.search(part) or WORKSTREAM_PATTERN.search(part):
                prefixes.add("/".join(parts[: index + 1]))
            elif index == last_index and (
                PART_SUFFIX_PATTERN.search(part)
                or TESTS_NUM_PATTERN.search(part)
                or PY_NUM_PREFIX_PATTERN.search(part)
            ):
                prefixes.add(normalized)
    return prefixes

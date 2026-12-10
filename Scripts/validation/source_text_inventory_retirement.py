"""Verify exact retirement of non-default Structural known failures."""

from __future__ import annotations

import os
import posixpath
import re
import subprocess
from collections import defaultdict
from pathlib import Path

try:
    from .source_text_inventory_ratchet_helpers import _ratchet_key, _ratchet_path
except ImportError:
    from source_text_inventory_ratchet_helpers import _ratchet_key, _ratchet_path

RETIREMENT_REGISTRY = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs"
_RUNTIME_PROJECT = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"
_KNOWN_FAILURE_BASELINE = "Scripts/validation/ci_safe_known_failures.txt"
_RUNTIME_VALIDATION_PATH = re.compile(r"Packages/[^/]+/Tests/Runtime/(?:[^/]+/)*[^/]+\.cs")
_NONDEFAULT_STRUCTURAL_ENTRY = re.compile(
    rb'^[ \t]*Ci\(\s*"(?P<flag>--[A-Za-z0-9-]+)"\s*,\s*"(?:[^"\\\r\n]|\\[^\r\n])*"\s*,\s*'
    rb'[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)+\s*,\s*includeInDefault:\s*false\s*,\s*'
    rb'evidence:\s*ValidationEvidence\.Structural\s*\),[ \t]*(?:\r?\n|\Z)',
    re.MULTILINE,
)
_BEHAVIOR_ENTRY = re.compile(
    rb'^[ \t]*Ci\(\s*"(?P<flag>--[A-Za-z0-9-]+)"\s*,[^\r\n]*\bevidence:\s*ValidationEvidence\.Behavior\s*\),'
    rb'[ \t]*(?:\r?\n|\Z)',
    re.MULTILINE,
)
_COMPILE_LINE = re.compile(
    rb'^[ \t]*<Compile[ \t]+Include="(?P<path>[^"\r\n]+)"[ \t]*/>[ \t]*(?:\r?\n|\Z)', re.MULTILINE,
)


def _deleted_runtime_validations(root: Path, revision: str) -> set[str]:
    """Find committed runtime validation deletions and exclude Git-detected moves."""
    deleted = subprocess.run(
        ["git", "diff", "--no-renames", "--diff-filter=D", "--name-only", "-z", revision, "HEAD"],
        cwd=root, capture_output=True, check=True,
    ).stdout.split(b"\0")
    paths = {path for path in map(os.fsdecode, deleted) if _RUNTIME_VALIDATION_PATH.fullmatch(path)}
    if not paths:
        return set()
    renamed = subprocess.run(
        ["git", "diff", "--find-renames", "--diff-filter=R", "--name-status", "-z", revision, "HEAD"],
        cwd=root, capture_output=True, check=True,
    ).stdout.split(b"\0")
    return paths - {os.fsdecode(path) for path in renamed[1::3]}


def _retirement_blobs(root: Path, revision: str, path: str) -> tuple[bytes, bytes] | None:
    """Load the committed blobs when the mode and checked-out file match the commits."""
    modes = subprocess.run(
        ["git", "diff", "--summary", "--no-renames", revision, "HEAD", "--", path],
        cwd=root, capture_output=True, check=True,
    )
    dirty = subprocess.run(["git", "diff", "--quiet", "HEAD", "--", path], cwd=root, check=False)
    if modes.stdout or dirty.returncode != 0:
        return None
    base, head = (
        subprocess.run(["git", "show", f"{tip}:{path}"], cwd=root, capture_output=True, check=False)
        for tip in (revision, "HEAD")
    )
    return (base.stdout, head.stdout) if base.returncode == head.returncode == 0 else None


def _matches_retired_project(root: Path, revision: str, paths: set[str]) -> bool:
    """Accept only removal of exact Compile lines for the deleted validations."""
    blobs = _retirement_blobs(root, revision, _RUNTIME_PROJECT)
    if blobs is None:
        return False
    base, head = blobs
    project_dir = posixpath.dirname(_RUNTIME_PROJECT)
    includes = {posixpath.relpath(path, project_dir).encode("utf-8") for path in paths}
    removed: set[bytes] = set()

    def remove_include(match: re.Match[bytes]) -> bytes:
        """Project a trusted Compile line out only when it names a retired file."""
        include = match["path"].replace(b"\\", b"/")
        if include in includes:
            removed.add(include)
            return b""
        return match[0]

    return _COMPILE_LINE.sub(remove_include, base) == head and removed == includes


def _verified_retirement_flags(
    root: Path, revision: str, base_rows: list[dict[str, object]], head_files: set[str],
) -> dict[str, set[str]]:
    """Return deleted paths after proving trusted eligibility and both byte projections."""
    candidates = _deleted_runtime_validations(root, revision)
    if not candidates:
        return {}
    blobs = _retirement_blobs(root, revision, RETIREMENT_REGISTRY)
    if blobs is None:
        return {}
    baseline = subprocess.run(
        ["git", "show", f"{revision}:{_KNOWN_FAILURE_BASELINE}"],
        cwd=root, capture_output=True, check=False, encoding="utf-8-sig", errors="replace",
    )
    if baseline.returncode != 0:
        return {}
    base, head = blobs
    known_failures = {line.partition("#")[0].strip() for line in baseline.stdout.splitlines()}
    eligible_flags = {
        entry["flag"].decode("ascii") for entry in _NONDEFAULT_STRUCTURAL_ENTRY.finditer(base)
    } & known_failures
    flags_by_path: dict[str, set[str]] = defaultdict(set)
    spellings: dict[str, set[str]] = defaultdict(set)
    for row in base_rows:
        path, flag, _ = _ratchet_key(row)
        spellings[path].add(str(row["file"]).replace("\\", "/"))
        flags_by_path[path].add(flag)

    retirements: dict[str, set[str]] = {}
    for path in candidates:
        key = _ratchet_path(path)
        flags = flags_by_path[key]
        checkout_path = root / path
        if (
            key not in head_files and spellings[key] == {path} and flags and flags <= eligible_flags
            and not checkout_path.exists() and not checkout_path.is_symlink()
        ):
            retirements[path] = flags
    if not retirements:
        return {}

    flags = {flag.encode("ascii") for selected in retirements.values() for flag in selected}
    projected = _NONDEFAULT_STRUCTURAL_ENTRY.sub(lambda entry: b"" if entry["flag"] in flags else entry[0], base)
    head_folded = head.lower()
    if projected != head or any(b'"' + flag.lower() + b'"' in head_folded for flag in flags):
        return {}
    return retirements if _matches_retired_project(root, revision, set(retirements)) else {}


def _approved_behavior_retirements(
    root: Path, revision: str, base_rows: list[dict[str, object]], head_files: set[str], failures: list[str],
) -> dict[str, set[str]]:
    """Return deleted Behavior validations whose decreases all passed trusted approvals."""
    candidates = _deleted_runtime_validations(root, revision)
    if not candidates:
        return {}
    blobs = _retirement_blobs(root, revision, RETIREMENT_REGISTRY)
    if blobs is None:
        return {}
    flags_by_path: dict[str, set[str]] = defaultdict(set)
    spellings: dict[str, set[str]] = defaultdict(set)
    for row in base_rows:
        path, flag, _ = _ratchet_key(row)
        spellings[path].add(str(row["file"]).replace("\\", "/"))
        flags_by_path[path].add(flag)

    retirements: dict[str, set[str]] = {}
    for path in candidates:
        key = _ratchet_path(path)
        flags = flags_by_path[key]
        checkout_path = root / path
        if (
            key not in head_files and spellings[key] == {path} and flags and "" not in flags
            and not any(f" file={key} " in failure for failure in failures)
            and not checkout_path.exists() and not checkout_path.is_symlink()
        ):
            retirements[path] = flags
    if not retirements:
        return {}

    base, head = blobs
    flags = {flag.encode("ascii") for selected in retirements.values() for flag in selected}
    projected = _BEHAVIOR_ENTRY.sub(lambda entry: b"" if entry["flag"] in flags else entry[0], base)
    head_folded = head.lower()
    if projected != head or any(b'"' + flag.lower() + b'"' in head_folded for flag in flags):
        return {}
    for path, selected in sorted(retirements.items()):
        print(f"SOURCE_TEXT_RATCHET_BEHAVIOR_RETIREMENT_VERIFIED file={path} flags={','.join(sorted(selected))}")
    return retirements

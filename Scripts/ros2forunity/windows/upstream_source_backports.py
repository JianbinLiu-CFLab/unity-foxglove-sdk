#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Deterministically apply hash-verified upstream R2FU source backports
# during Windows runtime package generation without restoring whole-file overlays.

"""Hash-verified upstream source backport loader and applier for R2FU runtimes."""

from __future__ import annotations

import hashlib
import json
import re
from pathlib import Path


BACKPORTS_ROOT = Path(__file__).resolve().parent.parent / "upstream_backports"
# Applied in this order: a later patch may build on the output of an earlier one.
ACTIVE_BACKPORT_IDS = ("r2fu_pr59", "r2fu_pr61")
HUNK_HEADER_RE = re.compile(r"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@")


def _sha256_bytes(data: bytes) -> str:
    """Return the lowercase hex SHA-256 digest of a byte payload."""
    return hashlib.sha256(data).hexdigest()


def _normalized_text_sha256(data: bytes) -> str:
    """Return the lowercase hex SHA-256 digest with CRLF normalized to LF."""
    return _sha256_bytes(data.replace(b"\r\n", b"\n"))


def _parse_unified_diff(patch_text: str) -> dict[str, list[tuple[int, int, list[str]]]]:
    """Parse a unified diff into exact per-file hunks keyed by target script path."""
    file_hunks: dict[str, list[tuple[int, int, list[str]]]] = {}
    lines = patch_text.splitlines()
    index = 0
    current_path: str | None = None
    while index < len(lines):
        line = lines[index]
        if line.startswith("diff --git "):
            current_path = None
            index += 1
            continue
        if line.startswith("+++ "):
            target = line[4:].strip()
            if not target.startswith("b/"):
                raise ValueError(f"Unsupported unified diff target header: {line!r}")
            current_path = target[2:]
            if current_path in file_hunks:
                raise ValueError(f"Duplicate patch section for {current_path}")
            file_hunks[current_path] = []
            index += 1
            continue
        if line.startswith("@@ "):
            if current_path is None:
                raise ValueError("Unified diff hunk appeared before target file header")
            match = HUNK_HEADER_RE.match(line)
            if not match:
                raise ValueError(f"Malformed unified diff hunk header: {line!r}")
            old_start = int(match.group(1))
            old_count = int(match.group(2)) if match.group(2) is not None else 1
            index += 1
            hunk_lines: list[str] = []
            while index < len(lines):
                candidate = lines[index]
                if candidate.startswith(("diff --git ", "--- ", "+++ ", "@@ ")):
                    break
                if not candidate.startswith((" ", "+", "-")):
                    raise ValueError(f"Unsupported unified diff line in {current_path}: {candidate!r}")
                hunk_lines.append(candidate)
                index += 1
            file_hunks[current_path].append((old_start, old_count, hunk_lines))
            continue
        index += 1
    return file_hunks


def _apply_hunks(original_bytes: bytes, hunks: list[tuple[int, int, list[str]]], label: str) -> bytes:
    """Apply unified diff hunks strictly with exact line-number and context matching."""
    eol = b"\r\n" if b"\r\n" in original_bytes else b"\n"
    trailing_eol = original_bytes.endswith(eol)
    text = original_bytes.decode("utf-8")
    source_lines = text.splitlines()
    result: list[str] = []
    cursor = 0

    for old_start, old_count, hunk_lines in hunks:
        expected_index = old_start - 1 if old_count > 0 else old_start
        if expected_index < cursor or expected_index > len(source_lines):
            raise ValueError(f"Hunk out of range for {label}: expected line {old_start}")
        result.extend(source_lines[cursor:expected_index])
        cursor = expected_index
        consumed_old = 0
        for entry in hunk_lines:
            tag = entry[0]
            payload = entry[1:]
            if tag == " ":
                if cursor >= len(source_lines) or source_lines[cursor] != payload:
                    raise ValueError(f"Context mismatch in {label} at line {cursor + 1}")
                result.append(payload)
                cursor += 1
                consumed_old += 1
            elif tag == "-":
                if cursor >= len(source_lines) or source_lines[cursor] != payload:
                    raise ValueError(f"Deletion mismatch in {label} at line {cursor + 1}")
                cursor += 1
                consumed_old += 1
            elif tag == "+":
                result.append(payload)
            else:
                raise ValueError(f"Unexpected diff tag {tag!r} in {label}")
        if consumed_old != old_count:
            raise ValueError(
                f"Hunk line count mismatch in {label}: expected {old_count}, consumed {consumed_old}"
            )

    result.extend(source_lines[cursor:])
    eol_str = eol.decode("ascii")
    output = eol_str.join(result)
    if trailing_eol:
        output += eol_str
    return output.encode("utf-8")


def _load_backport_manifest(backport_id: str) -> tuple[Path, dict[str, object]]:
    """Load one registered upstream backport manifest and validate its patch digest."""
    directory = BACKPORTS_ROOT / backport_id
    manifest_path = directory / "manifest.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    patch_file = directory / str(manifest["patchFile"])
    actual_patch_sha = _normalized_text_sha256(patch_file.read_bytes())
    expected_patch_sha = str(manifest["patchSha256"])
    if actual_patch_sha != expected_patch_sha:
        raise ValueError(
            f"Upstream backport patch digest mismatch for {backport_id}: "
            f"expected {expected_patch_sha}, got {actual_patch_sha}"
        )
    return directory, manifest


def apply_upstream_source_backports(scripts: Path) -> list[dict[str, object]]:
    """Apply all active upstream source backports with strict pre/post SHA-256 verification."""
    applied: list[dict[str, object]] = []
    for backport_id in ACTIVE_BACKPORT_IDS:
        directory, manifest = _load_backport_manifest(backport_id)
        patch_path = directory / str(manifest["patchFile"])
        hunks_by_upstream_path = _parse_unified_diff(patch_path.read_text(encoding="utf-8"))
        files = manifest["files"]
        expected_upstream_paths = {str(entry["upstreamPath"]) for entry in files}
        if set(hunks_by_upstream_path.keys()) != expected_upstream_paths:
            raise ValueError(
                f"Patch file set mismatch for {backport_id}: "
                f"patch has {sorted(hunks_by_upstream_path)}, manifest expects {sorted(expected_upstream_paths)}"
            )

        for entry in files:
            relative_script = str(entry["scriptPath"])
            upstream_path = str(entry["upstreamPath"])
            expected_base = str(entry["expectedBaseSha256"])
            expected_patched = str(entry["expectedPatchedSha256"])
            target = scripts / relative_script
            if not target.is_file():
                raise ValueError(f"Missing target script for backport {backport_id}: {target}")
            original_bytes = target.read_bytes()
            actual_base = _normalized_text_sha256(original_bytes)
            if actual_base != expected_base:
                raise ValueError(
                    f"Unexpected base revision for {relative_script} in backport {backport_id}: "
                    f"expected {expected_base}, got {actual_base}"
                )
            patched_bytes = _apply_hunks(original_bytes, hunks_by_upstream_path[upstream_path], relative_script)
            actual_patched = _normalized_text_sha256(patched_bytes)
            if actual_patched != expected_patched:
                raise ValueError(
                    f"Patched digest mismatch for {relative_script} in backport {backport_id}: "
                    f"expected {expected_patched}, got {actual_patched}"
                )
            target.write_bytes(patched_bytes)

        applied.append(_provenance_record(manifest))
    return applied


def _provenance_record(manifest: dict[str, object]) -> dict[str, object]:
    """Return the normalized provenance object recorded in runtime and adoption manifests."""
    return {
        "id": manifest["id"],
        "upstreamRepo": manifest["upstreamRepo"],
        "upstreamPR": manifest["upstreamPR"],
        "upstreamMergeCommit": manifest["upstreamMergeCommit"],
        "baseRelease": manifest["baseRelease"],
        "baseR2fuCommit": manifest["baseR2fuCommit"],
        "scope": manifest["scope"],
        "nativeArtifactsChanged": manifest["nativeArtifactsChanged"],
        "patchSha256": manifest["patchSha256"],
        "files": [
            {
                "path": f"Runtime/Ros2ForUnity/Scripts/{entry['scriptPath']}",
                "baseSha256": entry["expectedBaseSha256"],
                "patchedSha256": entry["expectedPatchedSha256"],
                **(
                    {"packagedSha256": entry["expectedPackagedSha256"]}
                    if "expectedPackagedSha256" in entry
                    else {}
                ),
            }
            for entry in manifest["files"]
        ],
    }


def upstream_source_backport_provenance() -> list[dict[str, object]]:
    """Return provenance records for all active upstream source backports."""
    records: list[dict[str, object]] = []
    for backport_id in ACTIVE_BACKPORT_IDS:
        _, manifest = _load_backport_manifest(backport_id)
        records.append(_provenance_record(manifest))
    return records


def packaged_script_hashes(records: list[dict[str, object]]) -> dict[str, str]:
    """Return the digest each backported script has in the shipped package, where the last backport of a file wins."""
    return {
        entry["path"]: entry.get("packagedSha256", entry["patchedSha256"])
        for record in records
        for entry in record["files"]
    }

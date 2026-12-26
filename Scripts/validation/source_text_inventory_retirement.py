"""Verify exact finite-state runtime validation retirements, helper removals, and explicit renames."""

from __future__ import annotations

import hashlib
import os
import posixpath
import re
import subprocess
from collections import defaultdict
from pathlib import Path

try:
    from . import source_text_inventory_behavior as _behavior
    from .source_text_inventory_ratchet_helpers import (
        _load_ratchet_catalog,
        _matches_behavior_tests,
        _ratchet_key,
        _ratchet_path,
    )
except ImportError:
    import source_text_inventory_behavior as _behavior
    from source_text_inventory_ratchet_helpers import (
        _load_ratchet_catalog,
        _matches_behavior_tests,
        _ratchet_key,
        _ratchet_path,
    )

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
_COMPILE_LINE = re.compile(
    rb'^[ \t]*<Compile[ \t]+Include="(?P<path>[^"\r\n]+)"[ \t]*/>[ \t]*(?:\r?\n|\Z)', re.MULTILINE,
)
_COMPILE_ELEMENT = re.compile(
    rb'^[ \t]*<Compile\b[^<>]*\bInclude="(?P<path>[^"<>\r\n]+)"[^<>]*/>[ \t]*(?:\r?\n|\Z)',
    re.MULTILINE,
)
_REGISTRY_CALL_START = re.compile(rb"^[ \t]*(?:Ci|Local)\(", re.MULTILINE)
_REGISTRY_CALL_TAIL = re.compile(rb"[ \t]*,[ \t]*(?:\r?\n|\Z)")
_REGISTRY_FLAG_ARG = re.compile(rb'^\s*"(?P<flag>--[A-Za-z0-9-]+)"\s*,')
_REGISTRY_EVIDENCE_ARG = re.compile(rb"\bevidence:\s*ValidationEvidence\.")
_TOP_LEVEL_RUNTIME_FILE = re.compile(r"(Packages/[^/]+/Tests/Runtime)/([^/]+)\.cs")


def _deleted_runtime_validations(root: Path, revision: str) -> set[str]:
    """Find every committed deletion of a runtime validation path without Git rename heuristics."""
    deleted = subprocess.run(
        ["git", "diff", "--no-renames", "--diff-filter=D", "--name-only", "-z", revision, "HEAD"],
        cwd=root, capture_output=True, check=True,
    ).stdout.split(b"\0")
    return {path for path in map(os.fsdecode, deleted) if _RUNTIME_VALIDATION_PATH.fullmatch(path)}


def _path_exists_in_repo_or_rev(root: Path, revision: str, rel_path: str) -> bool:
    """Return whether rel_path exists in revision, HEAD, or the checked-out working tree."""
    if (root / rel_path).exists():
        return True
    for tip in (revision, "HEAD"):
        if subprocess.run(
            ["git", "cat-file", "-e", f"{tip}:{rel_path}"],
            cwd=root, capture_output=True, check=False,
        ).returncode == 0:
            return True
    return False


def _blob_sha256_lf(data: bytes) -> str:
    """Return the LF-normalized SHA-256 digest of a file blob."""
    return hashlib.sha256(data.replace(b"\r\n", b"\n")).hexdigest()


def _matches_added_runtime_blob(root: Path, revision: str, path: str, head_sig: str) -> bool:
    """Match an exact regular-file addition blob against the trusted revision and clean worktree."""
    expected = f":000000 100644 {'0' * 40} {head_sig} A\0{path}\0".encode()
    diff = subprocess.run(
        ["git", "diff", "--raw", "--no-abbrev", "--no-renames", "-z", revision, "HEAD", "--", path],
        cwd=root, capture_output=True, check=True,
    )
    target = root / path
    return (
        diff.stdout == expected
        and target.is_file()
        and not target.is_symlink()
        and subprocess.run(["git", "diff", "--quiet", "HEAD", "--", path], cwd=root, check=False).returncode == 0
    )


def _matches_rename_evidence(
    evidence: dict[str, str],
    registry_present: bool,
    registry_blobs: tuple[bytes, bytes] | None,
    project_present: bool,
    project_blobs: tuple[bytes, bytes] | None,
) -> bool:
    """Verify exact before/after Registry and project SHA-256 digests pinned by a RENAME approval."""
    for present, blobs, before_key, after_key in (
        (registry_present, registry_blobs, "registry_before_sha256", "registry_after_sha256"),
        (project_present, project_blobs, "project_before_sha256", "project_after_sha256"),
    ):
        if not present:
            if evidence[before_key] != "" or evidence[after_key] != "":
                return False
            continue
        if blobs is None:
            return False
        if _blob_sha256_lf(blobs[0]) != evidence[before_key] or _blob_sha256_lf(blobs[1]) != evidence[after_key]:
            return False
    return True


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


def _mask_csharp_bytes(content: bytes) -> bytes:
    """Replace comments and string/char literal contents with spaces while preserving byte offsets."""
    out = bytearray(content)
    index = 0
    length = len(content)
    while index < length:
        byte = content[index]
        if byte == 0x2F and index + 1 < length and content[index + 1] == 0x2F:
            while index < length and content[index] not in (0x0A, 0x0D):
                out[index] = 0x20
                index += 1
        elif byte == 0x2F and index + 1 < length and content[index + 1] == 0x2A:
            out[index] = 0x20
            out[index + 1] = 0x20
            index += 2
            while index < length:
                if content[index] == 0x2A and index + 1 < length and content[index + 1] == 0x2F:
                    out[index] = 0x20
                    out[index + 1] = 0x20
                    index += 2
                    break
                if content[index] not in (0x0A, 0x0D):
                    out[index] = 0x20
                index += 1
        elif byte == 0x40 and index + 1 < length and content[index + 1] == 0x22:
            out[index] = 0x20
            out[index + 1] = 0x20
            index += 2
            while index < length:
                if content[index] == 0x22:
                    out[index] = 0x20
                    index += 1
                    if index < length and content[index] == 0x22:
                        out[index] = 0x20
                        index += 1
                        continue
                    break
                if content[index] not in (0x0A, 0x0D):
                    out[index] = 0x20
                index += 1
        elif byte in (0x22, 0x27):
            quote = byte
            out[index] = 0x20
            index += 1
            while index < length:
                current = content[index]
                if current not in (0x0A, 0x0D):
                    out[index] = 0x20
                index += 1
                if current == 0x5C and index < length:
                    if content[index] not in (0x0A, 0x0D):
                        out[index] = 0x20
                    index += 1
                    continue
                if current == quote:
                    break
        else:
            index += 1
    return bytes(out)


def _registry_call_spans(content: bytes) -> list[tuple[int, int, bytes, bytes]]:
    """Find top-level single-line or multi-line Ci(...) and Local(...) registry entries."""
    masked = _mask_csharp_bytes(content)
    spans: list[tuple[int, int, bytes, bytes]] = []
    for match in _REGISTRY_CALL_START.finditer(masked):
        open_paren = match.end() - 1
        depth = 1
        index = open_paren + 1
        while index < len(masked) and depth > 0:
            if masked[index] == 0x28:
                depth += 1
            elif masked[index] == 0x29:
                depth -= 1
            index += 1
        if depth != 0:
            continue
        close_paren = index - 1
        tail = _REGISTRY_CALL_TAIL.match(masked, close_paren + 1)
        if tail is None:
            continue
        inner = content[open_paren + 1 : close_paren]
        flag_match = _REGISTRY_FLAG_ARG.match(inner)
        if flag_match is None or _REGISTRY_EVIDENCE_ARG.search(masked[open_paren + 1 : close_paren]) is None:
            continue
        spans.append((match.start(), tail.end(), flag_match["flag"], masked[match.start() : tail.end()]))
    return spans


def _project_registry_entries(content: bytes, flags: set[bytes]) -> tuple[bytes, set[bytes]]:
    """Remove only exact Ci(...)/Local(...) spans whose flag is in flags."""
    parts: list[bytes] = []
    removed: set[bytes] = set()
    cursor = 0
    for start, end, flag, _ in _registry_call_spans(content):
        if flag in flags and start >= cursor:
            parts.append(content[cursor:start])
            cursor = end
            removed.add(flag)
    parts.append(content[cursor:])
    return b"".join(parts), removed


def _matches_retired_project_if_present(root: Path, revision: str, paths: set[str]) -> bool:
    """Verify exact Compile removals when FoxgloveSdk.Tests.csproj exists in the repository."""
    in_base = subprocess.run(
        ["git", "cat-file", "-e", f"{revision}:{_RUNTIME_PROJECT}"],
        cwd=root, capture_output=True, check=False,
    ).returncode == 0
    in_head = subprocess.run(
        ["git", "cat-file", "-e", f"HEAD:{_RUNTIME_PROJECT}"],
        cwd=root, capture_output=True, check=False,
    ).returncode == 0
    if not in_base and not in_head and not (root / _RUNTIME_PROJECT).exists():
        return True
    blobs = _retirement_blobs(root, revision, _RUNTIME_PROJECT)
    if blobs is None:
        return False
    base, head = blobs
    project_dir = posixpath.dirname(_RUNTIME_PROJECT)
    relpaths = {
        posixpath.relpath(path, project_dir).encode("utf-8")
        for path in paths
        if path.startswith(project_dir + "/")
    }
    present_includes = {match["path"].replace(b"\\", b"/") for match in _COMPILE_ELEMENT.finditer(base)}
    top_level_includes = {rel for rel in relpaths if b"/" not in rel}
    if not top_level_includes <= present_includes:
        return False
    expected_removed = relpaths & present_includes
    removed: set[bytes] = set()

    def remove_include(match: re.Match[bytes]) -> bytes:
        """Project a trusted Compile element out only when it names a retired file."""
        include = match["path"].replace(b"\\", b"/")
        if include in expected_removed:
            removed.add(include)
            return b""
        return match[0]

    return _COMPILE_ELEMENT.sub(remove_include, base) == head and removed == expected_removed


def _matches_deleted_runtime_blob(root: Path, revision: str, entry: dict[str, object]) -> bool:
    """Match an exact regular-file deletion blob against the trusted revision and clean worktree."""
    path = str(entry["file"])
    expected = f":100644 000000 {entry['base_signature']} {'0' * 40} D\0{path}\0".encode()
    diff = subprocess.run(
        ["git", "diff", "--raw", "--no-abbrev", "--no-renames", "-z", revision, "HEAD", "--", path],
        cwd=root, capture_output=True, check=True,
    )
    return diff.stdout == expected and subprocess.run(
        ["git", "diff", "--quiet", "HEAD", "--", path], cwd=root, check=False,
    ).returncode == 0


def _approved_behavior_retirements(
    root: Path,
    revision: str,
    base_rows: list[dict[str, object]],
    head_files: set[str],
    failures: list[str],
    behavior_migrated: set[tuple[str, str, str]] | None = None,
    already_retired: dict[str, set[str]] | None = None,
) -> tuple[dict[str, set[str]], list[str]]:
    """Verify deleted/moved runtime validations and standalone helper deletions, failing closed on any drift."""
    structural_retired = already_retired or {}
    structural_paths = set(structural_retired)
    structural_flags = {flag for selected in structural_retired.values() for flag in selected}

    flags_by_path: dict[str, set[str]] = defaultdict(set)
    keys_by_path: dict[str, set[tuple[str, str, str]]] = defaultdict(set)
    files_by_flag: dict[str, set[str]] = defaultdict(set)
    spellings: dict[str, set[str]] = defaultdict(set)
    for row in base_rows:
        key = _ratchet_key(row)
        path, flag, _ = key
        spellings[path].add(str(row["file"]).replace("\\", "/"))
        flags_by_path[path].add(flag)
        keys_by_path[path].add(key)
        if flag:
            files_by_flag[flag].add(path)

    registry_present = _path_exists_in_repo_or_rev(root, revision, RETIREMENT_REGISTRY)
    registry_blobs = _retirement_blobs(root, revision, RETIREMENT_REGISTRY) if registry_present else None
    project_present = _path_exists_in_repo_or_rev(root, revision, _RUNTIME_PROJECT)
    project_blobs = _retirement_blobs(root, revision, _RUNTIME_PROJECT) if project_present else None
    base_spans = _registry_call_spans(registry_blobs[0]) if registry_blobs is not None else []
    head_spans = _registry_call_spans(registry_blobs[1]) if registry_blobs is not None else []
    base_reg_flags = {flag.decode("ascii") for _, _, flag, _ in base_spans}
    head_reg_flags = {flag.decode("ascii") for _, _, flag, _ in head_spans}

    candidates = _deleted_runtime_validations(root, revision) - structural_paths

    unapproved_flag_removals = base_reg_flags - head_reg_flags - structural_flags
    if not candidates:
        if unapproved_flag_removals and not any("SOURCE_TEXT_RATCHET_CLASS_" in f for f in failures):
            return {}, [
                "SOURCE_TEXT_RATCHET_RETIREMENT_INVALID reason=unapproved_registry_flag_removal "
                f"flags={','.join(sorted(unapproved_flag_removals))}"
            ]
        return {}, []

    replacements, trusted_runs, catalog_errors = _load_ratchet_catalog(root, revision)
    head_runs: set[tuple[str, str]] = set()
    if trusted_runs or any(entry.get("behavior_tests") for entry in replacements):
        try:
            head_runs = _behavior.registered_runs(_behavior.approval_document(root))
        except (OSError, ValueError, subprocess.CalledProcessError):
            head_runs = set()
    retire_entries_by_path: dict[str, list[dict[str, object]]] = defaultdict(list)
    rename_entries_by_path: dict[str, list[dict[str, object]]] = defaultdict(list)
    for entry in replacements:
        if entry.get("class") == "RETIRE":
            retire_entries_by_path[_ratchet_path(entry["file"])].append(entry)
        elif entry.get("class") == "RENAME":
            rename_entries_by_path[_ratchet_path(entry["file"])].append(entry)

    retirements: dict[str, set[str]] = {}
    helper_retirements: set[str] = set()
    approved_renames: dict[str, str] = {}
    retirement_failures: list[str] = []
    for path in sorted(candidates):
        key = _ratchet_path(path)
        flags = flags_by_path.get(key, set())
        file_keys = keys_by_path.get(key, set())
        checkout_path = root / path

        matched_rename: str | None = None
        if (
            not catalog_errors
            and key not in head_files
            and not checkout_path.exists()
            and not checkout_path.is_symlink()
            and not any(f" file={key} " in failure for failure in failures)
        ):
            for entry in rename_entries_by_path.get(key, ()):
                new_path = str(entry["replacement"])
                evidence = entry.get("rename_evidence")
                if (
                    str(entry["file"]) == path
                    and isinstance(evidence, dict)
                    and _matches_deleted_runtime_blob(root, revision, entry)
                    and _matches_added_runtime_blob(root, revision, new_path, str(entry["head_signature"]))
                    and _matches_rename_evidence(
                        evidence, registry_present, registry_blobs, project_present, project_blobs
                    )
                ):
                    matched_rename = new_path
                    break
        if matched_rename is not None:
            approved_renames[path] = matched_rename
            continue

        if file_keys:
            migrated_ok = behavior_migrated is None or all(
                item[2] in {"A", "B", "C"} and item in behavior_migrated for item in file_keys
            )
            if (
                key not in head_files and spellings.get(key) == {path} and flags and "" not in flags
                and migrated_ok and not any(f" file={key} " in failure for failure in failures)
                and not checkout_path.exists() and not checkout_path.is_symlink()
            ):
                retirements[path] = set(flags)
            elif not any(f" file={key} " in failure for failure in failures):
                retirement_failures.append(
                    f"SOURCE_TEXT_RATCHET_RETIREMENT_INVALID file={path} reason=unapproved_runtime_deletion"
                )
            continue

        matched_flags: set[str] = set()
        matched_helper = False
        top_match = _TOP_LEVEL_RUNTIME_FILE.fullmatch(path)
        top_is_registered = False
        if top_match is not None and base_spans:
            stem_re = re.compile(rb"\b" + re.escape(top_match.group(2).encode("utf-8")) + rb"\.")
            top_is_registered = any(stem_re.search(entry_bytes) is not None for _, _, _, entry_bytes in base_spans)
        if (
            not catalog_errors
            and key not in head_files
            and not checkout_path.exists()
            and not checkout_path.is_symlink()
        ):
            for entry in retire_entries_by_path.get(key, ()):
                tests = entry.get("behavior_tests")
                if not (
                    str(entry["file"]) == path
                    and isinstance(tests, list)
                    and bool(tests)
                    and _matches_deleted_runtime_blob(root, revision, entry)
                    and _matches_behavior_tests(root, tests)
                    and {(test["lane"], test["test"]) for test in tests} <= head_runs
                ):
                    continue
                flag_value = str(entry["validation_flag"]).strip()
                if flag_value:
                    matched_flags.add(flag_value)
                elif not top_is_registered:
                    matched_helper = True
        if matched_flags:
            retirements[path] = matched_flags
        elif matched_helper:
            helper_retirements.add(path)
        else:
            retirement_failures.append(
                f"SOURCE_TEXT_RATCHET_RETIREMENT_INVALID file={path} reason=unapproved_zero_row_retirement"
            )

    if not retirements and not helper_retirements and not approved_renames:
        return {}, retirement_failures

    all_retired_paths = set(retirements) | helper_retirements
    retired_flag_names = {flag for selected in retirements.values() for flag in selected}
    if retirements:
        if registry_blobs is None:
            retirement_failures.append(
                "SOURCE_TEXT_RATCHET_RETIREMENT_INVALID reason=registry_blobs_unavailable"
            )
            return {}, retirement_failures
        base, head = registry_blobs
        head_folded = head.lower()
        retired_key_set = {_ratchet_path(path) for path in retirements}
        if not retired_flag_names or any(
            not files_by_flag.get(flag, set()) <= retired_key_set for flag in retired_flag_names
        ):
            retirement_failures.append(
                "SOURCE_TEXT_RATCHET_RETIREMENT_INVALID reason=incomplete_flag_retirement"
            )
            return {}, retirement_failures
        flags = {flag.encode("ascii") for flag in retired_flag_names}
        projected, removed_flags = _project_registry_entries(base, flags)
        if (
            removed_flags != flags
            or projected != head
            or any(b'"' + flag.lower() + b'"' in head_folded for flag in flags)
        ):
            retirement_failures.append(
                "SOURCE_TEXT_RATCHET_RETIREMENT_INVALID reason=registry_projection_mismatch"
            )
            return {}, retirement_failures
    elif helper_retirements and not approved_renames:
        if registry_present and (registry_blobs is None or registry_blobs[0] != registry_blobs[1]):
            retirement_failures.append(
                "SOURCE_TEXT_RATCHET_RETIREMENT_INVALID reason=registry_modified_during_helper_retirement"
            )
            return {}, retirement_failures

    if all_retired_paths and not _matches_retired_project_if_present(root, revision, all_retired_paths):
        retirement_failures.append(
            "SOURCE_TEXT_RATCHET_RETIREMENT_INVALID reason=project_projection_mismatch"
        )
        return {}, retirement_failures
    if retirement_failures:
        return {}, retirement_failures

    result: dict[str, set[str]] = {}
    for path, selected in sorted(retirements.items()):
        print(f"SOURCE_TEXT_RATCHET_BEHAVIOR_RETIREMENT_VERIFIED file={path} flags={','.join(sorted(selected))}")
        result[path] = selected
    for path in sorted(helper_retirements):
        print(f"SOURCE_TEXT_RATCHET_HELPER_RETIREMENT_VERIFIED file={path}")
        result[path] = set()
    for old_path, new_path in sorted(approved_renames.items()):
        print(f"SOURCE_TEXT_RATCHET_RENAME_VERIFIED old={old_path} new={new_path}")
        result[old_path] = set()
    return result, []

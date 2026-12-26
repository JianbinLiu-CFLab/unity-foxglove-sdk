"""Verify exact retirement of non-default Structural known failures."""

from __future__ import annotations

import os
import posixpath
import re
import subprocess
import xml.etree.ElementTree as ET
from collections import defaultdict
from pathlib import Path, PurePosixPath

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
_DECOMPOSED_RUNTIME_FILE = re.compile(r"(Packages/[^/]+/Tests/Runtime)/Decomposed/([^/]+)/.+\.cs")


def _runtime_rename_map(root: Path, revision: str) -> dict[str, str]:
    """Return committed Git rename mappings (old_path -> new_path) for runtime validation files."""
    renamed = subprocess.run(
        ["git", "diff", "--find-renames", "--diff-filter=R", "--name-status", "-z", revision, "HEAD"],
        cwd=root, capture_output=True, check=True,
    ).stdout.split(b"\0")
    mapping: dict[str, str] = {}
    for index in range(0, len(renamed) - 2, 3):
        status = os.fsdecode(renamed[index])
        if not status.startswith("R"):
            continue
        old_path = os.fsdecode(renamed[index + 1])
        new_path = os.fsdecode(renamed[index + 2])
        if _RUNTIME_VALIDATION_PATH.fullmatch(old_path):
            mapping[old_path] = new_path
    return mapping


def _all_deleted_runtime_validations(root: Path, revision: str) -> set[str]:
    """Find every committed deletion of a runtime validation path, including Git-detected renames."""
    deleted = subprocess.run(
        ["git", "diff", "--no-renames", "--diff-filter=D", "--name-only", "-z", revision, "HEAD"],
        cwd=root, capture_output=True, check=True,
    ).stdout.split(b"\0")
    return {path for path in map(os.fsdecode, deleted) if _RUNTIME_VALIDATION_PATH.fullmatch(path)}


def _deleted_runtime_validations(root: Path, revision: str) -> set[str]:
    """Find committed runtime validation deletions and exclude Git-detected moves."""
    paths = _all_deleted_runtime_validations(root, revision)
    if not paths:
        return set()
    return paths - set(_runtime_rename_map(root, revision))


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


def _matches_msbuild_spec(spec: str, rel: str) -> bool:
    """Return whether a semicolon-separated MSBuild Include/Exclude/Remove spec matches rel."""
    rel_posix = PurePosixPath(rel)
    for item in spec.split(";"):
        pattern = item.strip().replace("\\", "/")
        if not pattern:
            continue
        if pattern == rel:
            return True
        if ("*" in pattern or "?" in pattern) and rel_posix.match(pattern):
            return True
    return False


def _compile_conditions_for_path(project_bytes: bytes, path: str) -> tuple[bool, set[str]]:
    """Parse project XML and return (compiled, conditions) for path while honoring Condition/Exclude/Remove."""
    project_dir = posixpath.dirname(_RUNTIME_PROJECT)
    if not path.startswith(project_dir + "/"):
        return True, {""}
    rel = posixpath.relpath(path, project_dir)
    try:
        root_elem = ET.fromstring(project_bytes)
    except ET.ParseError:
        return False, set()

    conditions: set[str] = set()
    for group in root_elem.iter():
        if group.tag.rsplit("}", 1)[-1] != "ItemGroup":
            continue
        group_cond = (group.attrib.get("Condition") or "").strip()
        for child in group:
            if child.tag.rsplit("}", 1)[-1] != "Compile":
                continue
            remove_spec = (child.attrib.get("Remove") or "").strip()
            if remove_spec and _matches_msbuild_spec(remove_spec, rel):
                return False, set()
            include_spec = (child.attrib.get("Include") or "").strip()
            if not include_spec or not _matches_msbuild_spec(include_spec, rel):
                continue
            exclude_spec = (child.attrib.get("Exclude") or "").strip()
            if exclude_spec and _matches_msbuild_spec(exclude_spec, rel):
                continue
            elem_cond = (child.attrib.get("Condition") or "").strip()
            combined = "&&".join(part for part in (group_cond, elem_cond) if part)
            conditions.add(combined)
    return bool(conditions), conditions


def _is_compiled_preserving_condition(base_proj: bytes, head_proj: bytes, old_path: str, new_path: str) -> bool:
    """Require new_path to remain compiled in head_proj without introducing a stricter Condition or Exclude/Remove."""
    base_ok, base_conds = _compile_conditions_for_path(base_proj, old_path)
    head_ok, head_conds = _compile_conditions_for_path(head_proj, new_path)
    if not head_ok:
        return False
    if "" in head_conds:
        return True
    return base_ok and bool(head_conds & base_conds)


def _registry_entries_by_flag(content: bytes, spans: list[tuple[int, int, bytes, bytes]]) -> dict[str, bytes]:
    """Map each registry flag string to its exact raw source bytes."""
    return {flag.decode("ascii"): content[start:end] for start, end, flag, _ in spans}


def _is_preserving_runtime_rename(
    root: Path,
    revision: str,
    old_path: str,
    new_path: str,
    registry_blobs: tuple[bytes, bytes] | None,
    project_blobs: tuple[bytes, bytes] | None,
    flags_by_path: dict[str, set[str]],
    base_spans: list[tuple[int, int, bytes, bytes]],
    head_spans: list[tuple[int, int, bytes, bytes]],
) -> bool:
    """Allow a Git rename to bypass retirement only when scope, compilation condition, and Registry execution semantics stay intact."""
    if not _RUNTIME_VALIDATION_PATH.fullmatch(new_path):
        return False
    target = root / new_path
    if not target.is_file() or target.is_symlink():
        return False
    if _path_exists_in_repo_or_rev(root, revision, _RUNTIME_PROJECT):
        if project_blobs is None:
            return False
        if not _is_compiled_preserving_condition(project_blobs[0], project_blobs[1], old_path, new_path):
            return False
    if _path_exists_in_repo_or_rev(root, revision, RETIREMENT_REGISTRY):
        if registry_blobs is None:
            return False
        base_reg, head_reg = registry_blobs
        base_raw_by_flag = _registry_entries_by_flag(base_reg, base_spans)
        head_raw_by_flag = _registry_entries_by_flag(head_reg, head_spans)
        old_flags = set(flags_by_path.get(_ratchet_path(old_path), set()))
        old_top = _TOP_LEVEL_RUNTIME_FILE.fullmatch(old_path)
        if old_top is not None:
            stem_re = re.compile(rb"\b" + re.escape(old_top.group(2).encode("utf-8")) + rb"\.")
            for _, _, flag, entry_bytes in base_spans:
                if stem_re.search(entry_bytes) is not None:
                    old_flags.add(flag.decode("ascii"))
        new_top = _TOP_LEVEL_RUNTIME_FILE.fullmatch(new_path)
        for flag in old_flags:
            if not flag:
                continue
            if flag not in base_raw_by_flag or flag not in head_raw_by_flag:
                return False
            base_entry = base_raw_by_flag[flag]
            head_entry = head_raw_by_flag[flag]
            if head_entry == base_entry:
                continue
            if old_top is None or new_top is None:
                return False
            projected_entry = re.sub(
                rb"\b" + re.escape(old_top.group(2).encode("utf-8")) + rb"\.",
                new_top.group(2).encode("utf-8") + b".",
                base_entry,
            )
            if head_entry != projected_entry:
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


def _runtime_validation_stem(path: str) -> tuple[str, str] | None:
    """Return (runtime_root, stem) for a top-level runtime validation or its Decomposed companion."""
    for pattern in (_TOP_LEVEL_RUNTIME_FILE, _DECOMPOSED_RUNTIME_FILE):
        match = pattern.fullmatch(path)
        if match is not None:
            return match.group(1), match.group(2)
    return None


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

    all_deleted = _all_deleted_runtime_validations(root, revision) - structural_paths
    rename_map = _runtime_rename_map(root, revision)
    candidates: set[str] = set()
    for path in all_deleted:
        new_path = rename_map.get(path)
        if new_path is not None and _is_preserving_runtime_rename(
            root, revision, path, new_path, registry_blobs, project_blobs, flags_by_path, base_spans, head_spans
        ):
            continue
        candidates.add(path)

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
    for entry in replacements:
        if entry.get("class") == "RETIRE":
            retire_entries_by_path[_ratchet_path(entry["file"])].append(entry)

    retirements: dict[str, set[str]] = {}
    helper_retirements: set[str] = set()
    retirement_failures: list[str] = []
    for path in sorted(candidates):
        key = _ratchet_path(path)
        flags = flags_by_path.get(key, set())
        file_keys = keys_by_path.get(key, set())
        checkout_path = root / path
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

    if not retirements and not helper_retirements:
        return {}, retirement_failures

    all_approved_paths = set(retirements) | helper_retirements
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
    else:
        if registry_present and (registry_blobs is None or registry_blobs[0] != registry_blobs[1]):
            retirement_failures.append(
                "SOURCE_TEXT_RATCHET_RETIREMENT_INVALID reason=registry_modified_during_helper_retirement"
            )
            return {}, retirement_failures

    if not _matches_retired_project_if_present(root, revision, all_approved_paths):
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
    return result, []

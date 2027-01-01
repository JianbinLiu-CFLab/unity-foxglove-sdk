"""Enforce source-size, partial-type, phase-path, and naming-hygiene guards."""

from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from pathlib import Path
from typing import Iterable, Mapping

REPOSITORY_ROOT = Path(__file__).resolve().parents[2]
if str(REPOSITORY_ROOT) not in sys.path:
    sys.path.insert(0, str(REPOSITORY_ROOT))

from Scripts.architecture.naming_hygiene import (  # noqa: E402
    PHASE_PATTERN,
    is_zero_exemption_path,
    naming_hygiene_prefixes,
    phase_prefixes,
)
from Scripts.architecture.reviewed_renames import completed_renames, load_reviewed_renames  # noqa: E402
from Scripts.package.package_catalog import package_root_for_path  # noqa: E402

BASELINE_PATH = REPOSITORY_ROOT / "Scripts" / "architecture" / "structure_guard_baseline.json"
CODE_SUFFIXES = {".cs", ".py"}
FILE_LIMIT = 1000
PARTIAL_LIMIT = 2000
PARTIAL_PATTERN = re.compile(
    r"\bpartial\s+(?:(?:class|struct|interface)|record(?:\s+(?:class|struct))?)\s+([A-Za-z_]\w*)"
)
TYPE_PATTERN = re.compile(r"\b(?:class|struct|interface|enum|record(?:\s+(?:class|struct))?)\s+([A-Za-z_]\w*)")
NAMESPACE_PATTERN = re.compile(r"\bnamespace\s+([A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*)")


def _relative_path(path: str | Path) -> str:
    """Return a repository-style path with forward slashes."""
    normalized = Path(path).as_posix()
    while normalized.startswith("./"):
        normalized = normalized[2:]
    return normalized


def _is_excluded(path: str) -> bool:
    """Return whether a tracked source path is outside the guard scope."""
    parts = Path(path).parts
    return "third-party" in parts or "Generated" in parts or path.endswith(".g.cs")


def line_count(path: Path) -> int:
    """Count physical lines, including a final unterminated line."""
    content = path.read_bytes()
    if not content:
        return 0
    return content.count(b"\n") + (0 if content.endswith(b"\n") else 1)


def _source_paths(root: Path, tracked_paths: Iterable[str]) -> list[str]:
    """Return in-scope tracked C# and Python paths."""
    return sorted(
        path
        for path in (_relative_path(item) for item in tracked_paths)
        if Path(path).suffix in CODE_SUFFIXES and not _is_excluded(path) and (root / path).is_file()
    )


def _namespace(source: str) -> str:
    """Return the first declared namespace or an empty namespace key."""
    match = NAMESPACE_PATTERN.search(source)
    return match.group(1) if match else ""


def _partial_names(source: str) -> set[str]:
    """Return partial type names declared in one source file."""
    return {match.group(1) for match in PARTIAL_PATTERN.finditer(source)}


def _package_root(path: str) -> str:
    """Return the package identity used in a partial-type key."""
    normalized = _relative_path(path)
    package = package_root_for_path(normalized)
    if package is not None:
        return package[0]
    parts = Path(normalized).parts
    return parts[0] if parts else ""


def _partial_key(path: str, namespace: str, name: str) -> str:
    """Build the stable serialized key for a partial type."""
    return "|".join((_package_root(path), namespace, name))


def _partial_totals(root: Path, paths: Iterable[str]) -> dict[str, int]:
    """Return total line counts grouped by package, namespace, and partial type."""
    totals: dict[str, int] = {}
    for path in paths:
        if Path(path).suffix != ".cs":
            continue
        source = (root / path).read_text(encoding="utf-8", errors="replace")
        names = _partial_names(source)
        if not names:
            continue
        namespace = _namespace(source)
        count = line_count(root / path)
        for name in names:
            key = _partial_key(path, namespace, name)
            totals[key] = totals.get(key, 0) + count
    return totals


def _phase_prefixes(paths: Iterable[str]) -> set[str]:
    """Return baseline prefixes for phase-numbered path segments."""
    return phase_prefixes(paths)


def _naming_hygiene_prefixes(paths: Iterable[str]) -> set[str]:
    """Return baseline prefixes for non-phase naming-hygiene violations."""
    return naming_hygiene_prefixes(paths)


def tracked_paths(root: Path) -> list[str]:
    """Return paths reported by git ls-files for a repository root."""
    completed = subprocess.run(
        ["git", "-C", str(root), "ls-files", "-z"],
        check=False,
        capture_output=True,
        text=True,
        encoding="utf-8",
    )
    if completed.returncode != 0:
        raise RuntimeError(completed.stderr.strip() or "git ls-files failed")
    return [line for line in completed.stdout.split("\0") if line]


def tracked_paths_at_revision(root: Path, revision: str) -> list[str]:
    """Return paths reported by git ls-tree for a trusted revision."""
    completed = subprocess.run(
        ["git", "-C", str(root), "ls-tree", "-r", "-z", "--name-only", revision],
        check=False,
        capture_output=True,
        text=True,
        encoding="utf-8",
    )
    if completed.returncode != 0:
        raise RuntimeError(completed.stderr.strip() or "git ls-tree failed")
    return [line for line in completed.stdout.split("\0") if line]


def measured_tree(root: Path, paths: Iterable[str]) -> dict[str, object]:
    """Measure current source ceilings, phase prefixes, and naming-hygiene prefixes."""
    path_list = [_relative_path(item) for item in paths]
    source_paths = _source_paths(root, path_list)
    counts = {path: line_count(root / path) for path in source_paths}
    partials = _partial_totals(root, source_paths)
    return {
        "files": {path: count for path, count in counts.items() if count > FILE_LIMIT},
        "partial_types": {key: count for key, count in partials.items() if count > PARTIAL_LIMIT},
        "phase_paths": sorted(_phase_prefixes(path_list)),
        "naming_hygiene_paths": sorted(_naming_hygiene_prefixes(path_list)),
    }


def _normalise_baseline(value: object) -> dict[str, object]:
    """Return a baseline with the expected sections and scalar values."""
    if not isinstance(value, dict):
        raise ValueError("baseline must be a JSON object")
    files = value.get("files", {})
    partial_types = value.get("partial_types", {})
    phase_paths = value.get("phase_paths", [])
    naming_hygiene_paths = value.get("naming_hygiene_paths", [])
    if (
        not isinstance(files, dict)
        or not isinstance(partial_types, dict)
        or not isinstance(phase_paths, list)
        or not isinstance(naming_hygiene_paths, list)
    ):
        raise ValueError("baseline sections have invalid types")
    return {
        "files": {str(path): int(limit) for path, limit in files.items()},
        "partial_types": {str(key): int(limit) for key, limit in partial_types.items()},
        "phase_paths": [str(path) for path in phase_paths],
        "naming_hygiene_paths": [str(path) for path in naming_hygiene_paths],
    }


def load_baseline(path: Path = BASELINE_PATH) -> dict[str, object]:
    """Load and validate a structure-guard baseline JSON file."""
    return _normalise_baseline(json.loads(path.read_text(encoding="utf-8")))


def load_baseline_at_revision(root: Path, revision: str) -> dict[str, object] | None:
    """Load the baseline file from a git revision, if that revision has one."""
    relative = _relative_path(BASELINE_PATH.relative_to(root))
    verified = subprocess.run(
        ["git", "-C", str(root), "rev-parse", "--verify", f"{revision}^{{commit}}"],
        check=False,
        capture_output=True,
        text=True,
    )
    if verified.returncode != 0:
        raise RuntimeError(verified.stderr.strip() or "git revision verification failed")
    listed = subprocess.run(
        ["git", "-C", str(root), "ls-tree", "-r", "--name-only", revision, "--", relative],
        check=False,
        capture_output=True,
        text=True,
    )
    if listed.returncode != 0:
        raise RuntimeError(listed.stderr.strip() or "git baseline path lookup failed")
    if not listed.stdout.splitlines():
        return None
    completed = subprocess.run(
        ["git", "-C", str(root), "show", f"{revision}:{relative}"],
        check=False,
        capture_output=True,
        text=True,
    )
    if completed.returncode != 0:
        raise RuntimeError(completed.stderr.strip() or "git baseline load failed")
    return _normalise_baseline(json.loads(completed.stdout))


def baseline_integrity_violations(
    baseline: dict[str, object],
    base_baseline: dict[str, object] | None,
    base_phase_paths: set[str] | None = None,
    renamed_ceilings: Mapping[str, Mapping[str, int]] | None = None,
    base_naming_hygiene_paths: set[str] | None = None,
) -> list[str]:
    """Reject baseline additions, public-surface exemptions, and ceiling growth."""
    errors: list[str] = []
    for section in ("phase_paths", "naming_hygiene_paths"):
        for path in sorted(baseline.get(section, [])):
            if is_zero_exemption_path(path):
                errors.append(f"BASELINE {section} zero_exemption={path}")

    if base_baseline is None:
        return errors

    for section in ("files", "partial_types"):
        current = baseline[section]
        base = {**base_baseline[section], **(renamed_ceilings or {}).get(section, {})}
        for key, limit in sorted(current.items()):
            if key not in base:
                errors.append(f"BASELINE {section} added={key} limit={limit}")
            elif int(limit) > int(base[key]):
                errors.append(
                    f"BASELINE {section} raised={key} base={base[key]} head={limit}"
                )

    added_phase_paths = set(baseline["phase_paths"]) - set(base_baseline["phase_paths"])
    if base_phase_paths is not None:
        added_phase_paths -= base_phase_paths
    errors.extend(f"BASELINE phase_paths added={path}" for path in sorted(added_phase_paths))

    added_naming_paths = set(baseline.get("naming_hygiene_paths", [])) - set(
        base_baseline.get("naming_hygiene_paths", [])
    )
    if base_naming_hygiene_paths is not None:
        added_naming_paths -= base_naming_hygiene_paths
    errors.extend(f"BASELINE naming_hygiene_paths added={path}" for path in sorted(added_naming_paths))
    return errors


def _declared_types(root: Path, keys: Iterable[str], revision: str | None = None) -> set[str]:
    """Return which of the given types, partial or not, a revision or the working tree declares."""
    wanted = set(keys)
    names = sorted({key.rsplit("|", 1)[1] for key in wanted})
    found = subprocess.run(
        ["git", "grep", "-l", "-z", "-w", "-F", *(part for name in names for part in ("-e", name)), *([revision] if revision else []), "--", "*.cs"],
        cwd=root,
        check=False,
        capture_output=True,
        text=True,
        encoding="utf-8",
    )
    if found.returncode > 1:
        raise RuntimeError(found.stderr.strip() or "git grep failed")
    types: set[str] = set()
    for entry in found.stdout.split("\0")[:-1]:
        if revision:
            path = entry.removeprefix(f"{revision}:")
            content = subprocess.run(["git", "show", entry], cwd=root, check=True, capture_output=True).stdout
        else:
            path = entry
            content = (root / path).read_bytes()
        source = content.decode("utf-8-sig", errors="replace")
        types.update(_partial_key(path, _namespace(source), name) for name in TYPE_PATTERN.findall(source))
    return types & wanted


def reviewed_rename_ceilings(
    root: Path,
    revision: str,
    base_paths: Iterable[str],
    paths: Iterable[str],
    base_baseline: dict[str, object],
) -> tuple[set[str], dict[str, dict[str, int]]]:
    """Return the renamed paths and the baseline ceilings that the trusted base lists for this tree."""
    renames = load_reviewed_renames(root, revision)
    renamed_paths = completed_renames(renames["paths"], set(base_paths), set(paths))
    files = base_baseline["files"]
    ceilings = {
        "files": {new: renames["file_ceilings"].get(new, files[old]) for new, old in renamed_paths.items() if old in files}
    }
    if renames["partial_types"]:
        types = base_baseline["partial_types"]
        renamed_types = completed_renames(
            renames["partial_types"],
            set(types) | _declared_types(root, renames["partial_types"].values(), revision),
            _declared_types(root, renames["partial_types"]),
        )
        ceilings["partial_types"] = {new: types[old] for new, old in renamed_types.items() if old in types}
    return set(renamed_paths), ceilings


def stale_baseline_violations(
    root: Path,
    paths: Iterable[str],
    baseline: dict[str, object],
) -> list[str]:
    """Reject baseline entries that no longer match the measured tree."""
    path_list = [_relative_path(item) for item in paths]
    source_paths = _source_paths(root, path_list)
    counts = {path: line_count(root / path) for path in source_paths}
    partials = _partial_totals(root, source_paths)
    measured_phase_paths = _phase_prefixes(path_list)
    measured_naming_paths = _naming_hygiene_prefixes(path_list)
    errors: list[str] = []

    for path, ceiling in sorted(baseline["files"].items()):
        count = counts.get(path)
        if count is None:
            errors.append(f"BASELINE stale_file={path} reason=missing")
        elif count <= FILE_LIMIT:
            errors.append(f"BASELINE stale_file={path} reason=below-limit lines={count}")
        elif int(ceiling) > count:
            errors.append(f"BASELINE stale_file={path} ceiling={ceiling} measured={count}")

    for key, ceiling in sorted(baseline["partial_types"].items()):
        count = partials.get(key)
        if count is None:
            errors.append(f"BASELINE stale_partial_type={key} reason=missing")
        elif count <= PARTIAL_LIMIT:
            errors.append(f"BASELINE stale_partial_type={key} reason=below-limit lines={count}")
        elif int(ceiling) > count:
            errors.append(f"BASELINE stale_partial_type={key} ceiling={ceiling} measured={count}")

    for path in sorted(set(baseline["phase_paths"]) - measured_phase_paths):
        errors.append(f"BASELINE stale_phase_path={path}")
    for path in sorted(set(baseline.get("naming_hygiene_paths", [])) - measured_naming_paths):
        errors.append(f"BASELINE stale_naming_hygiene_path={path}")
    return errors


def violations(root: Path, paths: Iterable[str], baseline: dict[str, object]) -> list[str]:
    """Return all guard violations for a tracked repository tree."""
    path_list = [_relative_path(item) for item in paths]
    source_paths = _source_paths(root, path_list)
    file_baseline = baseline["files"]
    partial_baseline = baseline["partial_types"]
    phase_baseline = {path for path in baseline["phase_paths"] if not is_zero_exemption_path(path)}
    naming_baseline = {
        path for path in baseline.get("naming_hygiene_paths", []) if not is_zero_exemption_path(path)
    }
    errors: list[str] = []
    for path in source_paths:
        count = line_count(root / path)
        ceiling = file_baseline.get(path, FILE_LIMIT)
        if count > ceiling:
            errors.append(f"G1 file={path} lines={count} limit={ceiling}")
    partials = _partial_totals(root, source_paths)
    for key, count in sorted(partials.items()):
        ceiling = partial_baseline.get(key, PARTIAL_LIMIT)
        if count > ceiling:
            errors.append(f"G2 partial_type={key} lines={count} limit={ceiling}")
    for prefix in sorted(_phase_prefixes(path_list) - phase_baseline):
        errors.append(f"G3 phase_path={prefix}")
    for prefix in sorted(_naming_hygiene_prefixes(path_list) - naming_baseline):
        errors.append(f"G4 naming_hygiene={prefix}")
    return errors


def update_baseline(root: Path, paths: Iterable[str], baseline: dict[str, object]) -> dict[str, object]:
    """Lower existing ceilings and remove obsolete entries without adding entries."""
    path_list = [_relative_path(item) for item in paths]
    source_paths = _source_paths(root, path_list)
    counts = {path: line_count(root / path) for path in source_paths}
    partials = _partial_totals(root, source_paths)
    files = {
        path: min(int(limit), counts[path])
        for path, limit in baseline["files"].items()
        if path in counts and counts[path] > FILE_LIMIT
    }
    partial_types = {
        key: min(int(limit), partials[key])
        for key, limit in baseline["partial_types"].items()
        if key in partials and partials[key] > PARTIAL_LIMIT
    }
    phase_paths = sorted(
        (set(baseline["phase_paths"]) & _phase_prefixes(path_list))
        - {p for p in baseline["phase_paths"] if is_zero_exemption_path(p)}
    )
    naming_hygiene_paths = sorted(
        (set(baseline.get("naming_hygiene_paths", [])) & _naming_hygiene_prefixes(path_list))
        - {p for p in baseline.get("naming_hygiene_paths", []) if is_zero_exemption_path(p)}
    )
    updated: dict[str, object] = {
        "files": files,
        "partial_types": partial_types,
        "phase_paths": phase_paths,
    }
    if naming_hygiene_paths or "naming_hygiene_paths" in baseline:
        updated["naming_hygiene_paths"] = naming_hygiene_paths
    return updated


def write_baseline(root: Path, paths: Iterable[str], path: Path = BASELINE_PATH) -> None:
    """Write an initial measured baseline or lower an existing baseline."""
    if path.exists():
        baseline = update_baseline(root, paths, load_baseline(path))
    else:
        baseline = measured_tree(root, paths)
    path.write_text(json.dumps(baseline, indent=2, sort_keys=True) + "\n", encoding="utf-8")


def main(argv: list[str] | None = None) -> int:
    """Run the structure guards or update their baseline."""
    parser = argparse.ArgumentParser()
    parser.add_argument("--write-baseline", action="store_true")
    parser.add_argument("--base-ref", default=None)
    args = parser.parse_args(argv)
    paths = tracked_paths(REPOSITORY_ROOT)
    if args.write_baseline:
        write_baseline(REPOSITORY_ROOT, paths)
        print("STRUCTURE_GUARDS_BASELINE_WRITTEN")
        return 0
    baseline = load_baseline()
    base_baseline = load_baseline_at_revision(REPOSITORY_ROOT, args.base_ref) if args.base_ref else None
    base_phase_paths = None
    base_naming_hygiene_paths = None
    renamed_ceilings = None
    if args.base_ref:
        base_paths = tracked_paths_at_revision(REPOSITORY_ROOT, args.base_ref)
        base_phase_paths = _phase_prefixes(base_paths)
        base_naming_hygiene_paths = _naming_hygiene_prefixes(base_paths)
        if base_baseline is not None:
            renamed_paths, renamed_ceilings = reviewed_rename_ceilings(
                REPOSITORY_ROOT, args.base_ref, base_paths, paths, base_baseline
            )
            base_phase_paths |= _phase_prefixes(renamed_paths)
            base_naming_hygiene_paths |= _naming_hygiene_prefixes(renamed_paths)
    errors = stale_baseline_violations(REPOSITORY_ROOT, paths, baseline)
    errors.extend(
        baseline_integrity_violations(
            baseline,
            base_baseline,
            base_phase_paths,
            renamed_ceilings,
            base_naming_hygiene_paths,
        )
    )
    errors.extend(violations(REPOSITORY_ROOT, paths, baseline))
    if errors:
        print("\n".join(errors))
        return 1
    print("STRUCTURE_GUARDS_OK")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

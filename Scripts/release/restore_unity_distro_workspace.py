#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Prepare and recover the persistent Unity distro workspace journal."""

from __future__ import annotations

import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import uuid


DISTROS = {"humble", "lyrical"}
STATE_VERSION = 4
STATE_DIRECTORY = ".u2f-distro-swap"
FORWARD_OPERATIONS = "operations"
RESTORE_OPERATIONS = "restore_operations"


def _project(workspace: Path) -> Path:
    """Return the Unity project directory under a runner workspace."""
    return workspace / "Unity2Foxglove"


def _state_root(workspace: Path) -> Path:
    """Return the persistent distro journal directory."""
    return _project(workspace) / STATE_DIRECTORY


def _atomic_write_json(path: Path, value: object) -> None:
    """Write a JSON journal through a flushed temporary file and atomic replace."""
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(f".{path.name}.{uuid.uuid4().hex}.tmp")
    try:
        with temporary.open("w", encoding="utf-8", newline="\n") as handle:
            json.dump(value, handle, indent=2, sort_keys=True)
            handle.write("\n")
            handle.flush()
            os.fsync(handle.fileno())
        os.replace(temporary, path)
    finally:
        temporary.unlink(missing_ok=True)


def _atomic_copy(source: Path, destination: Path) -> None:
    """Copy a tracked backup through a temporary file and atomic replace."""
    destination.parent.mkdir(parents=True, exist_ok=True)
    temporary = destination.with_name(f".{destination.name}.{uuid.uuid4().hex}.tmp")
    try:
        shutil.copy2(source, temporary)
        with temporary.open("r+b") as handle:
            handle.flush()
            os.fsync(handle.fileno())
        os.replace(temporary, destination)
    finally:
        temporary.unlink(missing_ok=True)


def _move_once(source: Path, destination: Path) -> bool:
    """Move one journal directory when ownership is unambiguous."""
    source_exists = source.exists()
    destination_exists = destination.exists()
    if not source_exists and destination_exists:
        return False
    if not source_exists and not destination_exists:
        raise RuntimeError(f"Missing journal source and destination: {source} -> {destination}")
    if source_exists and destination_exists:
        raise RuntimeError(f"Journal move has two owners: {source} and {destination}")
    destination.parent.mkdir(parents=True, exist_ok=True)
    shutil.move(str(source), str(destination))
    return True


def _git_bytes(project: Path, relative_path: str) -> bytes | None:
    """Read one tracked file from the current checkout, if it exists."""
    completed = subprocess.run(
        ["git", "-C", str(project.parent), "show", f"HEAD:{relative_path}"],
        stdout=subprocess.PIPE,
        stderr=subprocess.DEVNULL,
        check=False,
    )
    if completed.returncode != 0:
        return None
    return completed.stdout


def _git_head(project: Path) -> str | None:
    """Return the current checkout SHA, if Git is available."""
    completed = subprocess.run(
        ["git", "-C", str(project.parent), "rev-parse", "HEAD"],
        stdout=subprocess.PIPE,
        stderr=subprocess.DEVNULL,
        text=True,
        check=False,
    )
    if completed.returncode != 0:
        return None
    return completed.stdout.strip() or None


def _sha256(path: Path) -> str:
    """Return the SHA-256 digest of a file."""
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def _tracked_backup_matches(project: Path, backup: Path, relative_path: str) -> bool:
    """Check that a backup has the exact bytes tracked by the current HEAD."""
    head_bytes = _git_bytes(project, relative_path)
    return head_bytes is not None and _sha256(backup) == hashlib.sha256(head_bytes).hexdigest()


def _relative(project: Path, path: Path) -> str:
    """Return a project-relative POSIX path for journal storage."""
    return path.relative_to(project).as_posix()


def _absolute(project: Path, relative_path: str) -> Path:
    """Resolve a journal path while rejecting paths outside the Unity project."""
    root = project.resolve()
    candidate = (root / Path(relative_path)).resolve()
    if candidate == root or root not in candidate.parents:
        raise RuntimeError(f"Journal path escapes the Unity project: {relative_path}")
    return candidate


def _write_state(state_path: Path, state: dict[str, object]) -> None:
    """Persist the complete journal state atomically."""
    _atomic_write_json(state_path, state)


def _set_operation_status(
    state_path: Path,
    state: dict[str, object],
    operation_group: str,
    index: int,
    status: str,
) -> None:
    """Persist one operation status transition."""
    operations = state.get(operation_group)
    if not isinstance(operations, list) or index < 0 or index >= len(operations):
        raise RuntimeError(f"Invalid journal operation index: {operation_group}[{index}]")
    operation = operations[index]
    if not isinstance(operation, dict):
        raise RuntimeError("Journal operation is not an object")
    operation["status"] = status
    _write_state(state_path, state)


def _prepare(workspace: Path, distro: str, run_id: str) -> None:
    """Capture tracked backups and execute the explicit forward cache swap."""
    if distro not in DISTROS:
        raise RuntimeError(f"Unsupported distro: {distro}")
    if run_id and any(character not in "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._-" for character in run_id):
        raise RuntimeError("run id contains an unsupported character")

    project = _project(workspace)
    packages = project / "Packages"
    manifest = packages / "manifest.json"
    lock = packages / "packages-lock.json"
    state_root = _state_root(workspace)
    state_path = state_root / f"{distro}.state.json"
    if state_path.exists():
        raise RuntimeError(f"Distro recovery journal already exists: {state_path}")
    if not manifest.is_file():
        raise RuntimeError(f"Unity manifest is missing: {manifest}")

    token = run_id or uuid.uuid4().hex
    manifest_backup = state_root / f"{distro}-{token}.manifest.json"
    lock_backup = state_root / f"{distro}-{token}.lock.json"
    _atomic_copy(manifest, manifest_backup)
    if lock.is_file():
        _atomic_copy(lock, lock_backup)
        lock_backup_relative: str | None = _relative(project, lock_backup)
    else:
        lock_backup_relative = None

    library = project / "Library"
    jazzy = project / "Library-jazzy"
    target = project / f"Library-{distro}"
    prior_jazzy = project / f"Library-jazzy-prior-{token}"
    had_library = library.is_dir()
    had_jazzy = jazzy.is_dir()
    had_target = target.is_dir()

    operations: list[dict[str, object]] = []
    if had_library and had_jazzy:
        operations.append({
            "source": _relative(project, jazzy),
            "target": _relative(project, prior_jazzy),
            "status": "pending",
        })
    if had_library:
        operations.append({
            "source": _relative(project, library),
            "target": _relative(project, jazzy),
            "status": "pending",
        })
    if had_target:
        operations.append({
            "source": _relative(project, target),
            "target": _relative(project, library),
            "status": "pending",
        })

    restore_operations: list[dict[str, object]] = [
        {
            "source": _relative(project, library),
            "target": _relative(project, target),
            "status": "pending",
            "optional": True,
            "kind": "active",
        },
    ]
    state: dict[str, object] = {
        "version": STATE_VERSION,
        "distro": distro,
        "checkout_sha": _git_head(project),
        "run_id": token,
        "manifest_backup": _relative(project, manifest_backup),
        "lock_backup": lock_backup_relative,
        "had_library": had_library,
        "had_jazzy": had_jazzy,
        "had_target": had_target,
        "activation_started": False,
        "phase": "prepared",
        FORWARD_OPERATIONS: operations,
        RESTORE_OPERATIONS: restore_operations,
    }
    _write_state(state_path, state)

    for index, operation in enumerate(operations):
        _set_operation_status(state_path, state, FORWARD_OPERATIONS, index, "moving")
        _move_once(
            _absolute(project, str(operation["source"])),
            _absolute(project, str(operation["target"])),
        )
        _set_operation_status(state_path, state, FORWARD_OPERATIONS, index, "done")

    state["phase"] = "distro_active"
    state["activation_started"] = True
    _write_state(state_path, state)


def _quarantine(workspace: Path, paths: list[Path]) -> None:
    """Move ambiguous workspace caches to a disposable recovery directory."""
    existing = [path for path in paths if path.exists()]
    if not existing:
        return
    root = workspace / "build" / f"unity-workspace-recovery-{uuid.uuid4().hex}"
    root.mkdir(parents=True, exist_ok=True)
    for path in existing:
        destination = root / path.name
        if destination.exists():
            destination = root / f"{path.name}-{uuid.uuid4().hex}"
        shutil.move(str(path), str(destination))


def _restore_tracked_files(project: Path, state: dict[str, object]) -> None:
    """Restore tracked backups only when checkout identity and bytes still match."""
    checkout_sha = state.get("checkout_sha")
    current_sha = _git_head(project)
    if not isinstance(checkout_sha, str) or not checkout_sha or not current_sha or checkout_sha != current_sha:
        return

    manifest_backup = _absolute(project, str(state["manifest_backup"]))
    manifest_relative = "Unity2Foxglove/Packages/manifest.json"
    manifest = project / "Packages/manifest.json"
    if not manifest_backup.is_file() or not _tracked_backup_matches(project, manifest_backup, manifest_relative):
        return
    _atomic_copy(manifest_backup, manifest)

    lock_backup_value = state.get("lock_backup")
    lock = project / "Packages/packages-lock.json"
    lock_relative = "Unity2Foxglove/Packages/packages-lock.json"
    head_lock = _git_bytes(project, lock_relative)
    if lock_backup_value:
        lock_backup = _absolute(project, str(lock_backup_value))
        if lock_backup.is_file() and _tracked_backup_matches(project, lock_backup, lock_relative):
            _atomic_copy(lock_backup, lock)
    elif head_lock is None:
        lock.unlink(missing_ok=True)


def _recover_forward_operations(project: Path, state_path: Path, state: dict[str, object]) -> None:
    """Reverse forward moves using per-operation status and actual directory ownership."""
    operations = state.get(FORWARD_OPERATIONS)
    if not isinstance(operations, list):
        raise RuntimeError("Distro recovery journal has no forward operation list")
    for index in range(len(operations) - 1, -1, -1):
        operation = operations[index]
        if not isinstance(operation, dict):
            raise RuntimeError("Distro recovery journal contains an invalid forward operation")
        status = operation.get("status")
        if status == "reversed" or status == "pending":
            continue
        if status not in {"moving", "done", "reversing"}:
            raise RuntimeError(f"Unknown forward operation status: {status}")
        source = _absolute(project, str(operation["target"]))
        destination = _absolute(project, str(operation["source"]))
        source_exists = source.exists()
        destination_exists = destination.exists()
        if source_exists and not destination_exists:
            _set_operation_status(state_path, state, FORWARD_OPERATIONS, index, "reversing")
            _move_once(source, destination)
            _set_operation_status(state_path, state, FORWARD_OPERATIONS, index, "reversed")
        elif not source_exists and destination_exists:
            _set_operation_status(state_path, state, FORWARD_OPERATIONS, index, "reversed")
        elif source_exists and destination_exists:
            if status in {"moving", "reversing"}:
                _set_operation_status(state_path, state, FORWARD_OPERATIONS, index, "reversed")
            else:
                raise RuntimeError(f"Recovery cannot determine directory ownership: {source} and {destination}")
        elif status in {"moving", "reversing"}:
            raise RuntimeError(f"Completed journal move lost both paths: {source} and {destination}")


def _recover_restore_operations(
    project: Path,
    state_path: Path,
    state: dict[str, object],
    kinds: set[str],
) -> None:
    """Restore active, canonical, and Jazzy caches with persistent reverse progress."""
    operations = state.get(RESTORE_OPERATIONS)
    if not isinstance(operations, list):
        raise RuntimeError("Distro recovery journal has no restore operation list")
    for index, operation in enumerate(operations):
        if not isinstance(operation, dict):
            raise RuntimeError("Distro recovery journal contains an invalid restore operation")
        if operation.get("kind") not in kinds:
            continue
        status = operation.get("status")
        if status == "done":
            continue
        if status not in {"pending", "moving", "reversing"}:
            raise RuntimeError(f"Unknown restore operation status: {status}")
        source = _absolute(project, str(operation["source"]))
        destination = _absolute(project, str(operation["target"]))
        source_exists = source.exists()
        destination_exists = destination.exists()
        optional = bool(operation.get("optional"))
        if source_exists and not destination_exists:
            _set_operation_status(state_path, state, RESTORE_OPERATIONS, index, "moving")
            _move_once(source, destination)
            _set_operation_status(state_path, state, RESTORE_OPERATIONS, index, "done")
        elif not source_exists and destination_exists:
            _set_operation_status(state_path, state, RESTORE_OPERATIONS, index, "done")
        elif not source_exists and not destination_exists:
            if optional:
                _set_operation_status(state_path, state, RESTORE_OPERATIONS, index, "done")
            else:
                raise RuntimeError(f"Required restore paths are missing: {source} and {destination}")
        elif status in {"moving", "reversing"}:
            raise RuntimeError(f"Restore operation has two owners: {source} and {destination}")
        else:
            raise RuntimeError(f"Recovery cannot determine restore ownership: {source} and {destination}")


def _cleanup_state_files(project: Path, state: dict[str, object], state_path: Path) -> None:
    """Remove backups and the journal only after all recovery operations succeed."""
    for key in ("manifest_backup", "lock_backup"):
        value = state.get(key)
        if value:
            _absolute(project, str(value)).unlink(missing_ok=True)
    state_path.unlink(missing_ok=True)


def _quarantine_corrupt_state(workspace: Path, state_path: Path) -> None:
    """Retryable quarantine for malformed journals and their unknown caches."""
    if ".corrupt-" not in state_path.name:
        corrupt = state_path.with_name(f"{state_path.name}.corrupt-{uuid.uuid4().hex}")
        state_path.replace(corrupt)
    else:
        corrupt = state_path
    project = _project(workspace)
    distro = corrupt.name.split(".", 1)[0]
    for backup in corrupt.parent.glob(f"{distro}-*.manifest.json"):
        backup.unlink(missing_ok=True)
    for backup in corrupt.parent.glob(f"{distro}-*.lock.json"):
        backup.unlink(missing_ok=True)
    _quarantine(
        workspace,
        [
            project / "Library",
            project / "Library-jazzy",
            project / "Library-humble",
            project / "Library-lyrical",
            *project.glob("Library-jazzy-prior-*"),
        ],
    )
    corrupt.unlink(missing_ok=True)


def _restore_new_state(workspace: Path, state_path: Path) -> None:
    """Recover one versioned journal or quarantine it when it is unusable."""
    project = _project(workspace)
    try:
        state = json.loads(state_path.read_text(encoding="utf-8"))
        if not isinstance(state, dict) or state.get("version") != STATE_VERSION or state.get("distro") not in DISTROS:
            raise ValueError("unsupported journal schema")
        _write_state(state_path, {**state, "phase": "restoring"})
        state["phase"] = "restoring"
        if bool(state.get("activation_started")):
            _recover_restore_operations(project, state_path, state, {"active"})
        _recover_forward_operations(project, state_path, state)
        _restore_tracked_files(project, state)
        _cleanup_state_files(project, state, state_path)
    except (json.JSONDecodeError, KeyError, OSError, TypeError, ValueError, RuntimeError):
        _quarantine_corrupt_state(workspace, state_path)


def _legacy_tracked_restore(workspace: Path, project: Path, distro: str) -> None:
    """Restore legacy tracked backups only when their bytes match current HEAD."""
    manifest_backup = workspace / "build" / f"phase195-manifest-{distro}.json"
    manifest = project / "Packages/manifest.json"
    if manifest_backup.is_file() and _tracked_backup_matches(project, manifest_backup, "Unity2Foxglove/Packages/manifest.json"):
        _atomic_copy(manifest_backup, manifest)
    lock_backup = workspace / "build" / f"phase195-lock-{distro}.json"
    lock = project / "Packages/packages-lock.json"
    if lock_backup.is_file() and _tracked_backup_matches(project, lock_backup, "Unity2Foxglove/Packages/packages-lock.json"):
        _atomic_copy(lock_backup, lock)
    manifest_backup.unlink(missing_ok=True)
    lock_backup.unlink(missing_ok=True)


def _restore_legacy(workspace: Path, marker: Path) -> None:
    """Recover the legacy marker conservatively without guessing cache ownership."""
    project = _project(workspace)
    try:
        state = json.loads(marker.read_text(encoding="utf-8"))
        distro = state.get("distro") if isinstance(state, dict) else None
        if distro not in DISTROS:
            raise ValueError("invalid legacy distro marker")
        library = project / "Library"
        jazzy = project / "Library-jazzy"
        target = project / f"Library-{distro}"
        prior = sorted(project.glob("Library-jazzy-prior-*"))
        if not library.exists() and jazzy.exists() and not target.exists() and len(prior) <= 1:
            _move_once(jazzy, library)
            if prior and not jazzy.exists():
                _move_once(prior[0], jazzy)
        elif not library.exists() and jazzy.exists() and target.exists():
            _quarantine(workspace, [jazzy, target, *prior])
        elif not library.exists() and not jazzy.exists() and target.exists():
            _quarantine(workspace, [target, *prior])
        elif library.exists() and not jazzy.exists() and target.exists():
            _quarantine(workspace, [library, target, *prior])
        elif library.exists() and jazzy.exists() and target.exists():
            _quarantine(workspace, [library, jazzy, target, *prior])
        elif library.exists() and jazzy.exists() and not target.exists():
            _quarantine(workspace, [library, jazzy, *prior])
        elif library.exists() and not jazzy.exists() and not target.exists():
            _quarantine(workspace, [library, *prior])
        elif not library.exists() and not jazzy.exists() and not target.exists() and prior:
            _quarantine(workspace, prior)
        _legacy_tracked_restore(workspace, project, distro)
        marker.unlink(missing_ok=True)
    except (json.JSONDecodeError, OSError, TypeError, ValueError, RuntimeError):
        _quarantine_corrupt_state(workspace, marker)


def _restore(workspace: Path) -> None:
    """Recover all versioned and legacy journals left on a runner."""
    state_root = _state_root(workspace)
    if state_root.is_dir():
        for temporary in state_root.glob("*.tmp"):
            temporary.unlink(missing_ok=True)
        state_paths = sorted(state_root.glob("*.state.json")) + sorted(state_root.glob("*.state.json.corrupt-*"))
        for state_path in state_paths:
            if state_path.exists():
                _restore_new_state(workspace, state_path)
        _cleanup_orphan_backups(state_root)
    legacy_root = workspace / "build"
    if legacy_root.is_dir():
        markers = sorted(legacy_root.glob("phase195-distro-swap-*.json"))
        markers += sorted(legacy_root.glob("phase195-distro-swap-*.json.corrupt-*"))
        for marker in markers:
            if marker.exists():
                _restore_legacy(workspace, marker)
    if state_root.is_dir() and not any(state_root.iterdir()):
        state_root.rmdir()


def _cleanup_orphan_backups(state_root: Path) -> None:
    """Remove manifest and lock backups that have no surviving journal reference."""
    referenced: set[str] = set()
    journal_paths = list(state_root.glob("*.state.json")) + list(state_root.glob("*.state.json.corrupt-*"))
    for journal in journal_paths:
        try:
            state = json.loads(journal.read_text(encoding="utf-8"))
        except (OSError, json.JSONDecodeError):
            continue
        if isinstance(state, dict):
            for key in ("manifest_backup", "lock_backup"):
                value = state.get(key)
                if isinstance(value, str):
                    referenced.add(Path(value).name)
    for pattern in ("*.manifest.json", "*.lock.json"):
        for backup in state_root.glob(pattern):
            if backup.name not in referenced:
                backup.unlink(missing_ok=True)


def _parse_args(argv: list[str]) -> argparse.Namespace:
    """Parse the prepare or recovery command line."""
    parser = argparse.ArgumentParser()
    parser.add_argument("--workspace", required=True, type=Path)
    parser.add_argument("--prepare", action="store_true")
    parser.add_argument("--distro", choices=sorted(DISTROS))
    parser.add_argument("--run-id", default="")
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    """Run one workspace preparation or recovery operation."""
    args = _parse_args(argv or sys.argv[1:])
    workspace = args.workspace.resolve()
    if args.prepare:
        if not args.distro:
            raise SystemExit("--distro is required with --prepare")
        _prepare(workspace, args.distro, args.run_id)
    else:
        _restore(workspace)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

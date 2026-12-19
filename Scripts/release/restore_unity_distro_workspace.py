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
import re
import shutil
import subprocess
import sys
import uuid


DISTROS = {"humble", "lyrical"}
STATE_VERSION = 4
STATE_DIRECTORY = ".u2f-distro-swap"
FORWARD_OPERATIONS = "operations"
RESTORE_OPERATIONS = "restore_operations"
VALID_PHASES = {"prepared", "distro_active", "restoring"}
VALID_FORWARD_STATUSES = {"pending", "moving", "done", "reversing", "reversed"}
VALID_RESTORE_STATUSES = {"pending", "moving", "reversing", "done"}
VALID_STATE_KEYS = {
    "version",
    "distro",
    "checkout_sha",
    "run_id",
    "manifest_backup",
    "lock_backup",
    "had_library",
    "had_jazzy",
    "had_target",
    "activation_started",
    "phase",
    FORWARD_OPERATIONS,
    RESTORE_OPERATIONS,
}
RUN_ID_PATTERN = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$")
GIT_SHA_PATTERN = re.compile(r"^[0-9a-fA-F]{40,64}$")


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
    os.rename(source, destination)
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
    raw = project / Path(relative_path)
    _reject_symlink_chain(project, raw)
    candidate = (root / Path(relative_path)).resolve()
    if candidate == root or root not in candidate.parents:
        raise RuntimeError(f"Journal path escapes the Unity project: {relative_path}")
    return candidate


def _reject_symlink_chain(root: Path, candidate: Path) -> None:
    """Reject symlinks along a candidate path relative to its expected root."""
    if root.is_symlink():
        raise ValueError(f"Recovery root cannot be a symlink: {root}")
    try:
        relative = candidate.relative_to(root)
    except ValueError as exc:
        raise ValueError(f"Path escapes expected root: {candidate}") from exc
    current = root
    for part in relative.parts:
        current = current / part
        if current.is_symlink():
            raise ValueError(f"Recovery path cannot traverse a symlink: {current}")


def _validate_run_id(run_id: str) -> str:
    """Validate that a journal run identifier is a safe single path token."""
    if not isinstance(run_id, str) or ".." in run_id or not RUN_ID_PATTERN.fullmatch(run_id):
        raise ValueError("Invalid recovery journal run_id")
    return run_id


def _git_toplevel(workspace: Path) -> Path | None:
    """Return the Git worktree root when workspace is the repository root."""
    has_git_marker = (workspace / ".git").exists()
    completed = subprocess.run(
        ["git", "-C", str(workspace), "rev-parse", "--show-toplevel"],
        stdout=subprocess.PIPE,
        stderr=subprocess.DEVNULL,
        text=True,
        check=False,
    )
    if completed.returncode != 0:
        if has_git_marker:
            raise RuntimeError(f"Failed to verify Git worktree root for recovery workspace: {workspace}")
        return None
    root_text = completed.stdout.strip()
    if not root_text:
        if has_git_marker:
            raise RuntimeError(f"Empty Git worktree root for recovery workspace: {workspace}")
        return None
    root = Path(root_text).resolve()
    if os.path.normcase(str(root)) != os.path.normcase(str(workspace.resolve())):
        if has_git_marker:
            raise RuntimeError(f"Git worktree root mismatch for recovery workspace: {workspace}")
        return None
    return root


def _reject_tracked_recovery_state(workspace: Path) -> None:
    """Refuse recovery journals, backups, or legacy markers tracked in Git."""
    if _git_toplevel(workspace) is None:
        return
    completed = subprocess.run(
        [
            "git",
            "-C",
            str(workspace),
            "ls-files",
            "-z",
            "--",
            ":(icase)Unity2Foxglove/.u2f-distro-swap",
            ":(icase)build",
        ],
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        check=False,
    )
    if completed.returncode != 0:
        raise RuntimeError("Failed to inspect Git-tracked recovery state paths")
    tracked = [
        entry.decode("utf-8", errors="replace")
        for entry in completed.stdout.split(b"\0")
        if entry
    ]
    blocked: list[str] = []
    for tracked_path in tracked:
        normalized = tracked_path.replace("\\", "/").lower()
        if (
            normalized == "unity2foxglove/.u2f-distro-swap"
            or normalized.startswith("unity2foxglove/.u2f-distro-swap/")
            or normalized.startswith("build/phase195-distro-swap-")
            or normalized.startswith("build/phase195-manifest-")
            or normalized.startswith("build/phase195-lock-")
        ):
            blocked.append(tracked_path)
    if blocked:
        raise RuntimeError(
            "Refusing Git-tracked Unity recovery state files: " + ", ".join(sorted(blocked))
        )


def _validated_backup_path(project: Path, value: object, expected_name: str) -> Path:
    """Validate that a backup path matches the exact schema location in .u2f-distro-swap."""
    expected_relative = f"{STATE_DIRECTORY}/{expected_name}"
    if not isinstance(value, str) or value != expected_relative:
        raise ValueError(f"Unexpected recovery backup path: {value!r}")
    state_root = (project / STATE_DIRECTORY).resolve()
    resolved = _absolute(project, value)
    if resolved.parent != state_root or resolved.name != expected_name:
        raise ValueError(f"Backup path escapes recovery state directory: {value}")
    return resolved


def _validated_cache_dir(project: Path, value: object, allowed_names: set[str]) -> Path:
    """Validate that a journal move endpoint is an allowlisted direct cache child."""
    if not isinstance(value, str) or value not in allowed_names:
        raise ValueError(f"Disallowed recovery directory path: {value!r}")
    project_root = project.resolve()
    resolved = _absolute(project, value)
    if resolved.parent != project_root or resolved.name != value:
        raise ValueError(f"Recovery directory escapes Unity project root: {value}")
    return resolved


def _validate_journal_state(project: Path, state_path: Path, state: object) -> dict[str, object]:
    """Validate every journal field, backup path, and move path against a strict allowlist."""
    if not isinstance(state, dict):
        raise ValueError("Recovery journal must be a JSON object")
    if not set(state.keys()).issubset(VALID_STATE_KEYS):
        raise ValueError("Recovery journal contains unsupported keys")
    version = state.get("version")
    if type(version) is not int or version != STATE_VERSION:
        raise ValueError("Unsupported recovery journal version")
    distro = state.get("distro")
    if not isinstance(distro, str) or distro not in DISTROS:
        raise ValueError("Unsupported recovery journal distro")
    if state_path.name != f"{distro}.state.json":
        raise ValueError("Recovery journal filename does not match distro")
    run_id = _validate_run_id(state.get("run_id"))
    phase = state.get("phase")
    if not isinstance(phase, str) or phase not in VALID_PHASES:
        raise ValueError("Unsupported recovery journal phase")
    activation_started = state.get("activation_started")
    if type(activation_started) is not bool:
        raise ValueError("Recovery journal activation_started must be boolean")
    if phase == "prepared" and activation_started:
        raise ValueError("Prepared recovery journal cannot mark activation_started")
    if phase == "distro_active" and not activation_started:
        raise ValueError("Active recovery journal must mark activation_started")
    checkout_sha = state.get("checkout_sha")
    if checkout_sha is not None and (
        not isinstance(checkout_sha, str) or not GIT_SHA_PATTERN.fullmatch(checkout_sha)
    ):
        raise ValueError("Invalid recovery journal checkout_sha")
    for flag in ("had_library", "had_jazzy", "had_target"):
        if flag in state and type(state[flag]) is not bool:
            raise ValueError(f"Recovery journal {flag} must be boolean")

    _validated_backup_path(project, state.get("manifest_backup"), f"{distro}-{run_id}.manifest.json")
    lock_backup = state.get("lock_backup")
    if lock_backup is not None:
        _validated_backup_path(project, lock_backup, f"{distro}-{run_id}.lock.json")

    allowed_cache_names = {
        "Library",
        "Library-jazzy",
        f"Library-{distro}",
        f"Library-jazzy-prior-{run_id}",
    }
    allowed_forward_pairs = (
        ("Library-jazzy", f"Library-jazzy-prior-{run_id}"),
        ("Library", "Library-jazzy"),
        (f"Library-{distro}", "Library"),
    )
    forward_operations = state.get(FORWARD_OPERATIONS)
    if not isinstance(forward_operations, list) or len(forward_operations) > len(allowed_forward_pairs):
        raise ValueError("Invalid recovery forward operation list")
    last_rank = -1
    for operation in forward_operations:
        if not isinstance(operation, dict) or set(operation.keys()) != {"source", "target", "status"}:
            raise ValueError("Recovery forward operation must have exact schema fields")
        source = operation.get("source")
        target = operation.get("target")
        status = operation.get("status")
        if status not in VALID_FORWARD_STATUSES:
            raise ValueError(f"Invalid forward operation status: {status!r}")
        pair = (source, target)
        if pair not in allowed_forward_pairs:
            raise ValueError(f"Disallowed forward operation pair: {pair!r}")
        rank = allowed_forward_pairs.index(pair)
        if rank <= last_rank:
            raise ValueError(f"Out-of-order or duplicate forward operation: {pair!r}")
        last_rank = rank
        _validated_cache_dir(project, source, allowed_cache_names)
        _validated_cache_dir(project, target, allowed_cache_names)

    restore_operations = state.get(RESTORE_OPERATIONS)
    if not isinstance(restore_operations, list) or len(restore_operations) != 1:
        raise ValueError("Invalid recovery restore operation list")
    restore_op = restore_operations[0]
    if not isinstance(restore_op, dict) or set(restore_op.keys()) != {"source", "target", "status", "optional", "kind"}:
        raise ValueError("Recovery restore operation must have exact schema fields")
    if restore_op.get("source") != "Library" or restore_op.get("target") != f"Library-{distro}":
        raise ValueError("Disallowed restore operation endpoints")
    if restore_op.get("kind") != "active" or type(restore_op.get("optional")) is not bool:
        raise ValueError("Invalid restore operation metadata")
    if restore_op.get("status") not in VALID_RESTORE_STATUSES:
        raise ValueError("Invalid restore operation status")
    _validated_cache_dir(project, restore_op["source"], allowed_cache_names)
    _validated_cache_dir(project, restore_op["target"], allowed_cache_names)
    return state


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
    if run_id:
        try:
            _validate_run_id(run_id)
        except ValueError as exc:
            raise RuntimeError(str(exc)) from exc
    _reject_tracked_recovery_state(workspace)

    project = _project(workspace)
    packages = project / "Packages"
    manifest = packages / "manifest.json"
    lock = packages / "packages-lock.json"
    state_root = _state_root(workspace)
    if state_root.is_symlink():
        raise RuntimeError(f"Recovery state directory cannot be a symlink: {state_root}")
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
        os.rename(path, destination)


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
    sources = {operation["source"] for operation in operations if isinstance(operation, dict)}
    for index in range(len(operations) - 1, -1, -1):
        operation = operations[index]
        if not isinstance(operation, dict):
            raise RuntimeError("Distro recovery journal contains an invalid forward operation")
        status = operation.get("status")
        if status not in VALID_FORWARD_STATUSES:
            raise RuntimeError(f"Unknown forward operation status: {status}")
        source = _absolute(project, str(operation["target"]))
        destination = _absolute(project, str(operation["source"]))
        source_exists = source.exists()
        destination_exists = destination.exists()
        if status in {"pending", "reversed"}:
            # A target that is also another move's source may legitimately hold that move's cache.
            if not destination_exists or (source_exists and operation["target"] not in sources):
                raise RuntimeError(f"Journal status {status} contradicts the layout: {destination} and {source}")
            continue
        if source_exists and not destination_exists:
            _set_operation_status(state_path, state, FORWARD_OPERATIONS, index, "reversing")
            _move_once(source, destination)
            _set_operation_status(state_path, state, FORWARD_OPERATIONS, index, "reversed")
        elif not source_exists and destination_exists:
            _set_operation_status(state_path, state, FORWARD_OPERATIONS, index, "reversed")
        elif source_exists and destination_exists:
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
    """Remove allowlisted backups and the journal only after all recovery operations succeed."""
    distro = str(state["distro"])
    run_id = _validate_run_id(state.get("run_id"))
    manifest_backup = _validated_backup_path(
        project,
        state.get("manifest_backup"),
        f"{distro}-{run_id}.manifest.json",
    )
    manifest_backup.unlink(missing_ok=True)
    lock_value = state.get("lock_backup")
    if lock_value is not None:
        lock_backup = _validated_backup_path(
            project,
            lock_value,
            f"{distro}-{run_id}.lock.json",
        )
        lock_backup.unlink(missing_ok=True)
    state_path.unlink(missing_ok=True)


def _quarantine_corrupt_state(workspace: Path, state_path: Path) -> None:
    """Retryable quarantine for malformed journals and their unknown caches."""
    if ".corrupt-" not in state_path.name:
        corrupt = state_path.with_name(f"{state_path.name}.corrupt-{uuid.uuid4().hex}")
        state_path.replace(corrupt)
    else:
        corrupt = state_path
    project = _project(workspace)
    state_root = _state_root(workspace)
    if state_root.is_dir() and not state_root.is_symlink() and corrupt.parent.resolve() == state_root.resolve():
        distro = corrupt.name.split(".", 1)[0]
        if distro in DISTROS:
            for pattern in (f"{distro}-*.manifest.json", f"{distro}-*.lock.json"):
                for backup in state_root.glob(pattern):
                    if not backup.is_symlink():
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
        if state_path.is_symlink() or ".corrupt-" in state_path.name:
            raise ValueError("corrupt or symlinked recovery journal")
        raw_state = json.loads(state_path.read_text(encoding="utf-8"))
        state = _validate_journal_state(project, state_path, raw_state)
        _write_state(state_path, {**state, "phase": "restoring"})
        state["phase"] = "restoring"
        if bool(state.get("activation_started")):
            _recover_restore_operations(project, state_path, state, {"active"})
        _recover_forward_operations(project, state_path, state)
        _restore_tracked_files(project, state)
        _cleanup_state_files(project, state, state_path)
    except (KeyError, TypeError, ValueError, RuntimeError) as exc:
        print(f"Quarantining unusable recovery journal {state_path}: {exc}", file=sys.stderr, flush=True)
        _quarantine_corrupt_state(workspace, state_path)


def _legacy_tracked_restore(workspace: Path, project: Path, distro: str) -> None:
    """Restore legacy tracked backups only when their bytes match current HEAD."""
    manifest_backup = workspace / "build" / f"phase195-manifest-{distro}.json"
    manifest = project / "Packages/manifest.json"
    if (
        not manifest_backup.is_symlink()
        and manifest_backup.is_file()
        and _tracked_backup_matches(project, manifest_backup, "Unity2Foxglove/Packages/manifest.json")
    ):
        _atomic_copy(manifest_backup, manifest)
    lock_backup = workspace / "build" / f"phase195-lock-{distro}.json"
    lock = project / "Packages/packages-lock.json"
    if (
        not lock_backup.is_symlink()
        and lock_backup.is_file()
        and _tracked_backup_matches(project, lock_backup, "Unity2Foxglove/Packages/packages-lock.json")
    ):
        _atomic_copy(lock_backup, lock)
    if not manifest_backup.is_symlink():
        manifest_backup.unlink(missing_ok=True)
    if not lock_backup.is_symlink():
        lock_backup.unlink(missing_ok=True)


def _restore_legacy(workspace: Path, marker: Path) -> None:
    """Recover the legacy marker conservatively without guessing cache ownership."""
    project = _project(workspace)
    try:
        if marker.is_symlink() or ".corrupt-" in marker.name:
            raise ValueError("corrupt or symlinked legacy distro marker")
        state = json.loads(marker.read_text(encoding="utf-8"))
        distro = state.get("distro") if isinstance(state, dict) else None
        if distro not in DISTROS or marker.name != f"phase195-distro-swap-{distro}.json":
            raise ValueError("invalid legacy distro marker")
        library = project / "Library"
        jazzy = project / "Library-jazzy"
        target = project / f"Library-{distro}"
        prior = sorted(project.glob("Library-jazzy-prior-*"))
        if not library.exists() and jazzy.exists() and not target.exists() and len(prior) <= 1:
            _move_once(jazzy, library)
            if prior and not jazzy.exists():
                _move_once(prior[0], jazzy)
        else:
            _quarantine(workspace, [library, jazzy, target, *prior])
        _legacy_tracked_restore(workspace, project, distro)
        marker.unlink(missing_ok=True)
    except (TypeError, ValueError, RuntimeError) as exc:
        print(f"Quarantining unusable legacy distro marker {marker}: {exc}", file=sys.stderr, flush=True)
        _quarantine_corrupt_state(workspace, marker)


def _restore(workspace: Path) -> None:
    """Recover all versioned and legacy journals left on a runner."""
    _reject_tracked_recovery_state(workspace)
    state_root = _state_root(workspace)
    if state_root.is_symlink():
        raise RuntimeError(f"Recovery state directory cannot be a symlink: {state_root}")
    if state_root.is_dir():
        for temporary in state_root.glob("*.tmp"):
            if not temporary.is_symlink():
                temporary.unlink(missing_ok=True)
        state_paths = sorted(state_root.glob("*.state.json")) + sorted(state_root.glob("*.state.json.corrupt-*"))
        for state_path in state_paths:
            if state_path.exists() or state_path.is_symlink():
                _restore_new_state(workspace, state_path)
        _cleanup_orphan_backups(state_root)
    legacy_root = workspace / "build"
    if legacy_root.is_dir() and not legacy_root.is_symlink():
        markers = sorted(legacy_root.glob("phase195-distro-swap-*.json"))
        markers += sorted(legacy_root.glob("phase195-distro-swap-*.json.corrupt-*"))
        for marker in markers:
            if marker.exists() or marker.is_symlink():
                _restore_legacy(workspace, marker)
    if state_root.is_dir() and not state_root.is_symlink() and not any(state_root.iterdir()):
        state_root.rmdir()


def _cleanup_orphan_backups(state_root: Path) -> None:
    """Remove manifest and lock backups that have no surviving journal reference."""
    referenced: set[str] = set()
    journal_paths = list(state_root.glob("*.state.json")) + list(state_root.glob("*.state.json.corrupt-*"))
    for journal in journal_paths:
        if journal.is_symlink():
            continue
        try:
            state = json.loads(journal.read_text(encoding="utf-8"))
        except (OSError, json.JSONDecodeError):
            continue
        if isinstance(state, dict):
            for key in ("manifest_backup", "lock_backup"):
                value = state.get(key)
                if isinstance(value, str) and value.startswith(f"{STATE_DIRECTORY}/"):
                    referenced.add(Path(value).name)
    for pattern in ("*.manifest.json", "*.lock.json"):
        for backup in state_root.glob(pattern):
            if not backup.is_symlink() and backup.name not in referenced:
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

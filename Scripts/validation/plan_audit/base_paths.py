"""Locate audited files in a base revision that precedes the package folder move."""

from __future__ import annotations

import json
import subprocess
from collections.abc import Callable
from pathlib import Path

FORMER_PACKAGE_FOLDERS = {
    "Packages/backends/dev.terun.foxglove/": "Packages/dev.unity2foxglove.sdk/",
    "Packages/ros2/dev.terun.ros2.bridge/": "Packages/dev.unity2foxglove.ros2bridge/",
}
GitReader = Callable[[list[str]], str]


def base_location(base_revision: str, path: str, git: GitReader) -> str:
    """Return where the base keeps a path: in the former package folder only if the base lacks the current one."""
    for current, former in FORMER_PACKAGE_FOLDERS.items():
        if path.startswith(current):
            moved = not git(["git", "ls-tree", base_revision, "--", current.rstrip("/")]).strip()
            return former + path[len(current):] if moved else path
    return path


def read_base(base_revision: str, path: str, git: GitReader) -> str:
    """Read one file of the base, whose package may still be in its former folder."""
    try:
        return git(["git", "show", f"{base_revision}:{path}"])
    except subprocess.CalledProcessError:
        former = base_location(base_revision, path, git)
        if former == path:
            raise
        return git(["git", "show", f"{base_revision}:{former}"])


def _unchanged_moves(folder: str, base_folder: str, base_revision: str, root: Path, git: GitReader) -> set[str]:
    """Return the current paths of base files that only changed their package folder."""
    moved: dict[str, str] = {}
    for line in git(["git", "ls-tree", "-r", base_revision, "--", base_folder]).splitlines():
        metadata, former = line.split("\t", 1)
        current = folder + former[len(base_folder):]
        if (root / current).is_file() and not (root / former).is_file():
            moved[current] = metadata.split()[2]
    if not moved:
        return set()
    blobs = git(["git", "hash-object", "--", *moved]).splitlines()
    return {current for (current, expected), actual in zip(moved.items(), blobs, strict=True) if actual == expected}


def owner_base_paths(folder: str, renames_path: str, base_revision: str, root: Path, git: GitReader) -> set[str] | None:
    """Return the owner paths that the base vouches for: its own files, the renames it lists, and unchanged files of a moved package."""
    try:
        base_folder = base_location(base_revision, folder, git)
        if base_folder != folder:
            return _unchanged_moves(folder, base_folder, base_revision, root, git)
        tracked = set(git(["git", "ls-tree", "-r", "--name-only", base_revision, "--", folder, renames_path]).splitlines())
        renames = json.loads(git(["git", "show", f"{base_revision}:{renames_path}"])) if renames_path in tracked else {}
    except (OSError, subprocess.CalledProcessError, subprocess.TimeoutExpired):
        return None
    return tracked | {new for old, new in renames.items() if old in tracked and not (root / old).is_file()}

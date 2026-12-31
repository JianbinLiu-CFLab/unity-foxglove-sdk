"""Expand base-trusted lifecycle owner rename manifests fail-closed."""

from __future__ import annotations

from pathlib import Path


def expand_owner_renames(
    tracked: set[str],
    renames: object,
    root: Path,
) -> set[str] | None:
    """Return allowed replacement paths listed on the base for removed owner files.

    Accepts either a single destination string or a non-empty list of non-empty
    destination strings per source path (for 1-to-N splits). Returns ``None`` if
    the manifest shape is invalid.
    """
    if not isinstance(renames, dict):
        return None
    allowed: set[str] = set()
    for old, target in renames.items():
        if not isinstance(old, str) or not old:
            return None
        if isinstance(target, str) and target:
            targets = [target]
        elif isinstance(target, list) and target and all(isinstance(item, str) and item for item in target):
            targets = target
        else:
            return None
        if old in tracked and not (root / old).is_file():
            allowed.update(targets)
    return tracked | allowed

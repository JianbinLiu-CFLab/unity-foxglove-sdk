"""Read the reviewed renames that a structural guard accepts from its trusted base revision."""

from __future__ import annotations

import json
import subprocess
from collections.abc import Collection, Mapping
from pathlib import Path

RENAMES_REL = "Scripts/architecture/reviewed_renames.json"
SECTIONS = ("paths", "partial_types", "file_ceilings")


def load_reviewed_renames(repository: Path, revision: str) -> dict[str, dict]:
    """Return the rename list of a revision, or empty sections if that revision has none."""
    def git(*arguments: str) -> str:
        """Run Git in the repository and return its output."""
        completed = subprocess.run(["git", "-C", str(repository), *arguments], check=False, capture_output=True, text=True, encoding="utf-8")
        if completed.returncode != 0:
            raise RuntimeError(completed.stderr.strip() or f"git {arguments[0]} failed for {revision}")
        return completed.stdout

    if not git("ls-tree", "--full-tree", "--name-only", revision, "--", RENAMES_REL).strip():
        return {section: {} for section in SECTIONS}
    renames = json.loads(git("show", f"{revision}:{RENAMES_REL}"))
    if (
        not isinstance(renames, dict)
        or set(renames) != set(SECTIONS)
        or not all(isinstance(section, dict) for section in renames.values())
    ):
        raise ValueError(f"{RENAMES_REL} must contain exactly the objects {', '.join(SECTIONS)}")
    for section in ("paths", "partial_types"):
        if len(set(renames[section].values())) != len(renames[section]):
            raise ValueError(f"{RENAMES_REL} lists one new name twice in {section}")
    ceilings = renames["file_ceilings"]
    if not set(ceilings) <= set(renames["paths"].values()) or not all(type(limit) is int for limit in ceilings.values()):
        raise ValueError(f"{RENAMES_REL} has a ceiling that is no number or belongs to no renamed file")
    return renames


def completed_renames(renames: Mapping[str, str], base: Collection[str], head: Collection[str]) -> dict[str, str]:
    """Map each new name to its original, for listed renames of a base name that is gone from the head."""
    return {new: old for old, new in renames.items() if old in base and new not in base and old not in head}

# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Locate datasets; this module must not need third-party packages."""

from __future__ import annotations

import os
import sys
from pathlib import Path

# True in the executable, where these files have no folder of their own.
FROZEN = getattr(sys, "frozen", False)


def program_root(program: Path) -> Path:
    """Return the repository that contains the executable, or else the folder of the executable."""
    repositories = (path for path in program.parents if (path / "Tools" / "ros2_datasets").is_dir())
    return next(repositories, program.parent)


REPO_ROOT = program_root(Path(sys.executable).resolve()) if FROZEN else Path(__file__).resolve().parents[2]


def resolve_dataset(name: str, dataset_root: str | None = None) -> Path:
    """Resolve a bag name against --dataset-root, U2F_DATASET_ROOT or <repo>/datasets."""
    root = dataset_root or os.environ.get("U2F_DATASET_ROOT") or REPO_ROOT / "datasets"
    return (Path(root) / name).resolve()

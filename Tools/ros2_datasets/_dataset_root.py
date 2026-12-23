# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Locate datasets; this module must not need third-party packages."""

from __future__ import annotations

import os
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]


def resolve_dataset(name: str, dataset_root: str | None = None) -> Path:
    """Resolve a bag name against --dataset-root, U2F_DATASET_ROOT or <repo>/datasets."""
    root = dataset_root or os.environ.get("U2F_DATASET_ROOT") or REPO_ROOT / "datasets"
    return (Path(root) / name).resolve()

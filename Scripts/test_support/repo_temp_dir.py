"""Repository-local scratch roots for Python regression fixtures."""

from __future__ import annotations

import pathlib
import tempfile


_REPOSITORY_ROOT = pathlib.Path(__file__).resolve().parents[2]
_SCRATCH_ROOT = _REPOSITORY_ROOT / "build" / "Tests" / "python_scratch"


def temporary_directory(prefix: str) -> tempfile.TemporaryDirectory[str]:
    """Create one automatically cleaned test directory inside the repository build root."""
    _SCRATCH_ROOT.mkdir(parents=True, exist_ok=True)
    return tempfile.TemporaryDirectory(prefix=prefix, dir=_SCRATCH_ROOT)

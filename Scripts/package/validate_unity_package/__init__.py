"""Import-compatible package for Unity package validation."""

from __future__ import annotations

import sys as _phase192_sys
import types as _phase192_types
from pathlib import Path as _Phase192Path

_PHASE192_FACADE_FILE = _Phase192Path(__file__).resolve().parents[1] / "validate_unity_package.py"
__file__ = str(_PHASE192_FACADE_FILE)

from . import foundation as _phase192_foundation
from . import layout_contracts as _phase192_layout
from . import package_contracts as _phase192_package
from . import asset_contracts as _phase192_asset
from . import content_contracts as _phase192_content
from . import notice_contracts as _phase192_notice
from . import cli as _phase192_cli

_PHASE192_SECTION_MODULES = (
    _phase192_foundation,
    _phase192_layout,
    _phase192_package,
    _phase192_asset,
    _phase192_content,
    _phase192_notice,
    _phase192_cli,
)
_PHASE192_EXPORT_NAMES = set()
for _phase192_section in _PHASE192_SECTION_MODULES:
    for _phase192_name in _phase192_section.__all__:
        _PHASE192_EXPORT_NAMES.add(_phase192_name)
for _phase192_name in _PHASE192_EXPORT_NAMES:
    for _phase192_section in _PHASE192_SECTION_MODULES:
        if hasattr(_phase192_section, _phase192_name):
            globals()[_phase192_name] = getattr(_phase192_section, _phase192_name)
            break
for _phase192_section in _PHASE192_SECTION_MODULES:
    for _phase192_name in _PHASE192_EXPORT_NAMES:
        if _phase192_name in globals():
            _phase192_section.__dict__[_phase192_name] = globals()[_phase192_name]


class _Phase192PackageModule(_phase192_types.ModuleType):
    """Mirror facade state into the decomposed validator modules."""

    def __setattr__(self, name, value):
        """Mirror assignments into the decomposed implementation."""
        super().__setattr__(name, value)
        if (
            not name.startswith("__")
            and not name.startswith("_phase192_")
            and name not in {"_PHASE192_SECTION_MODULES", "_PHASE192_EXPORT_NAMES"}
        ):
            for _phase192_section in _PHASE192_SECTION_MODULES:
                if hasattr(_phase192_section, name):
                    setattr(_phase192_section, name, value)

    def __delattr__(self, name):
        """Mirror deletions into the decomposed implementation."""
        super().__delattr__(name)
        if (
            not name.startswith("__")
            and not name.startswith("_phase192_")
            and name not in {"_PHASE192_SECTION_MODULES", "_PHASE192_EXPORT_NAMES"}
        ):
            for _phase192_section in _PHASE192_SECTION_MODULES:
                if hasattr(_phase192_section, name):
                    try:
                        delattr(_phase192_section, name)
                    except AttributeError:
                        pass


__all__ = sorted(_PHASE192_EXPORT_NAMES)
_phase192_module = _phase192_sys.modules.get(__name__)
if _phase192_module is not None:
    _phase192_module.__class__ = _Phase192PackageModule
del _phase192_sys, _phase192_types, _Phase192Path, _PHASE192_FACADE_FILE
del _phase192_module, _phase192_section, _phase192_name

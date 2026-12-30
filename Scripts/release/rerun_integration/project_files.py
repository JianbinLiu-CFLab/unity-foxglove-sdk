# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Scaffold one isolated Unity project that contains a single product."""

from __future__ import annotations

import json
from pathlib import Path
import re
import shutil

from Scripts.package.package_catalog import PACKAGES

from .common import (
    LIVE_TRANSPORT_PACKAGES,
    LIVE_TRANSPORT_REGISTRY,
    REPO_ROOT,
    RERUN_PACKAGE,
    STANDARD_UNITY_PACKAGES,
    write_json,
)


def write_project_settings(source: Path, destination: Path) -> None:
    """Copy ProjectSettings.asset without the host project's scripting defines."""
    text, count = re.subn(
        r"(?m)^  scriptingDefineSymbols:(?: \{\})?\r?\n(?:    .*\r?\n)*",
        "  scriptingDefineSymbols: {}\n",
        source.read_text(encoding="utf-8"),
        count=1,
    )
    if count != 1:
        raise RuntimeError("ProjectSettings.asset has no scriptingDefineSymbols block")
    destination.write_text(text, encoding="utf-8")


def create_project(project: Path, package: str, live_transport: bool = False) -> None:
    """Create a Unity project that installs one product from this repository and imports its Rerun samples."""
    if project.exists() and any(project.iterdir()):
        raise RuntimeError(f"Project folder is not empty: {project}")
    settings = project / "ProjectSettings"
    settings.mkdir(parents=True)
    (project / "Assets").mkdir()
    source_settings = REPO_ROOT / "Unity2Foxglove" / "ProjectSettings"
    shutil.copy2(source_settings / "ProjectVersion.txt", settings / "ProjectVersion.txt")
    write_project_settings(source_settings / "ProjectSettings.asset", settings / "ProjectSettings.asset")
    source = REPO_ROOT / PACKAGES[package].directory
    declared = json.loads((source / "package.json").read_text(encoding="utf-8"))["dependencies"]
    manifest: dict[str, object] = {"dependencies": {
        **{name: version for name, version in STANDARD_UNITY_PACKAGES.items() if name not in declared},
        **(LIVE_TRANSPORT_PACKAGES if live_transport else {}),
        package: "file:" + source.resolve().as_posix(),
    }}
    if live_transport:
        manifest["scopedRegistries"] = [LIVE_TRANSPORT_REGISTRY]
    if package == RERUN_PACKAGE:
        shutil.copytree(source / "Samples~", project / "Assets" / "Samples" / "Rerun")
        manifest["testables"] = [package]
    write_json(project / "Packages" / "manifest.json", manifest)

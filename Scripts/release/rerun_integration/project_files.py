# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Scaffold one isolated temporary Unity project per Rerun integration mode."""

from __future__ import annotations

import json
from pathlib import Path
import re
import shutil

from .common import REPO_ROOT, STANDARD_UNITY_MODULES, write_json
from .editmode_tests import write_integration_tests
from .foxrun_generation import generate_foxrun_sources
from .il2cpp_builder import write_il2cpp_builder

_CAPTURE_PROBES = ("RerunCaptureProbe.cs", "RerunExplicitProbe.cs")


def write_project_settings(source: Path, destination: Path, defines: tuple[str, ...]) -> None:
    """Rewrite scriptingDefineSymbols in ProjectSettings.asset for one validation mode."""
    text = source.read_text(encoding="utf-8")
    pattern = re.compile(r"(?m)^  scriptingDefineSymbols:(?: \{\})?\r?\n(?:    .*\r?\n)*")
    if defines:
        value = ";".join(defines)
        replacement = f"  scriptingDefineSymbols:\n    Standalone: {value}\n"
    else:
        replacement = "  scriptingDefineSymbols: {}\n"
    text, count = pattern.subn(replacement, text, count=1)
    if count != 1:
        raise RuntimeError("ProjectSettings.asset has no scriptingDefineSymbols block")
    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_text(text, encoding="utf-8")


def write_capture_probes(project: Path, adapter_package: Path) -> Path:
    """Move the adapter's FoxRun capture probes into a project assembly the generator can target."""
    probe_root = project / "Assets" / "CaptureProbes"
    probe_root.mkdir(parents=True, exist_ok=True)
    runtime_tests = adapter_package / "Tests" / "Runtime"
    for name in _CAPTURE_PROBES:
        shutil.copy2(runtime_tests / name, probe_root / name)
    write_json(
        probe_root / "RerunCaptureProbes.asmdef",
        {
            "name": "RerunCaptureProbes",
            "references": ["Unity.FoxgloveSDK", "Unity.FoxgloveSDK.Rerun", "Unity.RerunSDK"],
            "autoReferenced": False,
        },
    )
    tests_asmdef = runtime_tests / "Unity.FoxgloveSDK.Rerun.Tests.asmdef"
    tests = json.loads(tests_asmdef.read_text(encoding="utf-8"))
    tests["references"] = [*tests.get("references", []), "RerunCaptureProbes"]
    write_json(tests_asmdef, tests)
    for name in _CAPTURE_PROBES:
        (runtime_tests / name).unlink()
    return probe_root


def manifest_path(project: Path) -> Path:
    """Return the UPM manifest.json path for a temporary Unity validation project."""
    return project / "Packages" / "manifest.json"


def enable_sensor_bridge(project: Path) -> None:
    """Include the optional Bridge only for the final sensor PlayMode run."""
    bridge = "dev.unity2foxglove.ros2bridge"
    path = manifest_path(project)
    manifest = json.loads(path.read_text(encoding="utf-8"))
    manifest["dependencies"][bridge] = "file:" + (REPO_ROOT / "Packages" / bridge).resolve().as_posix()
    tests = project / "PackageSources" / "dev.unity2foxglove.rerun" / "Tests" / "PlayMode"
    asmdef = tests / "Unity.FoxgloveSDK.Rerun.PlayModeTests.asmdef"
    assembly = json.loads(asmdef.read_text(encoding="utf-8"))
    assembly["references"].extend(["Unity2Foxglove.Ros2Bridge", "Unity2Foxglove.Ros2Bridge.Generated"])
    assembly["versionDefines"].append({
        "name": bridge, "expression": "", "define": "RERUN_SENSOR_BRIDGE_TEST",
    })
    write_json(asmdef, assembly)
    write_json(path, manifest)


def create_project(
    unity: Path,
    project: Path,
    rerun_sdk: Path,
    mode: str,
    include_sdk: bool,
    include_rerun: bool,
    include_adapter: bool,
    defines: tuple[str, ...],
) -> None:
    """Create a fresh isolated Unity project configured for one validation mode."""
    if project.exists():
        shutil.rmtree(project)
    project.mkdir(parents=True)
    (project / "Assets").mkdir()
    settings = project / "ProjectSettings"
    settings.mkdir()
    source_settings = REPO_ROOT / "Unity2Foxglove" / "ProjectSettings"
    shutil.copy2(source_settings / "ProjectVersion.txt", settings / "ProjectVersion.txt")
    shutil.copy2(source_settings / "ProjectSettings.asset", settings / "ProjectSettings.asset")
    write_project_settings(settings / "ProjectSettings.asset", settings / "ProjectSettings.asset", defines)
    write_il2cpp_builder(project, mode)
    write_integration_tests(project, mode)

    packages = dict(STANDARD_UNITY_MODULES)
    if include_sdk:
        packages["dev.unity2foxglove.sdk"] = "file:" + (REPO_ROOT / "Packages" / "dev.unity2foxglove.sdk").resolve().as_posix()
    if include_rerun:
        packages["dev.unity2rerun.sdk"] = "file:" + (rerun_sdk / "Packages" / "dev.unity2rerun.sdk").resolve().as_posix()
    if include_adapter:
        adapter_package = project / "PackageSources" / "dev.unity2foxglove.rerun"
        shutil.copytree(REPO_ROOT / "Packages" / "dev.unity2foxglove.rerun", adapter_package)
        packages["dev.unity2foxglove.rerun"] = "file:" + adapter_package.resolve().as_posix()
        if mode == "combined-positive":
            probe_root = write_capture_probes(project, adapter_package)
            generate_foxrun_sources(unity, project, probe_root)
    manifest: dict[str, object] = {"dependencies": packages}
    if mode == "rerun-only":
        manifest["testables"] = ["dev.unity2rerun.sdk"]
    elif mode == "combined-positive":
        manifest["testables"] = ["dev.unity2foxglove.rerun"]
    write_json(manifest_path(project), manifest)

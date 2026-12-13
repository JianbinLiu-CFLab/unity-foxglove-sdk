#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Verify that Compliance archive inventories and RuntimeSupport installed
# inventories declare distinct scopes and differ only on build-patched metadata files.

"""Structured JSON behavior tests for R2FU archive vs installed runtime inventories."""

from __future__ import annotations

import hashlib
import importlib.util
import json
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path


ROOT = Path(__file__).resolve().parents[4]
DISTROS = ("humble", "jazzy", "lyrical")
LYRICAL_ZENOH_CONFIGS = {
    "Ros2ForUnity/Plugins/Windows/x86_64/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_ROUTER_CONFIG.json5",
    "Ros2ForUnity/Plugins/Windows/x86_64/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5",
    "StreamingAssets/Ros2ForUnity/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_ROUTER_CONFIG.json5",
    "StreamingAssets/Ros2ForUnity/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5",
}


def _load_module(name: str, path: Path):
    """Import a standalone script module by path."""
    spec = importlib.util.spec_from_file_location(name, path)
    if spec is None or spec.loader is None:
        raise ImportError(f"Unable to load module spec from {path}")
    module = importlib.util.module_from_spec(spec)
    sys.modules[name] = module
    spec.loader.exec_module(module)
    return module


def _sha256_file(path: Path) -> str:
    """Return the lowercase hex SHA-256 digest of a file."""
    return hashlib.sha256(path.read_bytes()).hexdigest()


class RuntimeInventoryScopeTests(unittest.TestCase):
    """Validate structured inventoryScope semantics across all three Windows runtimes."""

    def test_compliance_and_runtime_inventories_declare_distinct_scopes_and_match_on_disk(self) -> None:
        """Archive and installed inventories differ only on post-extraction patched files."""
        for distro in DISTROS:
            with self.subTest(distro=distro):
                compliance_path = (
                    ROOT
                    / "Packages"
                    / "dev.unity2foxglove.ros2forunity"
                    / "Compliance"
                    / f"r2fu-{distro}-win64-runtime-inventory.json"
                )
                package_root = ROOT / f"Packages/dev.unity2foxglove.ros2forunity.runtime.{distro}.win64"
                installed_path = package_root / "RuntimeSupport" / f"r2fu-{distro}-win64-runtime-inventory.json"

                archive_inv = json.loads(compliance_path.read_text(encoding="utf-8"))
                installed_inv = json.loads(installed_path.read_text(encoding="utf-8"))

                self.assertEqual("upstream_archive", archive_inv.get("inventoryScope"))
                self.assertEqual("installed_package", installed_inv.get("inventoryScope"))

                archive_map = {entry["path"]: entry["sha256"] for entry in archive_inv["files"]}
                installed_map = {entry["path"]: entry["sha256"] for entry in installed_inv["files"]}
                self.assertEqual(set(archive_map.keys()), set(installed_map.keys()))

                differing = {path for path in archive_map if archive_map[path] != installed_map[path]}
                self.assertGreater(len(differing), 0)
                for rel_path in sorted(differing):
                    self.assertFalse(rel_path.lower().endswith(".dll"), f"DLL hash diverged: {rel_path}")
                    allowed_patched = rel_path.endswith(".deps.json") or (
                        distro == "lyrical" and rel_path in LYRICAL_ZENOH_CONFIGS
                    )
                    self.assertTrue(allowed_patched, f"Unexpected inventory divergence for {rel_path}")
                    on_disk = (
                        package_root / "Runtime/Ros2ForUnity" / rel_path
                        if rel_path.startswith("StreamingAssets/")
                        else package_root / "Runtime" / rel_path
                    )
                    self.assertTrue(on_disk.is_file(), f"Missing installed file: {on_disk}")
                    self.assertEqual(installed_map[rel_path], _sha256_file(on_disk))

    def test_inspect_zip_marks_generated_inventory_as_upstream_archive(self) -> None:
        """Running each distro's inspector emits inventoryScope == 'upstream_archive'."""
        for distro in DISTROS:
            with self.subTest(distro=distro), tempfile.TemporaryDirectory() as temp:
                script = ROOT / f"Scripts/ros2forunity/windows/{distro}/inspect_r2fu_runtime_artifact.py"
                inspector = _load_module(f"inspect_{distro}_scope_test", script)
                archive = Path(temp) / f"Ros2ForUnity_{distro}_standalone_windows_x86_64.zip"
                with zipfile.ZipFile(archive, "w") as zf:
                    zf.writestr("Ros2ForUnity/Plugins/Windows/x86_64/rcl.dll", b"stub-rcl")
                out = Path(temp) / "inventory.json"
                paths = inspector.ArtifactPaths(archive, Path(temp) / "missing.sha256.txt", out)
                result = inspector.inspect_zip(paths)
                self.assertEqual("upstream_archive", result["inventoryScope"])


if __name__ == "__main__":
    unittest.main()

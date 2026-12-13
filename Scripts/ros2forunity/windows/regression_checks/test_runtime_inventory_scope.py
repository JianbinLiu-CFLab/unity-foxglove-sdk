#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Verify that Compliance archive inventories and RuntimeSupport runtime
# inventories declare accurate scopes and match their respective file contracts.

"""Structured JSON behavior tests for R2FU archive vs RuntimeSupport inventories."""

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
WINDOWS_DIR = ROOT / "Scripts" / "ros2forunity" / "windows"
if str(WINDOWS_DIR) not in sys.path:
    sys.path.insert(0, str(WINDOWS_DIR))

import upstream_source_backports as usb


DISTROS = ("humble", "jazzy", "lyrical")
ARCHIVE_SCOPE = "upstream_archive"
RUNTIME_SUPPORT_SCOPE = "archive_with_post_extract_metadata_patches"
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

    def test_compliance_and_runtime_inventories_declare_accurate_scopes_and_match_contracts(self) -> None:
        """Archive and RuntimeSupport inventories agree on ZIP structure and differ only on patched metadata."""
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
                runtime_inv_path = package_root / "RuntimeSupport" / f"r2fu-{distro}-win64-runtime-inventory.json"
                runtime_manifest = json.loads(
                    (package_root / "RuntimeSupport/runtime-manifest.json").read_text(encoding="utf-8")
                )

                archive_inv = json.loads(compliance_path.read_text(encoding="utf-8"))
                runtime_inv = json.loads(runtime_inv_path.read_text(encoding="utf-8"))

                self.assertEqual(ARCHIVE_SCOPE, archive_inv.get("inventoryScope"))
                self.assertEqual(RUNTIME_SUPPORT_SCOPE, runtime_inv.get("inventoryScope"))
                self.assertEqual(archive_inv["fileCount"], runtime_inv["fileCount"])
                self.assertEqual(runtime_manifest["inventoryFileCount"], runtime_inv["fileCount"])

                archive_map = {entry["path"]: entry["sha256"] for entry in archive_inv["files"]}
                runtime_map = {entry["path"]: entry["sha256"] for entry in runtime_inv["files"]}
                self.assertEqual(set(archive_map.keys()), set(runtime_map.keys()))

                differing = {path for path in archive_map if archive_map[path] != runtime_map[path]}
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
                    self.assertEqual(runtime_map[rel_path], _sha256_file(on_disk))

                for backport in runtime_manifest.get("sourceBackports", []):
                    for file_entry in backport["files"]:
                        rel_script = file_entry["path"].removeprefix("Runtime/")
                        self.assertEqual(archive_map[rel_script], runtime_map[rel_script])
                        on_disk = package_root / file_entry["path"]
                        self.assertEqual(
                            file_entry["patchedSha256"],
                            usb._normalized_text_sha256(on_disk.read_bytes()),
                        )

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
                self.assertEqual(ARCHIVE_SCOPE, result["inventoryScope"])

    def test_builder_write_package_files_marks_runtime_inventory_scope(self) -> None:
        """Each distro builder writes the archive-with-patches scope while leaving the source inventory untouched."""
        for distro in DISTROS:
            with self.subTest(distro=distro), tempfile.TemporaryDirectory() as temp:
                builder_script = ROOT / f"Scripts/ros2forunity/windows/{distro}/build_r2fu_runtime_package.py"
                builder = _load_module(f"builder_{distro}_scope_test", builder_script)
                root = Path(temp)
                package = root / "package"
                runtime_root = package / "Runtime" / "Ros2ForUnity"
                (runtime_root / "Scripts").mkdir(parents=True)
                metadata_tpl = "<metadata><version><sha>{}</sha><desc>v1.1.0</desc></version></metadata>"
                (runtime_root / "metadata_ros2_for_unity.xml").write_text(
                    metadata_tpl.format("8ca6fc21ca035c1f70e62a20b124bb60cc666a24"),
                    encoding="utf-8",
                )
                (runtime_root / "metadata_ros2cs.xml").write_text(
                    metadata_tpl.format("bd2df2067df79c259111040d599d5c84f19cb7e6"),
                    encoding="utf-8",
                )
                source_inventory_path = root / "archive-inventory.json"
                source_inventory = {
                    "inventoryScope": ARCHIVE_SCOPE,
                    "fileCount": 1,
                    "files": [{"path": "Ros2ForUnity/Plugins/Windows/x86_64/rcl.dll", "sha256": "a" * 64, "size": 1}],
                }
                source_inventory_path.write_text(json.dumps(source_inventory), encoding="utf-8")
                artifact = builder.RuntimeArtifact(
                    name=builder.ARTIFACT_NAME,
                    sha256="b" * 64,
                    size=123,
                    inventory_file_count=1,
                )
                paths = builder.BuildPaths(root / "runtime.zip", source_inventory_path, package)

                builder.write_package_files(paths, source_inventory, artifact)

                emitted_path = package / "RuntimeSupport" / f"r2fu-{distro}-win64-runtime-inventory.json"
                emitted = json.loads(emitted_path.read_text(encoding="utf-8"))
                self.assertEqual(RUNTIME_SUPPORT_SCOPE, emitted["inventoryScope"])
                self.assertEqual(ARCHIVE_SCOPE, json.loads(source_inventory_path.read_text(encoding="utf-8"))["inventoryScope"])


if __name__ == "__main__":
    unittest.main()

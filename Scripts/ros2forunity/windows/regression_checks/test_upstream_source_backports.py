#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Verify the shared hash-verified upstream source backport pipeline.

"""Regression tests for Scripts/ros2forunity/windows/upstream_source_backports.py."""

from __future__ import annotations

import hashlib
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

import runtime_source_layout
import upstream_source_backports as usb


def _invert_hunks(
    hunks: list[tuple[int, int, list[str]]],
) -> list[tuple[int, int, list[str]]]:
    """Invert unified diff hunks to reconstruct the exact base file from the patched file."""
    inverted: list[tuple[int, int, list[str]]] = []
    delta = 0
    for old_start, old_count, hunk_lines in hunks:
        new_start = old_start + delta
        new_count = sum(1 for entry in hunk_lines if entry.startswith((" ", "+")))
        swapped = [
            ("-" + entry[1:] if entry.startswith("+") else "+" + entry[1:] if entry.startswith("-") else entry)
            for entry in hunk_lines
        ]
        inverted.append((new_start, new_count, swapped))
        delta += new_count - old_count
    return inverted


SCRIPTS = "Runtime/Ros2ForUnity/Scripts"
LIFECYCLE = "ROS2ExecutorLifecycle.cs"


def _write_release_sources(scripts: Path) -> None:
    """Reconstruct the v1.1.0 release sources from the packaged Jazzy scripts by undoing every backport."""
    package = ROOT / "Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64" / SCRIPTS
    for path in usb.packaged_script_hashes(usb.upstream_source_backport_provenance()):
        name = Path(path).name
        source = (package / name).read_bytes()
        if name == LIFECYCLE:
            source = source.replace(b"(!quitting)", b"(!Volatile.Read(ref quitting))")
        (scripts / name).write_bytes(source)
    for backport_id in reversed(usb.ACTIVE_BACKPORT_IDS):
        directory, manifest = usb._load_backport_manifest(backport_id)
        hunks = usb._parse_unified_diff((directory / str(manifest["patchFile"])).read_text(encoding="utf-8"))
        for entry in manifest["files"]:
            target = scripts / str(entry["scriptPath"])
            target.write_bytes(
                usb._apply_hunks(target.read_bytes(), _invert_hunks(hunks[str(entry["upstreamPath"])]), target.name)
            )


class UpstreamSourceBackportsTests(unittest.TestCase):
    """Validate deterministic backport application, input rejection, and provenance."""

    def _assert_packaged(self, scripts: Path) -> None:
        """Require that applied sources, after the SDK source adaptation, are the packaged ones."""
        lifecycle = scripts / LIFECYCLE
        lifecycle.write_text(
            runtime_source_layout._plain_stop_flag_reads(lifecycle.read_text(encoding="utf-8")),
            encoding="utf-8",
            newline="\n",
        )
        for path, expected in usb.packaged_script_hashes(usb.upstream_source_backport_provenance()).items():
            name = Path(path).name
            self.assertEqual(expected, usb._normalized_text_sha256((scripts / name).read_bytes()), name)

    def test_shipped_runtime_scripts_and_manifests_match_the_active_backports(self) -> None:
        """All three Windows runtimes carry the backported scripts and their provenance."""
        provenance = usb.upstream_source_backport_provenance()
        self.assertEqual(
            [
                ("r2fu-pr59", 59, "b3848c559b98e6630a72bb536d85a09e966f24b0"),
                ("r2fu-pr61", 61, "6b2ec5f8c7a857df34a4383050307996802da33a"),
            ],
            [(record["id"], record["upstreamPR"], record["upstreamMergeCommit"]) for record in provenance],
        )
        for record in provenance:
            self.assertEqual("v1.1.0", record["baseRelease"])
            self.assertEqual("8ca6fc21ca035c1f70e62a20b124bb60cc666a24", record["baseR2fuCommit"])
            self.assertEqual("managed-source-only", record["scope"])
            self.assertFalse(record["nativeArtifactsChanged"])

        adoption = json.loads(
            (ROOT / "Packages/dev.unity2foxglove.ros2forunity/Compliance/ros2-for-unity-adoption-manifest.json").read_text(
                encoding="utf-8"
            )
        )
        self.assertEqual(provenance, adoption["currentRecommendedRuntime"]["sourceBackports"])
        adopted = {item["packageName"]: item for item in adoption["supportedRuntimePackages"]}

        for distro in ("humble", "jazzy", "lyrical"):
            with self.subTest(distro=distro):
                package_name = f"dev.terun.ros2.runtime.{distro}.win64"
                pkg = ROOT / "Packages" / "ros2" / "runtimes" / package_name
                manifest = json.loads((pkg / "RuntimeSupport/runtime-manifest.json").read_text(encoding="utf-8"))
                self.assertEqual("v1.1.0", manifest["release"]["releaseTag"])
                self.assertEqual("8ca6fc21ca035c1f70e62a20b124bb60cc666a24", manifest["release"]["ros2ForUnitySha"])
                self.assertEqual(provenance, manifest["sourceBackports"])
                self.assertEqual(provenance, adopted[package_name]["sourceBackports"])
                for path, expected in usb.packaged_script_hashes(provenance).items():
                    self.assertEqual(expected, usb._normalized_text_sha256((pkg / path).read_bytes()), path)

    def test_applier_reproduces_exact_patched_bytes_without_local_zip(self) -> None:
        """Reconstructing the release sources and applying all patches reproduces the packaged scripts."""
        with tempfile.TemporaryDirectory() as temp:
            scripts = Path(temp)
            _write_release_sources(scripts)
            self.assertEqual(usb.upstream_source_backport_provenance(), usb.apply_upstream_source_backports(scripts))
            self._assert_packaged(scripts)

    def test_applier_rejects_unexpected_base_revision_and_already_patched_input(self) -> None:
        """Unexpected input bytes or already-patched sources must fail closed."""
        with tempfile.TemporaryDirectory() as temp:
            scripts = Path(temp)
            _write_release_sources(scripts)
            usb.apply_upstream_source_backports(scripts)
            with self.assertRaisesRegex(ValueError, "Unexpected base revision"):
                usb.apply_upstream_source_backports(scripts)

            (scripts / "ROS2Node.cs").write_bytes(b"// unexpected input\r\n")
            with self.assertRaisesRegex(ValueError, "Unexpected base revision"):
                usb.apply_upstream_source_backports(scripts)

    def test_applier_reproduces_exact_patched_bytes_from_all_v110_zips_when_available(self) -> None:
        """When local v1.1.0 archives are present, all three distros reproduce exact shipped hashes."""
        provenance = usb.upstream_source_backport_provenance()
        checked = 0
        for distro in ("humble", "jazzy", "lyrical"):
            archive = (
                ROOT
                / "r2fu-runtime-artifacts"
                / distro
                / "windows_x86_64"
                / f"Ros2ForUnity_{distro}_standalone_windows_x86_64.zip"
            )
            if not archive.is_file():
                continue
            checked += 1
            with self.subTest(distro=distro), tempfile.TemporaryDirectory() as temp:
                scripts = Path(temp)
                with zipfile.ZipFile(archive) as zf:
                    for path in usb.packaged_script_hashes(provenance):
                        name = Path(path).name
                        (scripts / name).write_bytes(zf.read(f"Ros2ForUnity/Scripts/{name}"))
                applied = usb.apply_upstream_source_backports(scripts)
                self.assertEqual(provenance, applied)
                self._assert_packaged(scripts)
        if checked == 0:
            self.skipTest("Local v1.1.0 archives are not present in this environment")


if __name__ == "__main__":
    unittest.main()

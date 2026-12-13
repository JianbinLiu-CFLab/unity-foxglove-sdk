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


ROOT = Path(__file__).resolve().parents[3]
WINDOWS_DIR = ROOT / "Scripts" / "ros2forunity" / "windows"
if str(WINDOWS_DIR) not in sys.path:
    sys.path.insert(0, str(WINDOWS_DIR))

import upstream_source_backports as usb


class UpstreamSourceBackportsTests(unittest.TestCase):
    """Validate deterministic backport application, input rejection, and provenance."""

    def test_shipped_runtime_scripts_and_manifests_match_pr59_backport(self) -> None:
        """All three Windows runtimes carry exact PR #59 patched scripts and provenance."""
        provenance = usb.upstream_source_backport_provenance()
        self.assertEqual(1, len(provenance))
        record = provenance[0]
        self.assertEqual("r2fu-pr59", record["id"])
        self.assertEqual(59, record["upstreamPR"])
        self.assertEqual("b3848c559b98e6630a72bb536d85a09e966f24b0", record["upstreamMergeCommit"])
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

        for distro in ("humble", "jazzy", "lyrical"):
            with self.subTest(distro=distro):
                pkg = ROOT / f"Packages/dev.unity2foxglove.ros2forunity.runtime.{distro}.win64"
                manifest = json.loads((pkg / "RuntimeSupport/runtime-manifest.json").read_text(encoding="utf-8"))
                self.assertEqual("v1.1.0", manifest["release"]["releaseTag"])
                self.assertEqual("8ca6fc21ca035c1f70e62a20b124bb60cc666a24", manifest["release"]["ros2ForUnitySha"])
                self.assertEqual(provenance, manifest["sourceBackports"])
                for file_entry in record["files"]:
                    target = pkg / file_entry["path"]
                    actual_sha = hashlib.sha256(target.read_bytes()).hexdigest()
                    self.assertEqual(file_entry["patchedSha256"], actual_sha)

    def test_applier_rejects_unexpected_base_revision_and_already_patched_input(self) -> None:
        """Unexpected input bytes or already-patched sources must fail closed."""
        provenance = usb.upstream_source_backport_provenance()[0]
        with tempfile.TemporaryDirectory() as temp:
            scripts = Path(temp)
            pkg = ROOT / "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64"
            for file_entry in provenance["files"]:
                name = Path(file_entry["path"]).name
                (scripts / name).write_bytes((pkg / file_entry["path"]).read_bytes())

            with self.assertRaisesRegex(ValueError, "Unexpected base revision"):
                usb.apply_upstream_source_backports(scripts)

            (scripts / "ROS2Node.cs").write_bytes(b"// unexpected input\r\n")
            with self.assertRaisesRegex(ValueError, "Unexpected base revision"):
                usb.apply_upstream_source_backports(scripts)

    def test_applier_reproduces_exact_patched_bytes_from_v110_zip_when_available(self) -> None:
        """Applying the backport to raw v1.1.0 ZIP scripts reproduces the exact shipped hashes."""
        archive = ROOT / "r2fu-runtime-artifacts/jazzy/windows_x86_64/Ros2ForUnity_jazzy_standalone_windows_x86_64.zip"
        if not archive.is_file():
            self.skipTest(f"Local v1.1.0 archive not present: {archive}")
        provenance = usb.upstream_source_backport_provenance()[0]
        with tempfile.TemporaryDirectory() as temp:
            scripts = Path(temp)
            with zipfile.ZipFile(archive) as zf:
                for file_entry in provenance["files"]:
                    name = Path(file_entry["path"]).name
                    raw = zf.read(f"Ros2ForUnity/Scripts/{name}")
                    (scripts / name).write_bytes(raw)
            applied = usb.apply_upstream_source_backports(scripts)
            self.assertEqual([provenance], applied)
            for file_entry in provenance["files"]:
                name = Path(file_entry["path"]).name
                self.assertEqual(file_entry["patchedSha256"], hashlib.sha256((scripts / name).read_bytes()).hexdigest())


if __name__ == "__main__":
    unittest.main()

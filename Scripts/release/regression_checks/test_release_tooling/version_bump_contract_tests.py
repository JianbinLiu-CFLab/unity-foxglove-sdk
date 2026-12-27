# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Repository-wide release pin and dry-run contract tests for bump_version.py."""

from __future__ import annotations

from .foundation import *


class VersionBumpContractTests(unittest.TestCase):
    """Verify full-repository dry-run release planning and unplanned-pin rejection."""

    def setUp(self) -> None:
        """Load a fresh bump_version module for each test."""
        self.bump_module = load_module("bump_version_contract_test", BUMP_VERSION_PATH)

    def test_dry_run_bump_plans_every_release_pin_in_the_repository(self) -> None:
        """A full dry-run bump of this repository plans every release-pinned file and writes nothing."""
        def snapshot(root: Path) -> dict[str, tuple[int, int]]:
            """Capture tracked-like file metadata outside build output."""
            result = {}
            try:
                tracked = subprocess.run(
                    ["git", "-C", str(root), "ls-files", "-z"],
                    check=True,
                    capture_output=True,
                ).stdout.split(b"\0")
                paths = [root / Path(item.decode("utf-8")) for item in tracked if item]
            except (OSError, subprocess.CalledProcessError, UnicodeDecodeError):
                paths = [path for path in root.rglob("*") if path.is_file()]
            for path in paths:
                relative = path.relative_to(root).as_posix()
                if relative.startswith(".git/") or relative.startswith("build/"):
                    continue
                try:
                    stat = path.stat()
                    result[relative] = (stat.st_mtime_ns, stat.st_size)
                except OSError:
                    continue
            return result

        expected = {
            "CHANGELOG.md",
            "CITATION.cff",
            "README.md",
            "Packages/dev.unity2foxglove.sdk/package.json",
            "Packages/dev.unity2foxglove.sdk/README.md",
            "Packages/dev.unity2foxglove.sdk/Documentation~/deu/02_Installation_und_Schnellstart.md",
            "Packages/dev.unity2foxglove.sdk/Documentation~/en/02_Installation_and_Quick_Start.md",
            "Packages/dev.unity2foxglove.sdk/Documentation~/zh/02_安装与快速上手.md",
            "Packages/dev.unity2foxglove.remotegateway.win64/package.json",
            "Packages/dev.unity2foxglove.ros2bridge/package.json",
            "Packages/dev.unity2foxglove.ros2forunity/package.json",
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Phase16Validation/IsPythonDocstringLine.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxRunMessagePackArtifactAcceptanceValidation.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase107Validation.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase108Validation.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138HValidation.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138IValidation.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138Validation.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Unit/Architecture/UnityDemoSamplesAssetsTests.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/EditorSchemaAndSampleReviewTests.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/WorkstreamFClosureTests.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Unit/SdkRosBoundaryValidation/RosFreeCoreProductionBoundaryTests.cs",
            "Scripts/package/regression_checks/test_validate_phase186_package_matrix/cross_package_boundary_tests.py",
            "Scripts/package/regression_checks/test_validate_phase186_package_matrix/package_manifest_tests.py",
            "Scripts/package/regression_checks/test_validate_unity_package/package_structure_tests.py",
            "Scripts/package/validate_phase186_package_matrix.py",
            "Scripts/package/validate_unity_package/package_contracts.py",
            "Scripts/ros2forunity/windows/humble/validate_ros2forunity_package/package_metadata.py",
            "Scripts/ros2forunity/windows/jazzy/validate_ros2forunity_package/package_metadata.py",
            "Scripts/ros2forunity/windows/lyrical/validate_ros2forunity_package/package_metadata.py",
            "Scripts/samples/regression_checks/test_sample_sync_tooling/bridge_sample_tests.py",
            "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/99.0.0",
            "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/99.0.0.meta",
            "Unity2Foxglove/Packages/packages-lock.json",
            "docs/releases/RELEASE_NOTES_v99.0.0.md",
        }

        before = snapshot(ROOT)
        bump = self.bump_module.VersionBump(ROOT, "99.0.0", "2099-01-01", True)
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(0, bump.run())

        planned = {bump.rel(change.path) for change in bump.changes}
        self.assertEqual([], sorted(expected - planned), "release pins missing from the bump plan")
        self.assertEqual([], sorted(planned - expected), "new release pins: add them to this contract")
        self.assertEqual(before, snapshot(ROOT))
        self.assertFalse((ROOT / "docs/releases/RELEASE_NOTES_v99.0.0.md").exists())

    def test_release_pin_scan_rejects_unplanned_current_version_reference(self) -> None:
        """Reject a new release pin that is absent from the bump plan."""
        temporary_root = ROOT / "build" / "tmp"
        temporary_root.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=temporary_root) as directory:
            root = Path(directory)
            planned = root / "README.md"
            unexpected = root / "new-release-pin.txt"
            planned.write_text("1.2.3\n", encoding="utf-8")
            unexpected.write_text("1.2.3\n", encoding="utf-8")
            bump = self.bump_module.VersionBump(root, "2.0.0", "2026-06-08", True)
            bump.changes.append(self.bump_module.PlannedChange(planned, "test"))
            self.assertEqual(["new-release-pin.txt"], bump.find_unplanned_release_pins("1.2.3"))


VersionBumpContractTests.__module__ = "Scripts.release.regression_checks.test_release_tooling"

__all__ = ["VersionBumpContractTests"]

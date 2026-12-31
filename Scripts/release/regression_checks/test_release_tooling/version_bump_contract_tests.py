# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Repository-wide release pin, sample move, install URL, and release-note contract tests."""

from __future__ import annotations

from .foundation import *


class VersionBumpContractTests(unittest.TestCase):
    """Verify full-repository dry-run planning, sample moves, install URLs, and release notes."""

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
            "Packages/backends/dev.terun.foxglove/package.json",
            "Packages/backends/dev.terun.foxglove/README.md",
            "Packages/backends/dev.terun.foxglove/Documentation~/deu/02_Installation_und_Schnellstart.md",
            "Packages/backends/dev.terun.foxglove/Documentation~/en/02_Installation_and_Quick_Start.md",
            "Packages/backends/dev.terun.foxglove/Documentation~/zh/02_安装与快速上手.md",
            "Packages/backends/dev.terun.foxglove.gateway.win64/package.json",
            "Packages/ros2/dev.terun.ros2.bridge/package.json",
            "Packages/ros2/dev.terun.ros2.native/package.json",
            "Packages/backends/dev.terun.foxglove/Tests/Unit/Architecture/UnityDemoSamplesAssetsTests.cs",
            "Packages/backends/dev.terun.foxglove/Tests/Unit/Harness/EditorSchemaAndSampleReviewTests.cs",
            "Packages/backends/dev.terun.foxglove/Tests/Unit/Harness/DemoLegacyInputCompileTests.cs",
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

    def test_move_imported_sample_directory_dry_run_and_apply_preserves_guid(self) -> None:
        """Sample folder and folder .meta move atomically while keeping the exact GUID."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            samples = root / "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK"
            old_dir = samples / "1.9.7/Virtual LiDAR Maze Demo"
            old_dir.mkdir(parents=True, exist_ok=True)
            (old_dir / "Sample.cs").write_text("// sample\n", encoding="utf-8")
            old_meta = samples / "1.9.7.meta"
            meta_bytes = b"fileFormatVersion: 2\nguid: 0123456789abcdef0123456789abcdef\nfolderAsset: yes\n"
            old_meta.write_bytes(meta_bytes)

            dry_bump = self.bump_module.VersionBump(root, "1.9.8", "2026-12-27", True)
            dry_bump.move_imported_sample_directory("1.9.7")
            self.assertTrue((samples / "1.9.7").is_dir())
            self.assertTrue(old_meta.is_file())
            self.assertFalse((samples / "1.9.8").exists())
            self.assertEqual(
                {
                    "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/1.9.8",
                    "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/1.9.8.meta",
                },
                {dry_bump.rel(change.path) for change in dry_bump.changes},
            )

            real_bump = self.bump_module.VersionBump(root, "1.9.8", "2026-12-27", False)
            real_bump.move_imported_sample_directory("1.9.7")
            self.assertFalse((samples / "1.9.7").exists())
            self.assertFalse(old_meta.exists())
            self.assertTrue((samples / "1.9.8/Virtual LiDAR Maze Demo/Sample.cs").is_file())
            self.assertEqual(meta_bytes, (samples / "1.9.8.meta").read_bytes())

    def test_move_imported_sample_directory_rolls_back_on_later_failure(self) -> None:
        """A later bump failure must restore both the moved sample folder and its .meta."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            samples = root / "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK"
            (samples / "1.9.7/Virtual LiDAR Maze Demo").mkdir(parents=True, exist_ok=True)
            (samples / "1.9.7.meta").write_text("guid: abc\n", encoding="utf-8")

            bump = self.bump_module.VersionBump(root, "1.9.8", "2026-12-27", False)
            bump.move_imported_sample_directory("1.9.7")
            self.assertTrue((samples / "1.9.8").is_dir())
            bump._restore_on_failure()
            self.assertTrue((samples / "1.9.7/Virtual LiDAR Maze Demo").is_dir())
            self.assertTrue((samples / "1.9.7.meta").is_file())
            self.assertFalse((samples / "1.9.8").exists())
            self.assertFalse((samples / "1.9.8.meta").exists())

    def test_move_imported_sample_directory_rejects_duplicate_versions(self) -> None:
        """Fail closed when both old and new sample version directories exist."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            samples = root / "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK"
            (samples / "1.9.7").mkdir(parents=True, exist_ok=True)
            (samples / "1.9.7.meta").write_text("guid: a\n", encoding="utf-8")
            (samples / "1.9.8").mkdir(parents=True, exist_ok=True)
            (samples / "1.9.8.meta").write_text("guid: b\n", encoding="utf-8")

            bump = self.bump_module.VersionBump(root, "1.9.8", "2026-12-27", False)
            with self.assertRaisesRegex(ValueError, "Both old and target sample"):
                bump.move_imported_sample_directory("1.9.7")

    def test_update_install_doc_urls_pins_unpinned_and_updates_existing_tags(self) -> None:
        """Root README and EN/ZH/DE install docs pin and rotate #vX.Y.Z Git URLs."""
        base_url = "https://github.com/Brotarbeiter/csharp-terun-sdk.git?path=/Packages/backends/dev.terun.foxglove"
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            doc_paths = [root / rel for rel in self.bump_module.SDK_INSTALL_URL_DOC_PATHS]
            for path in doc_paths:
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(f"Install via:\n\n```text\n{base_url}\n```\n", encoding="utf-8")

            first = self.bump_module.VersionBump(root, "1.9.8", "2026-12-27", False)
            first.update_install_doc_urls()
            for path in doc_paths:
                self.assertIn(f"{base_url}#v1.9.8\n", path.read_text(encoding="utf-8"))

            second = self.bump_module.VersionBump(root, "1.9.9", "2027-01-10", False)
            second.update_install_doc_urls()
            for path in doc_paths:
                text = path.read_text(encoding="utf-8")
                self.assertIn(f"{base_url}#v1.9.9\n", text)
                self.assertNotIn("#v1.9.8", text)

    def test_update_install_doc_urls_replaces_the_former_package_path(self) -> None:
        """URLs pinned to the package folder used up to v1.9.8 move to the current folder."""
        repository = "https://github.com/Brotarbeiter/csharp-terun-sdk.git?path=/Packages/"
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "README.md"
            path.write_text(f"{repository}dev.unity2foxglove.sdk#v1.9.8\n", encoding="utf-8")

            self.bump_module.VersionBump(Path(temp), "1.9.9", "2027-01-10", False).update_install_doc_urls()

            self.assertEqual(
                f"{repository}backends/dev.terun.foxglove#v1.9.9\n", path.read_text(encoding="utf-8")
            )

    def test_create_release_notes_populates_from_promoted_changelog(self) -> None:
        """Non-empty Unreleased changelog notes populate RELEASE_NOTES with unwrapped list items."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            changelog = root / "CHANGELOG.md"
            changelog.write_text(
                "# Changelog\n\n---\n\n## Unreleased\n\n"
                "### Fixed\n\n"
                "- Fixed 64 MiB bridge sidecar limit.\n"
                "  It previously rejected large point clouds.\n"
                "  - Keep nested sub-bullets\n"
                "    on their own line.\n"
                "- Inline ```code``` on a bullet with\n"
                "  --verify still joins cleanly.\n\n"
                "```text\n"
                "keep code line 1\n"
                "keep code line 2\n"
                "```\n\n"
                "    - name: lidar\n"
                "      topic: /points\n\n"
                "Name | Value\n"
                "--- | ---\n"
                "foo | bar\n\n"
                "- Summary with inline table:\n"
                "  Key | State\n"
                "  --- | ---\n"
                "  a | b\n\n"
                "- ```bash\n"
                "  echo first\n"
                "  echo second\n"
                "  ```\n\n"
                "## 1.9.7 - 2026-11-02\n\n- Old.\n",
                encoding="utf-8",
            )

            bump = self.bump_module.VersionBump(root, "1.9.8", "2026-12-27", False)
            bump.update_changelog()
            bump.create_release_notes()

            notes_path = root / "docs/releases/RELEASE_NOTES_v1.9.8.md"
            self.assertTrue(notes_path.is_file())
            notes = notes_path.read_text(encoding="utf-8")
            self.assertIn("# Unity2Foxglove v1.9.8 Release Notes", notes)
            self.assertIn("Release date: 2026-12-27", notes)
            self.assertIn("backends/dev.terun.foxglove#v1.9.8", notes)
            self.assertIn("## Changes", notes)
            self.assertIn(
                "- Fixed 64 MiB bridge sidecar limit. It previously rejected large point clouds.\n",
                notes,
            )
            self.assertIn("  - Keep nested sub-bullets on their own line.\n", notes)
            self.assertIn(
                "- Inline ```code``` on a bullet with --verify still joins cleanly.\n",
                notes,
            )
            self.assertIn("```text\nkeep code line 1\nkeep code line 2\n```", notes)
            self.assertIn("    - name: lidar\n      topic: /points\n", notes)
            self.assertIn("Name | Value\n--- | ---\nfoo | bar\n", notes)
            self.assertIn(
                "- Summary with inline table:\n  Key | State\n  --- | ---\n  a | b\n",
                notes,
            )
            self.assertIn(
                "- ```bash\n  echo first\n  echo second\n  ```\n",
                notes,
            )
            self.assertNotIn("Replace this summary", notes)


VersionBumpContractTests.__module__ = "Scripts.release.regression_checks.test_release_tooling"

__all__ = ["VersionBumpContractTests"]

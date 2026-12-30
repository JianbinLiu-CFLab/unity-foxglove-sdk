"""Regression checks for repository Packages/ layout and package folder names."""

from __future__ import annotations

from .foundation import *


def _write_minimal_package(package_dir: Path, manifest_name: str, with_internal_meta: bool = True) -> None:
    """Create one minimal package directory with a neutral version and optional internal .meta."""
    package_dir.mkdir(parents=True, exist_ok=True)
    (package_dir / "package.json").write_text(
        json.dumps({"name": manifest_name, "version": "0.1.0"}),
        encoding="utf-8",
    )
    if with_internal_meta:
        (package_dir / "package.json.meta").write_text(
            "fileFormatVersion: 2\nguid: 0123456789abcdef0123456789abcdef\n",
            encoding="utf-8",
        )
        runtime_dir = package_dir / "Runtime"
        runtime_dir.mkdir(exist_ok=True)
        (package_dir / "Runtime.meta").write_text(
            "fileFormatVersion: 2\nguid: fedcba9876543210fedcba9876543210\n",
            encoding="utf-8",
        )


def _create_valid_packages_tree(root: Path, include_core: bool = False) -> Path:
    """Build a valid tiered Packages/ tree on disk without git tracking."""
    packages = root / "Packages"
    packages.mkdir(parents=True, exist_ok=True)
    (packages / "README.md").write_text("# Packages\n", encoding="utf-8")
    _write_minimal_package(packages / "backends" / "dev.example.alpha", "dev.example.alpha")
    _write_minimal_package(packages / "ros2" / "dev.example.ros2.bridge", "dev.example.ros2.bridge")
    _write_minimal_package(
        packages / "ros2" / "runtimes" / "dev.example.ros2.runtime.jazzy.win64",
        "dev.example.ros2.runtime.jazzy.win64",
    )
    if include_core:
        _write_minimal_package(packages / "core" / "dev.example.core", "dev.example.core")
    return packages


class PackageLayoutTests:
    """Exercise filesystem layout checks under Packages/."""

    def test_packages_layout_accepts_valid_tier_structure_and_package_names(self) -> None:
        """A valid tiered Packages/ tree with internal .meta files passes both layout checks."""
        for include_core in (False, True):
            with self.subTest(include_core=include_core), tempfile.TemporaryDirectory() as temp:
                packages = _create_valid_packages_tree(Path(temp), include_core=include_core)
                results = []
                self.validator.check_packages_root_layout(results, packages)
                self.validator.check_package_directory_names(results, packages)

                self.assertEqual(2, len(results))
                self.assertTrue(all(item.ok for item in results), [item.detail for item in results])

    def test_packages_root_layout_rejects_legacy_package_folder(self) -> None:
        """A legacy flat package folder at Packages/ root must fail with its concrete path."""
        with tempfile.TemporaryDirectory() as temp:
            packages = _create_valid_packages_tree(Path(temp))
            _write_minimal_package(packages / "dev.unity2foxglove.sdk", "dev.unity2foxglove.sdk")

            results = []
            self.validator.check_packages_root_layout(results, packages)

        self.assertEqual(1, len(results))
        self.assertFalse(results[0].ok)
        self.assertIn("Packages/dev.unity2foxglove.sdk", results[0].detail)

    def test_packages_root_layout_rejects_build_directory(self) -> None:
        """An untracked build output directory at Packages/ root must fail with its path."""
        with tempfile.TemporaryDirectory() as temp:
            packages = _create_valid_packages_tree(Path(temp))
            build_dir = packages / "build"
            build_dir.mkdir()
            (build_dir / "artifact.dll").write_bytes(b"binary")

            results = []
            self.validator.check_packages_root_layout(results, packages)

        self.assertEqual(1, len(results))
        self.assertFalse(results[0].ok)
        self.assertIn("Packages/build", results[0].detail)

    def test_packages_root_layout_rejects_category_directory_meta_files(self) -> None:
        """Direct .meta files in category directories fail while package-internal .meta files stay allowed."""
        with tempfile.TemporaryDirectory() as temp:
            packages = _create_valid_packages_tree(Path(temp))
            backends_meta = packages / "backends" / "dev.example.alpha.meta"
            runtimes_meta = packages / "ros2" / "runtimes" / "dev.example.ros2.runtime.jazzy.win64.meta"
            backends_meta.write_text("fileFormatVersion: 2\n", encoding="utf-8")
            runtimes_meta.write_text("fileFormatVersion: 2\n", encoding="utf-8")

            results = []
            self.validator.check_packages_root_layout(results, packages)

        self.assertEqual(1, len(results))
        self.assertFalse(results[0].ok)
        self.assertIn("Packages/backends/dev.example.alpha.meta", results[0].detail)
        self.assertIn("Packages/ros2/runtimes/dev.example.ros2.runtime.jazzy.win64.meta", results[0].detail)
        self.assertNotIn("Runtime.meta", results[0].detail)
        self.assertNotIn("package.json.meta", results[0].detail)

    def test_package_directory_names_rejects_manifest_name_mismatch(self) -> None:
        """A package folder whose directory name differs from package.json name must fail."""
        with tempfile.TemporaryDirectory() as temp:
            packages = _create_valid_packages_tree(Path(temp))
            _write_minimal_package(packages / "backends" / "dev.example.wrong.folder", "dev.example.actual.name")

            results = []
            self.validator.check_package_directory_names(results, packages)

        self.assertEqual(1, len(results))
        self.assertFalse(results[0].ok)
        self.assertIn("Packages/backends/dev.example.wrong.folder", results[0].detail)
        self.assertIn("dev.example.actual.name", results[0].detail)

    def test_package_directory_names_fails_closed_on_unreadable_manifest(self) -> None:
        """A malformed package.json under Packages/ must fail with its concrete path."""
        with tempfile.TemporaryDirectory() as temp:
            packages = _create_valid_packages_tree(Path(temp))
            broken = packages / "ros2" / "dev.example.broken"
            broken.mkdir(parents=True)
            (broken / "package.json").write_text("{invalid json", encoding="utf-8")

            results = []
            self.validator.check_package_directory_names(results, packages)

        self.assertEqual(1, len(results))
        self.assertFalse(results[0].ok)
        self.assertIn("Packages/ros2/dev.example.broken/package.json", results[0].detail)

    def test_main_invokes_package_layout_gates(self) -> None:
        """The release validator entry point must run both repository package layout checks."""
        with mock.patch.object(self.validator, "check_packages_root_layout") as root_gate, \
            mock.patch.object(self.validator, "check_package_directory_names") as name_gate, \
            mock.patch.object(self.validator, "load_package_json", return_value={}):
            self.assertEqual(0, self.validator.main())

        root_gate.assert_called_once_with(mock.ANY)
        name_gate.assert_called_once_with(mock.ANY)


__all__ = ["PackageLayoutTests"]

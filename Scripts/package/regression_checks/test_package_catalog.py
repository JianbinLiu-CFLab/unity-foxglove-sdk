# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Regression tests for the repository package catalog."""

from __future__ import annotations

import json
import tempfile
import unittest
from pathlib import Path

from Scripts.package.package_catalog import (
    PACKAGES,
    iter_package_roots,
    package_root_for_path,
    resolve_package_dir,
)

ROOT = Path(__file__).resolve().parents[3]


def write_package(packages: Path, directory: str) -> Path:
    """Create one minimal package and return its directory."""
    package = packages / directory
    package.mkdir(parents=True)
    (package / "package.json").write_text(json.dumps({"name": package.name}), encoding="utf-8")
    return package


class PackageCatalogTests(unittest.TestCase):
    """Keep package discovery independent of the folder depth."""

    def test_registry_matches_the_packages_in_the_repository(self) -> None:
        """Every package on disk is registered with its real folder and manifest name."""
        found = {
            json.loads((root / "package.json").read_text(encoding="utf-8"))["name"]: root.relative_to(ROOT).as_posix()
            for root in iter_package_roots(ROOT / "Packages")
        }
        self.assertEqual(found, {package_id: entry.directory for package_id, entry in PACKAGES.items()})
        self.assertEqual([], [entry for entry in PACKAGES.values() if Path(entry.directory).name != entry.package_id])

    def test_flat_and_nested_packages_are_found_once(self) -> None:
        """Layer folders are searched at any depth, but the inside of a package is not."""
        with tempfile.TemporaryDirectory() as temporary:
            packages = Path(temporary)
            flat = write_package(packages, "dev.unity2foxglove.sdk")
            write_package(flat, "Tests/Fixtures/dev.example.fixture")
            backend = write_package(packages, "backends/dev.terun.foxglove")
            runtime = write_package(packages, "ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64")
            (packages / "README.md").write_text("# Packages\n", encoding="utf-8")
            (packages / "core").mkdir()

            self.assertEqual({flat, backend, runtime}, set(iter_package_roots(packages)))
            self.assertEqual(3, len(list(iter_package_roots(packages))))
            for package in (flat, backend, runtime):
                self.assertEqual(package, resolve_package_dir(packages, package.name))
            with self.assertRaises(LookupError):
                resolve_package_dir(packages, "dev.example.fixture")

    def test_unregistered_package_is_found(self) -> None:
        """A package that nobody registered is still visible to every check."""
        with tempfile.TemporaryDirectory() as temporary:
            package = write_package(Path(temporary), "backends/dev.example.unregistered")
            self.assertNotIn(package.name, PACKAGES)
            self.assertEqual([package], list(iter_package_roots(Path(temporary))))
            self.assertEqual(package, resolve_package_dir(Path(temporary), package.name))

    def test_missing_and_duplicate_packages_are_rejected(self) -> None:
        """An ID must name exactly one folder."""
        with tempfile.TemporaryDirectory() as temporary:
            packages = Path(temporary)
            with self.assertRaisesRegex(LookupError, "dev.terun.rerun.*found 0"):
                resolve_package_dir(packages, "dev.terun.rerun")
            write_package(packages, "dev.terun.rerun")
            write_package(packages, "backends/dev.terun.rerun")
            with self.assertRaisesRegex(LookupError, "dev.terun.rerun.*found 2"):
                resolve_package_dir(packages, "dev.terun.rerun")

    def test_repository_paths_are_split_at_the_package(self) -> None:
        """The split works for flat, nested, and unregistered packages, and rejects other paths."""
        for path, expected in (
            ("Packages/dev.unity2foxglove.sdk/package.json", ("Packages/dev.unity2foxglove.sdk", "package.json")),
            (
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Clock.cs",
                ("Packages/backends/dev.terun.foxglove", "Runtime/Core/Clock.cs"),
            ),
            (
                "Packages/ros2/runtimes/dev.example.unregistered/Runtime/a.b/x.dll",
                ("Packages/ros2/runtimes/dev.example.unregistered", "Runtime/a.b/x.dll"),
            ),
            ("Packages/README.md", None),
            ("Packages/dev.unity2foxglove.rerun.meta", None),
            ("Packages/ros2/runtimes.meta", None),
            ("Unity2Foxglove/Packages/manifest.json", None),
            ("Scripts/package/package_catalog.py", None),
        ):
            with self.subTest(path=path):
                self.assertEqual(expected, package_root_for_path(path))


if __name__ == "__main__":
    unittest.main()

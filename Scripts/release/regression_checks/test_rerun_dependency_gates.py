"""Regression tests for shared Rerun/Foxglove dependency consistency and Unity activation."""

from __future__ import annotations

import re
import shutil
import tempfile
import unittest
from pathlib import Path

from Scripts.release.regression_checks.test_release_tooling import (
    rerun_dependency_uniqueness_tests as gate,
)


_REPO_ROOT = Path(__file__).resolve().parents[3]
_FOXGLOVE_PACKAGE = _REPO_ROOT / "Packages/dev.unity2foxglove.sdk"
_EXTERNAL_DEPS_DEFINE = "UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS"


class RerunDependencyGateTests(unittest.TestCase):
    """Behavioral tests for Route A shared dependency identity and activation gates."""

    def _real_package_pair(self) -> dict[str, Path]:
        """Return the real Foxglove and pinned Rerun package roots."""
        rerun_root = gate.default_rerun_root()
        rerun_package = rerun_root / "Packages/dev.unity2rerun.sdk"
        self.assertTrue(
            rerun_package.is_dir(),
            f"Unity2Rerun checkout is required for the dependency gate: {rerun_package}",
        )
        return {
            "foxglove": _FOXGLOVE_PACKAGE,
            "rerun": rerun_package,
        }

    def test_dependency_lock_matches_both_package_owners(self) -> None:
        """Locked assembly identity, SHA-256, and NuGet versions match both real packages."""
        gate.validate_dependency_consistency(self._real_package_pair())

    def test_workflow_checkout_matches_dependency_lock_commit(self) -> None:
        """CI checks out the exact Unity2Rerun commit recorded in rerun_dependency_lock.json."""
        lock = gate.load_dependency_lock()
        expected_commit = lock["rerun_repository"]["commit"]
        workflow = (_REPO_ROOT / ".github/workflows/dotnet-tests.yml").read_text(encoding="utf-8")
        match = re.search(
            r"repository:\s*JianbinLiu-CFLab/unity-rerun-sdk\s*\n\s*ref:\s*([0-9a-f]{40})\b",
            workflow,
        )
        self.assertIsNotNone(match, "dotnet-tests.yml must pin JianbinLiu-CFLab/unity-rerun-sdk")
        self.assertEqual(expected_commit, match.group(1))

    def test_real_combined_packages_require_external_shared_deps_define(self) -> None:
        """Without the external-deps define, real Foxglove + Rerun packages conflict on all 3 shared DLLs."""
        roots = self._real_package_pair()
        with self.assertRaises(AssertionError) as ctx:
            gate.validate_active_assembly_uniqueness(roots, defines=())
        message = str(ctx.exception)
        self.assertIn("Google.Protobuf.dll", message)
        self.assertIn("K4os.Compression.LZ4.dll", message)
        self.assertIn("K4os.Hash.xxHash.dll", message)

    def test_real_combined_packages_activate_single_owner_with_external_shared_deps_define(self) -> None:
        """With the external-deps define, real Foxglove + Rerun packages have one active owner per DLL."""
        roots = self._real_package_pair()
        gate.validate_active_assembly_uniqueness(roots, defines=(_EXTERNAL_DEPS_DEFINE,))

    def test_real_standalone_packages_pass_without_define(self) -> None:
        """Real Foxglove-only and Rerun-only standalone installs pass without the define."""
        roots = self._real_package_pair()
        gate.validate_active_assembly_uniqueness({"foxglove": roots["foxglove"]}, defines=())
        gate.validate_active_assembly_uniqueness({"rerun": roots["rerun"]}, defines=())

    def test_invalid_package_root_is_rejected(self) -> None:
        """Missing directories and non-package directories fail closed with ValueError."""
        with tempfile.TemporaryDirectory() as directory:
            with self.assertRaises(ValueError):
                gate.validate_active_assembly_uniqueness([Path(directory) / "missing"])
            invalid_file = Path(directory) / "file"
            invalid_file.write_bytes(b"not a package")
            with self.assertRaises(ValueError):
                gate.validate_active_assembly_uniqueness([invalid_file])
            empty_dir = Path(directory) / "not-a-package"
            empty_dir.mkdir()
            with self.assertRaises(ValueError):
                gate.validate_active_assembly_uniqueness([empty_dir])

    def test_single_package_duplicate_is_rejected(self) -> None:
        """Duplicate active runtime DLLs within a single package are rejected."""
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory) / "package"
            root.mkdir(parents=True)
            (root / "package.json").write_text("{}", encoding="utf-8")
            first = root / "Runtime/Plugins"
            second = root / "Plugins"
            first.mkdir(parents=True)
            second.mkdir(parents=True)
            source = _FOXGLOVE_PACKAGE / "Plugins/Google.Protobuf/Google.Protobuf.dll"
            shutil.copyfile(source, first / "Google.Protobuf.dll")
            shutil.copyfile(source, second / "Google.Protobuf.dll")
            with self.assertRaisesRegex(AssertionError, "Google\\.Protobuf\\.dll"):
                gate.validate_active_assembly_uniqueness({"package": root})

    def test_define_constraints_parser_stops_at_sibling_yaml_keys(self) -> None:
        """YAML list entries under sibling keys after defineConstraints are ignored."""
        meta_text = (
            "fileFormatVersion: 2\n"
            "PluginImporter:\n"
            "  serializedVersion: 3\n"
            "  defineConstraints:\n"
            "  - '!UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS'\n"
            "  isPreloaded: 0\n"
            "  customLabels:\n"
            "  - 'UNRELATED_LABEL'\n"
        )
        self.assertEqual(
            ["!UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS"],
            gate._define_constraints(meta_text),
        )

    def test_mixed_declared_nuget_versions_are_rejected(self) -> None:
        """A package mixing the locked NuGet version with a stale version fails consistency."""
        with tempfile.TemporaryDirectory() as directory:
            roots = self._make_shared_package_pair(Path(directory), rerun_constrained=True)
            tests_dir = roots["rerun"] / "Tests"
            tests_dir.mkdir(parents=True)
            (tests_dir / "Good.csproj").write_text(
                '<Project><ItemGroup><PackageReference Include="Google.Protobuf" Version="3.29.3" /></ItemGroup></Project>',
                encoding="utf-8",
            )
            (tests_dir / "Stale.csproj").write_text(
                '<Project><ItemGroup><PackageReference Include="Google.Protobuf" Version="3.28.3" /></ItemGroup></Project>',
                encoding="utf-8",
            )
            with self.assertRaisesRegex(AssertionError, "3\\.28\\.3"):
                gate.validate_dependency_consistency(roots)

    def test_editor_only_plugin_is_excluded_from_runtime_activation(self) -> None:
        """A DLL enabled only for Editor in platformData does not collide with runtime DLLs."""
        with tempfile.TemporaryDirectory() as directory:
            roots = self._make_shared_package_pair(Path(directory), rerun_constrained=True)
            editor_dll = roots["rerun"] / "Runtime/Plugins/Google.Protobuf.dll"
            Path(str(editor_dll) + ".meta").write_text(
                "fileFormatVersion: 2\n"
                "PluginImporter:\n"
                "  serializedVersion: 3\n"
                "  platformData:\n"
                "    Any:\n"
                "      enabled: 0\n"
                "      settings: {}\n"
                "    Editor:\n"
                "      enabled: 1\n"
                "      settings: {}\n",
                encoding="utf-8",
            )
            # Without the define, LZ4 and xxHash still collide, while Editor-only Protobuf does not.
            with self.assertRaises(AssertionError) as ctx:
                gate.validate_active_assembly_uniqueness(roots, defines=())
            self.assertNotIn("Google.Protobuf.dll", str(ctx.exception))
            self.assertIn("K4os.Compression.LZ4.dll", str(ctx.exception))

    def _make_shared_package_pair(self, directory: Path, rerun_constrained: bool) -> dict[str, Path]:
        """Build a synthetic two-package fixture copying the real shared DLL binaries."""
        foxglove = directory / "foxglove"
        rerun = directory / "rerun"
        for root in (foxglove, rerun):
            root.mkdir(parents=True)
            (root / "package.json").write_text("{}", encoding="utf-8")
        pairs = (
            ("Plugins/Google.Protobuf/Google.Protobuf.dll", "Runtime/Plugins/Google.Protobuf.dll"),
            (
                "Runtime/Plugins/compression/K4os.Compression.LZ4.dll",
                "Runtime/Plugins/compression/K4os.Compression.LZ4.dll",
            ),
            (
                "Runtime/Plugins/compression/K4os.Hash.xxHash.dll",
                "Runtime/Plugins/compression/K4os.Hash.xxHash.dll",
            ),
        )
        for fox_relative, rerun_relative in pairs:
            fox_path = foxglove / fox_relative
            rerun_path = rerun / rerun_relative
            fox_path.parent.mkdir(parents=True, exist_ok=True)
            rerun_path.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(_FOXGLOVE_PACKAGE / fox_relative, fox_path)
            shutil.copyfile(_FOXGLOVE_PACKAGE / fox_relative, rerun_path)
            if rerun_constrained:
                Path(str(rerun_path) + ".meta").write_text(
                    "fileFormatVersion: 2\n"
                    "PluginImporter:\n"
                    "  serializedVersion: 3\n"
                    "  defineConstraints:\n"
                    "  - '!UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS'\n"
                    "  platformData:\n"
                    "    Any:\n"
                    "      enabled: 1\n"
                    "      settings: {}\n",
                    encoding="utf-8",
                )
        return {"foxglove": foxglove, "rerun": rerun}


if __name__ == "__main__":
    unittest.main()

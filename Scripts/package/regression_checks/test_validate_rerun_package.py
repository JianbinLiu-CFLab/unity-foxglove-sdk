"""Regression tests for the optional Rerun package release validator."""

from __future__ import annotations

import importlib.util
import sys
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
VALIDATOR_PATH = ROOT / "Scripts/package/validate_rerun_package.py"


def load_validator():
    """Load the validator as an isolated module."""
    spec = importlib.util.spec_from_file_location("validate_rerun_package_under_test", VALIDATOR_PATH)
    module = importlib.util.module_from_spec(spec)
    assert spec.loader is not None
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


class ValidateRerunPackageTests(unittest.TestCase):
    """Keep the optional package release contract fail-closed."""

    def test_current_package_passes_all_release_checks(self) -> None:
        """The checked-in adapter package satisfies its release boundary."""
        validator = load_validator()
        self.assertTrue(all(ok for _name, ok, _detail in validator.validate()))

    def test_manifest_dependency_drift_is_rejected(self) -> None:
        """A tested dependency pin cannot silently change."""
        validator = load_validator()
        original = validator.PACKAGE
        with tempfile.TemporaryDirectory() as temporary:
            package = Path(temporary) / "dev.unity2foxglove.rerun"
            package.mkdir()
            (package / "package.json").write_text(
                '{"name":"dev.unity2foxglove.rerun","version":"0.1.0",'
                '"license":"Apache-2.0","dependencies":{"dev.unity2foxglove.sdk":"1.9.7",'
                '"dev.unity2rerun.sdk":"0.4.1"},"samples":[]}',
                encoding="utf-8",
            )
            validator.PACKAGE = package
            results: list[tuple[str, bool, str]] = []
            manifest = validator._load_manifest(results)
            validator._check_dependencies(results, manifest)
        validator.PACKAGE = original
        self.assertFalse(results[-1][1])

    def test_missing_sample_sidecar_is_rejected(self) -> None:
        """A Unity sample asset without its meta sidecar is a release failure."""
        validator = load_validator()
        original = validator.PACKAGE
        with tempfile.TemporaryDirectory() as temporary:
            package = Path(temporary) / "dev.unity2foxglove.rerun"
            sample = package / "Samples~" / "MultiEndpointTelemetry"
            sample.mkdir(parents=True)
            (sample / "Probe.cs").write_text("class Probe {}", encoding="utf-8")
            validator.PACKAGE = package
            results: list[tuple[str, bool, str]] = []
            validator._check_meta_files(results)
        validator.PACKAGE = original
        self.assertFalse(results[-1][1])
        self.assertIn("Probe.cs", results[-1][2])


if __name__ == "__main__":
    unittest.main()

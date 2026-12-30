"""Regression checks for Scripts/validation/verify_required_behavior_runs.py."""

from __future__ import annotations

import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

from Scripts.validation import verify_required_behavior_runs as verifier


ROOT = Path(__file__).resolve().parents[3]
SCRIPT = Path(verifier.__file__).resolve()


class RequiredBehaviorRunsTests(unittest.TestCase):
    """Verify report checking, fail-closed schema validation, and workflow wiring."""

    def test_checked_in_catalog_is_valid_across_all_five_lanes(self) -> None:
        """The checked-in catalog must load cleanly and enroll all five CI lanes."""
        catalog = verifier.load_catalog(ROOT)
        self.assertEqual(verifier.LANES, set(catalog.keys()))
        runs = verifier.registered_runs(catalog)
        self.assertGreaterEqual(len(runs), 980)

    def test_registered_behavior_must_execute_in_its_own_ci_report(self) -> None:
        """A missing, skipped, failed, or mismatched-class result fails across all five lanes."""
        method = "Demo.ProductTests.ConstructsProduct"
        trx = (
            '<TestRun xmlns="urn:trx"><TestDefinitions>'
            '<UnitTest id="1"><TestMethod className="Demo.ProductTests" name="ConstructsProduct"/></UnitTest>'
            '<UnitTest id="2"><TestMethod className="Other.ProductTests" name="ConstructsProduct"/></UnitTest>'
            "</TestDefinitions><Results>{}</Results></TestRun>"
        )
        nunit = "<test-run><test-suite>{}</test-suite></test-run>"
        cases = (
            ("sdk-xunit", trx, '<UnitTestResult testId="1" outcome="{}"/>',
             '<UnitTestResult testId="2" outcome="Passed"/>', "NotExecuted"),
            ("bridge-xunit", trx, '<UnitTestResult testId="1" outcome="{}"/>',
             '<UnitTestResult testId="2" outcome="Passed"/>', "NotExecuted"),
            ("windows-ros2-native", trx, '<UnitTestResult testId="1" outcome="{}"/>',
             '<UnitTestResult testId="2" outcome="Passed"/>', "NotExecuted"),
            ("unity-editmode", nunit,
             '<test-case classname="Demo.ProductTests" methodname="ConstructsProduct" result="{}"/>',
             '<test-case classname="Other.ProductTests" methodname="ConstructsProduct" result="Passed"/>', "Skipped"),
            ("unity-playmode", nunit,
             '<test-case classname="Demo.ProductTests" methodname="ConstructsProduct" result="{}"/>',
             '<test-case classname="Other.ProductTests" methodname="ConstructsProduct" result="Passed"/>', "Skipped"),
        )
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            catalog = root / verifier.CATALOG
            catalog.parent.mkdir(parents=True)
            report = root / "results.xml"
            for lane, template, row, other, skip_outcome in cases:
                catalog.write_text(json.dumps({lane: [method]}), encoding="utf-8")
                command = [sys.executable, "-I", "-B", str(SCRIPT), lane, str(report), "--root", str(root)]
                outcomes = (
                    (row.format("Passed"), 0),
                    (other, 1),
                    ("", 1),
                    (row.format("Passed") + row.format(skip_outcome), 1),
                    (row.format("Failed"), 1),
                )
                for rows, expected in outcomes:
                    with self.subTest(lane=lane, rows=rows):
                        report.write_text(template.format(rows), encoding="utf-8")
                        run = subprocess.run(command, capture_output=True, text=True, check=False)
                        self.assertEqual(expected, run.returncode, run.stdout + run.stderr)
                        if expected:
                            self.assertIn(method, run.stdout)
                report.unlink()
                missing_report = subprocess.run(command, capture_output=True, text=True, check=False)
                self.assertEqual(1, missing_report.returncode)

    def test_invalid_catalog_formats_fail_closed(self) -> None:
        """Missing, non-object, unknown-lane, empty, duplicate, and malformed catalogs must fail."""
        valid_trx = (
            '<TestRun xmlns="urn:trx"><TestDefinitions>'
            '<UnitTest id="1"><TestMethod className="Demo.Tests" name="Case"/></UnitTest>'
            '</TestDefinitions><Results><UnitTestResult testId="1" outcome="Passed"/></Results></TestRun>'
        )
        invalid_payloads: tuple[tuple[str, str | None], ...] = (
            ("missing file", None),
            ("malformed json", "{not json"),
            ("non-object array", '["Demo.Tests.Case"]'),
            ("empty object", "{}"),
            ("unknown lane", json.dumps({"bogus-lane": ["Demo.Tests.Case"]})),
            ("legacy replacements wrapper", json.dumps({"replacements": [], "required_behavior_runs": {"sdk-xunit": ["Demo.Tests.Case"]}})),
            ("empty lane list", json.dumps({"sdk-xunit": []})),
            ("duplicate entries", json.dumps({"sdk-xunit": ["Demo.Tests.Case", "Demo.Tests.Case"]})),
            ("non-string entry", json.dumps({"sdk-xunit": [123]})),
            ("unqualified test name", json.dumps({"sdk-xunit": ["Unqualified"]})),
            ("missing requested lane", json.dumps({"bridge-xunit": ["Demo.Tests.Case"]})),
        )
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            catalog = root / verifier.CATALOG
            catalog.parent.mkdir(parents=True)
            report = root / "unit.trx"
            report.write_text(valid_trx, encoding="utf-8")
            command = [sys.executable, "-I", "-B", str(SCRIPT), "sdk-xunit", str(report), "--root", str(root)]
            for label, payload in invalid_payloads:
                with self.subTest(case=label):
                    if payload is None:
                        if catalog.exists():
                            catalog.unlink()
                    else:
                        catalog.write_text(payload, encoding="utf-8")
                    run = subprocess.run(command, capture_output=True, text=True, check=False)
                    self.assertEqual(1, run.returncode, f"{label}: {run.stdout}{run.stderr}")

    def test_workflows_invoke_verifier_with_matching_lanes(self) -> None:
        """All three CI workflows must call verify_required_behavior_runs.py for every lane."""
        dotnet = (ROOT / ".github/workflows/dotnet-tests.yml").read_text(encoding="utf-8")
        sdk_run = 'dotnet test --no-restore Packages/backends/dev.terun.foxglove/Tests/Unit/FoxgloveSdk.UnitTests.csproj --logger "trx;LogFileName=unit-tests.trx" --results-directory build/TestResults/Unit'
        sdk_verify = "python3 -I -B Scripts/validation/verify_required_behavior_runs.py sdk-xunit build/TestResults/Unit/unit-tests.trx"
        self.assertGreaterEqual(dotnet.find(sdk_run), 0)
        self.assertGreater(dotnet.find(sdk_verify), dotnet.find(sdk_run))

        bridge_run = (
            "dotnet test --no-restore Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/"
            'Unity2Foxglove.Ros2Bridge.UnitTests.csproj --logger "trx;LogFileName=unit-tests-ros2bridge.trx" '
            "--results-directory build/TestResults/Ros2Bridge"
        )
        bridge_verify = (
            "python3 -I -B Scripts/validation/verify_required_behavior_runs.py "
            "bridge-xunit build/TestResults/Ros2Bridge/unit-tests-ros2bridge.trx"
        )
        self.assertGreaterEqual(dotnet.find(bridge_run), 0)
        self.assertGreater(dotnet.find(bridge_verify), dotnet.find(bridge_run))
        self.assertIn("name: ros2bridge-unit-test-results", dotnet)
        self.assertIn("path: build/TestResults/Ros2Bridge", dotnet)

        unity = (ROOT / ".github/workflows/unity-compile.yml").read_text(encoding="utf-8")
        self.assertIn(
            "python -I -B Scripts/validation/verify_required_behavior_runs.py unity-editmode build/unity-tests/editmode/results.xml",
            unity,
        )
        self.assertIn(
            "python -I -B Scripts/validation/verify_required_behavior_runs.py unity-playmode build/unity-tests/playmode/results.xml",
            unity,
        )

        win_native = (ROOT / ".github/workflows/windows-ros2-native.yml").read_text(encoding="utf-8")
        self.assertIn(
            "python -I -B Scripts/validation/verify_required_behavior_runs.py windows-ros2-native build/TestResults/WindowsRos2Native/unit-tests-windows-native.trx",
            win_native,
        )


if __name__ == "__main__":
    unittest.main()

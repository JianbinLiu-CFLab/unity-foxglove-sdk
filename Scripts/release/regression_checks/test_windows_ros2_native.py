"""Exercise the Windows ROS2 Native workflow gate and test selection."""

from __future__ import annotations

import json
from pathlib import Path
import re
import shlex
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

from Scripts.release import ci_scope
from Scripts.release.regression_checks.test_ci_scope import (
    DOTNET_WORKFLOW_PATH, ROOT, _catalog_json, _commit_changes,
)
from Scripts.release.regression_checks.test_release_tooling.foundation import (
    normalize_workflow_expression, parse_workflow_jobs, run_workflow_bash,
)


CATALOG = Path("Scripts/validation/source_text_ratchet_replacements.json")
FILTER_SCRIPT = ROOT / "Scripts/release/windows_ros2_native_filter.py"
SDK_UNIT = ROOT / "Packages/dev.unity2foxglove.sdk/Tests/Unit"
DEFERRED = "Draft pull request: self-hosted windows-ros2-native deferred until ready_for_review"
NATIVE_ONLY_FILE = re.compile(r"(?:\s*//[^\n]*\n|\s*\n)*#if UNITY2FOXGLOVE_ROS2_FOR_UNITY\b")


def _run_filter(repo: Path) -> subprocess.CompletedProcess[str]:
    """Run the selection CLI with the same isolated interpreter flags used on CI."""
    return subprocess.run(
        [sys.executable, "-I", "-B", str(FILTER_SCRIPT)], cwd=repo,
        capture_output=True, text=True, timeout=30, check=False,
    )


def _selected(expression: str, name: str) -> bool:
    """Match a test against the emitted VSTest equality or contains clauses."""
    return any(
        clause == f"FullyQualifiedName={name}"
        or (clause.startswith("FullyQualifiedName~") and clause.split("~", 1)[1] in name)
        for clause in expression.split("|")
    )


def _write_discovery(path: Path, cases: list[tuple[str, str]], **completion: object) -> None:
    """Write batched VSTest messages followed by the discovery completion event."""
    tests = [{"Id": case_id, "FullyQualifiedName": method} for case_id, method in cases]
    messages = [
        {"MessageType": "TestDiscovery.TestFound", "Payload": tests[:-1]},
        {"MessageType": "TestDiscovery.Completed", "Payload": {
            "TotalTests": len(cases), "IsAborted": False, "LastDiscoveredTests": tests[-1:],
            "FullyDiscoveredSources": ["Native.dll"], "PartiallyDiscoveredSources": [],
            "NotDiscoveredSources": [], "SkippedDiscoverySources": [],
        } | completion},
    ]
    path.write_text("\n".join(
        "TpTrace Verbose: TestRequestSender.OnDiscoveryMessageReceived: Received message: " + json.dumps(message)
        for message in messages
    ), encoding="utf-8")


def _write_trx(path: Path, cases: list[tuple[str, str, str, str]]) -> None:
    """Write VSTest result rows and their corresponding method definitions."""
    root = ET.Element("TestRun", {"xmlns": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"})
    definitions = ET.SubElement(root, "TestDefinitions")
    results = ET.SubElement(root, "Results")
    summary = ET.SubElement(root, "ResultSummary")
    ET.SubElement(summary, "Counters", total=str(len(cases)))
    for case_id, method, display, outcome in cases:
        owner, name = method.rsplit(".", 1)
        test = ET.SubElement(definitions, "UnitTest", id=case_id)
        ET.SubElement(test, "TestMethod", className=owner, name=name)
        ET.SubElement(results, "UnitTestResult", testId=case_id, testName=display, outcome=outcome)
    ET.ElementTree(root).write(path, encoding="utf-8")


class WindowsNativeCoverageTests(unittest.TestCase):
    """Verify that a filtered run needs complete, passing coverage evidence."""

    def setUp(self) -> None:
        """Create the matching Windows discovery and three test reports."""
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.directory = Path(temp.name)
        self.diagnostics = self.directory / "discovery.log"
        self.windows_trx = self.directory / "windows.trx"
        self.native_trx = self.directory / "native.trx"
        self.default_trx = self.directory / "default.trx"
        self.windows = [("win", "Sensors.Native.Case", "Sensors.Native.Case", "Passed")]
        self.native = [
            ("a", "Shared.Sensor.Theory", "Shared.Sensor.Theory(rate: 1)", "Passed"),
            ("b", "Shared.Sensor.Theory", "Shared.Sensor.Theory(rate: 2)", "Passed"),
        ]
        self.default = [(f"sdk-{case_id}", method, display, outcome) for case_id, method, display, outcome in self.native]
        self.discovered = [(case_id, method) for case_id, method, _, _ in self.windows + self.native]

    def _verify_coverage(self, **completion: object) -> subprocess.CompletedProcess[str]:
        """Exercise isolated-mode coverage verification through its CI command."""
        _write_discovery(self.diagnostics, self.discovered, **completion)
        _write_trx(self.windows_trx, self.windows)
        _write_trx(self.native_trx, self.native)
        _write_trx(self.default_trx, self.default)
        return subprocess.run(
            [sys.executable, "-I", "-B", str(FILTER_SCRIPT), "--verify-coverage",
             str(self.diagnostics), str(self.windows_trx), str(self.native_trx), str(self.default_trx)],
            cwd=ROOT, capture_output=True, text=True, timeout=30, check=False,
        )

    def test_windows_and_hosted_runs_cover_discovered_cases(self) -> None:
        """The filtered run can reuse matching passing cases from both hosted configurations."""
        result = self._verify_coverage()
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("Verified coverage for 3 discovered Windows Native tests", result.stdout)

    def test_new_windows_only_or_native_only_test_needs_full_run(self) -> None:
        """Unselected tests outside the registry need proof from both hosted lanes."""
        test = ("new", "Sensors.NewNativeTests.RequiresJazzy")
        self.discovered.append(test)
        self.assertNotEqual(self._verify_coverage().returncode, 0)
        self.native.append((*test, test[1], "Passed"))
        fallback = self._verify_coverage()
        self.assertNotEqual(fallback.returncode, 0)
        self.assertRegex(fallback.stdout, rf"(?m)^::warning title=[^:]+::.*{re.escape(test[1])}")
        self.windows.append((*test, test[1], "Passed"))
        self.assertEqual(self._verify_coverage().returncode, 0)

    def test_linux_skip_or_missing_theory_result_needs_full_run(self) -> None:
        """Both reports must cover every distinct case and every repeated result row."""
        case = self.native[-1]
        self.native[-1] = (*case[:3], "NotExecuted")
        self.assertNotEqual(self._verify_coverage().returncode, 0)
        self.native[-1] = case
        self.default.pop()
        self.assertNotEqual(self._verify_coverage().returncode, 0)
        self.default.append((f"sdk-{case[0]}", *case[1:]))
        self.native.append(case)
        self.assertNotEqual(self._verify_coverage().returncode, 0)

    def test_incomplete_discovery_needs_full_run(self) -> None:
        """An aborted, partial, or incomplete discovery cannot justify dropping tests."""
        for completion in ({"IsAborted": True}, {"TotalTests": 4}, {"NotDiscoveredSources": ["Native.dll"]}):
            with self.subTest(completion=completion):
                self.assertNotEqual(self._verify_coverage(**completion).returncode, 0)


class WindowsRos2NativeTests(unittest.TestCase):
    """Verify Native scheduling, aggregate results and filter coverage."""

    def test_workflow_routes_draft_transitions_and_requires_hosted_success(self) -> None:
        """Draft transitions rerun the gate and hosted failures skip the self-hosted job."""
        workflow = DOTNET_WORKFLOW_PATH.read_text(encoding="utf-8")
        event_types = re.search(
            r"(?m)^  pull_request:\n(?:    [^\n]+\n)*?    types: *\[([^\n]+)\]$", workflow,
        )
        self.assertIsNotNone(event_types)
        self.assertEqual(
            {item.strip() for item in event_types[1].split(",")},
            {"opened", "synchronize", "reopened", "ready_for_review", "converted_to_draft"},
        )
        jobs = parse_workflow_jobs(workflow)
        native = jobs["windows-ros2-native"]
        self.assertCountEqual(
            native["needs"], ["push-evidence", "linux-xunit", "linux-python-regressions", "optional-ros2-native"],
        )
        condition = normalize_workflow_expression(native["if"])
        self.assertIn("(github.event_name != 'pull_request' || github.event.pull_request.draft != true)", condition)
        self.assertNotRegex(condition, r"\b(?:always|failure|cancelled)\s*\(")
        self.assertEqual("./.github/workflows/windows-ros2-native.yml", native["uses"])
        reusable = (ROOT / ".github/workflows/windows-ros2-native.yml").read_text(encoding="utf-8")
        native_job = parse_workflow_jobs(reusable)["windows-ros2-native"]
        reusable_condition = normalize_workflow_expression(native_job["if"])
        self.assertIn("github.event.pull_request.draft != true", reusable_condition)
        self.assertIn("github.actor == github.repository_owner", reusable_condition)
        evidence = next(step for step in jobs["push-evidence"]["steps"] if step.get("id") == "evidence")
        argv = shlex.split(evidence["run"])
        self.assertCountEqual(
            [argv[index + 1] for index, arg in enumerate(argv) if arg == "--job"],
            [native["name"], f"{native['name']} / {native_job['name']}"],
        )
        self.assertEqual(jobs["test"]["if"], "always()")

    def test_actual_aggregate_step_defers_only_required_draft_native(self) -> None:
        """Execute the workflow step for Draft, Ready, push and ineligible runner outcomes."""
        jobs = parse_workflow_jobs(DOTNET_WORKFLOW_PATH.read_text(encoding="utf-8"))
        script = jobs["test"]["steps"][0]["run"]
        healthy = dict.fromkeys((
            "LINUX_XUNIT_RESULT", "LINUX_RUNTIME_RESULT", "LINUX_PYTHON_RESULT", "SOURCE_TEXT_INVENTORY_RESULT",
            "LINUX_CONFORMANCE_RESULT", "ADAPTER_RESULT", "NATIVE_RESULT", "PUSH_EVIDENCE_RESULT",
            "RUNTIME_VALIDATION_RESULT", "U2R2_RESULT", "WINDOWS_RESULT", "ANALYZER_RESULT",
        ), "success") | {
            "PULL_REQUEST_DRAFT": "false",
            "WINDOWS_ROS2_NATIVE_REQUIRED": "true",
            "WINDOWS_ROS2_NATIVE_EXPECTED": "true",
            "WINDOWS_ROS2_NATIVE_RESULT": "success",
        }
        deferred = {"PULL_REQUEST_DRAFT": "true", "WINDOWS_ROS2_NATIVE_RESULT": "skipped"}
        cases = (
            ("Draft with required Native", deferred, 1, DEFERRED),
            ("Draft with a successful Native result", {"PULL_REQUEST_DRAFT": "true"}, 1, DEFERRED),
            ("Draft with no Native changes", deferred | {
                "WINDOWS_ROS2_NATIVE_REQUIRED": "false", "WINDOWS_ROS2_NATIVE_EXPECTED": "false",
            }, 0, "Validation aggregate passed."),
            ("Draft with an ineligible runner", deferred | {
                "WINDOWS_ROS2_NATIVE_EXPECTED": "false",
            }, 0, "Validation aggregate passed."),
            ("Healthy Ready or push", {}, 0, "Validation aggregate passed."),
            ("Ready with required Native skipped", {"WINDOWS_ROS2_NATIVE_RESULT": "skipped"}, 1,
             "windows-ros2-native: skipped"),
            ("Ready with missing scope", {"WINDOWS_ROS2_NATIVE_REQUIRED": "", "WINDOWS_ROS2_NATIVE_EXPECTED": "false",
                                          "WINDOWS_ROS2_NATIVE_RESULT": "skipped"}, 1,
             "scope output is missing or invalid"),
        )
        for label, overrides, status, diagnostic in cases:
            with self.subTest(label=label):
                result = run_workflow_bash(ROOT, script, **(healthy | overrides))
                transcript = result.stdout + result.stderr
                self.assertEqual(result.returncode, status, transcript)
                self.assertIn(diagnostic, transcript)
                if status == 0:
                    self.assertNotIn(DEFERRED, transcript)

        for env, job in (
            ("PUSH_EVIDENCE_RESULT", "push-evidence"), ("LINUX_XUNIT_RESULT", "linux-xunit"),
            ("LINUX_PYTHON_RESULT", "linux-python-regressions"), ("NATIVE_RESULT", "optional-ros2-native"),
        ):
            with self.subTest(job=job):
                result = run_workflow_bash(ROOT, script, **(healthy | {
                    env: "failure", "WINDOWS_ROS2_NATIVE_RESULT": "skipped",
                    "WINDOWS_ROS2_NATIVE_EXPECTED": "false",
                }))
                self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
                self.assertIn(f"{job}: failure", result.stdout)

    def test_isolated_filter_covers_registered_and_ros2_test_types(self) -> None:
        """The checkout catalog and ROS2 unit test paths provide real selection inputs."""
        result = _run_filter(ROOT)
        self.assertEqual(result.returncode, 0, result.stderr)
        expression = result.stdout.strip()
        registry = json.loads((ROOT / CATALOG).read_text(encoding="utf-8"))
        registered = registry["required_behavior_runs"]["windows-ros2-native"]
        self.assertTrue(registered)
        for method in registered:
            with self.subTest(method=method):
                self.assertTrue(_selected(expression, method))

        native_only = [path for path in SDK_UNIT.rglob("*.cs")
                       if NATIVE_ONLY_FILE.match(path.read_text(encoding="utf-8-sig"))]
        self.assertTrue(native_only)
        sources = [*(SDK_UNIT / "Ros2ForUnity").rglob("*.cs"), *(SDK_UNIT / "Decomposed/Ros2ForUnity").rglob("*.cs"),
                   *native_only, SDK_UNIT / "Sensors/ImuInboundTests.cs"]
        self.assertGreater(len(sources), 1)
        for path in sources:
            source = path.read_text(encoding="utf-8-sig")
            namespace = re.search(r"(?m)^namespace ([\w.]+)", source)
            for name in re.findall(r"(?m)^\s*public (?:sealed |partial )*class (\w+Tests)\b", source):
                with self.subTest(path=path, test_type=name):
                    self.assertIsNotNone(namespace)
                    self.assertTrue(_selected(expression, f"{namespace[1]}.{name}.Fact"))

    def test_scope_exempt_contract_tests_run_fully_in_hosted_lanes(self) -> None:
        """An exempt file needs no Native selection and hides no test from the hosted Windows xUnit lane."""
        result = _run_filter(ROOT)
        self.assertEqual(result.returncode, 0, result.stderr)
        exempt = [path for path in SDK_UNIT.rglob("*.cs")
                  if not ci_scope.matches_windows_ros2_native(path.relative_to(ROOT).as_posix())]
        self.assertTrue(exempt)
        for path in exempt:
            source = path.read_text(encoding="utf-8-sig")
            namespace = re.search(r"(?m)^namespace ([\w.]+)", source)
            names = re.findall(r"(?m)^\s*public (?:sealed |partial )*class (\w+Tests)\b", source)
            with self.subTest(path=path):
                self.assertTrue(names)
                self.assertEqual(
                    [], re.findall(r"(?m)^\s*#\s*if\b|[\[,]\s*(?!Fact\b|Theory\b)\w+(?:Fact|Theory)\b", source),
                    "Exempt contract tests use only [Fact] and [Theory], without #if. Move other tests to another file.",
                )
            for name in names:
                for method in ["Fact", *re.findall(r"(?m)^\s*public (?:async )?(?:void|Task) (\w+)\(", source)]:
                    with self.subTest(path=path, method=method):
                        self.assertIsNotNone(namespace)
                        self.assertFalse(_selected(result.stdout.strip(), f"{namespace[1]}.{name}.{method}"))

    def test_filter_reads_new_catalog_entry_and_fails_on_invalid_catalog(self) -> None:
        """Repository catalog changes reach the isolated CLI and invalid input emits no filter."""
        with tempfile.TemporaryDirectory() as temporary_dir:
            repo = Path(temporary_dir)
            subprocess.run(["git", "init", "-q"], cwd=repo, check=True)
            _commit_changes(repo, {CATALOG.as_posix(): _catalog_json(windows_native=["Existing.Test.Case"])})
            new_method = "Future.Test.AddedTheory"
            before = _run_filter(repo)
            self.assertEqual(before.returncode, 0, before.stderr)
            self.assertFalse(_selected(before.stdout.strip(), new_method))
            _commit_changes(repo, {CATALOG.as_posix(): _catalog_json(
                windows_native=["Existing.Test.Case", new_method],
            )})
            after = _run_filter(repo)
            self.assertEqual(after.returncode, 0, after.stderr)
            self.assertTrue(_selected(after.stdout.strip(), new_method))
            self.assertTrue(_selected(after.stdout.strip(), "Existing.Test.Case"))

            for catalog in (
                "{invalid-json", _catalog_json(windows_native=[]),
                _catalog_json(windows_native=["Future.Test.Method|FullyQualifiedName~Other"]),
                _catalog_json(windows_native=["Future.Test.Méthod"]),
            ):
                with self.subTest(catalog=catalog):
                    (repo / CATALOG).write_text(catalog, encoding="utf-8")
                    invalid = _run_filter(repo)
                    self.assertNotEqual(invalid.returncode, 0)
                    self.assertEqual(invalid.stdout.strip(), "")


if __name__ == "__main__":
    unittest.main()

from .foundation import *

from Scripts.smoke.mcap import process_runner


_MCAP_TIMEOUT_HELPERS = frozenset({"invoke_command_capture", "run_package_manager"})
_MCAP_HELPER_RECEIVERS = frozenset({"_configuration", "configuration", "_measurement", "measurement"})

def _is_mcap_timeout_helper(function: ast.expr) -> bool:
    """Return whether a call targets one of the conformance helper APIs."""
    if isinstance(function, ast.Name):
        return function.id in _MCAP_TIMEOUT_HELPERS
    return (
        isinstance(function, ast.Attribute)
        and function.attr in _MCAP_TIMEOUT_HELPERS
        and isinstance(function.value, ast.Name)
        and function.value.id in _MCAP_HELPER_RECEIVERS
    )

def _mcap_timeout_calls(source_paths: list[Path]) -> list[tuple[str, int]]:
    """Return known MCAP helper calls that introduce a fixed timeout."""

    timeout_calls: list[tuple[str, int]] = []
    for source_path in source_paths:
        tree = ast.parse(source_path.read_text(encoding="utf-8"))
        for node in ast.walk(tree):
            if not isinstance(node, ast.Call):
                continue
            if not any(keyword.arg == "timeout_seconds" for keyword in node.keywords):
                continue
            if _is_mcap_timeout_helper(node.func):
                timeout_calls.append((source_path.name, node.lineno))
    return timeout_calls


class McapConformanceToolTests(unittest.TestCase):
    """Regression coverage for the release-blocking official MCAP differential."""

    def setUp(self) -> None:
        """Load a fresh conformance wrapper for each test."""
        self.conformance = load_module("mcap_conformance_under_test", MCAP_CONFORMANCE_PATH)

    def test_conformance_wrapper_uses_named_split_package(self) -> None:
        """The Phase121 wrapper keeps its execution sections in one named package."""
        package = MCAP_CONFORMANCE_PATH.with_suffix("")
        self.assertTrue(package.is_dir())
        self.assertTrue((package / "__main__.py").is_file())
        import subprocess

        script = r'''
import importlib
import runpy
import sys
from unittest import mock

package_name = sys.argv[1]
case = sys.argv[2]
package = importlib.import_module(package_name)
cli = importlib.import_module(package_name + ".cli")
sys.argv = [package_name]

def effect(*args, **kwargs):
    """Return or raise the requested facade outcome for the subprocess probe."""
    if case == "return":
        return 3
    if case == "keyboard":
        raise KeyboardInterrupt
    raise RuntimeError("boom")

package_main = mock.Mock(side_effect=effect)
cli_main = mock.Mock(side_effect=effect)
try:
    with mock.patch.object(package, "main", package_main):
        with mock.patch.object(cli, "main", cli_main):
            runpy.run_module(package_name + ".__main__", run_name="__main__")
except BaseException:
    print("PACKAGE_CALLS=" + repr(package_main.call_args_list))
    print("CLI_CALLS=" + repr(cli_main.call_args_list))
    raise
'''
        package_name = "Scripts.mcap.conformance.run_phase121_conformance"
        for case, expected_return in (("return", 3), ("keyboard", 130), ("runtime", 1)):
            with self.subTest(case=case):
                completed = subprocess.run(
                    [sys.executable, "-c", script, package_name, case],
                    cwd=ROOT,
                    capture_output=True,
                    text=True,
                    check=False,
                    timeout=60,
                )
                self.assertEqual(expected_return, completed.returncode)
                self.assertIn("PACKAGE_CALLS=[call([])]", completed.stdout)
                self.assertIn("CLI_CALLS=[]", completed.stdout)
                if case == "runtime":
                    self.assertIn("[phase121-conformance] FAIL: boom", completed.stderr)

    def test_official_conformance_stages_have_no_hardcoded_deadlines(self) -> None:
        """Official finite stages should run to completion independent of host speed."""
        source_paths = [MCAP_CONFORMANCE_PATH]
        package = MCAP_CONFORMANCE_PATH.with_suffix("")
        source_paths.extend(sorted(package.glob("*.py")))
        self.assertEqual([], _mcap_timeout_calls(source_paths))

    def test_timeout_guard_detects_attribute_calls(self) -> None:
        """The timeout guard must inspect qualified helper calls, not only bare names."""
        with tempfile.TemporaryDirectory() as temporary:
            fixture = Path(temporary) / "fixture.py"
            fixture.write_text(
                "_configuration.invoke_command_capture(['tool'], timeout_seconds=60)\n",
                encoding="utf-8",
            )
            self.assertEqual([("fixture.py", 1)], _mcap_timeout_calls([fixture]))

    def test_timeout_guard_ignores_unrelated_attribute_calls(self) -> None:
        """The timeout guard must not flag unrelated objects with the same method name."""
        with tempfile.TemporaryDirectory() as temporary:
            fixture = Path(temporary) / "fixture.py"
            fixture.write_text(
                "third_party.invoke_command_capture(['tool'], timeout_seconds=60)\n",
                encoding="utf-8",
            )
            self.assertEqual([], _mcap_timeout_calls([fixture]))

    def test_public_configuration_state_tracks_configuration_module(self) -> None:
        """Facade configuration values stay synchronized after runtime updates."""
        from Scripts.mcap.conformance import run_phase121_conformance as facade
        from Scripts.mcap.conformance.run_phase121_conformance import configuration

        chosen = ROOT / "build" / "review-official-root"
        facade.set_official_root(chosen)
        self.assertEqual(chosen.resolve(), facade.OFFICIAL_ROOT)
        self.assertEqual(chosen.resolve(), configuration.OFFICIAL_ROOT)
        report = ROOT / "build" / "review-report.json"
        with mock.patch.object(facade._checkout, "write_ci_smoke_report"):
            self.assertEqual(0, facade.main(["--report-path", str(report), "--ci-smoke"]))
        self.assertEqual(report.resolve(), facade.REPORT_PATH)
        self.assertEqual(report.resolve(), configuration.REPORT_PATH)

    def test_conformance_report_json_contains_required_schema_fields(self) -> None:
        """Generated Phase121 reports must expose externalToolingStatus, runners, and verdict."""
        from Scripts.mcap.conformance import run_phase121_conformance as facade

        with tempfile.TemporaryDirectory() as temporary:
            report_path = Path(temporary) / "phase121-report.json"
            self.assertEqual(0, facade.main(["--report-path", str(report_path), "--ci-smoke"]))
            payload = json.loads(report_path.read_text(encoding="utf-8"))
            self.assertEqual("ci-smoke", payload["externalToolingStatus"])
            self.assertIsInstance(payload["runners"], list)
            self.assertGreaterEqual(len(payload["runners"]), 3)
            self.assertEqual("CI SMOKE ONLY", payload["verdict"])

    def test_timeout_failure_details_preserve_the_timeout_reason(self) -> None:
        """Large runner output must not truncate away the actionable timeout diagnosis."""
        stdout = "running csharp-streamed-reader\n" + "\n".join(
            f"  testing fixture-{index}.mcap" for index in range(600)
        )
        result = self.conformance.CommandResult(
            -1,
            stdout,
            "Timed out after 180 second(s).",
            "runner command",
            timed_out=True,
        )

        report = self.conformance.measure_runner_output(
            "csharp-streamed-reader",
            "streamed-reader",
            result,
        )

        failure = report["failures"][0]
        self.assertTrue(failure["timedOut"])
        self.assertIn("Timed out after 180 second(s).", failure["details"])

    def test_bounded_runner_caps_utf8_output_by_bytes(self) -> None:
        """Multibyte diagnostics must respect the configured byte budget."""
        result = process_runner.run_bounded(
            [sys.executable, "-c", "print('😀' * 20)"],
            cwd=ROOT,
            env={},
            timeout=5,
            max_output_bytes=8,
        )
        self.assertTrue(result.output_truncated)
        self.assertLessEqual(len(result.stdout.encode("utf-8")), 8)

    def test_posix_timeout_escalates_from_term_to_kill(self) -> None:
        """A stubborn POSIX child must receive a group SIGKILL after the grace period."""
        process = mock.Mock(pid=4242)
        process.wait.side_effect = [subprocess.TimeoutExpired(["child"], 0.5), None]
        with mock.patch.object(process_runner.os, "name", "posix"):
            with mock.patch.object(process_runner.os, "killpg", create=True) as killpg:
                process_runner._terminate_tree(process)
        self.assertEqual(
            [signal.SIGTERM, getattr(signal, "SIGKILL", signal.SIGTERM)],
            [call.args[1] for call in killpg.call_args_list],
        )

    def test_posix_timeout_kills_group_after_root_exits_on_term(self) -> None:
        """Children that ignore SIGTERM must still receive a group SIGKILL after a fast root exit."""
        process = mock.Mock(pid=4242)
        process.wait.return_value = None
        with mock.patch.object(process_runner.os, "name", "posix"):
            with mock.patch.object(process_runner.os, "killpg", create=True) as killpg:
                process_runner._terminate_tree(process)
        self.assertEqual(
            [signal.SIGTERM, getattr(signal, "SIGKILL", signal.SIGTERM)],
            [call.args[1] for call in killpg.call_args_list],
        )

McapConformanceToolTests.__module__ = 'Scripts.release.regression_checks.test_release_tooling'

__all__ = ["McapConformanceToolTests"]

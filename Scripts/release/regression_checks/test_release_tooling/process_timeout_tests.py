from .foundation import *

class _ProcessTimeoutTests:
    """Subprocess timing, output truncation, timeout, and cleanup regression checks."""

    def test_fatal_run_raises_after_printing_failure(self) -> None:
        """Fatal subprocess failures should abort at the point of failure."""
        failed = self.run_ci.OwnedCommandResult(returncode=7)
        with mock.patch.object(self.run_ci, "_run_owned_command", return_value=failed):
            self.assertFalse(self.run_ci.run(["tool"], "nonfatal", fatal=False))
            with self.assertRaises(SystemExit) as context:
                self.run_ci.run(["tool"], "fatal", fatal=True)
        self.assertEqual(7, context.exception.code)

    def test_run_reports_elapsed_seconds_on_success(self) -> None:
        """Direct command success output should include stable one-decimal elapsed time."""
        completed = subprocess.CompletedProcess(args=["tool"], returncode=0, stdout="", stderr="")

        with mock.patch.object(self.run_ci.time, "monotonic", side_effect=[10.0, 11.24]):
            with mock.patch.object(self.run_ci, "_run_owned_command", return_value=self.run_ci.OwnedCommandResult(0)):
                with mock.patch("sys.stdout", new_callable=io.StringIO) as stdout:
                    self.assertTrue(self.run_ci.run(["tool"], "timed success"))

        self.assertIn(f"{self.run_ci.PASS} timed success (1.2s)", stdout.getvalue())

    def test_run_reports_elapsed_seconds_on_nonzero_exit(self) -> None:
        """Direct command failures should retain their exit code and include elapsed time."""
        failed = subprocess.CompletedProcess(args=["tool"], returncode=7, stdout="", stderr="")

        with mock.patch.object(self.run_ci.time, "monotonic", side_effect=[15.0, 16.24]):
            with mock.patch.object(self.run_ci, "_run_owned_command", return_value=self.run_ci.OwnedCommandResult(7)):
                with mock.patch("sys.stdout", new_callable=io.StringIO) as stdout:
                    self.assertFalse(self.run_ci.run(["tool"], "timed failure"))

        self.assertIn(
            f"{self.run_ci.FAIL} timed failure (exit 7) (1.2s)",
            stdout.getvalue(),
        )

    def test_run_captured_returns_elapsed_seconds_on_success(self) -> None:
        """Captured package-validator results should carry elapsed time for ordered replay."""
        completed = subprocess.CompletedProcess(
            args=["tool"],
            returncode=0,
            stdout="validator output\n",
            stderr="",
        )

        with mock.patch.object(self.run_ci.time, "monotonic", side_effect=[20.0, 21.26]):
            with mock.patch.object(
                self.run_ci,
                "_run_owned_command",
                return_value=self.run_ci.OwnedCommandResult(0, "validator output\n", ""),
            ):
                result = self.run_ci.run_captured(
                    ["tool"],
                    "captured validator",
                )

        self.assertIsInstance(result, self.run_ci.CapturedCommandResult)
        self.assertEqual("captured validator", result.label)
        self.assertTrue(result.ok)
        self.assertEqual(0, result.returncode)
        self.assertAlmostEqual(1.26, result.elapsed_seconds)
        self.assertEqual("validator output\n", result.stdout)
        self.assertEqual("", result.stderr)
        self.assertIsNone(result.timeout_seconds)

    def test_run_captured_preserves_nonzero_result_without_timeout(self) -> None:
        """Captured non-timeout failures should preserve their process result and elapsed time."""
        failed = subprocess.CompletedProcess(
            args=["tool"],
            returncode=9,
            stdout="validator stdout\n",
            stderr="validator stderr\n",
        )

        with mock.patch.object(self.run_ci.time, "monotonic", side_effect=[25.0, 26.24]):
            with mock.patch.object(
                self.run_ci,
                "_run_owned_command",
                return_value=self.run_ci.OwnedCommandResult(9, "validator stdout\n", "validator stderr\n"),
            ):
                result = self.run_ci.run_captured(["tool"], "captured failure")

        self.assertIsInstance(result, self.run_ci.CapturedCommandResult)
        self.assertEqual("captured failure", result.label)
        self.assertFalse(result.ok)
        self.assertEqual(9, result.returncode)
        self.assertAlmostEqual(1.24, result.elapsed_seconds)
        self.assertEqual("validator stdout\n", result.stdout)
        self.assertEqual("validator stderr\n", result.stderr)
        self.assertIsNone(result.timeout_seconds)

    def test_run_captured_timeout_caches_its_effective_timeout(self) -> None:
        """Captured timeout diagnostics should use the one timeout value enforced by subprocess."""
        timeout = subprocess.TimeoutExpired(
            ["tool"],
            7,
            output="partial stdout\n",
            stderr="partial stderr\n",
        )

        with mock.patch.object(self.run_ci.time, "monotonic", side_effect=[30.0, 31.24]):
            with mock.patch.object(
                self.run_ci,
                "command_timeout_seconds",
                side_effect=[7, 99],
            ) as command_timeout:
                with mock.patch.object(
                    self.run_ci,
                    "_run_owned_command",
                    return_value=self.run_ci.OwnedCommandResult(
                        124, "partial stdout\n", "partial stderr\n", timed_out=True
                    ),
                ) as run_process:
                    result = self.run_ci.run_captured(["tool"], "captured timeout")

        command_timeout.assert_called_once_with()
        self.assertEqual(7, run_process.call_args.kwargs["timeout_seconds"])
        self.assertIsInstance(result, self.run_ci.CapturedCommandResult)
        self.assertFalse(result.ok)
        self.assertEqual(124, result.returncode)
        self.assertAlmostEqual(1.24, result.elapsed_seconds)
        self.assertEqual(7, result.timeout_seconds)
        self.assertEqual("partial stdout\n", result.stdout)
        self.assertEqual("partial stderr\n", result.stderr)

    def test_job_timeout_scales_with_command_timeout_when_not_overridden(self) -> None:
        """A larger per-command budget must leave room for sequential suite commands."""
        with mock.patch.dict(
            os.environ,
            {"UNITY2FOXGLOVE_CI_TIMEOUT": "1200"},
            clear=False,
        ) as environment:
            environment.pop("UNITY2FOXGLOVE_CI_JOB_TIMEOUT", None)
            self.assertGreaterEqual(
                self.run_ci.job_timeout_seconds(),
                1200 * self.run_ci.JOB_TIMEOUT_COMMAND_BUDGET,
            )

    def test_explicit_job_timeout_remains_authoritative(self) -> None:
        """An explicit suite timeout remains the operator's override."""
        with mock.patch.dict(
            os.environ,
            {
                "UNITY2FOXGLOVE_CI_TIMEOUT": "1200",
                "UNITY2FOXGLOVE_CI_JOB_TIMEOUT": "2400",
            },
            clear=False,
        ):
            self.assertEqual(2400, self.run_ci.job_timeout_seconds())

    def test_run_captured_bounds_large_output_with_marker(self) -> None:
        """Captured command output is bounded and marked when truncated."""
        huge = "x" * (self.run_ci.MAX_CAPTURED_OUTPUT_CHARS + 4096)
        completed = subprocess.CompletedProcess(args=["tool"], returncode=0, stdout=huge, stderr=huge)
        with mock.patch.object(
            self.run_ci,
            "_run_owned_command",
            return_value=self.run_ci.OwnedCommandResult(0, huge, huge),
        ):
            result = self.run_ci.run_captured(["tool"], "large output")
        self.assertLessEqual(len(result.stdout), self.run_ci.MAX_CAPTURED_OUTPUT_CHARS)
        self.assertIn("output truncated at", result.stdout)
        self.assertLessEqual(len(result.stderr), self.run_ci.MAX_CAPTURED_OUTPUT_CHARS)

    def test_restore_fallback_retries_only_restore_state_failures(self) -> None:
        """Restore-state failures trigger exactly one fallback retry."""
        restore_failure = self.run_ci.CapturedCommandResult(
            "build", False, 1, 0.1, "error NETSDK1004: project.assets.json not found", ""
        )
        with mock.patch.object(self.run_ci, "run_captured", return_value=restore_failure):
            with mock.patch.object(self.run_ci, "run", return_value=True) as fallback:
                self.assertTrue(self.run_ci.run_with_restore_fallback(["first"], ["restore"], "build"))
        fallback.assert_called_once_with(["restore"], "build (retry with restore)", fatal=False)

    def test_restore_fallback_does_not_hide_non_restore_failure(self) -> None:
        """Compiler failures are returned without a misleading restore retry."""
        compiler_failure = self.run_ci.CapturedCommandResult(
            "build", False, 1, 0.1, "error CS1002: ; expected", ""
        )
        with mock.patch.object(self.run_ci, "run_captured", return_value=compiler_failure):
            with mock.patch.object(self.run_ci, "run") as fallback:
                self.assertFalse(self.run_ci.run_with_restore_fallback(["first"], ["restore"], "build"))
        fallback.assert_not_called()

    def test_run_parallel_replays_ordered_command_elapsed_time(self) -> None:
        """Parallel validator replay should retain labels, output order, return codes, and elapsed time."""
        captured_results = {
            "first validator": self.run_ci.CapturedCommandResult(
                label="first validator",
                ok=True,
                returncode=0,
                elapsed_seconds=1.2,
                stdout="first output\n",
                stderr="",
            ),
            "second validator": self.run_ci.CapturedCommandResult(
                label="second validator",
                ok=False,
                returncode=9,
                elapsed_seconds=4.6,
                stdout="",
                stderr="second error\n",
            ),
        }

        def fake_run_captured(_cmd: list[str], label: str):
            """Return complete captured command results without starting a subprocess."""
            return captured_results[label]

        with mock.patch.object(self.run_ci, "run_captured", side_effect=fake_run_captured):
            with mock.patch("sys.stdout", new_callable=io.StringIO) as stdout:
                with mock.patch("sys.stderr", new_callable=io.StringIO) as stderr:
                    results = self.run_ci.run_parallel(
                        [
                            ("first validator", ["first"]),
                            ("second validator", ["second"]),
                        ]
                    )

        rendered_stdout = stdout.getvalue()
        self.assertEqual({"first validator": True, "second validator": False}, results)
        self.assertIn("--- first validator ---", rendered_stdout)
        self.assertIn("first output", rendered_stdout)
        self.assertIn(f"{self.run_ci.PASS} first validator (1.2s)", rendered_stdout)
        self.assertIn("--- second validator ---", rendered_stdout)
        self.assertIn(
            f"{self.run_ci.FAIL} second validator (exit 9) (4.6s)",
            rendered_stdout,
        )
        self.assertLess(rendered_stdout.index("--- first validator ---"), rendered_stdout.index("--- second validator ---"))
        self.assertLess(rendered_stdout.index("first output"), rendered_stdout.index("--- second validator ---"))
        self.assertIn("second error", stderr.getvalue())

    def test_run_parallel_replays_captured_timeout_once_in_declaration_order(self) -> None:
        """Captured timeouts should retain partial output and use one timeout-specific replay diagnostic."""
        captured_results = {
            "first validator": self.run_ci.CapturedCommandResult(
                label="first validator",
                ok=True,
                returncode=0,
                elapsed_seconds=1.2,
                stdout="first output\n",
                stderr="",
            ),
            "timeout validator": self.run_ci.CapturedCommandResult(
                label="timeout validator",
                ok=False,
                returncode=124,
                elapsed_seconds=4.6,
                stdout="partial timeout stdout\n",
                stderr="partial timeout stderr\n",
                timeout_seconds=7,
            ),
        }

        def fake_run_captured(_cmd: list[str], label: str):
            """Return captured results without starting a subprocess."""
            return captured_results[label]

        with mock.patch.object(self.run_ci, "run_captured", side_effect=fake_run_captured):
            with mock.patch("sys.stdout", new_callable=io.StringIO) as stdout:
                with mock.patch("sys.stderr", new_callable=io.StringIO) as stderr:
                    results = self.run_ci.run_parallel(
                        [
                            ("first validator", ["first"]),
                            ("timeout validator", ["timeout"]),
                        ]
                    )

        rendered_stdout = stdout.getvalue()
        rendered_stderr = stderr.getvalue()
        rendered = rendered_stdout + rendered_stderr
        self.assertEqual({"first validator": True, "timeout validator": False}, results)
        self.assertLess(rendered_stdout.index("--- first validator ---"), rendered_stdout.index("--- timeout validator ---"))
        self.assertLess(rendered_stdout.index("first output"), rendered_stdout.index("--- timeout validator ---"))
        self.assertIn("partial timeout stdout", rendered_stdout)
        self.assertIn("partial timeout stderr", rendered_stderr)
        self.assertIn(
            f"{self.run_ci.FAIL} timeout validator timed out after 7s (4.6s)",
            rendered_stdout,
        )
        self.assertEqual(1, rendered.count(f"{self.run_ci.FAIL} timeout validator"))
        self.assertNotIn(f"{self.run_ci.FAIL} timeout validator (exit 124)", rendered)

    def test_run_timeout_reports_reason_and_elapsed_seconds(self) -> None:
        """Timed-out direct commands should retain their limit and show elapsed time."""
        with mock.patch.object(self.run_ci.time, "monotonic", side_effect=[30.0, 31.28]):
            with mock.patch.object(
                self.run_ci,
                "_run_owned_command",
                return_value=self.run_ci.OwnedCommandResult(124, timed_out=True),
            ):
                with mock.patch("sys.stdout", new_callable=io.StringIO) as stdout:
                    self.assertFalse(self.run_ci.run(["tool"], "timeout", timeout_seconds=7))

        rendered = stdout.getvalue()
        self.assertIn(f"{self.run_ci.FAIL} timeout timed out after 7s", rendered)
        self.assertIn("(1.3s)", rendered)

    def test_run_ci_reports_timeout_without_hanging(self) -> None:
        """Subprocess timeouts should fail the command instead of hanging local CI."""
        with mock.patch.dict(os.environ, {"UNITY2FOXGLOVE_CI_TIMEOUT": "1"}):
            with mock.patch.object(
                self.run_ci,
                "_run_owned_command",
                return_value=self.run_ci.OwnedCommandResult(124, timed_out=True),
            ):
                self.assertFalse(self.run_ci.run(["tool"], "timeout", fatal=False))
                with self.assertRaises(SystemExit) as context:
                    self.run_ci.run(["tool"], "fatal-timeout", fatal=True)
        self.assertEqual(124, context.exception.code)

    def test_run_can_disable_wall_clock_timeout(self) -> None:
        """Finite gates should be allowed to finish without a machine-specific deadline."""
        completed = subprocess.CompletedProcess(args=["tool"], returncode=0, stdout="", stderr="")

        with mock.patch.object(
            self.run_ci,
            "_run_owned_command",
            return_value=self.run_ci.OwnedCommandResult(0),
        ) as run_process:
            self.assertTrue(self.run_ci.run(["tool"], "finite gate", disable_timeout=True))

        self.assertIsNone(run_process.call_args.kwargs["timeout_seconds"])

    def test_run_timeout_terminates_descendant_process(self) -> None:
        """The uncaptured runner must terminate a child that outlives its parent."""
        self._assert_runner_timeout_terminates_descendant(captured=False)

    def test_run_captured_timeout_terminates_descendant_process(self) -> None:
        """The captured runner must terminate a child that outlives its parent."""
        self._assert_runner_timeout_terminates_descendant(captured=True)

    def test_owned_command_keeps_success_after_residual_tree_is_cleaned(self) -> None:
        """A transient descendant must not turn a successful command into exit 125 after cleanup."""
        process = mock.Mock(returncode=0)
        process.communicate.return_value = ("output\n", "")
        tree = mock.Mock(process=process)
        tree.terminate.return_value = []

        with mock.patch.object(self.run_ci, "start_owned_process", return_value=tree):
            with mock.patch.object(self.run_ci, "await_tree_quiescence", return_value=[424242]):
                result = self.run_ci._run_owned_command(
                    ["tool"], capture_output=True, timeout_seconds=10
                )

        self.assertEqual(0, result.returncode)
        self.assertEqual("output\n", result.stdout)
        self.assertEqual((), result.residual_pids)
        tree.terminate.assert_called_once_with()

    def test_owned_command_does_not_promote_unknown_returncode_to_success(self) -> None:
        """An unavailable process return code must not be rewritten as zero."""
        process = mock.Mock(returncode=None)
        process.communicate.return_value = ("output\n", "")
        tree = mock.Mock(process=process)
        tree.terminate.return_value = []

        with mock.patch.object(self.run_ci, "start_owned_process", return_value=tree):
            with mock.patch.object(self.run_ci, "await_tree_quiescence", return_value=[]):
                result = self.run_ci._run_owned_command(
                    ["tool"], capture_output=True, timeout_seconds=10
                )

        self.assertIsNone(result.returncode)

    def test_owned_command_fails_closed_when_cleanup_leaves_residual_tree(self) -> None:
        """A descendant that survives termination must retain the fail-closed result."""
        process = mock.Mock(returncode=0)
        process.communicate.return_value = ("output\n", "")
        tree = mock.Mock(process=process)
        tree.terminate.return_value = [424242]

        with mock.patch.object(self.run_ci, "start_owned_process", return_value=tree):
            with mock.patch.object(self.run_ci, "await_tree_quiescence", return_value=[424242]):
                result = self.run_ci._run_owned_command(
                    ["tool"], capture_output=True, timeout_seconds=10
                )

        self.assertEqual(125, result.returncode)
        self.assertEqual((424242,), result.residual_pids)

    def _assert_runner_timeout_terminates_descendant(self, *, captured: bool) -> None:
        """Verify timeout cleanup reaches descendants for both runner surfaces."""
        with tempfile.TemporaryDirectory() as temp:
            child_pid_path = Path(temp) / "child.pid"
            parent_code = (
                "import pathlib, subprocess, sys, time; "
                f"child=subprocess.Popen([sys.executable, '-c', 'import time; time.sleep(60)']); "
                f"pathlib.Path({str(child_pid_path)!r}).write_text(str(child.pid), encoding='utf-8'); "
                "time.sleep(60)"
            )
            command = [sys.executable, "-c", parent_code]
            if captured:
                with mock.patch.object(self.run_ci, "command_timeout_seconds", return_value=5):
                    result = self.run_ci.run_captured(command, "captured process tree timeout")
                self.assertFalse(result.ok)
                self.assertEqual(124, result.returncode)
            else:
                result = self.run_ci.run(command, "process tree timeout", timeout_seconds=5)
                self.assertFalse(result)

            deadline = time.monotonic() + 4
            child_pid = None
            while time.monotonic() < deadline:
                if child_pid_path.is_file():
                    child_pid = int(child_pid_path.read_text(encoding="utf-8"))
                    if not self._pid_is_running(child_pid):
                        break
                time.sleep(0.05)
            self.assertIsNotNone(child_pid)
            self.assertFalse(self._pid_is_running(child_pid), f"descendant remained alive: {child_pid}")

    @staticmethod
    def _pid_is_running(pid: int) -> bool:
        """Return whether the operating-system process identifier is alive."""
        try:
            os.kill(pid, 0)
        except (OSError, ProcessLookupError):
            return False
        return True

__all__ = ['_ProcessTimeoutTests']

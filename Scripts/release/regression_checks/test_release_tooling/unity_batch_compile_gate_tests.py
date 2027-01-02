from .foundation import *


UNITY_TEST_RUNNER_PATH = ROOT / "Scripts" / "release" / "run_unity_tests.py"

CONSOLE_HOST = load_module("unity_tests_console_host", UNITY_TEST_RUNNER_PATH).CONSOLE_HOST
CLIENT = {"pid": 11, "ppid": 1, "name": "Unity.Licensing.Client.exe", "exe": "Data/Unity.Licensing.Client.exe"}
CONSOLE = {"pid": 12, "ppid": 11, "name": "conhost.exe", "exe": CONSOLE_HOST}
# Processes that are left after Unity, the ones that survive their termination, and the ones that fail the run.
RESIDUAL_CASES = (
    ([CLIENT], (), []),
    ([CONSOLE, CLIENT], (), []),
    ([CLIENT], (11,), [11]),
    ([CLIENT, {**CONSOLE, "pid": 13, "ppid": 1}], (), [13]),
    ([CLIENT, {**CONSOLE, "exe": None}], (), [12]),
    ([CLIENT, {**CONSOLE, "exe": "Data/conhost.exe"}], (), [12]),
    ([CLIENT, {"pid": 14, "ppid": 11, "name": "other.exe", "exe": "Data/other.exe"}], (), [14]),
    ([CONSOLE], (), [12]),
    ([CONSOLE, {**CLIENT, "exe": "../Unity.Licensing.Client.exe"}], (), [12, 11]),
    ([{**CLIENT, "exe": None}], (), [11]),
)


def describe_in(unity_directory: Path, processes: list[dict[str, object]]) -> list[dict[str, object]]:
    """Return the processes with their paths inside the directory of the fake Unity. The console host is in Windows."""
    return [
        {**entry, "exe": exe and str(exe if exe == CONSOLE_HOST else unity_directory / exe)}
        for entry in processes
        for exe in (entry["exe"],)
    ]

class UnityBatchCompileGateTests(unittest.TestCase):
    """Regression coverage for the non-interactive Unity gate wrapper."""

    def setUp(self) -> None:
        """Load the Unity gate module from the checkout under test."""
        self.gate = load_module("unity_batch_compile_under_test", UNITY_BATCH_COMPILE_PATH)

    def test_compile_verdict_rejects_compiler_errors_and_warnings(self) -> None:
        """Reject a batch log containing compiler or analyzer errors or CS warnings."""
        verdict, errors, warnings = self.gate.compile_verdict(
            1,
            "Assets/Foo.cs(4,2): error CS0103: missing\n"
            "Assets/Baz.cs(7,1): error FOXR2F007: missing native assembly\n"
            "Assets/Bar.cs(8,1): warning CS0219: unused\n",
        )
        self.assertEqual("FAIL", verdict)
        self.assertEqual(2, len(errors))
        self.assertEqual(1, len(warnings))

    def test_compile_verdict_ignores_non_cs_analyzer_warnings_on_zero_exit(self) -> None:
        """Intentional non-CS analyzer warnings must not fail a clean Unity compile."""
        verdict, errors, warnings = self.gate.compile_verdict(
            0,
            "Assets/Tests/PlayMode/TerunAsmdefProbeSource.cs(29,37): warning TERUNSERVICE006: defaults\n",
        )
        self.assertEqual("PASS", verdict)
        self.assertEqual([], errors)
        self.assertEqual([], warnings)

    def test_default_timeout_allows_cold_unity_import(self) -> None:
        """Allow a cold self-hosted workspace enough time for Unity package import."""
        self.assertEqual(60 * 60, self.gate.DEFAULT_TIMEOUT_SECONDS)

    def test_compile_verdict_marks_invalid_package_environment_not_run(self) -> None:
        """Classify Unity package-manager environment failures as not run."""
        verdict, diagnostics, _ = self.gate.compile_verdict(
            1,
            '[Package Manager] The "path" argument must be of type string\n',
        )
        self.assertEqual("NOT_RUN", verdict)
        self.assertEqual(
            ['[Package Manager] The "path" argument must be of type string'],
            diagnostics,
        )

    def test_run_preserves_compiler_diagnostics_when_tree_is_not_quiet(self) -> None:
        """Keep compiler errors and observed residual PIDs when cleanup also fails."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            project = root / "Unity2Foxglove"
            project.mkdir()
            unity = root / "Unity.exe"
            unity.write_text("stub", encoding="utf-8")
            log_path = root / "unity.log"
            process = mock.Mock()

            def finish_process(*_args, **_kwargs):
                """Write the compiler failure before the controlled process exits."""
                log_path.write_text(
                    "Assets/Foo.cs(4,2): error CS0103: missing\n",
                    encoding="utf-8",
                )
                return 3

            process.wait.side_effect = finish_process
            tree = mock.Mock(process=process)
            tree.terminate.return_value = [424242]
            environment = {name: "present" for name in self.gate.REQUIRED_ENVIRONMENT}
            with mock.patch.dict(os.environ, environment, clear=False):
                with mock.patch.object(self.gate, "_active_unity_project", return_value=False):
                    with mock.patch(
                        "Scripts.unity_build.unity_il2cpp.start_owned_process",
                        return_value=tree,
                    ):
                        with mock.patch(
                            "Scripts.unity_build.unity_il2cpp.await_tree_quiescence",
                            return_value=[424242],
                        ):
                            with mock.patch("sys.stdout", new_callable=io.StringIO) as output:
                                result = self.gate.run(unity, project, log_path)

            payload = json.loads(output.getvalue())
        self.assertEqual(1, result)
        self.assertEqual("FAIL", payload["verdict"])
        self.assertEqual(3, payload["exit_code"])
        self.assertTrue(any("error CS0103" in line for line in payload["errors"]))
        self.assertIn("Unity process tree did not quiesce after exit", payload["errors"])
        self.assertEqual([424242], payload["residual_pids"])

    def test_run_refuses_incomplete_environment_before_launch(self) -> None:
        """Refuse to launch Unity when required user environment is absent."""
        environment = {name: os.environ.pop(name, None) for name in self.gate.REQUIRED_ENVIRONMENT}
        try:
            with tempfile.TemporaryDirectory() as temp:
                log_path = Path(temp) / "missing.log"
                log_path.write_text("stale compiler output", encoding="utf-8")
                with mock.patch("sys.stdout", new_callable=io.StringIO) as output:
                    result = self.gate.run(Path("missing-unity"), Path("missing-project"), log_path)
                self.assertEqual("", log_path.read_text(encoding="utf-8"))
        finally:
            for name, value in environment.items():
                if value is not None:
                    os.environ[name] = value
        self.assertEqual(7, result)
        result_payload = json.loads(output.getvalue())
        self.assertEqual("NOT_RUN", result_payload["verdict"])
        self.assertEqual(7, result_payload["exit_code"])

    def test_import_and_missing_env_preflight_do_not_require_home_directory(self) -> None:
        """Importing and preflighting the compile gate must emit NOT_RUN even if Path.home fails."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            log_path = root / "missing-home.log"
            cleared = {name: "" for name in (*self.gate.REQUIRED_ENVIRONMENT, "UNITY_EXE", "UNITY_PATH")}
            with mock.patch.object(Path, "home", side_effect=RuntimeError("Could not determine home directory")):
                reloaded = load_module("unity_batch_compile_no_home", UNITY_BATCH_COMPILE_PATH)
                with mock.patch.dict(os.environ, cleared, clear=False):
                    with mock.patch("sys.stdout", new_callable=io.StringIO) as output:
                        result = reloaded.main(
                            [
                                "--project-path",
                                str(root / "Project"),
                                "--log-file",
                                str(log_path),
                            ]
                        )
            payload = json.loads(log_path.with_suffix(".json").read_text(encoding="utf-8"))
        self.assertEqual(7, result)
        self.assertEqual("NOT_RUN", payload["verdict"])
        self.assertEqual(7, payload["exit_code"])
        self.assertTrue(any("missing environment" in item for item in payload["diagnostics"]))
        self.assertEqual("NOT_RUN", json.loads(output.getvalue())["verdict"])

    def test_run_returns_not_run_when_tilde_expansion_fails(self) -> None:
        """Unresolvable ~ Unity paths must return NOT_RUN instead of crashing."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            log_path = root / "tilde-fail.log"
            environment = {name: "present" for name in self.gate.REQUIRED_ENVIRONMENT}
            with mock.patch.dict(os.environ, environment, clear=False):
                with mock.patch.object(Path, "expanduser", side_effect=RuntimeError("Could not determine home directory")):
                    with mock.patch("sys.stdout", new_callable=io.StringIO):
                        result = self.gate.run(
                            Path("~/Unity/Hub/Editor/6000.3.14f1/Editor/Unity"),
                            root / "Project",
                            log_path,
                        )
            payload = json.loads(log_path.with_suffix(".json").read_text(encoding="utf-8"))
        self.assertEqual(7, result)
        self.assertEqual("NOT_RUN", payload["verdict"])
        self.assertTrue(any("unable to resolve path" in item for item in payload["diagnostics"]))

    def test_main_honors_local_env_override_and_explicit_unity_precedence(self) -> None:
        """Honor local UNITY_EXE/UNITY_PATH when --unity is omitted, while explicit --unity always wins."""
        with mock.patch.object(self.gate, "run", return_value=0) as run:
            with mock.patch.dict(os.environ, {"UNITY_EXE": "", "UNITY_PATH": "/alt/Unity"}, clear=False):
                self.assertEqual(0, self.gate.main(["--project-path", "project", "--log-file", "unity.log"]))
            self.assertEqual(Path("/alt/Unity"), run.call_args.args[0])
            run.reset_mock()
            with mock.patch.dict(os.environ, {"UNITY_EXE": "/env/Unity", "UNITY_PATH": "/alt/Unity"}, clear=False):
                self.assertEqual(0, self.gate.main(["--project-path", "project", "--log-file", "unity.log"]))
            self.assertEqual(Path("/env/Unity"), run.call_args.args[0])
            run.reset_mock()
            with mock.patch.dict(os.environ, {"UNITY_EXE": "/env/Unity", "UNITY_PATH": "/alt/Unity"}, clear=False):
                self.assertEqual(
                    0,
                    self.gate.main(
                        ["--unity", "/pinned/Unity", "--project-path", "project", "--log-file", "unity.log"]
                    ),
                )
            self.assertEqual(Path("/pinned/Unity"), run.call_args.args[0])

    def test_main_passes_timeout_to_batch_runner(self) -> None:
        """Forward the command-line timeout to the batch runner."""
        with mock.patch.object(self.gate, "run", return_value=0) as run:
            with mock.patch.object(
                sys,
                "argv",
                [
                    "run_unity_batch_compile.py",
                    "--unity",
                    "unity.exe",
                    "--project-path",
                    "project",
                    "--log-file",
                    "unity.log",
                    "--timeout-seconds",
                    "17",
                ],
            ):
                self.assertEqual(0, self.gate.main())
        run.assert_called_once_with(
            Path("unity.exe"),
            Path("project"),
            Path("unity.log"),
            17,
        )

    def test_script_entrypoint_resolves_repository_imports(self) -> None:
        """Running the gate as a file must reach its JSON verdict before launch."""
        with tempfile.TemporaryDirectory(dir=ROOT) as temp:
            root = Path(temp)
            project = root / "Unity2Foxglove"
            project.mkdir()
            log_path = root / "build" / "unity.log"
            environment = os.environ.copy()
            environment["PYTHONPATH"] = ""
            environment.update({name: "present" for name in self.gate.REQUIRED_ENVIRONMENT})
            completed = subprocess.run(
                [
                    sys.executable,
                    "-B",
                    str(UNITY_BATCH_COMPILE_PATH),
                    "--unity",
                    sys.executable,
                    "--project-path",
                    str(project),
                    "--log-file",
                    str(log_path),
                    "--timeout-seconds",
                    "2",
                ],
                cwd=ROOT,
                env=environment,
                capture_output=True,
                text=True,
                check=False,
            )
            self.assertNotIn("ModuleNotFoundError", completed.stderr)
            self.assertIn('"verdict":', completed.stdout)
            self.assertTrue(log_path.with_suffix(".json").is_file())

    def test_run_resolves_relative_unity_and_project_paths_before_launch(self) -> None:
        """The Unity gate must compare and launch using absolute paths."""
        with tempfile.TemporaryDirectory(dir=ROOT) as temp:
            root = Path(temp)
            project = root / "Unity2Foxglove"
            project.mkdir()
            unity = root / "Unity.exe"
            unity.write_text("", encoding="utf-8")
            log_path = root / "build" / "unity.log"
            process = mock.Mock(returncode=0)
            process.wait.side_effect = lambda timeout=None: (
                log_path.parent.mkdir(parents=True, exist_ok=True),
                log_path.write_text("Unity compile completed\n", encoding="utf-8"),
                0,
            )[-1]
            tree = mock.Mock(process=process)
            tree.terminate.return_value = []
            with mock.patch.dict(
                os.environ,
                {name: "present" for name in self.gate.REQUIRED_ENVIRONMENT},
                clear=False,
            ):
                with mock.patch.object(self.gate, "_active_unity_project", return_value=False):
                    with mock.patch(
                        "Scripts.unity_build.unity_il2cpp.start_owned_process",
                        return_value=tree,
                    ) as start:
                        with mock.patch(
                            "Scripts.unity_build.unity_il2cpp.await_tree_quiescence",
                            return_value=[],
                        ):
                            result = self.gate.run(
                                Path(os.path.relpath(unity)),
                                Path(os.path.relpath(project)),
                                log_path,
                                timeout_seconds=1,
                            )
            self.assertEqual(0, result)
            command = start.call_args.args[0]
            self.assertEqual(str(unity.resolve()), command[0])
            self.assertEqual(str(project.resolve()), command[command.index("-projectPath") + 1])

    def test_run_accepts_only_the_licensing_client_after_unity(self) -> None:
        """Apply the same rule as the Unity Test Runner to processes that outlive Unity."""
        for processes, survivors, unexpected in RESIDUAL_CASES:
            with self.subTest(processes=processes, survivors=survivors), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                project = root / "Project"
                project.mkdir()
                unity = root / "Unity.exe"
                unity.write_text("stub", encoding="utf-8")
                log_path = root / "unity.log"
                tree = mock.Mock()
                tree.process.wait.side_effect = lambda timeout, log=log_path: log.write_text("Done\n", encoding="utf-8") * 0
                tree.terminate.return_value = list(survivors)
                launcher = "Scripts.unity_build.unity_il2cpp"
                with contextlib.ExitStack() as stack:
                    environment = {name: "present" for name in self.gate.REQUIRED_ENVIRONMENT}
                    stack.enter_context(mock.patch.dict(os.environ, environment, clear=False))
                    stack.enter_context(mock.patch.object(self.gate, "_active_unity_project", return_value=False))
                    stack.enter_context(mock.patch(f"{launcher}.start_owned_process", return_value=tree))
                    stack.enter_context(
                        mock.patch(
                            f"{launcher}.await_tree_quiescence",
                            return_value=[process["pid"] for process in processes],
                        )
                    )
                    stack.enter_context(
                        mock.patch(
                            "Scripts.release.run_unity_tests.describe_processes",
                            return_value=describe_in(root, processes),
                        )
                    )
                    stack.enter_context(mock.patch("sys.stdout", new_callable=io.StringIO))
                    result = self.gate.run(unity, project, log_path)
                payload = json.loads(log_path.with_suffix(".json").read_text(encoding="utf-8"))
                self.assertEqual("FAIL" if unexpected else "PASS", payload["verdict"])
                self.assertEqual(1 if unexpected else 0, result)
                self.assertEqual(sorted(unexpected), payload["residual_pids"])
                self.assertEqual(
                    [process["pid"] for process in processes],
                    [process["pid"] for process in payload["residual_processes"]],
                )


UnityBatchCompileGateTests.__module__ = 'Scripts.release.regression_checks.test_release_tooling'


class UnityTestRunnerTests(unittest.TestCase):
    """Regression coverage for the Unity Test Runner wrapper."""

    def setUp(self) -> None:
        """Load the Unity Test Runner module from the checkout under test."""
        self.runner = load_module("unity_test_runner_under_test", UNITY_TEST_RUNNER_PATH)

    def test_parse_nunit_results_passes_and_counts(self) -> None:
        """Parse a passing NUnit result with stable summary counts."""
        with tempfile.TemporaryDirectory() as temp:
            results = Path(temp) / "results.xml"
            results.write_text(
                '<test-run total="1" passed="1" failed="0" inconclusive="0" skipped="0">'
                '<test-suite total="1" passed="1" failed="0" inconclusive="0" skipped="0">'
                '<test-case fullname="Smoke.Passes" result="Passed" />'
                '</test-suite>'
                '</test-run>',
                encoding="utf-8",
            )
            verdict, failed, counts = self.runner.parse_nunit_results(results)
        self.assertEqual("PASS", verdict)
        self.assertEqual([], failed)
        self.assertEqual(1, counts["passed"])

    def test_parse_nunit_results_reports_failed_test_name(self) -> None:
        """Expose the failing NUnit test name in the verdict."""
        with tempfile.TemporaryDirectory() as temp:
            results = Path(temp) / "results.xml"
            results.write_text(
                '<test-run total="1" passed="0" failed="1" inconclusive="0" skipped="0">'
                '<test-case fullname="Smoke.Fails" result="Failed" />'
                '</test-run>',
                encoding="utf-8",
            )
            verdict, failed, _ = self.runner.parse_nunit_results(results)
        self.assertEqual("FAIL", verdict)
        self.assertEqual(["Smoke.Fails"], failed)

    def test_parse_nunit_results_rejects_empty_run(self) -> None:
        """Reject a Unity run that discovered no tests."""
        with tempfile.TemporaryDirectory() as temp:
            results = Path(temp) / "results.xml"
            results.write_text(
                '<test-run total="0" passed="0" failed="0" inconclusive="0" skipped="0" />',
                encoding="utf-8",
            )
            verdict, failed, counts = self.runner.parse_nunit_results(results)
        self.assertEqual("FAIL", verdict)
        self.assertEqual([], failed)
        self.assertEqual(0, counts["total"])

    def test_parse_nunit_results_rejects_all_skipped(self) -> None:
        """Reject a Unity run where every discovered test was skipped."""
        with tempfile.TemporaryDirectory() as temp:
            results = Path(temp) / "results.xml"
            results.write_text('<test-run total="3" passed="0" failed="0" inconclusive="0" skipped="3" />', encoding="utf-8")
            verdict, failed, counts = self.runner.parse_nunit_results(results)
        self.assertEqual("FAIL", verdict)
        self.assertEqual([], failed)
        self.assertEqual(3, counts["skipped"])

    def test_parse_nunit_results_rejects_all_inconclusive(self) -> None:
        """Reject a Unity run where every discovered test was inconclusive."""
        with tempfile.TemporaryDirectory() as temp:
            results = Path(temp) / "results.xml"
            results.write_text('<test-run total="2" passed="0" failed="0" inconclusive="2" skipped="0" />', encoding="utf-8")
            verdict, failed, counts = self.runner.parse_nunit_results(results)
        self.assertEqual("FAIL", verdict)
        self.assertEqual([], failed)
        self.assertEqual(2, counts["inconclusive"])

    def test_parse_nunit_results_rejects_mixed_passed_and_skipped(self) -> None:
        """Reject skipped, malformed, negative, and inconsistent NUnit summaries."""
        with tempfile.TemporaryDirectory() as temp:
            results = Path(temp) / "results.xml"
            results.write_text('<test-run total="3" passed="1" failed="0" inconclusive="0" skipped="2" />', encoding="utf-8")
            verdict, failed, counts = self.runner.parse_nunit_results(results)
        self.assertEqual("FAIL", verdict)
        self.assertEqual([], failed)
        self.assertEqual(1, counts["passed"])
        cases = (
            ('<test-run total="one" passed="1" failed="0" inconclusive="0" skipped="0" />', {}),
            ('<test-run total="-1" passed="1" failed="0" inconclusive="0" skipped="0" />', {"total": -1}),
            ('<test-run total="1" passed="2" failed="0" inconclusive="0" skipped="0" />', {"passed": 2}),
        )
        for xml, expected_counts in cases:
            with self.subTest(xml=xml):
                with tempfile.TemporaryDirectory() as temp:
                    results = Path(temp) / "results.xml"
                    results.write_text(xml, encoding="utf-8")
                    verdict, failed, counts = self.runner.parse_nunit_results(results)
                self.assertEqual("FAIL", verdict)
                self.assertTrue(failed)
                if expected_counts:
                    for key, value in expected_counts.items():
                        self.assertEqual(value, counts[key])
                else:
                    self.assertEqual({}, counts)

    def test_parse_nunit_results_rejects_cases_that_contradict_a_passing_summary(self) -> None:
        """Reject a passing summary whose test cases are missing, extra, skipped, or unknown."""
        summary = '<test-run total="1" passed="1" failed="0" inconclusive="0" skipped="0">{}</test-run>'
        cases = (
            "",
            '<test-case fullname="Fake.Test" result="Skipped" />',
            '<test-case fullname="Fake.Test" result="Inconclusive" />',
            '<test-case fullname="Fake.Test" result="Unknown" />',
            '<test-case fullname="Fake.A" result="Passed" /><test-case fullname="Fake.B" result="Passed" />',
        )
        for children in cases:
            with self.subTest(children=children):
                with tempfile.TemporaryDirectory() as temp:
                    results = Path(temp) / "results.xml"
                    results.write_text(summary.format(children), encoding="utf-8")
                    verdict, failed, counts = self.runner.parse_nunit_results(results)
                self.assertEqual("FAIL", verdict)
                self.assertTrue(failed)
                self.assertEqual(1, counts["passed"])

    def test_parse_nunit_results_rejects_missing_summary(self) -> None:
        """Reject malformed NUnit XML without a summary element."""
        with tempfile.TemporaryDirectory() as temp:
            results = Path(temp) / "results.xml"
            results.write_text("<test-suite />", encoding="utf-8")
            verdict, failed, counts = self.runner.parse_nunit_results(results)
        self.assertEqual("FAIL", verdict)
        self.assertTrue(failed)
        self.assertEqual({}, counts)

    def test_run_marks_missing_environment_not_run(self) -> None:
        """Classify missing Unity environment variables as NOT_RUN."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            environment = {name: os.environ.pop(name, None) for name in self.runner.REQUIRED_ENVIRONMENT}
            try:
                result = self.runner.run(
                    root / "Unity.exe",
                    root / "Project",
                    "EditMode",
                    root / "results.xml",
                    root / "unity.log",
                )
            finally:
                for name, value in environment.items():
                    if value is not None:
                        os.environ[name] = value
            payload = json.loads((root / "results.json").read_text(encoding="utf-8"))
        self.assertEqual(7, result)
        self.assertEqual("NOT_RUN", payload["verdict"])
        self.assertEqual([], payload["residual_processes"])

    def test_import_and_missing_env_preflight_do_not_require_home_directory(self) -> None:
        """Importing and preflighting the test runner must emit NOT_RUN even if Path.home fails."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            results = root / "results.xml"
            cleared = {name: "" for name in (*self.runner.REQUIRED_ENVIRONMENT, "UNITY_EXE", "UNITY_PATH")}
            with mock.patch.object(Path, "home", side_effect=RuntimeError("Could not determine home directory")):
                reloaded = load_module("unity_test_runner_no_home", UNITY_TEST_RUNNER_PATH)
                with mock.patch.dict(os.environ, cleared, clear=False):
                    with mock.patch("sys.stdout", new_callable=io.StringIO) as output:
                        result = reloaded.main(
                            [
                                "--project-path",
                                str(root / "Project"),
                                "--test-platform",
                                "EditMode",
                                "--test-results",
                                str(results),
                                "--log-file",
                                str(root / "unity.log"),
                            ]
                        )
            payload = json.loads(results.with_suffix(".json").read_text(encoding="utf-8"))
        self.assertEqual(7, result)
        self.assertEqual("NOT_RUN", payload["verdict"])
        self.assertEqual(7, payload["exit_code"])
        self.assertTrue(any("missing environment" in item for item in payload["diagnostics"]))
        self.assertEqual("NOT_RUN", json.loads(output.getvalue())["verdict"])

    def test_run_returns_not_run_when_tilde_expansion_fails(self) -> None:
        """Unresolvable ~ Unity paths must return NOT_RUN instead of crashing."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            results = root / "results.xml"
            environment = {name: "present" for name in self.runner.REQUIRED_ENVIRONMENT}
            with mock.patch.dict(os.environ, environment, clear=False):
                with mock.patch.object(Path, "expanduser", side_effect=RuntimeError("Could not determine home directory")):
                    with mock.patch("sys.stdout", new_callable=io.StringIO):
                        result = self.runner.run(
                            Path("~/Unity/Hub/Editor/6000.3.14f1/Editor/Unity"),
                            root / "Project",
                            "EditMode",
                            results,
                            root / "unity.log",
                        )
            payload = json.loads(results.with_suffix(".json").read_text(encoding="utf-8"))
        self.assertEqual(7, result)
        self.assertEqual("NOT_RUN", payload["verdict"])
        self.assertTrue(any("unable to resolve path" in item for item in payload["diagnostics"]))

    def test_main_honors_local_env_override_and_explicit_unity_precedence(self) -> None:
        """Honor local UNITY_EXE/UNITY_PATH when --unity is omitted, while explicit --unity always wins."""
        base_args = [
            "--test-platform",
            "EditMode",
            "--test-results",
            "results.xml",
            "--log-file",
            "unity.log",
        ]
        with mock.patch.object(self.runner, "run", return_value=0) as run:
            with mock.patch.dict(os.environ, {"UNITY_EXE": "", "UNITY_PATH": "/alt/Unity"}, clear=False):
                self.assertEqual(0, self.runner.main(base_args))
            self.assertEqual(Path("/alt/Unity"), run.call_args.args[0])
            run.reset_mock()
            with mock.patch.dict(os.environ, {"UNITY_EXE": "/env/Unity", "UNITY_PATH": "/alt/Unity"}, clear=False):
                self.assertEqual(0, self.runner.main(base_args))
            self.assertEqual(Path("/env/Unity"), run.call_args.args[0])
            run.reset_mock()
            with mock.patch.dict(os.environ, {"UNITY_EXE": "/env/Unity", "UNITY_PATH": "/alt/Unity"}, clear=False):
                self.assertEqual(0, self.runner.main(["--unity", "/pinned/Unity", *base_args]))
            self.assertEqual(Path("/pinned/Unity"), run.call_args.args[0])

    def _run_unity(
        self,
        case_result: str,
        *,
        times_out: bool = False,
        residual: tuple[int, ...] = (),
        survivors: tuple[int, ...] = (),
        described: list[dict[str, object]] | None = None,
    ) -> tuple[int, dict]:
        """Run one test case in a fake Unity and return the exit code and the JSON verdict."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            project = root / "Project"
            project.mkdir()
            unity = root / "Unity.exe"
            unity.write_text("stub", encoding="utf-8")
            results = root / "results.xml"

            def finish(*_args, **_kwargs):
                """Write the NUnit result, then exit or time out."""
                passed = int(case_result == "Passed")
                results.write_text(
                    f'<test-run total="1" passed="{passed}" failed="{1 - passed}" inconclusive="0" skipped="0">'
                    f'<test-case fullname="Smoke.Case" result="{case_result}" /></test-run>',
                    encoding="utf-8",
                )
                if times_out:
                    raise subprocess.TimeoutExpired(["unity"], 1)
                return 0

            tree = mock.Mock()
            tree.process.wait.side_effect = finish
            tree.terminate.return_value = list(survivors)
            launcher = "Scripts.unity_build.unity_il2cpp"
            with contextlib.ExitStack() as stack:
                environment = {name: "present" for name in self.runner.REQUIRED_ENVIRONMENT}
                stack.enter_context(mock.patch.dict(os.environ, environment, clear=False))
                stack.enter_context(mock.patch.object(self.runner, "_active_unity_project", return_value=False))
                stack.enter_context(mock.patch(f"{launcher}.start_owned_process", return_value=tree))
                stack.enter_context(mock.patch(f"{launcher}.await_tree_quiescence", return_value=list(residual)))
                if described is not None:
                    stack.enter_context(
                        mock.patch.object(self.runner, "describe_processes", return_value=describe_in(root, described))
                    )
                exit_code = self.runner.run(
                    unity, project, "PlayMode", results, root / "unity.log", timeout_seconds=1
                )
            self.assertEqual(bool(residual) or times_out, tree.terminate.called)
            return exit_code, json.loads(results.with_suffix(".json").read_text(encoding="utf-8"))

    def test_run_marks_timeout_and_failed_test(self) -> None:
        """Classify a timed-out process and preserve the failed test name."""
        result, payload = self._run_unity("Failed", times_out=True)
        self.assertEqual(1, result)
        self.assertEqual("FAIL", payload["verdict"])
        self.assertIn("Smoke.Case", payload["failed_tests"])
        self.assertTrue(payload["timed_out"])

    def test_run_fails_and_names_processes_that_outlive_unity(self) -> None:
        """Reject a passing run that leaves processes behind."""
        import psutil

        result, payload = self._run_unity("Passed", residual=(424242, os.getpid()))
        self.assertEqual(1, result)
        self.assertIn("Unity process tree did not quiesce after exit", payload["diagnostics"])
        self.assertEqual([424242, os.getpid()], payload["residual_pids"])
        described = {entry["pid"]: entry for entry in payload["residual_processes"]}
        self.assertEqual([424242, os.getpid()], list(described))
        self.assertEqual(psutil.Process().name(), described[os.getpid()]["name"])
        self.assertEqual(os.getppid(), described[os.getpid()]["ppid"])
        self.assertEqual(psutil.Process().exe(), described[os.getpid()]["exe"])

    def test_run_accepts_only_the_licensing_client_after_unity(self) -> None:
        """The licensing client ends by its own timer, so it can outlive Unity. Nothing else may."""
        for processes, survivors, unexpected in RESIDUAL_CASES:
            with self.subTest(processes=processes, survivors=survivors):
                result, payload = self._run_unity(
                    "Passed",
                    residual=tuple(process["pid"] for process in processes),
                    survivors=survivors,
                    described=processes,
                )
                self.assertEqual("FAIL" if unexpected else "PASS", payload["verdict"])
                self.assertEqual(1 if unexpected else 0, result)
                self.assertEqual(unexpected, payload["residual_pids"])
                self.assertEqual(
                    [process["pid"] for process in processes],
                    [process["pid"] for process in payload["residual_processes"]],
                )

    def test_main_forwards_platform_and_paths(self) -> None:
        """Forward command-line test platform and output paths to run."""
        with mock.patch.object(self.runner, "run", return_value=0) as run:
            self.assertEqual(
                0,
                self.runner.main(
                    [
                        "--test-platform",
                        "EditMode",
                        "--test-results",
                        "results.xml",
                        "--log-file",
                        "unity.log",
                        "--nographics",
                    ]
                ),
            )
        self.assertEqual("EditMode", run.call_args.args[2])
        self.assertTrue(run.call_args.args[6])
        self.assertIsNone(run.call_args.args[7])

    def test_unexpected_residuals_accepts_posix_licensing_client_inside_editor(self) -> None:
        """Allow the POSIX Unity.Licensing.Client inside the Unity Editor directory."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            unity = root / "Unity"
            client = {"pid": 21, "ppid": 1, "name": "Unity.Licensing.Client", "exe": str(root / "Data/Unity.Licensing.Client")}
            external = {"pid": 22, "ppid": 1, "name": "Unity.Licensing.Client", "exe": str(root.parent / "Unity.Licensing.Client")}
            self.assertEqual([], self.runner.unexpected_residuals([client], unity))
            self.assertEqual([22], self.runner.unexpected_residuals([client, external], unity))

    def test_main_forwards_test_category(self) -> None:
        """Forward a Unity test category filter to the runner."""
        with mock.patch.object(self.runner, "run", return_value=0) as run:
            self.assertEqual(
                0,
                self.runner.main(
                    [
                        "--test-platform",
                        "PlayMode",
                        "--test-results",
                        "results.xml",
                        "--log-file",
                        "unity.log",
                        "--test-category",
                        "GraphicsAcceptance",
                    ]
                ),
            )
        self.assertEqual("GraphicsAcceptance", run.call_args.args[7])


UnityTestRunnerTests.__module__ = "Scripts.release.regression_checks.test_release_tooling"

__all__ = ["UnityBatchCompileGateTests", "UnityTestRunnerTests"]

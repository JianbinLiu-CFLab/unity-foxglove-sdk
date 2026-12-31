from .foundation import *

class _RuntimeGuardTests:
    """Selector help, acceptance tooling, and maintained runtime guard checks."""

    def test_phase184_acceptance_regression_module_constants_are_exact(self) -> None:
        """The tooling lane must name only the six maintained pure unittest modules."""
        expected = {
            name: module
            for name, module, _label in self.PHASE184_ACCEPTANCE_TOOLING_SUITES
        }

        self.assertEqual(
            expected,
            {name: getattr(self.run_ci, name, None) for name in expected},
        )

    def test_maintained_ci_dispatches_phase185_and_phase186_manual_regressions(self) -> None:
        """Maintained CI must execute the standalone Phase185 and Phase186-H suites."""
        self.assertIn(
            "Scripts.smoke.terun.regression_checks.test_terun_messagepack_probe",
            self.run_ci.PACKAGE_LANE_REGRESSION_MODULES,
        )
        self.assertIn(
            "Scripts.smoke.terun.regression_checks.test_ros2_bridge_manual",
            self.run_ci.PACKAGE_LANE_REGRESSION_MODULES,
        )

    def test_unity_build_requires_succeeded_build_result(self) -> None:
        """Unity build helper must gate success on BuildReport.summary.result."""
        source = (ROOT / "Unity2Foxglove" / "Assets" / "Editor" / "FoxgloveBuild.cs").read_text(encoding="utf-8")
        self.assertIn("report.summary.result == BuildResult.Succeeded", source)
        self.assertIn("report.summary.totalErrors == 0", source)

    def test_mcap_preflight_binds_latest_completion_and_clears_stale_evidence(self) -> None:
        """Replay preflight must not overwrite edits or expose evidence for a failed path."""
        source = (ROOT / "Packages" / "backends" / "dev.terun.foxglove" / "Editor" / "Manager" / "McapReplayPreflightDrawer.cs").read_text(encoding="utf-8")
        self.assertIn("_pendingLatestReplayPathSnapshot", source)
        self.assertIn("ClearCurrentEvidence", source)

    def test_latest_recording_scan_is_streaming_and_cancellable(self) -> None:
        """Latest-recording discovery must avoid eager path-array materialization."""
        source = (ROOT / "Packages" / "backends" / "dev.terun.foxglove" / "Editor" / "Manager" / "McapReplayPreflightDrawer.cs").read_text(encoding="utf-8")
        self.assertIn("Directory.EnumerateFiles", source)
        self.assertNotIn("Directory.GetFiles(recordingsDir, \"*.mcap\", SearchOption.AllDirectories)", source)

    def test_mcap_preflight_rejects_malformed_manifest_hash_identity(self) -> None:
        """Replay identity must not classify arbitrary text as a manifest hash."""
        source = (ROOT / "Packages" / "backends" / "dev.terun.foxglove" / "Editor" / "Manager" / "McapReplayPreflightDrawer.cs").read_text(encoding="utf-8")
        self.assertIn("IsValidTerunHash", source)
        self.assertIn("if (!IsValidTerunHash(hash))", source)
        self.assertIn("return string.Empty;", source)

    def test_encoding_inspectors_preserve_unsupported_serialized_values(self) -> None:
        """Enum inspectors must not rewrite forward-compatible raw values on repaint."""
        terun = (ROOT / "Packages" / "backends" / "dev.terun.foxglove" / "Editor" / "Shared" / "TerunEncodingEditorLabels.cs").read_text(encoding="utf-8")
        publisher = (ROOT / "Packages" / "backends" / "dev.terun.foxglove" / "Editor" / "Shared" / "PublisherEncodingEditorLabels.cs").read_text(encoding="utf-8")
        self.assertIn("EditorGUI.BeginChangeCheck", terun)
        self.assertIn("EditorGUI.EndChangeCheck", terun)
        self.assertIn("EditorGUI.BeginChangeCheck", publisher)

    def test_phase13_try_read_repo_text_fails_closed_on_missing_source(self) -> None:
        """Shared runtime validation source helper must fail closed on missing files."""
        source = read_runtime_validation_source(
            ROOT / "Packages" / "backends" / "dev.terun.foxglove" / "Tests" / "Unit" / "TestHelpers" / "RepositorySourceReaders.cs"
        )
        self.assertIn("if (!File.Exists(path))", source)
        self.assertIn("throw new FileNotFoundException", source)

    def test_phase13_recording_fixture_owns_and_cleans_temp_path(self) -> None:
        """Recording validation must retain the temp-path identity through cleanup."""
        source = (ROOT / "Packages" / "backends" / "dev.terun.foxglove" / "Tests" / "Unit" / "Replay" / "ReplayPipelineLifecycleTests.cs").read_text(encoding="utf-8")
        self.assertIn("var recordingPath = Path.GetTempFileName()", source)
        self.assertIn("File.Delete(recordingPath)", source)

    def test_editor_security_uses_canonical_loopback_host_policy(self) -> None:
        """Root-CA exposure warnings must normalize IPv4/IPv6 loopback forms."""
        source = (ROOT / "Packages" / "backends" / "dev.terun.foxglove" / "Editor" / "Manager" / "FoxgloveManagerEditor.Security.cs").read_text(encoding="utf-8")
        self.assertIn("FoxgloveManager.IsLoopbackHost(distributorHost)", source)

    def test_editor_path_picker_tolerates_malformed_existing_value(self) -> None:
        """Passive inspector rendering must survive malformed serialized paths."""
        source = (ROOT / "Packages" / "backends" / "dev.terun.foxglove" / "Editor" / "Manager" / "FoxgloveManagerEditor.Helpers.cs").read_text(encoding="utf-8")
        self.assertIn("catch (Exception)", source)
        self.assertIn("return GetDefaultDir();", source)

    def test_phase140_queue_stress_bounds_thread_joins(self) -> None:
        """Concurrent queue validation must not hang indefinitely on a stalled worker."""
        source = (ROOT / "Packages" / "backends" / "dev.terun.foxglove" / "Tests" / "Unit" / "Core" / "RuntimeUtilitiesEdgeTests.cs").read_text(encoding="utf-8")
        self.assertIn("producer.Join(TimeSpan.FromSeconds", source)
        self.assertIn("consumer.Join(TimeSpan.FromSeconds", source)

    def test_phase162_bounded_runner_does_not_turn_timeout_into_success(self) -> None:
        """A timed-out ROS2 helper must return a nonzero status even if the child lingers."""
        facade = ROOT / "Scripts" / "smoke" / "ros2" / "lyrical_zenoh_player_smoke.py"
        package = facade.with_suffix("")
        sources = [facade]
        if package.is_dir():
            sources.extend(sorted(package.glob("*.py")))
        source = "\n".join(path.read_text(encoding="utf-8") for path in sources)
        self.assertIn("if process.poll() is None", source)
        self.assertIn("returncode = 124", source)

    def test_phase184_acceptance_regressions_have_a_truthful_dedicated_lane(self) -> None:
        """The selector must execute exactly six pure unittest suites in locked order."""
        with mock.patch.object(self.run_ci, "run", return_value=True) as run:
            with mock.patch.object(
                sys,
                "argv",
                ["run_ci.py", "--only", "phase184-acceptance-tooling"],
            ):
                self.assertEqual(0, self.run_ci.main())

        observed = [(call.args[0], call.args[1]) for call in run.call_args_list]
        self.assertEqual(
            [
                ([sys.executable, "-m", "unittest", module], label)
                for _name, module, label in self.PHASE184_ACCEPTANCE_TOOLING_SUITES
            ],
            observed,
        )
        self.assertTrue(
            all(
                call.kwargs.get("disable_timeout", False) is False
                for call in run.call_args_list
            )
        )

        phase184_modules = [
            module
            for _name, module, _label in self.PHASE184_ACCEPTANCE_TOOLING_SUITES
        ]
        self.assertTrue(
            all(
                command[:3] == [sys.executable, "-m", "unittest"]
                and len(command) == 4
                for command, _label in observed
            )
        )
        self.assertTrue(
            all(
                module.startswith("Scripts.smoke.terun.regression_checks.test_")
                for module in phase184_modules
            )
        )
        self.assertTrue(
            {
                "Scripts.smoke.terun.terun_profile_acceptance",
                "Scripts.smoke.terun.foxglove_cli_install",
                "Scripts.smoke.terun.foxglove_desktop_live_acceptance",
            }.isdisjoint(phase184_modules)
        )

        with mock.patch.object(self.run_ci, "run", return_value=True) as phase181_run:
            with mock.patch.object(
                sys,
                "argv",
                ["run_ci.py", "--only", "phase181-ros2-regression"],
            ):
                self.assertEqual(0, self.run_ci.main())

        phase181_commands = {
            tuple(call.args[0])
            for call in phase181_run.call_args_list
        }
        self.assertTrue(
            all(
                (sys.executable, "-m", "unittest", module)
                not in phase181_commands
                for module in phase184_modules
            )
        )

    def test_phase184_acceptance_tooling_lane_propagates_failure(self) -> None:
        """A failing Phase184 tooling suite must fail its dedicated selector."""

        with mock.patch.object(
            self.run_ci,
            "run",
            side_effect=(False, True, True, True, True, True),
        ):
            with mock.patch.object(
                sys,
                "argv",
                ["run_ci.py", "--only", "phase184-acceptance-tooling"],
            ):
                self.assertEqual(1, self.run_ci.main())

    def test_only_help_lists_phase184_acceptance_tooling_selector(self) -> None:
        """CLI help must name the dedicated Phase184 tooling lane honestly."""

        with mock.patch.object(sys, "argv", ["run_ci.py", "--help"]):
            with mock.patch("sys.stdout", new_callable=io.StringIO) as stdout:
                with self.assertRaises(SystemExit) as context:
                    self.run_ci.main()

        self.assertEqual(0, context.exception.code)
        self.assertIn("phase184-acceptance-tooling", stdout.getvalue())

    def test_phase184_acceptance_tooling_command_is_exact(self) -> None:
        """The dedicated lane must remain a tooling test, not claim runtime execution."""

        jobs = self.run_ci.build_default_ci_jobs(
            types.SimpleNamespace(skip_analyzer=False)
        )
        job = next(
            candidate
            for candidate in jobs
            if candidate.name == "phase184-acceptance-tooling"
        )
        self.assertEqual(
            (
                sys.executable,
                str(RUN_CI_PATH.resolve()),
                "--only",
                "phase184-acceptance-tooling",
            ),
            tuple(job.command),
        )

    def test_phase186_bridge_tooling_selector_is_default_but_live_is_not(self) -> None:
        """Ordinary CI runs static tooling; provisioned live work stays explicit."""

        jobs = self.run_ci.build_default_ci_jobs(
            types.SimpleNamespace(skip_analyzer=False)
        )
        names = [job.name for job in jobs]
        self.assertIn("phase186-bridge-tooling", names)
        self.assertNotIn("ros2-bridge-windows-live", names)
        tooling = next(job for job in jobs if job.name == "phase186-bridge-tooling")
        self.assertFalse(tooling.disable_timeout)

    def test_phase186_bridge_tooling_selector_runs_exact_static_suites_and_matrix(self) -> None:
        """The tooling selector must never launch Unity, a sidecar, or a ROS peer."""

        with mock.patch.object(self.run_ci, "run", return_value=True) as run:
            with mock.patch.object(
                sys,
                "argv",
                ["run_ci.py", "--only", "phase186-bridge-tooling"],
            ):
                self.assertEqual(0, self.run_ci.main())

        commands = [call.args[0] for call in run.call_args_list]
        self.assertEqual(
            [
                [sys.executable, "-m", "unittest", module]
                for module in self.PHASE186_BRIDGE_TOOLING_SUITES
            ]
            + [
                [sys.executable, "Scripts/package/validate_package_matrix.py"],
                [sys.executable, "-m", "Scripts.smoke.terun.ros2_bridge_provenance"],
            ],
            commands,
        )
        flattened = " ".join(part for command in commands for part in command)
        self.assertNotIn(
            [
                sys.executable,
                "-m",
                "Scripts.smoke.terun.ros2_bridge_certification",
            ],
            commands,
        )
        self.assertNotIn("ros2_bridge_acceptance --case", flattened)

        provenance_call = next(
            call
            for call in run.call_args_list
            if call.args[0][-1] == "Scripts.smoke.terun.regression_checks.test_ros2_bridge_provenance"
        )
        self.assertEqual(self.run_ci.job_timeout_seconds(), provenance_call.kwargs["timeout_seconds"])
        for call in run.call_args_list:
            command = call.args[0]
            if command[-1] not in self.PHASE186_BRIDGE_TOOLING_SUITES or command[-1] == "Scripts.smoke.terun.regression_checks.test_ros2_bridge_provenance":
                continue
            self.assertIsNot(True, call.kwargs.get("disable_timeout", False))

    def test_phase186_bridge_windows_live_selector_runs_exact_certification(self) -> None:
        """The live selector must bind certification identity to the current SHA."""

        head = "a" * 40
        with mock.patch.object(self.run_ci, "current_git_head", return_value=head):
            with mock.patch.object(self.run_ci, "run", return_value=True) as run:
                with mock.patch.object(
                    sys,
                    "argv",
                    ["run_ci.py", "--only", "ros2-bridge-windows-live"],
                ):
                    self.assertEqual(0, self.run_ci.main())

        self.assertEqual(1, run.call_count)
        command = run.call_args.args[0]
        self.assertEqual(
            [
                sys.executable,
                "-m",
                "Scripts.smoke.terun.ros2_bridge_certification",
                "--expected-head",
                head,
                "--output-root",
                "build/phase186/windows-live",
                "--run-id",
                self.run_ci.phase186_certification_run_id(head),
            ],
            command,
        )
        self.assertEqual(self.run_ci.job_timeout_seconds(), run.call_args.kwargs["timeout_seconds"])

    def test_phase186_bridge_windows_live_not_run_is_not_promoted_to_pass(self) -> None:
        """Any nonzero certification result, including NOT RUN, fails the selector."""

        with mock.patch.object(self.run_ci, "current_git_head", return_value="b" * 40):
            with mock.patch.object(self.run_ci, "run", return_value=False):
                with mock.patch.object(
                    sys,
                    "argv",
                    ["run_ci.py", "--only", "ros2-bridge-windows-live"],
                ):
                    self.assertEqual(1, self.run_ci.main())

    def test_phase186_selectors_are_named_in_help(self) -> None:
        """Both honest Phase186 lanes must be discoverable without reading the plan."""

        with mock.patch.object(sys, "argv", ["run_ci.py", "--help"]):
            with mock.patch("sys.stdout", new_callable=io.StringIO) as stdout:
                with self.assertRaises(SystemExit) as context:
                    self.run_ci.main()

        self.assertEqual(0, context.exception.code)
        rendered = stdout.getvalue()
        self.assertIn("phase186-bridge-tooling", rendered)
        self.assertIn("ros2-bridge-windows-live", rendered)

    def test_only_help_lists_dotnet_lane_selectors(self) -> None:
        """CLI help should expose each direct dotnet lane selector."""
        with mock.patch.object(sys, "argv", ["run_ci.py", "--help"]):
            with mock.patch("sys.stdout", new_callable=io.StringIO) as stdout:
                with self.assertRaises(SystemExit) as context:
                    self.run_ci.main()

        self.assertEqual(0, context.exception.code)
        for selector in ("xunit", "xunit-adapter", "xunit-native", "xunit-manager-boundary"):
            help_pattern = re.escape(selector).replace(r"\-", r"-\s*")
            self.assertRegex(stdout.getvalue(), help_pattern)

    def test_unknown_only_selector_is_a_usage_error(self) -> None:
        """A misspelled lane must never become a zero-work success."""
        with mock.patch.object(
            sys,
            "argv",
            ["run_ci.py", "--only", "pacakges"],
        ), mock.patch("sys.stderr", new_callable=io.StringIO) as stderr:
            with self.assertRaises(SystemExit) as context:
                self.run_ci.main()

        self.assertEqual(2, context.exception.code)
        self.assertIn("invalid choice", stderr.getvalue())

    def test_direct_analyzer_skip_is_a_usage_error(self) -> None:
        """The analyzer-only selector cannot claim success when its only lane is skipped."""
        with mock.patch.object(
            sys,
            "argv",
            ["run_ci.py", "--only", "analyzer", "--skip-analyzer"],
        ), mock.patch("sys.stderr", new_callable=io.StringIO) as stderr:
            with self.assertRaises(SystemExit) as context:
                self.run_ci.main()

        self.assertEqual(2, context.exception.code)
        self.assertIn("--skip-analyzer cannot be combined with --only analyzer", stderr.getvalue())

    def test_terun_command_rejects_duplicate_next_revision_options(self) -> None:
        """The Terun command must reject every duplicate --next-revision occurrence."""
        source = (
            ROOT
            / "Packages"
            / "ros2"
            / "dev.terun.ros2.native"
            / "Editor"
            / "Native"
            / "Terun"
            / "TerunRos2InterfacePackageCommand.cs"
        ).read_text(encoding="utf-8")
        self.assertIn("nextRevisionOptionCount", source)
        self.assertIn("nextRevisionOptionCount > 1", source)

    def test_terun_command_has_no_exit_code_local_shadowing(self) -> None:
        """The batch argument error path must compile without local-name shadowing."""
        source = (
            ROOT
            / "Packages"
            / "ros2"
            / "dev.terun.ros2.native"
            / "Editor"
            / "Native"
            / "Terun"
            / "TerunRos2InterfacePackageCommand.cs"
        ).read_text(encoding="utf-8")
        self.assertIn("var argumentErrorCode = ReportArgumentError", source)
        self.assertNotIn("var exitCode = ReportArgumentError", source)

    def test_all_ros2forunity_inspectors_handle_external_output_paths(self) -> None:
        """Every maintained distro inspector must report external outputs without raising."""
        for distro in ("humble", "jazzy", "lyrical"):
            source = (
                ROOT
                / "Scripts"
                / "ros2forunity"
                / "windows"
                / distro
                / "inspect_r2fu_runtime_artifact.py"
            ).read_text(encoding="utf-8")
            self.assertIn("display_output", source)
            self.assertIn("except ValueError", source)

    def test_empty_ci_result_summary_is_non_pass(self) -> None:
        """An aggregate with no executed lanes must fail instead of vacuously passing."""
        with mock.patch("sys.stdout", new_callable=io.StringIO) as stdout:
            result = self.run_ci.report_ci_job_results({})

        self.assertEqual(1, result)
        self.assertIn("No CI checks were executed.", stdout.getvalue())

    def test_default_analyzer_skip_exposes_machine_readable_lane(self) -> None:
        """A permitted partial default run must identify its skipped analyzer lane explicitly."""
        with mock.patch.object(self.run_ci, "run_ci_jobs", return_value={"other": True}):
            with mock.patch.object(
                sys,
                "argv",
                ["run_ci.py", "--skip-analyzer"],
            ), mock.patch("sys.stdout", new_callable=io.StringIO) as stdout:
                result = self.run_ci.main()

        rendered = stdout.getvalue()
        self.assertEqual(0, result)
        self.assertIn("[SKIP] analyzer", rendered)
        self.assertIn("SKIPPED_LANES=analyzer", rendered)
        self.assertIn("All executed CI checks passed.", rendered)
        self.assertNotIn("All CI checks passed.", rendered)

    def test_mediafoundation_native_smoke_classifies_trx_outcomes(self) -> None:
        """Native smoke classification must read TRX and fail closed on missing or unmatched results."""
        cases = (
            ("passed", "Passed", (True, False)),
            ("skipped", "NotExecuted", (True, True)),
            ("failed", "Failed", (False, False)),
            ("missing_trx", None, (False, False)),
            ("zero_match", "UnrelatedTest", (False, False)),
        )
        for name, outcome, expected in cases:
            with self.subTest(case=name), tempfile.TemporaryDirectory() as temp:
                trx_path = Path(temp) / "mediafoundation-native-smoke.trx"
                if outcome == "UnrelatedTest":
                    trx_path.write_text(
                        '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
                        '<Results><UnitTestResult testName="Other.Test" outcome="Passed" /></Results></TestRun>',
                        encoding="utf-8",
                    )
                elif outcome is not None:
                    trx_path.write_text(
                        '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
                        '<Results><UnitTestResult testName="Unity.FoxgloveSDK.UnitTests.Sensors.'
                        'H264AccessUnitValidationBehaviorTests.'
                        'MediaFoundationNativeSmokeProducesLowLatencyAccessUnits" '
                        f'outcome="{outcome}" /></Results></TestRun>',
                        encoding="utf-8",
                    )
                fake = self.run_ci.CapturedCommandResult(label="mf-smoke", ok=True, returncode=0, stdout="", stderr="", elapsed_seconds=0.1)
                with mock.patch.object(self.run_ci, "run_captured", return_value=fake):
                    actual = self.run_ci.run_mediafoundation_native_smoke(
                        ["dotnet", "test"], ["dotnet", "test"], "mf-smoke", trx_path=trx_path
                    )
                self.assertEqual(expected, actual)

    def test_mediafoundation_native_smoke_prints_trx_failure_detail_on_truncated_output(self) -> None:
        """Smoke failures must surface TRX Message and StackTrace even when stdout is truncated."""
        with tempfile.TemporaryDirectory() as temp:
            trx_path = Path(temp) / "mediafoundation-native-smoke.trx"
            trx_path.write_text(
                '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
                '<Results><UnitTestResult testName="Unity.FoxgloveSDK.UnitTests.Sensors.'
                'H264AccessUnitValidationBehaviorTests.'
                'MediaFoundationNativeSmokeProducesLowLatencyAccessUnits" outcome="Failed">'
                '<Output><ErrorInfo>'
                '<Message>mf-smoke-root-cause</Message>'
                '<StackTrace>at H264AccessUnitValidationBehaviorTests.cs:line 64</StackTrace>'
                '</ErrorInfo></Output></UnitTestResult></Results></TestRun>',
                encoding="utf-8",
            )
            fake = self.run_ci.CapturedCommandResult(
                label="mf-smoke",
                ok=False,
                returncode=1,
                stdout="... <output truncated at 262144 characters> ...\n",
                stderr="",
                elapsed_seconds=0.5,
            )
            with mock.patch.object(self.run_ci, "run_captured", return_value=fake), mock.patch(
                "sys.stdout", new_callable=io.StringIO
            ) as stdout:
                actual = self.run_ci.run_mediafoundation_native_smoke(
                    ["dotnet", "test"], ["dotnet", "test"], "mf-smoke", trx_path=trx_path
                )

        rendered = stdout.getvalue()
        self.assertEqual((False, False), actual)
        self.assertIn("mf-smoke-root-cause", rendered)
        self.assertIn("at H264AccessUnitValidationBehaviorTests.cs:line 64", rendered)

__all__ = ['_RuntimeGuardTests']

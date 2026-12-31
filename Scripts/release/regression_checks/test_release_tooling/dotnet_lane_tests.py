from .foundation import *

class _DotnetLaneTests:
    """Flat .NET CI lane selection, restore handling, and native environment tests."""

    def test_main_dispatches_dotnet_parent_through_flat_parallel_jobs(self) -> None:
        """The dotnet parent selection should use the top-level lane scheduler."""
        observed: dict[str, object] = {}

        def fake_run_ci_jobs(jobs, max_workers):
            """Capture the flattened lane jobs without executing subprocesses."""
            observed["names"] = [job.name for job in jobs]
            observed["max_workers"] = max_workers
            return {job.name: True for job in jobs}

        with mock.patch.object(self.run_ci, "run_ci_jobs", side_effect=fake_run_ci_jobs):
            with mock.patch.object(self.run_ci, "restore_with_ignoring_failed_sources", return_value=True):
                with mock.patch.object(self.run_ci, "run_with_restore_fallback", return_value=True):
                    with mock.patch.object(sys, "argv", ["run_ci.py", "--only", "dotnet", "--jobs", "2"]):
                        self.assertEqual(0, self.run_ci.main())

        self.assertEqual(
            [
                "mediafoundation-native-smoke",
                "xunit",
                "xunit-adapter",
                "xunit-native",
                "xunit-manager-boundary",
                "ros2bridge-xunit",
                "performance-regression",
            ],
            observed.get("names"),
        )
        self.assertEqual(2, observed.get("max_workers"))

    def _flat_dotnet_lane_cases(self):
        """Return the exact restore and command contracts for every flat dotnet lane."""
        return [
            (
                "xunit",
                self.run_ci.UNIT_TESTS_PROJ,
                self.run_ci.UNIT_TEST_PROPS,
                "Restore xUnit unit test project",
                [
                    "dotnet",
                    "test",
                    "--no-restore",
                    self.run_ci.UNIT_TESTS_PROJ,
                    *self.run_ci.UNIT_TEST_PROPS,
                    "--logger",
                    "trx;LogFileName=unit-tests.trx",
                    "--results-directory",
                    str(self.run_ci.UNIT_TEST_RESULTS_DIR),
                ],
                "xUnit unit tests",
                "unit-tests.trx",
                self.run_ci.CI_ROOT / "test-results" / "unit",
            ),
            (
                "xunit-adapter",
                self.run_ci.UNIT_TESTS_PROJ,
                self.run_ci.UNIT_ADAPTER_TEST_PROPS,
                "Restore xUnit optional ROS2 adapter lane",
                [
                    "dotnet",
                    "test",
                    "--no-restore",
                    self.run_ci.UNIT_TESTS_PROJ,
                    *self.run_ci.UNIT_ADAPTER_TEST_PROPS,
                    "--logger",
                    "trx;LogFileName=unit-tests-adapter.trx",
                    "--results-directory",
                    str(self.run_ci.UNIT_ADAPTER_TEST_RESULTS_DIR),
                ],
                "xUnit optional ROS2 adapter unit tests",
                "unit-tests-adapter.trx",
                self.run_ci.CI_ROOT / "test-results" / "unit-adapter",
            ),
            (
                "xunit-native",
                self.run_ci.UNIT_TESTS_PROJ,
                self.run_ci.UNIT_NATIVE_TEST_PROPS,
                "Restore xUnit Native ROS2 compilation lane",
                [
                    "dotnet",
                    "test",
                    "--no-restore",
                    self.run_ci.UNIT_TESTS_PROJ,
                    *self.run_ci.UNIT_NATIVE_TEST_PROPS,
                    "--logger",
                    "trx;LogFileName=unit-tests-native.trx",
                    "--results-directory",
                    str(self.run_ci.UNIT_NATIVE_TEST_RESULTS_DIR),
                ],
                "xUnit Native ROS2 compilation unit tests",
                "unit-tests-native.trx",
                self.run_ci.CI_ROOT / "test-results" / "unit-native",
            ),
            (
                "xunit-manager-boundary",
                self.run_ci.UNIT_TESTS_PROJ,
                self.run_ci.UNIT_MANAGER_BOUNDARY_TEST_PROPS,
                "Restore Manager production-boundary xUnit lane",
                [
                    "dotnet",
                    "test",
                    "--no-restore",
                    self.run_ci.UNIT_TESTS_PROJ,
                    *self.run_ci.UNIT_MANAGER_BOUNDARY_TEST_PROPS,
                    "--logger",
                    "trx;LogFileName=unit-tests-manager-boundary.trx",
                    "--results-directory",
                    str(self.run_ci.UNIT_MANAGER_BOUNDARY_TEST_RESULTS_DIR),
                ],
                "xUnit Manager production-boundary tests",
                "unit-tests-manager-boundary.trx",
                self.run_ci.UNIT_MANAGER_BOUNDARY_TEST_RESULTS_DIR,
            ),
        ]

    def test_flat_dotnet_selectors_restore_and_run_isolated_lanes(self) -> None:
        """Each flat selector should restore its isolated lane then run it once without restore."""
        cases = self._flat_dotnet_lane_cases()
        xunit_artifacts: list[tuple[str, str]] = []
        lane_msbuild_roots: list[tuple[str, ...]] = []

        for (
            selector,
            project,
            props,
            restore_label,
            command,
            run_label,
            trx_name,
            results_dir,
        ) in cases:
            with self.subTest(selector=selector):
                with mock.patch.object(
                    self.run_ci,
                    "restore_with_ignoring_failed_sources",
                    return_value=True,
                ) as restore:
                    with mock.patch.object(self.run_ci, "run", return_value=True) as run:
                        with mock.patch.object(self.run_ci, "run_with_restore_fallback") as fallback:
                            with mock.patch.object(sys, "argv", ["run_ci.py", "--only", selector]):
                                self.assertEqual(0, self.run_ci.main())

                restore.assert_called_once_with(project, restore_label, props, fatal=False)
                run.assert_called_once_with(command, run_label, **self._native_run_kwargs(selector))
                fallback.assert_not_called()
                self.assertIn("--no-restore", command)
                isolated_roots = [
                    prop.split("=", 1)[1]
                    for prop in props
                    if prop.startswith(
                        (
                            "-p:BaseOutputPath=",
                            "-p:BaseIntermediateOutputPath=",
                            "-p:MSBuildProjectExtensionsPath=",
                            "-p:RestoreOutputPath=",
                        )
                    )
                ]
                self.assertEqual(4, len(isolated_roots))
                isolated_root = str(self.run_ci.ISOLATED_DOTNET_ROOT.resolve()).replace("\\", "/") + "/"
                self.assertTrue(all(root.startswith(isolated_root) for root in isolated_roots))
                lane_msbuild_roots.append(
                    tuple(root.replace("\\", "/").rstrip("/") for root in isolated_roots)
                )

                if selector == "xunit-adapter":
                    self.assertIn("-p:IncludeRos2ForUnityAdapter=true", props)
                if selector == "xunit-native":
                    self.assertIn("-p:IncludeRos2ForUnityNative=true", props)
                if selector == "xunit-manager-boundary":
                    self.assertIn("-p:IncludeManagerProductionBoundary=true", props)
                if trx_name is not None:
                    self.assertIsNotNone(results_dir)
                    self.assertIn(f"trx;LogFileName={trx_name}", command)
                    self.assertIn(str(results_dir), command)
                    xunit_artifacts.append((trx_name, str(results_dir)))

        self.assertEqual(4, len({trx_name for trx_name, _ in xunit_artifacts}))
        self.assertEqual(4, len({results_dir for _, results_dir in xunit_artifacts}))
        self.assertEqual(4, len(lane_msbuild_roots))
        self.assertEqual(4, len(set(lane_msbuild_roots)))

    def test_flat_dotnet_lane_failure_does_not_retry_with_restore(self) -> None:
        """Every failed lane should report failure after one no-restore command."""
        for (
            selector,
            project,
            props,
            restore_label,
            command,
            run_label,
            _trx_name,
            _results_dir,
        ) in self._flat_dotnet_lane_cases():
            with self.subTest(selector=selector):
                with mock.patch.object(
                    self.run_ci,
                    "restore_with_ignoring_failed_sources",
                    return_value=True,
                ) as restore:
                    with mock.patch.object(self.run_ci, "run", return_value=False) as run:
                        with mock.patch.object(self.run_ci, "run_with_restore_fallback") as fallback:
                            with mock.patch.object(sys, "argv", ["run_ci.py", "--only", selector]):
                                self.assertEqual(1, self.run_ci.main())

                restore.assert_called_once_with(project, restore_label, props, fatal=False)
                run.assert_called_once_with(command, run_label, **self._native_run_kwargs(selector))
                self.assertIn("--no-restore", command)
                fallback.assert_not_called()

    def _native_run_kwargs(self, selector: str) -> dict[str, object]:
        """Return the extra run() arguments one flat selector passes."""
        return {"env": self.run_ci.native_xunit_environment()} if selector == "xunit-native" else {}

    def test_native_xunit_environment_matches_the_windows_native_lane_path(self) -> None:
        """Native xUnit should find rcl.dll the way windows-ros2-native.yml puts it on PATH."""
        self.assertIsNone(self.run_ci.native_xunit_environment({"PATH": "base"}, windows=False))
        plugins = (
            self.run_ci.REPO_ROOT
            / "Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64"
        )
        self.assertTrue((plugins / "rcl.dll").is_file())
        ros_root = Path("ros2-jazzy")
        env = self.run_ci.native_xunit_environment(
            {"PATH": "base", "PHASE186_ROS2_JAZZY_ROOT": str(ros_root)}, windows=True
        )
        self.assertEqual(
            os.pathsep.join([str(plugins), str(ros_root / "bin"), str(ros_root / "Scripts"), "base"]),
            env["PATH"],
        )
        self.assertEqual(
            os.pathsep.join([str(plugins), "base"]),
            self.run_ci.native_xunit_environment({"PATH": "base"}, windows=True)["PATH"],
        )

    def test_flat_dotnet_lane_restore_failure_skips_the_no_restore_command(self) -> None:
        """Every failed explicit restore should fail its lane without running its test command."""
        for (
            selector,
            project,
            props,
            restore_label,
            _command,
            _run_label,
            _trx_name,
            _results_dir,
        ) in self._flat_dotnet_lane_cases():
            with self.subTest(selector=selector):
                with mock.patch.object(
                    self.run_ci,
                    "restore_with_ignoring_failed_sources",
                    return_value=False,
                ) as restore:
                    with mock.patch.object(self.run_ci, "run") as run:
                        with mock.patch.object(self.run_ci, "run_with_restore_fallback") as fallback:
                            with mock.patch.object(sys, "argv", ["run_ci.py", "--only", selector]):
                                self.assertEqual(1, self.run_ci.main())

                restore.assert_called_once_with(project, restore_label, props, fatal=False)
                run.assert_not_called()
                fallback.assert_not_called()

__all__ = ['_DotnetLaneTests']

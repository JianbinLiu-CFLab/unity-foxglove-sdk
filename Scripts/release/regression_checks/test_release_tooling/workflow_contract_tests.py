from .foundation import *

class _WorkflowContractTests:
    """GitHub workflow and package-lane regression contracts."""

    def test_unity_tests_separate_graphics_acceptance_from_headless_runs(self) -> None:
        """Run graphics acceptance tests with a real display and exclude them from headless lanes."""
        workflow = UNITY_COMPILE_WORKFLOW_PATH.read_text(encoding="utf-8")
        unity_tests = workflow.split("  unity-tests:\n", 1)[1].split("  unity_required:\n", 1)[0]
        self.assertIn('--test-category "!GraphicsAcceptance"', unity_tests)
        graphics = unity_tests.split("      - name: Run Unity graphics acceptance tests", 1)[1]
        graphics_run = graphics.split("      - name: Upload Unity graphics acceptance diagnostics", 1)[0]
        self.assertIn("--test-category GraphicsAcceptance", graphics_run)
        self.assertIn("!cancelled() && needs.unity_scope.outputs.graphics_required == 'true'", graphics_run)
        self.assertIn("steps.graphics_acceptance.outcome == 'failure'", graphics)
        self.assertNotIn("--nographics", graphics_run)
        self.assertIn("build/unity-tests/graphics", graphics)

    def test_unity_distro_compile_job_is_matrixed_and_restores_workspace(self) -> None:
        """Distro compile coverage must isolate Humble/Lyrical caches and restore the checkout."""
        workflow = UNITY_COMPILE_WORKFLOW_PATH.read_text(encoding="utf-8")
        self.assertIn("distro:", workflow.split("  unity_distro_compile:\n", 1)[1].split("  unity_required:\n", 1)[0])
        job = workflow.split("  unity_distro_compile:\n", 1)[1].split("  unity_required:\n", 1)[0]
        self.assertIn("matrix:", job)
        self.assertIn("distro: ${{ fromJSON(needs.unity_scope.outputs.distro_matrix) }}", job)
        self.assertIn("max-parallel: 1", job)
        self.assertIn("if: always()", job)
        self.assertIn("restore_unity_distro_workspace.py", job)
        self.assertIn("workflow_dispatch", workflow)
        self.assertIn("inputs:", workflow)
        self.assertIn("clean: false", job)
        self.assertIn(".u2f-distro-swap", job)
        self.assertIn("git status --porcelain", job)
        self.assertIn("Library(?:-[A-Za-z0-9._-]+)?", job)
        self.assertIn("git clean -ffdx -e 'Unity2Foxglove/Library/' -e 'Unity2Foxglove/Library-*/'", job)
        self.assertNotIn("Library*/'", job)
        self.assertIn("-e 'build/unity-batch-compile/'", job)
        self.assertIn(
            '("dev.terun.ros2.runtime.{0}.win64" -f $env:DISTRO)',
            job,
        )
        self.assertIn(
            '("dev.terun.ros2.interfaces.{0}.win64" -f $env:DISTRO)',
            job,
        )
        self.assertNotIn("junction", job.lower())
        aggregate = workflow.split("  unity_required:\n", 1)[1]
        needs = aggregate.split("    if:", 1)[0]
        self.assertIn("- unity-tests", needs)
        self.assertIn("- unity_distro_compile", needs)
        self.assertIn("TEST_RESULT:", aggregate)
        self.assertIn("DISTRO_RESULT:", aggregate)
        self.assertIn("DISTRO_REQUIRED:", aggregate)
        self.assertIn("- unity_rerun_integration", needs)
        self.assertIn("RERUN_RESULT:", aggregate)
        self.assertIn("RERUN_REQUIRED:", aggregate)

    def test_nightly_calls_the_native_and_unity_gates(self) -> None:
        """The Nightly caller runs full xUnit and the same Unity jobs with full matrix inputs."""
        workflow = (ROOT / ".github/workflows/nightly-self-hosted-matrix.yml").read_text(encoding="utf-8")
        jobs = parse_workflow_jobs(workflow)
        self.assertEqual("./.github/workflows/windows-ros2-native.yml", jobs["windows-native"]["uses"])
        self.assertEqual("./.github/workflows/unity-compile.yml", jobs["unity"]["uses"])
        self.assertRegex(workflow, r"(?m)^    - cron: '0 23 \* \* \*'$")
        self.assertIn("  workflow_dispatch:", workflow)
        self.assertIn("      distro: both\n      rerun: il2cpp", workflow)
        self.assertNotIn("sdk_test_artifact:", workflow)
        self.assertNotIn("native_test_artifact:", workflow)

    def test_run_ci_includes_schema_generated_output_freshness(self) -> None:
        """Local CI should reject stale committed schema generator outputs."""
        self.assertEqual(
            "Scripts/schema/validate_schema_generated_outputs.py",
            self.run_ci.SCHEMA_GENERATED_OUTPUT_VALIDATOR,
        )

    def test_dotnet_workflow_runs_schema_generated_output_freshness(self) -> None:
        """Remote CI must compare outputs against its pinned Foxglove checkout."""
        workflow = DOTNET_WORKFLOW_PATH.read_text(encoding="utf-8")
        self.assertNotIn(
            "run: python3 Scripts/schema/validate_schema_generated_outputs.py",
            workflow,
        )
        self.assertIn(
            "validate_schema_generated_outputs.py",
            (ROOT / "Scripts/release/run_ci/cli.py").read_text(encoding="utf-8"),
        )

    def test_dotnet_workflow_runs_xunit_before_runtime_gate(self) -> None:
        """The unit-test gate must not be hidden behind an earlier runtime failure."""
        workflow = DOTNET_WORKFLOW_PATH.read_text(encoding="utf-8")
        xunit = active_workflow_line_index(workflow, "- name: Run xUnit unit tests")
        runtime = active_workflow_line_index(workflow, "- name: Run Manager production-boundary xUnit lane")
        self.assertLess(xunit, runtime)

    def test_dotnet_workflow_runs_package_sample_closure_lane(self) -> None:
        """The required workflow runs the package and sample closure lane."""
        workflow = DOTNET_WORKFLOW_PATH.read_text(encoding="utf-8")
        step = active_workflow_line_index(workflow, "- name: Run package and sample closure lane")
        command = active_workflow_line_index(workflow, "run: python3 -B Scripts/release/run_ci.py --only packages")
        self.assertLess(step, command)
        inventory = (ROOT / "Scripts/release/regression_inventory.py").read_text(encoding="utf-8")
        package_runner = (ROOT / "Scripts/release/run_ci/foundation.py").read_text(encoding="utf-8")
        self.assertIn("Scripts.smoke.ros2.regression_checks.test_external_adapter_cleanup", inventory)
        self.assertNotIn("Scripts.smoke.ros2.regression_checks.test_external_adapter_cleanup", package_runner)

    def test_dotnet_workflow_runs_workstream_f_runtime_closure_validations(self) -> None:
        """The retired --phase121 step is removed after migration to xUnit conformance contracts."""
        workflow = DOTNET_WORKFLOW_PATH.read_text(encoding="utf-8")
        ci_safe_step = active_workflow_line_index(workflow, "- name: Run Manager production-boundary xUnit lane")
        self.assertGreaterEqual(ci_safe_step, 0)
        self.assertNotIn("--phase121", workflow)

    def test_dotnet_workflow_collects_independent_gate_results_after_early_failure(self) -> None:
        """Independent remote gates must execute after an earlier step fails."""
        workflow = DOTNET_WORKFLOW_PATH.read_text(encoding="utf-8")
        for step in (
            "- name: Run xUnit unit tests",
            "- name: Run Terun publish panel behavior tests",
            "- name: Validate source generator DLL freshness script",
            "- name: Run Manager production-boundary xUnit lane",
            "- name: Run Phase179 ROS2 acceptance helper regressions",
            "- name: Run Phase181 custom ROS2 acceptance helper regressions",
            "- name: Check Python regression inventory coverage",
            "- name: Run Phase186 Bridge tooling and package-composition gate",
            "- name: Run official MCAP differential conformance",
        ):
            start = active_workflow_line_index(workflow, step)
            lines = workflow.splitlines()
            self.assertTrue(
                any(line.strip() == "if: always()" for line in lines[start + 1 : start + 4]),
                step,
            )

    def test_dotnet_workflow_omits_retired_source_inventory_job(self) -> None:
        """Keep the retired source-text inventory steps out of dotnet-tests.yml and python regressions."""
        lines = DOTNET_WORKFLOW_PATH.read_text(encoding="utf-8").splitlines()
        self.assertFalse(any(line.strip() == "linux-source-text-inventory:" for line in lines))
        python_start = next(
            index
            for index, line in enumerate(lines)
            if line.strip() == "linux-python-regressions:"
        )
        python_end = next(
            index
            for index in range(python_start + 1, len(lines))
            if re.fullmatch(r"  [A-Za-z0-9_-]+:", lines[index])
        )
        python_job = "\n".join(lines[python_start:python_end])

        self.assertNotIn("Run live source-text inventory", python_job)
        self.assertNotIn("Upload live source-text inventory", python_job)

    def test_dotnet_workflow_provisions_phase186_websocket_runtime_dependency(self) -> None:
        """The module-execution regression must run with its websocket dependency installed."""
        workflow = DOTNET_WORKFLOW_PATH.read_text(encoding="utf-8")
        self.assertIn(
            "python3 -m pip install --disable-pip-version-check --no-input "
            "psutil==7.0.0 websockets==15.0.1",
            workflow,
        )

    def test_dotnet_workflow_provisions_mcap_timestamp_runtime_dependency(self) -> None:
        """The MCAP timestamp regression must run with its pinned reader installed."""
        workflow = DOTNET_WORKFLOW_PATH.read_text(encoding="utf-8")
        self.assertIn(
            "mcap==1.3.1",
            workflow,
        )

    def test_dotnet_workflow_runs_xunit_before_panel_lane(self) -> None:
        """The unit-test gate must run even when the panel lane fails first."""
        workflow = DOTNET_WORKFLOW_PATH.read_text(encoding="utf-8")
        xunit = active_workflow_line_index(workflow, "- name: Run xUnit unit tests")
        panel = active_workflow_line_index(workflow, "- name: Run Terun publish panel behavior tests")
        self.assertLess(xunit, panel)

    def test_workflow_line_lookup_rejects_commented_steps(self) -> None:
        """A commented workflow step must not satisfy an active CI contract."""
        workflow = (
            "# repository: foxglove/foxglove-sdk\n"
            "  # ref: ce6d8cd4f8833a8a98c8f8aceff4717d10535711\n"
        )

        with self.assertRaisesRegex(ValueError, "active workflow line is missing"):
            active_workflow_line_index(
                workflow,
                "repository: foxglove/foxglove-sdk",
            )

    def test_windows_workflow_executes_editor_restart_relay_process_tests(self) -> None:
        """The Windows-only restart behavior must not silently pass in an Ubuntu lane."""
        workflow = DOTNET_WORKFLOW_PATH.read_text(encoding="utf-8")
        windows_job = workflow.index("runs-on: windows-latest")
        adapter_property = workflow.index(
            "-p:IncludeRos2ForUnityAdapter=true",
            windows_job,
        )
        relay_filter = workflow.index(
            "FullyQualifiedName~Ros2ForUnityEditorRestartRelayTests",
            adapter_property,
        )

        self.assertLess(windows_job, adapter_property)
        self.assertLess(adapter_property, relay_filter)

    def test_packages_lane_executes_ros2_bridge_sample_regressions_and_drift_gate(self) -> None:
        """The package lane must execute both the sync helper tests and byte drift check."""
        calls: list[list[str]] = []

        def fake_run_parallel(commands: list[tuple[str, list[str]]]) -> dict[str, bool]:
            """Capture package subprocess commands without executing them."""
            calls.extend(command for _label, command in commands)
            return {label: True for label, _command in commands}

        with mock.patch.object(self.run_ci, "run_parallel", side_effect=fake_run_parallel):
            with mock.patch.object(
                sys,
                "argv",
                ["run_ci.py", "--only", "packages"],
            ):
                self.assertEqual(0, self.run_ci.main())

        self.assertIn(
            [
                sys.executable,
                "-m",
                "unittest",
                "Scripts.samples.regression_checks.test_sample_sync_tooling",
            ],
            calls,
        )
        self.assertIn(
            [
                sys.executable,
                "-m",
                "unittest",
                "Scripts.remotegateway.regression_checks.test_remote_gateway_tooling",
            ],
            calls,
        )
        self.assertIn(
            [
                sys.executable,
                "Scripts/samples/sync_ros2_bridge_sample.py",
                "--dry-run",
            ],
            calls,
        )
        self.assertIn(
            [sys.executable, "Scripts/samples/sync_maze_demo.py", "--dry-run"],
            calls,
        )
        self.assertIn(
            [sys.executable, self.run_ci.SCHEMA_GENERATED_OUTPUT_VALIDATOR],
            calls,
        )

    def test_packages_lane_executes_all_maintained_python_regression_modules(self) -> None:
        """Default package CI must execute maintained regression modules, not only validators."""
        expected = (
            "Scripts.validation.regression_checks.test_plan_audit_lib",
            "Scripts.validation.regression_checks.test_lifecycle_ownership",
            "Scripts.validation.regression_checks.test_lifecycle_owner_renames",
            "Scripts.validation.regression_checks.test_performance_evidence",
            "Scripts.validation.regression_checks.test_required_behavior_runs",
            "Scripts.architecture.regression_checks.test_structure_guards",
            "Scripts.architecture.regression_checks.test_reviewed_renames",
            "Scripts.release.regression_checks.test_regression_inventory",
            "Scripts.release.regression_checks.test_unity_workspace_recovery",
            "Scripts.release.regression_checks.test_rerun_integration_validation",
            "Scripts.release.regression_checks.test_bump_rerun_version",
            "Scripts.release.regression_checks.test_push_evidence",
            "Scripts.release.regression_checks.test_cancel_closed_pr_runs",
            "Scripts.release.regression_checks.test_ci_scope",
            "Scripts.release.regression_checks.test_ci_scope_unity_routing",
            "Scripts.release.regression_checks.test_windows_ros2_native",
            "Scripts.native.regression_checks.test_native_sources",
            "Scripts.package.regression_checks.test_validate_local_entrypoints",
            "Scripts.package.regression_checks.test_validate_package_matrix",
            "Scripts.package.regression_checks.test_package_catalog",
            "Scripts.package.regression_checks.test_compose_unity_manifest",
            "Scripts.package.regression_checks.test_validate_unity_package",
            "Scripts.package.regression_checks.test_validate_rerun_package",
            "Scripts.schema.regression_checks.test_schema_tooling",
            "Scripts.smoke.test_core_smoke_scripts",
            "Scripts.smoke.ros2.regression_checks.test_phase162_lyrical_zenoh_player_smoke",
            "Scripts.smoke.ros2.regression_checks.test_ros2_windows_env",
            "Scripts.smoke.terun.regression_checks.test_phase185_terun_messagepack_probe",
            "Scripts.smoke.terun.regression_checks.test_phase186_bridge_manual",
            "Scripts.validation.conformance.regression_checks.test_conformance_validators",
            "Scripts.validation.conformance.regression_checks.test_conformance_script_documentation",
            "Scripts.validation.conformance.regression_checks.test_run_conformance",
            "Scripts.validation.source_decomposition.regression_checks.test_source_layout",
            "Scripts.validation.source_decomposition.regression_checks.test_u2r2_protocol_limits",
            "Scripts.performance.regression_checks.test_replay_benchmark",
            "Scripts.smoke.replay.regression_checks.test_phase188_deterministic_replay_acceptance",
        )
        calls: list[list[str]] = []

        def fake_run_parallel(commands: list[tuple[str, list[str]]]) -> dict[str, bool]:
            """Capture package subprocess commands without executing them."""
            calls.extend(command for _label, command in commands)
            return {label: True for label, _command in commands}

        with mock.patch.object(self.run_ci, "run_parallel", side_effect=fake_run_parallel):
            with mock.patch.object(
                sys,
                "argv",
                ["run_ci.py", "--only", "packages"],
            ):
                self.assertEqual(0, self.run_ci.main())

        self.assertIn([sys.executable, "-m", "unittest", *expected], calls)

    def test_required_test_context_aggregates_all_managed_lanes(self) -> None:
        """The protected test context must fail when any managed lane fails."""
        workflow = DOTNET_WORKFLOW_PATH.read_text(encoding="utf-8")
        jobs_section = workflow[workflow.index("\njobs:\n") :]
        job_ids = re.findall(r"(?m)^  ([A-Za-z0-9_-]+):$", jobs_section)
        self.assertIn("test", job_ids)
        for dependency in (
            "linux-xunit",
            "linux-runtime",
            "linux-python-regressions",
            "linux-conformance-panels",
            "optional-ros2-adapter",
            "optional-ros2-native",
            "optional-ros2-runtime-validation",
            "windows-parity",
            "windows-xunit",
            "analyzer-freshness",
        ):
            self.assertIn(dependency, job_ids)
        for lane_prop in ("-p:IncludeRos2ForUnityAdapter=true", "-p:IncludeRos2ForUnityNative=true"):
            self.assertIn(
                f"FoxgloveSdk.UnitTests.csproj {lane_prop} --filter \"FullyQualifiedName~R2fuRuntimeCapabilityNormalizationTests|FullyQualifiedName~TerunSubscriptionCatalogTests\"",
                workflow,
            )
        runtime_job = workflow.split("\n  linux-runtime:\n", 1)[1].split("\n  linux-python-regressions:\n", 1)[0]
        self.assertIn("IncludeManagerProductionBoundary=true", runtime_job)
        self.assertNotIn("FoxgloveSdk.Tests.csproj", runtime_job)
        aggregate = workflow[workflow.index("\n  test:\n", workflow.index("jobs:")) :]
        self.assertIn("if: always()", aggregate)
        for dependency in job_ids:
            if dependency == "test":
                continue
            self.assertIn(f"      - {dependency}\n", aggregate, dependency)
            self.assertIn(f"needs['{dependency}'].result", aggregate, dependency)
            self.assertRegex(aggregate, rf'"{re.escape(dependency)}=\$[A-Z0-9_]+"', dependency)
        self.assertIn("Validation aggregate failed.", aggregate)

    def test_package_release_gate_scans_the_full_event_range(self) -> None:
        """Candidate detection must not miss runtime changes in a multi-commit push."""
        workflow = PACKAGE_WORKFLOW_PATH.read_text(encoding="utf-8")
        self.assertIn("fetch-depth: 0", workflow)
        self.assertIn('GITHUB_EVENT_PATH', workflow)
        self.assertIn('GITHUB_EVENT_NAME', workflow)
        self.assertIn('event["pull_request"]["base"]["sha"]', workflow)
        self.assertIn('event.get("before")', workflow)
        self.assertIn('os.environ["GITHUB_SHA"]', workflow)
        self.assertIn('"git", "diff", "--name-only", "--no-renames", before, after', workflow)
        self.assertIn('"git", "diff-tree", "--root", "--no-commit-id", "--name-only", "-r", "--no-renames", after', workflow)
        self.assertIn('inventory_path = Path(manifest["inventoryFile"])', workflow)
        self.assertIn('inventory_path = package / inventory_path', workflow)
        self.assertNotIn('package / "RuntimeSupport" / manifest["inventoryFile"]', workflow)
        self.assertNotIn('"HEAD^1", "HEAD"', workflow)

    def test_docs_fallback_scan_keeps_absolute_path_patterns(self) -> None:
        """The grep fallback must enforce the same path policy as ripgrep."""
        workflow = DOCS_WORKFLOW_PATH.read_text(encoding="utf-8")
        pattern_line = next(line for line in workflow.splitlines() if "pattern='" in line)
        fallback = pattern_line.split("pattern='", 1)[1].rsplit("'", 1)[0]
        self.assertIn('grep -RInE "$pattern" "${files[@]}"', workflow)
        self.assertIn('rg -n "$pattern" "${files[@]}"', workflow)
        self.assertNotIn("--exclude=", workflow)
        self.assertIn("[A-Za-z]:", fallback)
        self.assertIn("home", fallback)
        self.assertIn("Users", fallback)

    def test_native_source_guards_defer_platform_authority_to_asmdefs(self) -> None:
        """Package native sources must not disappear when Unity compiles the Windows Editor assembly."""
        native_root = ROOT / "Packages" / "ros2" / "dev.terun.ros2.native" / "Runtime" / "Native"
        native_sources = sorted(native_root.rglob("*.cs"))
        self.assertGreater(len(native_sources), 0)
        for source in native_sources:
            first_guard = next(
                (line.strip() for line in source.read_text(encoding="utf-8").splitlines() if line.strip().startswith("#if")),
                "",
            )
            if first_guard:
                self.assertEqual("#if UNITY2FOXGLOVE_ROS2_FOR_UNITY", first_guard, source)

        inspector = (
            ROOT
            / "Packages"
            / "ros2"
            / "dev.terun.ros2.native"
            / "Editor"
            / "Native"
            / "TerunRos2SubscriptionDiagnosticsInspector.cs"
        )
        self.assertEqual(
            "#if UNITY_EDITOR && UNITY2FOXGLOVE_ROS2_FOR_UNITY",
            next(line.strip() for line in inspector.read_text(encoding="utf-8").splitlines() if line.strip().startswith("#if")),
        )

        emitter_root = ROOT / "Packages" / "ros2" / "dev.terun.ros2.native" / "Editor" / "Native" / "Terun"
        for name in ("Ros2CustomDtoMapperEmitter.cs", "Ros2CustomPublishEmitter.cs", "Ros2InputDispatchEmitter.cs"):
            emitter = (emitter_root / name).read_text(encoding="utf-8")
            self.assertIn("UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN", emitter)

    def test_package_workflow_executes_every_r2fu_package_validator(self) -> None:
        """Remote package CI must cover the same six distro and artifact validators."""
        workflow = PACKAGE_WORKFLOW_PATH.read_text(encoding="utf-8")

        for distro in ("humble", "jazzy", "lyrical"):
            for validator in (
                "validate_r2fu_runtime_package",
                "validate_ros2forunity_package",
            ):
                command = (
                    "python3 Scripts/ros2forunity/windows/"
                    f"{distro}/{validator}.py"
                )
                self.assertEqual(1, workflow.count(command), command)

    def test_phase186_workflows_keep_tooling_and_provisioned_live_separate(self) -> None:
        """Hosted CI runs tooling while live certification requires a labeled owner."""

        dotnet_workflow = DOTNET_WORKFLOW_PATH.read_text(encoding="utf-8")
        self.assertIn(
            "run_ci.py --only phase186-bridge-tooling",
            dotnet_workflow,
        )
        live_workflow = PHASE186_WINDOWS_LIVE_WORKFLOW_PATH.read_text(encoding="utf-8")
        self.assertIn("workflow_dispatch:", live_workflow)
        self.assertIn("unity2foxglove-phase186-live", live_workflow)
        self.assertIn("run_ci.py --only ros2-bridge-windows-live", live_workflow)
        self.assertIn("build/phase186/windows-live", live_workflow)
        self.assertNotRegex(live_workflow, r"(?m)^\s+push:")
        self.assertNotRegex(live_workflow, r"(?m)^\s+pull_request:")

    def test_u2r2_native_container_uses_an_immutable_ros_digest(self) -> None:
        """The required native gate must use a reviewed immutable ROS image."""
        workflow = DOTNET_WORKFLOW_PATH.read_text(encoding="utf-8")
        job = re.search(r"(?ms)^  u2r2-native:\n(?P<body>.*?)(?=^  [A-Za-z0-9_-]+:|\Z)", workflow)
        self.assertIsNotNone(job)
        container = re.search(r"(?ms)^    container:\n(?P<body>.*?)(?=^    [A-Za-z0-9_-]+:|\Z)", job.group("body"))
        self.assertIsNotNone(container)
        image = re.search(r"(?m)^      image:\s*(?P<image>[^\s#]+)", container.group("body"))
        self.assertIsNotNone(image)
        self.assertRegex(image.group("image"), r"^ros@sha256:[0-9a-f]{64}$")

__all__ = ['_WorkflowContractTests']

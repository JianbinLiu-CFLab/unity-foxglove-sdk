from .foundation import *
from .foundation import commit_unity_scope_paths, run_unity_gate_step, unity_scope_fixture_files

class _RunCiTestsPart2:
    """Decomposed RunCiTests method group 2."""

    def test_packages_lane_executes_ros2_bridge_sample_regressions_and_drift_gate(self) -> None:
        """The package lane must execute both the sync helper tests and byte drift check."""
        calls: list[list[str]] = []

        def fake_run_parallel(commands: list[tuple[str, list[str]]]) -> dict[str, bool]:
            """Capture package subprocess commands without executing them."""
            calls.extend(command for _label, command in commands)
            return {label: True for label, _command in commands}

        with mock.patch.object(
            self.run_ci,
            "run_parallel",
            side_effect=fake_run_parallel,
        ):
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
            "Scripts.validation.regression_checks.test_ci_safe_baseline",
            "Scripts.validation.regression_checks.test_plan_audit_lib",
            "Scripts.validation.regression_checks.test_lifecycle_ownership",
            "Scripts.validation.regression_checks.test_lifecycle_owner_renames",
            "Scripts.validation.regression_checks.test_performance_evidence",
            "Scripts.validation.regression_checks.test_required_behavior_runs",
            "Scripts.validation.regression_checks.test_source_text_inventory",
            "Scripts.validation.regression_checks.test_source_text_inventory_gate",
            "Scripts.validation.regression_checks.test_source_text_inventory_semantics",
            "Scripts.validation.regression_checks.test_source_text_inventory_migration",
            "Scripts.validation.regression_checks.test_source_text_inventory_csv_migration",
            "Scripts.validation.regression_checks.test_source_text_inventory_review",
            "Scripts.validation.regression_checks.test_source_text_inventory_deduplication",
            "Scripts.validation.regression_checks.test_source_text_inventory_retirement",
            "Scripts.validation.regression_checks.test_source_text_delegate_targets",
            "Scripts.validation.regression_checks.test_source_text_inventory_delegate_ratchet",
            "Scripts.validation.regression_checks.test_source_text_inventory_helper_ratchet",
            "Scripts.validation.regression_checks.test_source_text_inventory_zero_row_blob",
            "Scripts.validation.regression_checks.test_trusted_inventory_artifact_cache",
            "Scripts.architecture.regression_checks.test_structure_guards",
            "Scripts.release.regression_checks.test_regression_inventory",
            "Scripts.release.regression_checks.test_unity_workspace_recovery",
            "Scripts.release.regression_checks.test_rerun_integration_validation",
            "Scripts.release.regression_checks.test_bump_rerun_version",
            "Scripts.release.regression_checks.test_push_evidence",
            "Scripts.release.regression_checks.test_ci_scope",
            "Scripts.release.regression_checks.test_windows_ros2_native",
            "Scripts.native.regression_checks.test_native_sources",
            "Scripts.package.regression_checks.test_validate_local_entrypoints",
            "Scripts.package.regression_checks.test_validate_phase186_package_matrix",
            "Scripts.package.regression_checks.test_compose_unity_manifest",
            "Scripts.package.regression_checks.test_validate_unity_package",
            "Scripts.package.regression_checks.test_validate_rerun_package",
            "Scripts.schema.regression_checks.test_schema_tooling",
            "Scripts.smoke.test_core_smoke_scripts",
            "Scripts.smoke.ros2.regression_checks.test_phase162_lyrical_zenoh_player_smoke",
            "Scripts.smoke.ros2.regression_checks.test_ros2_windows_env",
            "Scripts.smoke.foxrun.regression_checks.test_phase185_foxrun_messagepack_probe",
            "Scripts.smoke.foxrun.regression_checks.test_phase186_bridge_manual",
            "Scripts.validation.conformance.regression_checks.test_phase190_validators",
            "Scripts.validation.conformance.regression_checks.test_phase190_script_documentation",
            "Scripts.validation.conformance.regression_checks.test_run_conformance",
            "Scripts.validation.source_decomposition.regression_checks.test_source_layout",
            "Scripts.validation.source_decomposition.regression_checks.test_u2r2_protocol_limits",
            "Scripts.performance.regression_checks.test_phase188_replay",
            "Scripts.smoke.replay.regression_checks.test_phase188_deterministic_replay_acceptance",
        )
        calls: list[list[str]] = []

        def fake_run_parallel(commands: list[tuple[str, list[str]]]) -> dict[str, bool]:
            """Capture package subprocess commands without executing them."""
            calls.extend(command for _label, command in commands)
            return {label: True for label, _command in commands}

        with mock.patch.object(
            self.run_ci,
            "run_parallel",
            side_effect=fake_run_parallel,
        ):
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
            "analyzer-freshness",
        ):
            self.assertIn(dependency, job_ids)
        for flag in ("--phase179", "--phase181"):
            self.assertIn(
                "FoxgloveSdk.Tests.csproj -p:IncludeRos2ForUnityAdapter=true -- " + flag,
                workflow,
            )
        runtime_job = workflow.split("\n  linux-runtime:\n", 1)[1].split("\n  linux-python-regressions:\n", 1)[0]
        self.assertIn("FoxgloveSdk.Tests.csproj -- --ci-safe-ratchet", runtime_job)
        aggregate = workflow[workflow.index("\n  test:\n", workflow.index("jobs:")) :]
        self.assertIn("if: always()", aggregate)
        for dependency in job_ids:
            if dependency == "test":
                continue
            self.assertIn(f"      - {dependency}\n", aggregate, dependency)
            self.assertIn(f"needs['{dependency}'].result", aggregate, dependency)
            self.assertRegex(aggregate, rf'"{re.escape(dependency)}=\$[A-Z0-9_]+"', dependency)
        self.assertIn("Validation aggregate failed.", aggregate)

    def test_unity_batch_gate_is_present_and_path_aware(self) -> None:
        """Unity changes expose a required, path-aware aggregate gate."""
        workflow = (ROOT / ".github" / "workflows" / "unity-compile.yml").read_text(encoding="utf-8")
        self.assertIn("name: Unity batch compile and path-aware gate", workflow)
        self.assertNotIn("continue-on-error:", workflow)
        self.assertIn("run_unity_batch_compile.py", workflow)
        self.assertIn("  push:\n    branches: [main]", workflow)
        self.assertIn("  pull_request:\n    branches: [main]", workflow)
        self.assertNotIn("pull_request_target", workflow)

        scope = workflow.split("  unity_scope:\n", 1)[1].split("  unity_compile:\n", 1)[0]
        self.assertIn("unity_required: ${{ steps.scope.outputs.unity_required }}", scope)
        steps = parse_workflow_jobs(workflow)["unity_scope"]["steps"]
        evidence = next(step for step in steps if step.get("id") == "evidence")
        classifier = next(step for step in steps if step.get("id") == "scope")
        self.assertIn("--workflow unity-compile.yml --job unity-required", evidence["run"])
        self.assertIn('--emit-verified-base --require-verified-parent --branch "$BRANCH_NAME"', evidence["run"])
        self.assertIn("python3 -I -B Scripts/release/ci_scope.py --lane unity", classifier["run"])
        self.assertIn('--before "$VERIFIED_BASE"', classifier["run"])
        self.assertNotIn("actions/runners", workflow)
        self.assertNotIn("gh api", workflow)
        self.assertEqual(1, workflow.count("GH_TOKEN"))

        aggregate = workflow.split("  unity_required:\n", 1)[1]
        self.assertIn("always()", aggregate)
        self.assertIn("UNITY_GATE_NOT_REQUIRED", aggregate)
        self.assertIn("UNITY_SELF_HOSTED_RUNNER", aggregate)
        self.assertIn("UNITY_GATE_PASS", aggregate)
        self.assertIn("github.event.pull_request.head.repo.full_name", aggregate)
        self.assertNotIn("pull_request_target", workflow)
        self.assertLess(
            aggregate.index('&& [ "$PR_DRAFT" = "true" ]'),
            aggregate.index('if [ "$DISTRO_REQUIRED" = "true" ]'),
        )

    def test_self_hosted_windows_jobs_reuse_one_precheckout_runner_gate(self) -> None:
        """Structurally verify self-hosted jobs, condition parity, and preinstalled .NET gate behavior."""
        sample = textwrap.dedent(
            """\
            jobs:
              scalar_job:
                runs-on: self-hosted
                steps: []
              flow_job:
                runs-on: ["self-hosted", "Windows", "X64"]
                steps: []
              sequence_job:
                runs-on:
                  - self-hosted
                  - Windows
                steps: []
              mapping_job:
                runs-on:
                  group: local
                  labels:
                    - self-hosted
                    - Windows
                steps: []
              hosted_job:
                runs-on: ubuntu-latest
                steps: []
            """
        )
        parsed_sample = parse_workflow_jobs(sample)
        for job_id, expected_self_hosted in (
            ("scalar_job", True),
            ("flow_job", True),
            ("sequence_job", True),
            ("mapping_job", True),
            ("hosted_job", False),
        ):
            self.assertEqual(
                expected_self_hosted,
                is_self_hosted_runs_on(parsed_sample[job_id]["runs_on"]),
                job_id,
            )
        indented_sample = textwrap.dedent(
            """\
            jobs:
                four_space_job:
                    runs-on:
                        - self-hosted
                        - Windows
                    steps:
                        - &require_node24_runner
                            name: Require Node 24
                            run: echo ok
                        - name: Build
                          if: steps.sel.outputs.run == 'true'
                          run: dotnet build Foo.csproj
            """
        )
        parsed_indented = parse_workflow_jobs(indented_sample)
        self.assertTrue(is_self_hosted_runs_on(parsed_indented["four_space_job"]["runs_on"]))
        self.assertEqual("require_node24_runner", parsed_indented["four_space_job"]["steps"][0].get("anchor"))
        self.assertEqual(
            "steps.sel.outputs.run == 'true'",
            parsed_indented["four_space_job"]["steps"][1].get("if"),
        )
        self.assertTrue(dotnet_gate_covers_consumer("", "", require_exact=False))
        self.assertTrue(dotnet_gate_covers_consumer("", "steps.a.outputs.x == 'true'", require_exact=False))
        self.assertFalse(dotnet_gate_covers_consumer("steps.a.outputs.x == 'true'", "", require_exact=False))
        self.assertFalse(
            dotnet_gate_covers_consumer(
                "steps.a.outputs.x == 'true'",
                "steps.a.outputs.y == 'true'",
                require_exact=False,
            )
        )
        self.assertFalse(dotnet_gate_covers_consumer("", "always()", require_exact=False))
        self.assertFalse(
            dotnet_gate_covers_consumer("", "needs.scope.outputs.p == 'true'", require_exact=True)
        )

        discovered_jobs = 0
        dotnet_gate_scripts: dict[str, str] = {}
        workflow_paths = sorted((ROOT / ".github" / "workflows").glob("*.y*ml"))
        for path in workflow_paths:
            workflow = path.read_text(encoding="utf-8")
            parsed_jobs = parse_workflow_jobs(workflow)
            self_hosted_jobs = [
                (job_id, job)
                for job_id, job in parsed_jobs.items()
                if is_self_hosted_runs_on(job["runs_on"])
            ]
            if not self_hosted_jobs:
                continue
            anchor_count = sum(
                1
                for _job_id, job in self_hosted_jobs
                for step in job["steps"]
                if step.get("anchor") == "require_node24_runner"
            )
            if len(self_hosted_jobs) > 1:
                self.assertEqual(1, anchor_count, path.name)
            discovered_jobs += len(self_hosted_jobs)
            for job_id, job in self_hosted_jobs:
                steps = job["steps"]
                self.assertGreater(len(steps), 0, f"{path.name}:{job_id}")
                first_step = steps[0]
                self.assertTrue(
                    first_step.get("anchor") == "require_node24_runner"
                    or first_step.get("alias") == "require_node24_runner"
                    or (len(self_hosted_jobs) == 1 and first_step.get("name") == "Require Node 24-capable Actions runner"),
                    f"{path.name}:{job_id}",
                )
                for step in steps:
                    uses = str(step.get("uses", ""))
                    self.assertFalse(
                        uses.startswith("actions/setup-dotnet"),
                        f"{path.name}:{job_id} must not use {uses}",
                    )
                dotnet_consumer_indices = [
                    idx
                    for idx, step in enumerate(steps)
                    if "run_packaged_typesupport.py" in str(step.get("run", ""))
                    or re.search(
                        r"\bdotnet\s+(?:restore|test|build|run|publish)\b",
                        str(step.get("run", "")),
                    )
                ]
                if not dotnet_consumer_indices:
                    continue
                sdk_indices = [
                    idx
                    for idx, step in enumerate(steps)
                    if step.get("name") == "Require preinstalled .NET 10 SDK"
                ]
                self.assertEqual(1, len(sdk_indices), f"{path.name}:{job_id}")
                sdk_index = sdk_indices[0]
                sdk_step = steps[sdk_index]
                self.assertEqual("pwsh", sdk_step.get("shell"), f"{path.name}:{job_id}")
                sdk_script = str(sdk_step.get("run", ""))
                self.assertIn("Get-Command dotnet", sdk_script, f"{path.name}:{job_id}")
                self.assertIn("dotnet --version", sdk_script, f"{path.name}:{job_id}")
                self.assertIn("dotnet --list-sdks", sdk_script, f"{path.name}:{job_id}")
                self.assertIn("$LASTEXITCODE", sdk_script, f"{path.name}:{job_id}")
                self.assertLess(sdk_index, dotnet_consumer_indices[0], f"{path.name}:{job_id}")
                sdk_if = normalize_workflow_expression(sdk_step.get("if"))
                for consumer_index in dotnet_consumer_indices:
                    consumer_step = steps[consumer_index]
                    consumer_run = str(consumer_step.get("run", ""))
                    consumer_if = normalize_workflow_expression(consumer_step.get("if"))
                    require_exact = "run_packaged_typesupport.py" in consumer_run
                    self.assertTrue(
                        dotnet_gate_covers_consumer(
                            sdk_if,
                            consumer_if,
                            require_exact=require_exact,
                        ),
                        f"{path.name}:{job_id} SDK gate if={sdk_if!r} does not cover consumer if={consumer_if!r}",
                    )
                dotnet_gate_scripts[f"{path.name}:{job_id}"] = sdk_script
        self.assertGreater(discovered_jobs, 0)
        self.assertEqual(
            {
                "windows-ros2-native.yml:windows-ros2-native",
                "unity-compile.yml:unity-tests",
                "unity-compile.yml:unity_distro_compile",
            },
            set(dotnet_gate_scripts),
        )
        unique_scripts = {
            script_text: job_label
            for job_label, script_text in dotnet_gate_scripts.items()
        }
        for script_text, job_label in unique_scripts.items():
            with tempfile.TemporaryDirectory() as temp_dir:
                root = Path(temp_dir)
                valid_dir = root / "valid"
                valid_dir.mkdir()
                valid_shim = write_fake_dotnet_shim(
                    valid_dir,
                    version_output="11.0.100",
                    sdks_output="9.0.321 [C:\\fake\\sdk]\n10.0.405 [C:\\fake\\sdk]\n11.0.100 [C:\\fake\\sdk]",
                )
                ok = run_preinstalled_dotnet_gate(script_text, valid_dir)
                self.assertEqual(0, ok.returncode, f"{job_label}: {ok.stdout}\n{ok.stderr}")
                self.assertIn(f"Using dotnet: {valid_shim}", ok.stdout)
                self.assertIn("Default dotnet SDK version: 11.0.100", ok.stdout)
                self.assertIn("10.0.405", ok.stdout)

                missing_sdk_dir = root / "missing_sdk"
                missing_sdk_dir.mkdir()
                write_fake_dotnet_shim(
                    missing_sdk_dir,
                    version_output="9.0.321",
                    sdks_output="9.0.321 [C:\\fake\\sdk]\n11.0.100 [C:\\fake\\sdk]",
                )
                missing_sdk = run_preinstalled_dotnet_gate(script_text, missing_sdk_dir)
                self.assertNotEqual(0, missing_sdk.returncode, job_label)
                self.assertIn(
                    ".NET 10 SDK is required on the self-hosted runner.",
                    missing_sdk.stdout + missing_sdk.stderr,
                )

                failing_version_dir = root / "failing_version"
                failing_version_dir.mkdir()
                write_fake_dotnet_shim(
                    failing_version_dir,
                    version_output="broken",
                    version_exit=17,
                    sdks_output="10.0.405 [C:\\fake\\sdk]",
                )
                failing_version = run_preinstalled_dotnet_gate(script_text, failing_version_dir)
                self.assertNotEqual(0, failing_version.returncode, job_label)
                self.assertIn(
                    "Failed to query dotnet --version",
                    failing_version.stdout + failing_version.stderr,
                )

                failing_list_dir = root / "failing_list"
                failing_list_dir.mkdir()
                write_fake_dotnet_shim(
                    failing_list_dir,
                    version_output="10.0.405",
                    sdks_output="10.0.405 [C:\\fake\\sdk]",
                    sdks_exit=42,
                )
                failing_list = run_preinstalled_dotnet_gate(script_text, failing_list_dir)
                self.assertNotEqual(0, failing_list.returncode, job_label)
                self.assertIn(
                    "Failed to query dotnet --list-sdks",
                    failing_list.stdout + failing_list.stderr,
                )

                no_dotnet = run_preinstalled_dotnet_gate(script_text, None)
                self.assertNotEqual(0, no_dotnet.returncode, job_label)

    def test_unity_scope_matches_import_sensitive_paths(self) -> None:
        """Run the workflow scope against real Git changes for every path and enrollment case."""
        sdk = "Packages/dev.unity2foxglove.sdk"
        runtime = f"{sdk}/Tests/Runtime"
        bridge_test = "Packages/dev.unity2foxglove.ros2bridge/Tests/Unit/BridgeTests.cs"
        catalog = "Scripts/validation/required_behavior_runs.json"
        edit = "Unity.Tests.EditMode.First"
        edit_second = "Unity.Tests.EditMode.Second"
        play = "Unity.Tests.PlayMode.First"
        play_second = "Unity.Tests.PlayMode.Second"
        sdk_test = "Unity.Tests.Sdk.First"
        sdk_second = "Unity.Tests.Sdk.Second"

        def registrations(editmode: list[str], playmode: list[str], sdk_xunit: list[str]) -> str:
            """Serialize a fixture catalog with the three relevant lane arrays."""
            return json.dumps({
                "unity-editmode": editmode, "unity-playmode": playmode, "sdk-xunit": sdk_xunit,
            })

        original_catalog = registrations([edit, edit_second], [play, play_second], [sdk_test, sdk_second])
        scripts = unity_scope_fixture_files()
        unity_workflow = ".github/workflows/unity-compile.yml"
        workflow = (ROOT / unity_workflow).read_text(encoding="utf-8")
        scripts[unity_workflow] = workflow
        project = f"{runtime}/FoxgloveSdk.Tests.csproj"
        batch_changes = {f"{runtime}/Retired.cs": None, f"{runtime}/Retired.cs.meta": None,
                         f"{runtime}/Existing.cs": "updated"}
        skip = {
            "unity_required": "false",
            "distro_compile": "false",
            "packaged_typesupport": "false",
            "rerun_integration": "false",
            "rerun_modes": "",
            "rerun_il2cpp": "none",
        }
        unity = {**skip, "unity_required": "true"}
        both = {"rerun_integration": "true", "rerun_modes": "foxglove-only,rerun-only"}
        rerun = {**skip, "rerun_integration": "true", "rerun_modes": "rerun-only"}
        rerun_player = {**rerun, "rerun_il2cpp": "all"}
        foxglove_player = {**unity, "rerun_integration": "true", "rerun_modes": "foxglove-only", "rerun_il2cpp": "all"}
        both_players = {**both, "rerun_il2cpp": "all"}
        packaged = {**unity, "packaged_typesupport": "true"}
        full_unity = {**packaged, "distro_compile": "true"}
        full_editor = {**full_unity, **both}
        full_matrix = {**full_editor, "rerun_il2cpp": "all"}
        cases = [
            ("batch 9", batch_changes, skip),
            ("SDK added Runtime test", {f"{runtime}/New.cs": "new"}, unity),
            ("SDK added Unit test", {f"{sdk}/Tests/Unit/New.cs": "new"}, unity),
            ("SDK modified meta", {f"{runtime}/Retired.cs.meta": "changed"}, unity),
            ("bridge modified test", {bridge_test: "updated"}, unity),
            ("SDK test and runtime", {**batch_changes, f"{sdk}/Runtime/Production.cs": "new"}, unity),
            ("SDK test rename", {f"{runtime}/Retired.cs": None, f"{runtime}/Renamed.cs": "old"}, unity),
            ("SDK modified project", {project: "updated"}, skip),
            ("SDK modified project meta", {f"{project}.meta": "updated"}, unity),
            ("SDK deleted project", {project: None}, unity),
            ("SDK modified Unit test", {f"{sdk}/Tests/Unit/Existing.cs": "updated"}, skip),
            ("EditMode enrollment", {catalog: registrations([edit, edit_second, "Unity.Tests.EditMode.Third"], [play, play_second], [sdk_test, sdk_second])}, unity),
            ("EditMode removal", {catalog: registrations([edit], [play, play_second], [sdk_test, sdk_second])}, unity),
            ("PlayMode removal", {catalog: registrations([edit, edit_second], [play], [sdk_test, sdk_second])}, unity),
            ("SDK enrollment only", {catalog: registrations([edit, edit_second], [play, play_second], [sdk_test])}, skip),
            ("empty lane list", {catalog: registrations([], [play], [sdk_test])}, None),
            ("catalog formatting only", {catalog: json.dumps(json.loads(original_catalog), indent=2)}, skip),
            ("unreadable catalog", {catalog: "{"}, None),
            ("Unity workflow", {unity_workflow: workflow.replace("name: Unity batch compile and path-aware gate", "name: Unity CI", 1)}, full_editor),
            ("Unity scope script", {"Scripts/release/ci_scope.py": scripts["Scripts/release/ci_scope.py"] + "\n"}, full_editor),
            ("Push evidence script", {"Scripts/release/push_evidence.py": "new"}, full_editor),
        ]
        cases.extend((path, {path: "new"}, unity) for path in (
            f"{sdk}/Editor/Foo.cs",
            "Unity2Foxglove/Assets/Foo.cs",
            "Unity2Foxglove/Packages/manifest.json",
            "Unity2Foxglove/Packages/packages-lock.json",
            f"{sdk}/Foo.asmdef",
            f"{sdk}/Foo.asmref",
            f"{sdk}/Runtime/Foo.cs.meta",
        ))
        for distro, expected in (("humble", full_unity), ("lyrical", full_unity), ("jazzy", packaged)):
            path = f"Packages/dev.unity2foxglove.foxrun.ros2.interfaces.typesupport.{distro}.win64/Runtime/Foo.cs"
            cases.append((path, {path: "new"}, expected))
        for path in (
            "Packages/dev.unity2foxglove.rerun/Tests/Runtime/Unity.RerunSDK.Core.Tests/TransportTests.cs",
            "Packages/dev.unity2foxglove.rerun/Editor/RerunManagerEditor.cs",
        ):
            cases.append((path, {path: "new"}, rerun))
        for path in (
            "Packages/dev.unity2foxglove.rerun/Runtime/Core/RerunRuntime.cs",
            "Packages/dev.unity2foxglove.rerun/Runtime/Unity.RerunSDK.asmdef",
            "Packages/dev.unity2foxglove.rerun/package.json",
        ):
            cases.append((path, {path: "new"}, rerun_player))
        for path in (
            f"{sdk}/Plugins/Google.Protobuf.dll",
            f"{sdk}/package.json",
            f"{sdk}/Runtime/Unity.FoxgloveSDK.asmdef",
            f"{sdk}/Plugins/Google.Protobuf/Google.Protobuf.dll",
            f"{sdk}/Runtime/Plugins/compression/K4os.Compression.LZ4.dll",
        ):
            cases.append((path, {path: "new"}, foxglove_player))
        for path in (
            f"{sdk}/Runtime/Components/FoxRun/Transport/FoxRunTransportContracts.cs",
            f"{sdk}/Runtime/Components/Manager/FoxRunTransportCoordinator.cs",
            f"{sdk}/Runtime/Components/Manager/FoxgloveManager.FoxRunPublishing.cs",
        ):
            cases.append((path, {path: "new"}, unity))
        for path in (
            "Scripts/release/run_rerun_integration_validation.py",
            "Scripts/release/rerun_integration/checks.py",
        ):
            cases.append((path, {path: "new"}, {**skip, **both_players}))
        for path in (
            "Unity2Foxglove/ProjectSettings/ProjectSettings.asset",
            "Unity2Foxglove/ProjectSettings/ProjectVersion.txt",
        ):
            cases.append((path, {path: "new"}, {**unity, **both_players}))
        cases.append(("both products", {
            "Packages/dev.unity2foxglove.rerun/Tests/Runtime/New.cs": "new",
            f"{sdk}/Plugins/Google.Protobuf/Google.Protobuf.dll": "new",
        }, {**unity, **both_players}))
        cases.extend((path, {path: "new"}, skip) for path in (
            "README.md", "Scripts/release/run_ci.py", ".github/workflows/test.yml",
            "Packages/dev.unity2foxglove.rerun/README.md",
            "Packages/dev.unity2foxglove.rerun/Documentation~/zh/00_Prerequisites.md",
        ))
        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp) / "repo"
            subprocess.run(["git", "init", "-q", str(repo)], check=True)
            base = commit_unity_scope_paths(repo, {
                **scripts,
                f"{runtime}/Retired.cs": "old", f"{runtime}/Retired.cs.meta": "meta",
                f"{runtime}/Existing.cs": "old", f"{sdk}/Tests/Unit/Existing.cs": "old",
                bridge_test: "old", project: "old", f"{project}.meta": "meta",
                catalog: original_catalog,
            })
            output = Path(temp) / "outputs.txt"
            for name, changes, expected in cases:
                with self.subTest(case=name):
                    subprocess.run(["git", "switch", "--detach", "-q", base], cwd=repo, check=True)
                    head = commit_unity_scope_paths(repo, changes)
                    output.write_text("", encoding="utf-8")
                    result = run_unity_gate_step(
                        repo, "unity_scope", EVENT_NAME="pull_request", BASE_SHA=base,
                        HEAD_SHA=head, GITHUB_OUTPUT=str(output),
                    )
                    if expected is None:
                        self.assertNotEqual(0, result.returncode)
                        self.assertEqual("", output.read_text(encoding="utf-8"))
                        continue
                    self.assertEqual(0, result.returncode, result.stderr)
                    outputs = dict(line.split("=", 1) for line in output.read_text(encoding="utf-8").splitlines())
                    self.assertEqual(expected, {key: outputs[key] for key in expected})
                    if name == "batch 9":
                        aggregate = run_unity_gate_step(
                            repo, "unity_required", EVENT_NAME="pull_request", SCOPE_RESULT="success",
                            UNITY_REQUIRED=outputs["unity_required"], DISTRO_REQUIRED=outputs["distro_compile"],
                            RERUN_REQUIRED=outputs["rerun_integration"],
                            UNITY_RESULT="skipped", TEST_RESULT="skipped",
                            DISTRO_RESULT="skipped", RERUN_RESULT="skipped",
                        )
                        self.assertEqual(0, aggregate.returncode, aggregate.stderr)
                        self.assertEqual("UNITY_GATE_NOT_REQUIRED", aggregate.stdout.strip())

            subprocess.run(["git", "switch", "--detach", "-q", base], cwd=repo, check=True)
            commit_unity_scope_paths(repo, {catalog: registrations([edit], [play, "Unity.Tests.PlayMode.Second"], [sdk_test])})
            readme = commit_unity_scope_paths(repo, {"README.md": "new"})
            plugin = commit_unity_scope_paths(repo, {f"{sdk}/Plugins/Google.Protobuf/Google.Protobuf.dll": "new"})
            events = [
                ("push", readme, base, {}, unity),
                ("push", readme, base, {"PUSH_COVERED": "false"}, unity),
                ("push", readme, base, {"PUSH_COVERED": "true"}, skip),
                ("push", readme, "", {}, full_matrix),
                ("schedule", readme, "", {}, full_matrix),
                ("workflow_dispatch", readme, "", {"DISTRO_INPUT": "both", "RERUN_INPUT": "il2cpp"}, full_matrix),
            ]
            for head in (readme, plugin):
                events.extend((
                    ("workflow_dispatch", head, "", {}, full_unity),
                    ("workflow_dispatch", head, "", {"RERUN_INPUT": "skip"}, full_unity),
                    ("workflow_dispatch", head, "", {"RERUN_INPUT": "editor"}, full_editor),
                    ("workflow_dispatch", head, "", {"RERUN_INPUT": "il2cpp"}, full_matrix),
                ))
            for event, head, before, extra, expected in events:
                with self.subTest(event=event, plugin=head == plugin, before=before, extra=extra):
                    output.write_text("", encoding="utf-8")
                    inputs = {"DISTRO_INPUT": "humble"} | extra
                    result = run_unity_gate_step(
                        repo, "unity_scope", EVENT_NAME=event, VERIFIED_BASE=before,
                        HEAD_SHA=head, GITHUB_OUTPUT=str(output), **inputs,
                    )
                    self.assertEqual(0, result.returncode, result.stderr)
                    outputs = dict(line.split("=", 1) for line in output.read_text(encoding="utf-8").splitlines())
                    self.assertEqual(expected, {key: outputs[key] for key in expected})
                    if event in {"workflow_dispatch", "schedule"}:
                        self.assertEqual("true", outputs["graphics_required"])
                        legs = ["humble", "lyrical"] if event == "schedule" or inputs["DISTRO_INPUT"] == "both" else ["humble"]
                        self.assertEqual(legs, json.loads(outputs["distro_matrix"]))

    def test_unity_scope_consumes_all_changed_paths_before_matching(self) -> None:
        """A large changed-path list must not abort on a short-circuiting grep pipe."""
        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp) / "repo"
            subprocess.run(["git", "init", "-q", str(repo)], check=True)
            base = commit_unity_scope_paths(repo, {"README.md": "base", **unity_scope_fixture_files()})
            changes = {f"docs/generated-release-notes-{index}.md": "new" for index in range(2000)}
            changes["Packages/dev.unity2foxglove.sdk/Runtime/Foo.cs"] = "new"
            head = commit_unity_scope_paths(repo, changes)
            output = Path(temp) / "outputs.txt"
            result = run_unity_gate_step(
                repo, "unity_scope", EVENT_NAME="pull_request", BASE_SHA=base,
                HEAD_SHA=head, GITHUB_OUTPUT=str(output),
            )
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertIn("unity_required=true", output.read_text(encoding="utf-8").splitlines())

    def test_unity_required_gate_fails_closed_when_scope_needs_runner(self) -> None:
        """Execute the aggregate step for Draft, failed scope, disabled and complete runs."""
        workflow = (ROOT / ".github" / "workflows" / "unity-compile.yml").read_text(encoding="utf-8")
        jobs = parse_workflow_jobs(workflow)
        for job in ("unity_compile", "unity-tests", "unity_distro_compile", "unity_rerun_integration"):
            condition = normalize_workflow_expression(jobs[job]["if"])
            self.assertIn("github.event.pull_request.draft != true", condition)
            self.assertIn("vars.UNITY_SELF_HOSTED_RUNNER == 'enabled'", condition)
            self.assertIn("github.actor == github.repository_owner", condition)
            self.assertIn("github.event.pull_request.head.repo.full_name == github.repository", condition)
        healthy = dict.fromkeys(("SCOPE_RESULT", "UNITY_RESULT", "TEST_RESULT", "DISTRO_RESULT", "RERUN_RESULT"), "success") | {
            "EVENT_NAME": "pull_request", "PR_DRAFT": "false", "RUNNER_ENABLED": "enabled",
            "HEAD_REPOSITORY": "o/r", "BASE_REPOSITORY": "o/r", "GITHUB_ACTOR": "o", "REPOSITORY_OWNER": "o",
            "UNITY_REQUIRED": "true", "DISTRO_REQUIRED": "true", "RERUN_REQUIRED": "true", "GRAPHICS_REQUIRED": "true",
        }
        no_work = dict.fromkeys(("UNITY_REQUIRED", "DISTRO_REQUIRED", "RERUN_REQUIRED", "GRAPHICS_REQUIRED"), "false")
        rerun_only = no_work | dict.fromkeys(("UNITY_RESULT", "TEST_RESULT", "DISTRO_RESULT"), "skipped") | {"RERUN_REQUIRED": "true"}
        deferred = "Draft pull request: Unity self-hosted gate deferred until ready_for_review"
        cases = [
            ("Ready", {}, 0, "UNITY_GATE_PASS"),
            ("Draft without scope", no_work | {"PR_DRAFT": "true", "RUNNER_ENABLED": "disabled"}, 0, "UNITY_GATE_NOT_REQUIRED"),
            ("failed scope", no_work | {"SCOPE_RESULT": "failure"}, 1, "scope detection failed"),
            ("disabled runner", {"EVENT_NAME": "push", "RUNNER_ENABLED": "disabled"}, 1, "UNITY_SELF_HOSTED_RUNNER is not enabled"),
            ("missing distro", {"DISTRO_RESULT": "skipped"}, 1, "unity-distro-compile result: skipped"),
            ("fork", {"HEAD_REPOSITORY": "fork/r"}, 1, "self-hosted execution is blocked"),
            ("Rerun only", rerun_only, 0, "UNITY_GATE_PASS"),
            ("Rerun only failed", rerun_only | {"RERUN_RESULT": "failure"}, 1, "unity-rerun-integration result: failure"),
        ]
        for flag in no_work:
            cases.append((flag, no_work | {flag: ""}, 1, "missing or invalid required flag"))
        for flag in ("UNITY_REQUIRED", "DISTRO_REQUIRED", "RERUN_REQUIRED"):
            cases.append((flag, no_work | {flag: "true", "PR_DRAFT": "true", "DISTRO_RESULT": "skipped",
                                          "RERUN_RESULT": "skipped", "UNITY_RESULT": "skipped"}, 1, deferred))
        for label, overrides, status, message in cases:
            with self.subTest(case=label, outcome=message):
                result = run_unity_gate_step(ROOT, "unity_required", **(healthy | overrides))
                self.assertEqual(status, result.returncode, result.stdout + result.stderr)
                self.assertIn(message, result.stdout)

    def test_unity_batch_gate_runs_only_on_an_enabled_trusted_runner(self) -> None:
        """Schedule the self-hosted job only when enabled, and never run fork pull requests on it."""
        workflow = (ROOT / ".github" / "workflows" / "unity-compile.yml").read_text(encoding="utf-8")
        job = workflow.split("  unity_compile:\n", 1)[1].split("    steps:\n", 1)[0]
        self.assertIn("vars.UNITY_SELF_HOSTED_RUNNER == 'enabled'", job)
        self.assertNotIn("needs.unity_scope.outputs.runner_available", job)
        self.assertNotIn("pull_request_target", job)
        self.assertIn("github.event_name != 'pull_request'", job)
        self.assertIn("github.event.pull_request.head.repo.full_name == github.repository", job)
        self.assertLess(job.index("if:"), job.index("runs-on:"))

    def test_unity_scope_uses_pull_request_workflow_with_fork_guard(self) -> None:
        """Fork pull requests stay on the ordinary workflow and cannot use the self-hosted runner."""
        workflow = UNITY_COMPILE_WORKFLOW_PATH.read_text(encoding="utf-8")
        self.assertNotIn("pull_request_target", workflow)
        self.assertIn("github.event.pull_request.head.repo.full_name", workflow)
        self.assertIn("github.event_name == 'pull_request'", workflow)
        self.assertNotIn("Checkout pull request head for read-only scope detection", workflow)
        self.assertNotIn("Fetch trusted pull request base", workflow)

    def test_unity_batch_gate_enables_git_long_paths_before_checkout(self) -> None:
        """The runner checkout must support the repository's longest tracked paths on Windows."""
        workflow = (ROOT / ".github" / "workflows" / "unity-compile.yml").read_text(encoding="utf-8")
        steps = workflow.split("  unity_compile:\n", 1)[1].split("  unity_required:\n", 1)[0]
        self.assertIn("git config --global core.longpaths true", steps)
        self.assertIn("GIT_CONFIG_GLOBAL=", steps)
        self.assertLess(
            steps.index("core.longpaths true"),
            steps.index("uses: actions/checkout@"),
        )

    def test_unity_runner_bootstraps_powershell_path_before_pwsh_steps(self) -> None:
        """The runner must expose the MSI PowerShell executable before shell resolution."""
        workflow = UNITY_COMPILE_WORKFLOW_PATH.read_text(encoding="utf-8")
        steps = workflow.split("  unity_compile:\n", 1)[1].split("  unity_required:\n", 1)[0]
        bootstrap = steps.split("      - name: Enable Git long-path support", 1)[0]
        self.assertIn("shell: cmd", bootstrap)
        self.assertIn(r"POWERSHELL7=C:\Program Files\PowerShell\7", bootstrap)
        self.assertIn(r"%POWERSHELL7%\pwsh.exe", bootstrap)
        self.assertIn("%GITHUB_PATH%", bootstrap)
        self.assertIn("where pwsh", bootstrap)
        self.assertLess(bootstrap.index("shell: cmd"), steps.index("shell: pwsh"))

    def test_unity_workflow_preserves_library_and_separates_manual_runs(self) -> None:
        """Clean Unity runner inputs and prevent push runs from cancelling dispatch runs."""
        workflow = UNITY_COMPILE_WORKFLOW_PATH.read_text(encoding="utf-8")
        compile_job = workflow.split("  unity_compile:\n", 1)[1].split("  unity_required:\n", 1)[0]
        self.assertIn("clean: false", compile_job)
        self.assertIn("git clean -ffdx -e 'Unity2Foxglove/Library/' -e 'Unity2Foxglove/Library-*/'", compile_job)
        self.assertNotIn("Library*/'", compile_job)
        self.assertIn("--timeout-seconds 3600", compile_job)
        self.assertIn("github.event.pull_request.number || (github.event_name == 'push' && github.ref || github.sha)", workflow)
        self.assertIn("cancel-in-progress: ${{ github.event_name != 'workflow_dispatch' }}", workflow)

    def test_unity_rerun_integration_job_is_path_gated_and_required_when_triggered(self) -> None:
        """Each product's Unity integration must run on self-hosted CI only when that product changed."""
        workflow = UNITY_COMPILE_WORKFLOW_PATH.read_text(encoding="utf-8")
        job = workflow.split("  unity_rerun_integration:\n", 1)[1].split("  unity_required:\n", 1)[0]
        self.assertIn("needs.unity_scope.outputs.rerun_integration == 'true'", job)
        self.assertIn("vars.UNITY_SELF_HOSTED_RUNNER == 'enabled'", job)
        self.assertIn("Scripts/release/run_rerun_integration_validation.py", job)
        self.assertIn("--output build/226b/rerun-integration", job)
        self.assertIn("clean: false", job)
        self.assertIn("git clean -ffdx -e 'Unity2Foxglove/Library/' -e 'Unity2Foxglove/Library-*/'", job)
        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp) / "repo"
            subprocess.run(["git", "init", "-q", str(repo)], check=True)
            failed = run_unity_gate_step(
                repo, "unity_required", EVENT_NAME="pull_request", SCOPE_RESULT="success",
                UNITY_REQUIRED="true", DISTRO_REQUIRED="false", RERUN_REQUIRED="true",
                RUNNER_ENABLED="enabled", HEAD_REPOSITORY="o/r", BASE_REPOSITORY="o/r",
                GITHUB_ACTOR="o", REPOSITORY_OWNER="o",
                UNITY_RESULT="success", TEST_RESULT="success",
                DISTRO_RESULT="skipped", RERUN_RESULT="failure",
            )
            self.assertNotEqual(0, failed.returncode)
            self.assertIn("unity-rerun-integration result: failure", failed.stdout)

    def test_phase186_live_workflow_preserves_library_and_bootstraps_powershell(self) -> None:
        """The live certification lane must reuse the Unity cache and resolve PowerShell 7."""
        workflow = PHASE186_WINDOWS_LIVE_WORKFLOW_PATH.read_text(encoding="utf-8")
        self.assertIn(r"POWERSHELL7=C:\Program Files\PowerShell\7", workflow)
        self.assertIn("where pwsh", workflow)
        self.assertIn("clean: false", workflow)
        self.assertIn("git clean -ffdx -e Unity2Foxglove/Library/", workflow)
        self.assertLess(workflow.index("Bootstrap PowerShell 7"), workflow.index("uses: actions/checkout@"))

    def test_unity_scope_disables_rename_detection(self) -> None:
        """Renames must report both paths so moving compiled code cannot bypass the gate."""
        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp) / "repo"
            subprocess.run(["git", "init", "-q", str(repo)], check=True)
            runtime = "Packages/dev.unity2foxglove.sdk/Runtime/UnityPart.cs"
            base = commit_unity_scope_paths(repo, {runtime: "class UnityPart {}", **unity_scope_fixture_files()})
            head = commit_unity_scope_paths(repo, {runtime: None, "Docs/UnityPart.txt": "class UnityPart {}"})
            output = Path(temp) / "outputs.txt"
            result = run_unity_gate_step(repo, "unity_scope", EVENT_NAME="pull_request", BASE_SHA=base,
                                         HEAD_SHA=head, GITHUB_OUTPUT=str(output))
            self.assertEqual(0, result.returncode, result.stderr)
            self.assertIn("unity_required=true", output.read_text(encoding="utf-8").splitlines())

    def test_unity_project_bootstraps_r2fu_symbol_before_first_compile(self) -> None:
        """The Windows editor must see the optional R2FU assembly on its first import."""
        project_settings = (ROOT / "Unity2Foxglove" / "ProjectSettings" / "ProjectSettings.asset").read_text(
            encoding="utf-8"
        )
        self.assertRegex(
            project_settings,
            r"(?m)^\s*Standalone:.*\bUNITY2FOXGLOVE_ROS2_FOR_UNITY\b",
        )
        asmdef_paths = (
            ROOT
            / "Packages"
            / "dev.unity2foxglove.ros2forunity"
            / "Runtime"
            / "Native"
            / "Unity2Foxglove.Ros2ForUnity.Native.asmdef",
            ROOT
            / "Packages"
            / "dev.unity2foxglove.ros2forunity"
            / "Editor"
            / "Native"
            / "Unity2Foxglove.Ros2ForUnity.Native.Editor.asmdef",
        )
        for index, asmdef_path in enumerate(asmdef_paths):
            asmdef = json.loads(asmdef_path.read_text(encoding="utf-8"))
            self.assertIn("UNITY2FOXGLOVE_ROS2_FOR_UNITY", asmdef.get("defineConstraints", []))
            expected_platform_constraint = "UNITY_EDITOR_WIN" if index else "UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN"
            self.assertIn(expected_platform_constraint, asmdef.get("defineConstraints", []))

    def test_native_source_guards_defer_platform_authority_to_asmdefs(self) -> None:
        """Package native sources must not disappear when Unity compiles the Windows Editor assembly."""
        native_root = ROOT / "Packages" / "dev.unity2foxglove.ros2forunity" / "Runtime" / "Native"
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
            / "dev.unity2foxglove.ros2forunity"
            / "Editor"
            / "Native"
            / "FoxRunRos2SubscriptionDiagnosticsInspector.cs"
        )
        self.assertEqual(
            "#if UNITY_EDITOR && UNITY2FOXGLOVE_ROS2_FOR_UNITY",
            next(line.strip() for line in inspector.read_text(encoding="utf-8").splitlines() if line.strip().startswith("#if")),
        )

        emitter_root = ROOT / "Packages" / "dev.unity2foxglove.ros2forunity" / "Editor" / "Native" / "FoxRun"
        for name in ("Ros2CustomDtoMapperEmitter.cs", "Ros2CustomPublishEmitter.cs", "Ros2InputDispatchEmitter.cs"):
            emitter = (emitter_root / name).read_text(encoding="utf-8")
            self.assertIn("UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN", emitter)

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

__all__ = ["_RunCiTestsPart2"]

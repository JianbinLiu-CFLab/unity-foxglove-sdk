from .foundation import *
from .foundation import run_unity_gate_step

class _UnityRunnerGateTests:
    """Self-hosted Unity runner gate and workflow bootstrap regression checks."""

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
                "unity-compile.yml:unity_compile",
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
            / "ros2"
            / "dev.terun.ros2.native"
            / "Runtime"
            / "Native"
            / "Unity2Foxglove.Ros2ForUnity.Native.asmdef",
            ROOT
            / "Packages"
            / "ros2"
            / "dev.terun.ros2.native"
            / "Editor"
            / "Native"
            / "Unity2Foxglove.Ros2ForUnity.Native.Editor.asmdef",
        )
        for index, asmdef_path in enumerate(asmdef_paths):
            asmdef = json.loads(asmdef_path.read_text(encoding="utf-8"))
            self.assertIn("UNITY2FOXGLOVE_ROS2_FOR_UNITY", asmdef.get("defineConstraints", []))
            expected_platform_constraint = "UNITY_EDITOR_WIN" if index else "UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN"
            self.assertIn(expected_platform_constraint, asmdef.get("defineConstraints", []))

    def test_unity_workflows_pin_explicit_editor_path_for_gate_scripts(self) -> None:
        """CI workflows must pass an explicit pinned --unity path so ambient env vars cannot drift the Editor."""
        gate = load_module("unity_batch_compile_workflow_pin_check", UNITY_BATCH_COMPILE_PATH)
        expected_flag = f'--unity "{gate.WINDOWS_DEFAULT_UNITY}"'
        workflow_paths = (
            UNITY_COMPILE_WORKFLOW_PATH,
            ROOT / ".github" / "workflows" / "package-topology-unity.yml",
        )
        invocations = 0
        for workflow_path in workflow_paths:
            jobs = parse_workflow_jobs(workflow_path.read_text(encoding="utf-8"))
            for job_id, job in jobs.items():
                for step in job["steps"]:
                    run_text = str(step.get("run", ""))
                    for match in re.finditer(
                        r"python\s+-B\s+Scripts/release/run_unity_(?:batch_compile|tests)\.py[^\n]*(?:\n\s+--[^\n]*)*",
                        run_text,
                    ):
                        invocations += 1
                        snippet = match.group(0)
                        self.assertIn(
                            expected_flag,
                            snippet,
                            f"{workflow_path.name}:{job_id} missing pinned {expected_flag} in: {snippet}",
                        )
        self.assertEqual(11, invocations)

__all__ = ['_UnityRunnerGateTests']

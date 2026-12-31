from .foundation import *
from .foundation import commit_unity_scope_paths, run_unity_gate_step, unity_scope_fixture_files

class _UnityScopeGateTests:
    """Path-aware Unity CI scope matching regression checks."""

    def test_unity_scope_matches_import_sensitive_paths(self) -> None:
        """Run the workflow scope against real Git changes for every path and enrollment case."""
        sdk = "Packages/backends/dev.terun.foxglove"
        runtime = f"{sdk}/Tests/Runtime"
        unit = f"{sdk}/Tests/Unit"
        bridge_test = "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/BridgeTests.cs"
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
        batch_changes = {f"{unit}/Retired.cs": None, f"{unit}/Retired.cs.meta": None, f"{unit}/Existing.cs": "updated"}
        runtime_changes = {f"{runtime}/Retired.cs": None, f"{runtime}/Retired.cs.meta": None, f"{runtime}/Existing.cs": "updated"}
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
            ("SDK retired Runtime test", runtime_changes, unity),
            ("SDK added Runtime test", {f"{runtime}/New.cs": "new"}, unity),
            ("SDK added Unit test", {f"{sdk}/Tests/Unit/New.cs": "new"}, skip),
            ("SDK added test meta", {f"{sdk}/Tests/Unit/New.cs.meta": "meta"}, skip),
            ("SDK added folder meta", {f"{sdk}/Tests/Unit/NewFolder.meta": "meta"}, unity),
            ("SDK added test asmdef", {f"{sdk}/Tests/Unit/New.asmdef": "{}"}, unity),
            ("SDK added test asmref", {f"{sdk}/Tests/Unit/New.asmref": "{}"}, unity),
            ("SDK modified meta", {f"{runtime}/Retired.cs.meta": "changed"}, unity),
            ("bridge added test", {"Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/NewBridgeTests.cs": "new"}, unity),
            ("bridge modified test", {bridge_test: "updated"}, unity),
            ("SDK test and runtime", {**batch_changes, f"{sdk}/Runtime/Production.cs": "new"}, unity),
            ("SDK test rename", {f"{runtime}/Retired.cs": None, f"{runtime}/Renamed.cs": "old"}, unity),
            ("SDK modified project", {project: "updated"}, unity),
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
            path = f"Packages/ros2/runtimes/dev.terun.ros2.interfaces.{distro}.win64/Runtime/Foo.cs"
            cases.append((path, {path: "new"}, expected))
        for path in (
            "Packages/backends/dev.terun.rerun/Tests/Runtime/Unity.RerunSDK.Core.Tests/TransportTests.cs",
            "Packages/backends/dev.terun.rerun/Editor/RerunManagerEditor.cs",
        ):
            cases.append((path, {path: "new"}, rerun))
        for path in (
            "Packages/backends/dev.terun.rerun/Runtime/Core/RerunRuntime.cs",
            "Packages/backends/dev.terun.rerun/Runtime/Unity.RerunSDK.asmdef",
            "Packages/backends/dev.terun.rerun/package.json",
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
            f"{sdk}/Runtime/Components/Terun/Transport/TerunTransportContracts.cs",
            f"{sdk}/Runtime/Components/Manager/TerunTransportCoordinator.cs",
            f"{sdk}/Runtime/Components/Manager/FoxgloveManager.TerunPublishing.cs",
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
            "Packages/backends/dev.terun.rerun/Tests/Runtime/New.cs": "new",
            f"{sdk}/Plugins/Google.Protobuf/Google.Protobuf.dll": "new",
        }, {**unity, **both_players}))
        cases.extend((path, {path: "new"}, skip) for path in (
            "README.md", "Scripts/release/run_ci.py", ".github/workflows/test.yml",
            "Packages/backends/dev.terun.rerun/README.md",
            "Packages/backends/dev.terun.rerun/Documentation~/zh/00_Prerequisites.md",
        ))
        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp) / "repo"
            subprocess.run(["git", "init", "-q", str(repo)], check=True)
            base = commit_unity_scope_paths(repo, {
                **scripts,
                f"{runtime}/Retired.cs": "old", f"{runtime}/Retired.cs.meta": "meta", f"{runtime}/Existing.cs": "old",
                f"{unit}/Retired.cs": "old", f"{unit}/Retired.cs.meta": "meta", f"{unit}/Existing.cs": "old",
                bridge_test: "old", project: "old", f"{project}.meta": "meta", catalog: original_catalog,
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
            changes["Packages/backends/dev.terun.foxglove/Runtime/Foo.cs"] = "new"
            head = commit_unity_scope_paths(repo, changes)
            output = Path(temp) / "outputs.txt"
            result = run_unity_gate_step(
                repo, "unity_scope", EVENT_NAME="pull_request", BASE_SHA=base,
                HEAD_SHA=head, GITHUB_OUTPUT=str(output),
            )
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertIn("unity_required=true", output.read_text(encoding="utf-8").splitlines())

    def test_unity_scope_uses_pull_request_workflow_with_fork_guard(self) -> None:
        """Fork pull requests stay on the ordinary workflow and cannot use the self-hosted runner."""
        workflow = UNITY_COMPILE_WORKFLOW_PATH.read_text(encoding="utf-8")
        self.assertNotIn("pull_request_target", workflow)
        self.assertIn("github.event.pull_request.head.repo.full_name", workflow)
        self.assertIn("github.event_name == 'pull_request'", workflow)
        self.assertNotIn("Checkout pull request head for read-only scope detection", workflow)
        self.assertNotIn("Fetch trusted pull request base", workflow)

    def test_unity_required_accepts_inline_tests_only_when_compile_job_succeeded(self) -> None:
        """Inline Unity test completion satisfies unity-required only alongside a green unity-compile."""
        for label, inline, unity_result, test_result, expect_ok in (
            ("inline pass", "true", "success", "skipped", True),
            ("inline compile failed", "true", "failure", "skipped", False),
            ("not inline with skipped tests", "false", "success", "skipped", False),
            ("empty inline with skipped tests", "", "success", "skipped", False),
            ("separate pass", "false", "success", "success", True),
        ):
            with self.subTest(label=label):
                res = run_unity_gate_step(
                    ROOT, "unity_required", EVENT_NAME="pull_request", SCOPE_RESULT="success",
                    PR_DRAFT="false", HEAD_REPOSITORY="o/r", BASE_REPOSITORY="o/r",
                    GITHUB_ACTOR="owner", REPOSITORY_OWNER="owner", RUNNER_ENABLED="enabled",
                    UNITY_REQUIRED="true", GRAPHICS_REQUIRED="false",
                    DISTRO_REQUIRED="false", RERUN_REQUIRED="false",
                    UNITY_RESULT=unity_result, TEST_RESULT=test_result, TEST_INLINE=inline,
                    DISTRO_RESULT="skipped", RERUN_RESULT="skipped",
                )
                if expect_ok:
                    self.assertEqual(0, res.returncode, res.stderr)
                    self.assertEqual("UNITY_GATE_PASS", res.stdout.strip())
                else:
                    self.assertNotEqual(0, res.returncode)

    def test_unity_scope_disables_rename_detection(self) -> None:
        """Renames must report both paths so moving compiled code cannot bypass the gate."""
        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp) / "repo"
            subprocess.run(["git", "init", "-q", str(repo)], check=True)
            runtime = "Packages/backends/dev.terun.foxglove/Runtime/UnityPart.cs"
            base = commit_unity_scope_paths(repo, {runtime: "class UnityPart {}", **unity_scope_fixture_files()})
            head = commit_unity_scope_paths(repo, {runtime: None, "Docs/UnityPart.txt": "class UnityPart {}"})
            output = Path(temp) / "outputs.txt"
            result = run_unity_gate_step(repo, "unity_scope", EVENT_NAME="pull_request", BASE_SHA=base,
                                         HEAD_SHA=head, GITHUB_OUTPUT=str(output))
            self.assertEqual(0, result.returncode, result.stderr)
            self.assertIn("unity_required=true", output.read_text(encoding="utf-8").splitlines())

__all__ = ['_UnityScopeGateTests']

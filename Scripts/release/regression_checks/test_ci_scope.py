#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Behavioral Git-fixture tests for module-aware self-hosted CI scope.

"""Behavioral tests for Scripts/release/ci_scope.py using real Git repositories."""

from __future__ import annotations

import json
import posixpath
from pathlib import Path
import re
import shlex
import subprocess
import sys
import tempfile
import unittest
from unittest import mock
import xml.etree.ElementTree as ET

from Scripts.release import cancel_closed_pr_runs, ci_scope
from Scripts.release.regression_checks.test_release_tooling.foundation import parse_workflow_jobs


ROOT = Path(__file__).resolve().parents[3]
CI_SCOPE_SCRIPT = ROOT / "Scripts" / "release" / "ci_scope.py"
CANCEL_WORKFLOW_PATH = ROOT / ".github" / "workflows" / "cancel-closed-pr-runs.yml"
DOTNET_WORKFLOW_PATH = ROOT / ".github" / "workflows" / "dotnet-tests.yml"


def _git(repo: Path, *args: str) -> str:
    """Run one git command inside the isolated fixture repository."""
    return subprocess.check_output(["git", *args], cwd=repo, text=True).strip()


def _commit_changes(repo: Path, changes: dict[str, str | None], message: str = "fixture") -> str:
    """Apply file additions, edits, and deletions and commit them to repo."""
    for relative, content in changes.items():
        target = repo / relative
        if content is None:
            target.unlink()
        else:
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_text(content, encoding="utf-8")
    subprocess.run(["git", "-c", "core.autocrlf=false", "add", "-A"], cwd=repo, check=True)
    subprocess.run(
        [
            "git",
            "-c",
            "user.name=CI Scope Fixture",
            "-c",
            "user.email=ci-scope@example.invalid",
            "-c",
            "commit.gpgsign=false",
            "-c",
            "core.hooksPath=.git/hooks",
            "commit",
            "-qm",
            message,
        ],
        cwd=repo,
        check=True,
    )
    return _git(repo, "rev-parse", "HEAD")


def _catalog_json(
    *,
    editmode: list[str] | None = None,
    playmode: list[str] | None = None,
    windows_native: list[str] | None = None,
    sdk_xunit: list[str] | None = None,
    bridge_xunit: list[str] | None = None,
) -> str:
    """Build a minimal source_text_ratchet_replacements.json payload."""
    runs = {
        "unity-editmode": editmode if editmode is not None else ["Edit.One"],
        "unity-playmode": playmode if playmode is not None else ["Play.One"],
        "windows-ros2-native": windows_native if windows_native is not None else ["WinNative.One"],
        "sdk-xunit": sdk_xunit if sdk_xunit is not None else ["Sdk.One"],
    }
    if bridge_xunit is not None:
        runs["bridge-xunit"] = bridge_xunit
    return json.dumps({"replacements": [], "required_behavior_runs": runs})


class CiScopeTests(unittest.TestCase):
    """Verify fail-closed module routing for dotnet and Unity self-hosted lanes."""

    def test_rerun_routes_ci_orchestration_to_editor_and_keeps_player_builds(self) -> None:
        """Run both products in the Editor for orchestration and build their Players for shared build inputs."""
        path = ".github/workflows/unity-compile.yml"
        workflow = (ROOT / path).read_text(encoding="utf-8")
        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp)
            subprocess.run(["git", "init", "-q", str(repo)], check=True)
            base = _commit_changes(repo, {path: workflow})
            orchestration = _commit_changes(repo, {
                path: workflow.replace("name: Unity batch compile and path-aware gate", "name: Unity CI", 1),
                "Scripts/release/ci_scope.py": "new scope",
                "Scripts/release/push_evidence.py": "new evidence",
            })
            player_build = _commit_changes(repo, {
                "Scripts/release/run_rerun_integration_validation.py": "new build entry point",
            })
            for head, expected in ((orchestration, "none"), (player_build, "all")):
                with self.subTest(expected=expected):
                    decision, _ = ci_scope.evaluate_scope(repo, event="pull_request", base=base, head=head, lane="unity")
                    self.assertEqual(("foxglove-only", "rerun-only"), decision.rerun_modes)
                    self.assertEqual(expected, decision.rerun_il2cpp)

    def test_rerun_workflow_routes_player_configuration_changes_to_full_il2cpp(self) -> None:
        """Compare actual workflow revisions for scheduling, reports, and Player build inputs."""
        path = ".github/workflows/unity-compile.yml"
        workflow = (ROOT / path).read_text(encoding="utf-8")
        cases = (
            ("workflow display name", "name: Unity batch compile and path-aware gate", "name: Unity CI", "none"),
            (
                "job scheduling",
                "    needs: unity_scope\n    if: >-\n      needs.unity_scope.outputs.rerun_integration == 'true'\n",
                "    needs: [unity_scope, unity_compile]\n    if: >-\n      needs.unity_scope.outputs.rerun_integration == 'true'\n",
                "none",
            ),
            ("artifact name", "name: unity-rerun-integration-${{", "name: rerun-diagnostics-${{", "none"),
            ("Python dependencies", " rerun-sdk==0.31.4", " rerun-sdk==0.32.0", "all"),
            ("Player args", "--timeout-seconds 3600\n          --modes", "--timeout-seconds 3000\n          --modes", "all"),
            ("IL2CPP input", "--il2cpp ${{ needs.unity_scope.outputs.rerun_il2cpp }}", "--il2cpp none", "all"),
            ("shared Node runner", "$requiredVersion = [version]'2.327.1'", "$requiredVersion = [version]'2.328.0'", "all"),
            ("workflow environment", "\npermissions:\n", "\nenv:\n  UNITY_PATH: alternate\n\npermissions:\n", "all"),
            ("unrecognized job", "  unity_rerun_integration:", "  rerun_replacement:", "all"),
        )
        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp)
            subprocess.run(["git", "init", "-q", str(repo)], check=True)
            base = _commit_changes(repo, {path: workflow})
            for label, before, after, expected in cases:
                with self.subTest(change=label):
                    source = workflow.replace(before, after)
                    self.assertNotEqual(workflow, source)
                    head = _commit_changes(repo, {path: source}, label)
                    decision, _ = ci_scope.evaluate_scope(repo, event="pull_request", base=base, head=head, lane="unity")
                    self.assertTrue(decision.rerun_integration)
                    self.assertEqual(expected, decision.rerun_il2cpp)

    def test_shared_distro_workflow_scripts_schedule_both_legs(self) -> None:
        """Classify the shared Python entry points that the distro matrix actually invokes."""
        workflow = (ROOT / ".github/workflows/unity-compile.yml").read_text(encoding="utf-8")
        steps = parse_workflow_jobs(workflow)["unity_distro_compile"]["steps"]
        scripts = {
            path
            for step in steps
            for path in re.findall(r"\bScripts/[A-Za-z0-9_./-]+\.py\b", str(step.get("run", "")))
        }
        self.assertTrue(scripts)
        for path in sorted(scripts):
            with self.subTest(script=path):
                self.assertTrue((ROOT / path).is_file())
                with mock.patch.object(ci_scope, "_read_changed_entries", return_value=[("M", path)]):
                    decision, _ = ci_scope.evaluate_scope(ROOT, event="pull_request", base="base", head="head", lane="unity")
                self.assertTrue(decision.unity_required)
                self.assertTrue(decision.packaged_typesupport)
                self.assertEqual(["humble", "lyrical"], json.loads(decision.to_output_map()["distro_matrix"]))

    def test_rerun_workflow_passes_the_classified_mode_to_the_executor(self) -> None:
        """Resolve the workflow command and run its real CLI up to the Unity executor."""
        from Scripts.release import run_rerun_integration_validation as rerun

        entrypoint = "Scripts/release/run_rerun_integration_validation.py"
        workflow = (ROOT / ci_scope.UNITY_WORKFLOW_PATH).read_text(encoding="utf-8")
        steps = parse_workflow_jobs(workflow)["unity_rerun_integration"]["steps"]
        commands = [str(step["run"]) for step in steps if entrypoint in str(step.get("run", ""))]
        self.assertEqual(1, len(commands))
        both = ("foxglove-only", "rerun-only")
        for changed_path, modes, il2cpp in (
            ("Scripts/release/ci_scope.py", both, False),
            ("Packages/dev.unity2foxglove.rerun/Editor/RerunManagerEditor.cs", ("rerun-only",), False),
            ("Packages/dev.unity2foxglove.rerun/package.json", ("rerun-only",), True),
            ("Packages/dev.unity2foxglove.sdk/package.json", ("foxglove-only",), True),
            (entrypoint, both, True),
        ):
            with self.subTest(path=changed_path):
                with mock.patch.object(ci_scope, "_read_changed_entries", return_value=[("M", changed_path)]):
                    decision, _ = ci_scope.evaluate_scope(ROOT, event="pull_request", base="base", head="head", lane="unity")
                outputs = decision.to_output_map()
                self.assertEqual("true", outputs["rerun_integration"])
                command = re.sub(
                    r"\$\{\{\s*needs\.unity_scope\.outputs\.(\w+)\s*\}\}",
                    lambda match: outputs[match[1]],
                    commands[0],
                )
                argv = shlex.split(command)
                self.assertIn(argv[0], {"python", "python3", "python.exe"})
                with mock.patch.object(rerun, "run", return_value=0) as execute:
                    self.assertEqual(0, rerun.main(argv[argv.index(entrypoint) + 1:]))
                execute.assert_called_once()
                self.assertEqual((il2cpp, modes), execute.call_args.args[3:])

    def test_unity_distro_matrix_contains_only_requested_legs(self) -> None:
        """The matrix is valid and nonempty even when the job-level distro gate is off."""
        for targets, expected in (
            ("none", ["none"]), ("humble", ["humble"]), ("lyrical", ["lyrical"]), ("both", ["humble", "lyrical"]),
        ):
            with self.subTest(targets=targets):
                scope = ci_scope.ScopeDecision(distro_targets=targets).to_output_map()
                self.assertEqual(expected, json.loads(scope["distro_matrix"]))
                self.assertEqual(str(targets != "none").lower(), scope["distro_compile"])

    def test_windows_ros2_native_routing_matches_real_compile_and_runtime_boundaries(self) -> None:
        """Non-ROS2 modules skip windows-ros2-native while every real input triggers it."""
        sdk = "Packages/dev.unity2foxglove.sdk"
        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp) / "repo"
            subprocess.run(["git", "init", "-q", str(repo)], check=True)
            base = _commit_changes(
                repo,
                {
                    "README.md": "base\n",
                    ci_scope.CATALOG_PATH: _catalog_json(),
                },
                "base",
            )

            must_trigger = (
                f"{sdk}/Runtime/IO/Mcap/Writer/McapWriter.cs",
                f"{sdk}/Editor/Certificates/FoxgloveCertificatePairTransaction.cs",
                f"{sdk}/Editor/Shared/FoxgloveSourceEmitter/Emitter.cs",
                f"{sdk}/Editor/Shared/TypedMessagePack/Writer.cs",
                f"{sdk}/Editor/Shared/FoxRunManifest/Manifest.cs",
                f"{sdk}/Editor/Shared/FoxRunDescriptor/Descriptor.cs",
                f"{sdk}/Editor/Shared/FoxServiceSourceEmitter/Emitter.cs",
                f"{sdk}/Editor/Shared/OpenH264/Helper.cs",
                f"{sdk}/Editor/SourceGenerators/src/Generator.cs",
                f"{sdk}/Editor/FoxRun/FoxrunManifestWriter.cs",
                f"{sdk}/Editor/Publishers/OpenH264OfficialBinaryManifest.cs",
                f"{sdk}/Tests/Unit/FoxgloveSdk.UnitTests.csproj",
                f"{sdk}/Tests/Unit/Harness/SharedHelper.cs",
                f"{sdk}/Tests/Unit/Harness/PointCloudPipelineReviewTests.cs",
                f"{sdk}/Tests/Unit/Sensors/RosSimulationTimestampContractTests.cs",
                f"{sdk}/Tests/Unit/Ros2ForUnity/FoxRunRos2CustomContractTests.cs",
                f"{sdk}/Tests/Unit/Decomposed/Harness/PointCloudContractTests.cs",
                f"{sdk}/Tests/FoxgloveSdk.TestSurface.props",
                f"{sdk}/Tests/AdapterCompileStubs/FoxgloveLogHubCompileStubs.cs",
                f"{sdk}/Tests/NativeCompileStubs/Ros2ForUnityNativeCompileStubs.cs",
                f"{sdk}/Tests/Runtime/McapRecordReader.cs",
                f"{sdk}/Tests/Runtime/Decomposed/FoxRunGenerationDescriptorJsonReader/Part.cs",
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityImuInboundBridge.cs",
                "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Node.cs",
                "Packages/dev.unity2foxglove.foxrun.ros2.interfaces/Runtime/Msg.cs",
                "Packages/dev.unity2foxglove.foxrun.ros2.interfaces.typesupport.jazzy.win64/Runtime/Foo.dll",
                "Tools/source_text_delegate_targets/FoxDelegateTargets.props",
                "Scripts/validation/source_text_delegate_targets.tsv",
                "NuGet.config",
                "Scripts/release/windows_ros2_native_filter.py",
                "Scripts/validation/source_text_inventory_behavior.py",
                "Scripts/release/ci_scope.py",
                "Scripts/release/push_evidence.py",
                ".github/workflows/dotnet-tests.yml",
                ".github/workflows/windows-ros2-native.yml",
            )
            for path in must_trigger:
                with self.subTest(trigger=path):
                    subprocess.run(["git", "switch", "--detach", "-q", base], cwd=repo, check=True)
                    head = _commit_changes(repo, {path: "changed\n"})
                    decision, _entries = ci_scope.evaluate_scope(
                        repo, event="pull_request", base=base, head=head, lane="dotnet",
                    )
                    self.assertTrue(decision.windows_ros2_native, path)

            must_skip = (
                "docs/guide.md",
                "Scripts/release/run_ci.py",
                "Scripts/validation/trusted_inventory_artifact_cache.py",
                "Packages/dev.unity2foxglove.rerun/README.md",
                "Packages/dev.unity2foxglove.rerun/Runtime/Core/RerunRuntime.cs",
                "Packages/dev.unity2foxglove.rerun/Tests/Runtime/Unity.RerunSDK.Core.Tests/TransportTests.cs",
                "Scripts/smoke/ros2/pointcloud2_inbound_topic_switch/PointCloud2InboundTopicSwitchProbe/Host/LiveRos2Facades.cs",
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Bridge.cs",
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/README.md",
                "Packages/dev.unity2foxglove.remotegateway.win64/Runtime/Gateway.cs",
                "Tools/foxglove-extensions/foxrun-publish-panel/package.json",
                "Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/Runtime/Foo.cs",
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Foo.cs",
                f"{sdk}/Tests/Runtime/Phase190Validation.cs",
                f"{sdk}/Tests/Unit/Architecture/GatewayBoundaryStructuralContractTests.cs",
                f"{sdk}/Tests/Unit/Harness/PointCloudPipelineContractsTests.cs",
                f"{sdk}/Tests/Unit/Harness/PointCloudPipelineContractsTests.cs.meta",
                f"{sdk}/Tests/Unit/Sensors/CameraDiagnosticsContractTests.cs",
                ".github/workflows/docs-check.yml",
            )
            for path in must_skip:
                with self.subTest(skip=path):
                    subprocess.run(["git", "switch", "--detach", "-q", base], cwd=repo, check=True)
                    head = _commit_changes(repo, {path: "changed\n"})
                    decision, _entries = ci_scope.evaluate_scope(
                        repo, event="pull_request", base=base, head=head, lane="dotnet",
                    )
                    self.assertFalse(decision.windows_ros2_native, path)

    def test_unity_per_distro_graphics_and_rerun_routing(self) -> None:
        """Distro, graphics, and per-product outputs trigger only for their real dependencies."""
        sdk = "Packages/dev.unity2foxglove.sdk"
        rerun = "Packages/dev.unity2foxglove.rerun"
        both = ("foxglove-only", "rerun-only")
        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp) / "repo"
            subprocess.run(["git", "init", "-q", str(repo)], check=True)
            base = _commit_changes(repo, {"README.md": "base\n"}, "base")

            cases = (
                (
                    "humble only",
                    {"Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/Runtime/A.cs": "x"},
                    dict(unity_required=True, graphics_required=False, packaged_typesupport=True, distro_targets="humble", rerun_modes=(), rerun_il2cpp="none"),
                ),
                (
                    "lyrical only",
                    {"Packages/dev.unity2foxglove.foxrun.ros2.interfaces.typesupport.lyrical.win64/Runtime/A.cs": "x"},
                    dict(unity_required=True, graphics_required=False, packaged_typesupport=True, distro_targets="lyrical", rerun_modes=(), rerun_il2cpp="none"),
                ),
                (
                    "both distros",
                    {
                        "Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/Runtime/A.cs": "x",
                        "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/B.cs": "x",
                    },
                    dict(unity_required=True, graphics_required=False, packaged_typesupport=True, distro_targets="both", rerun_modes=(), rerun_il2cpp="none"),
                ),
                (
                    "jazzy typesupport only",
                    {"Packages/dev.unity2foxglove.foxrun.ros2.interfaces.typesupport.jazzy.win64/Runtime/A.cs": "x"},
                    dict(unity_required=True, graphics_required=False, packaged_typesupport=True, distro_targets="none", rerun_modes=(), rerun_il2cpp="none"),
                ),
                *((
                    f"shared r2fu race test {name} triggers both distros",
                    {f"Unity2Foxglove/Assets/Tests/EditMode/R2fuExecutorRace/{name}.cs": "x"},
                    dict(unity_required=True, graphics_required=False, packaged_typesupport=True, distro_targets="both", rerun_modes=(), rerun_il2cpp="none"),
                ) for name in ("R2fuNodeDisposalRaceEditModeTests", "R2fuShutdownReadinessTests")),
                (
                    "non-camera sdk runtime skips graphics",
                    {f"{sdk}/Runtime/IO/Mcap/Writer/McapWriter.cs": "x"},
                    dict(unity_required=True, graphics_required=False, packaged_typesupport=False, distro_targets="none", rerun_modes=(), rerun_il2cpp="none"),
                ),
                (
                    "camera runtime triggers graphics without rerun",
                    {f"{sdk}/Runtime/Schemas/Camera/CameraModel.cs": "x"},
                    dict(unity_required=True, graphics_required=True, packaged_typesupport=False, distro_targets="none", rerun_modes=(), rerun_il2cpp="none"),
                ),
                (
                    "video runtime triggers graphics",
                    {f"{sdk}/Runtime/Schemas/Proto/Video/OpenH264EncoderSidecar.cs": "x"},
                    dict(unity_required=True, graphics_required=True, packaged_typesupport=False, distro_targets="none", rerun_modes=(), rerun_il2cpp="none"),
                ),
                (
                    "camera acceptance test triggers graphics",
                    {"Unity2Foxglove/Assets/Tests/PlayMode/CameraGraphicsAcceptanceTests.cs": "x"},
                    dict(unity_required=True, graphics_required=True, packaged_typesupport=False, distro_targets="none", rerun_modes=(), rerun_il2cpp="none"),
                ),
                (
                    "rerun runtime builds only the rerun player",
                    {f"{rerun}/Runtime/Core/RerunRuntime.cs": "x"},
                    dict(unity_required=False, graphics_required=False, packaged_typesupport=False, distro_targets="none", rerun_modes=("rerun-only",), rerun_il2cpp="all"),
                ),
                *((
                    f"rerun build input {source} builds the rerun player",
                    {f"{rerun}/Editor/{source}": "x"},
                    dict(unity_required=False, graphics_required=False, packaged_typesupport=False, distro_targets="none", rerun_modes=("rerun-only",), rerun_il2cpp="all"),
                ) for source in (
                    "TerunBuildPreprocess.cs", "TerunCodeGenerator.cs", "Shared/TerunSourceEmitter.cs",
                    "SourceGenerators/src/TerunSourceGenerator.cs",
                    "SourceGenerators/analyzers/dotnet/cs/TerunSourceGenerator.dll")),
                (
                    "rerun inspector stays in the editor",
                    {f"{rerun}/Editor/RerunManagerEditor.cs": "x"},
                    dict(unity_required=False, graphics_required=False, packaged_typesupport=False, distro_targets="none", rerun_modes=("rerun-only",), rerun_il2cpp="none"),
                ),
                (
                    "rerun manifest builds only the rerun player",
                    {f"{rerun}/package.json": "x"},
                    dict(unity_required=False, graphics_required=False, packaged_typesupport=False, distro_targets="none", rerun_modes=("rerun-only",), rerun_il2cpp="all"),
                ),
                *((
                    f"rerun {folder} stays in the editor",
                    {f"{rerun}/{folder}/A.cs.meta": "x"},
                    dict(unity_required=False, graphics_required=False, packaged_typesupport=False, distro_targets="none", rerun_modes=("rerun-only",), rerun_il2cpp="none"),
                ) for folder in ("Editor", "Tests/Runtime", "Samples~/LiveViewer")),
                *((
                    f"rerun document {document} skips everything",
                    {f"{rerun}/{document}": "x"},
                    dict(unity_required=False, graphics_required=False, packaged_typesupport=False, distro_targets="none", rerun_modes=(), rerun_il2cpp="none"),
                ) for document in ("README.md", "CHANGELOG.md", "Documentation~/en/00_Prerequisites.md")),
                *((
                    f"foxglove {dependency} builds only the foxglove player",
                    {f"{sdk}/{dependency}": "x"},
                    dict(unity_required=True, packaged_typesupport=False, distro_targets="none", rerun_modes=("foxglove-only",), rerun_il2cpp="all"),
                ) for dependency in (
                    "Plugins/Google.Protobuf/Google.Protobuf.dll", "Runtime/Plugins/A.dll", "package.json", "Runtime/A.asmdef")),
                *((
                    f"foxglove {feature} skips the product gate",
                    {f"{sdk}/Runtime/{feature}.cs": "x"},
                    dict(unity_required=True, packaged_typesupport=False, distro_targets="none", rerun_modes=(), rerun_il2cpp="none"),
                ) for feature in (
                    "Sensors/Imu/A", "Components/Publishing/FoxglovePublisherBase", "Components/Manager/FoxRunTransportCoordinator")),
                (
                    "ros2 bridge skips the product gate",
                    {"Packages/dev.unity2foxglove.ros2bridge/Runtime/A.cs": "x"},
                    dict(unity_required=True, graphics_required=False, packaged_typesupport=False, distro_targets="none", rerun_modes=(), rerun_il2cpp="none"),
                ),
                (
                    "project settings build both products",
                    {"Unity2Foxglove/ProjectSettings/ProjectVersion.txt": "x"},
                    dict(unity_required=True, packaged_typesupport=False, distro_targets="none", rerun_modes=both, rerun_il2cpp="all"),
                ),
                (
                    "integration scripts build both products",
                    {"Scripts/release/rerun_integration/checks.py": "x"},
                    dict(unity_required=False, graphics_required=False, packaged_typesupport=False, distro_targets="none", rerun_modes=both, rerun_il2cpp="all"),
                ),
                (
                    "scope script checks both products in the editor",
                    {"Scripts/release/push_evidence.py": "x"},
                    dict(unity_required=True, graphics_required=True, distro_targets="both", rerun_modes=both, rerun_il2cpp="none"),
                ),
                (
                    "both products in one change",
                    {f"{rerun}/Editor/A.cs": "x", f"{sdk}/package.json": "x"},
                    dict(unity_required=True, rerun_modes=both, rerun_il2cpp="all"),
                ),
                (
                    "docs only skips everything",
                    {"docs/notes.md": "x"},
                    dict(unity_required=False, graphics_required=False, packaged_typesupport=False, distro_targets="none", rerun_modes=(), rerun_il2cpp="none"),
                ),
            )
            for label, changes, expected in cases:
                with self.subTest(case=label):
                    subprocess.run(["git", "switch", "--detach", "-q", base], cwd=repo, check=True)
                    head = _commit_changes(repo, changes)
                    decision, _entries = ci_scope.evaluate_scope(
                        repo, event="pull_request", base=base, head=head, lane="unity",
                    )
                    for field, expected_value in expected.items():
                        self.assertEqual(expected_value, getattr(decision, field), f"{label}:{field}")

    def test_catalog_lane_diffing_rename_protection_and_fail_closed_errors(self) -> None:
        """Catalog edits target only changed lanes, renames stay visible, and bad JSON fails closed."""
        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp) / "repo"
            subprocess.run(["git", "init", "-q", str(repo)], check=True)
            base = _commit_changes(
                repo,
                {
                    ci_scope.CATALOG_PATH: _catalog_json(),
                    "Packages/dev.unity2foxglove.sdk/Tests/Runtime/OldHelper.cs": "same content\n" * 20,
                },
                "base",
            )

            # 1. Formatting-only catalog edit skips both lanes.
            head_fmt = _commit_changes(
                repo,
                {ci_scope.CATALOG_PATH: json.dumps(json.loads(_catalog_json()), indent=4)},
            )
            decision_fmt, _ = ci_scope.evaluate_scope(repo, event="pull_request", base=base, head=head_fmt)
            self.assertFalse(decision_fmt.windows_ros2_native)
            self.assertFalse(decision_fmt.unity_required)

            # 2. windows-ros2-native lane edit triggers only windows_ros2_native.
            subprocess.run(["git", "switch", "--detach", "-q", base], cwd=repo, check=True)
            head_native = _commit_changes(
                repo,
                {ci_scope.CATALOG_PATH: _catalog_json(windows_native=["WinNative.One", "WinNative.Two"])},
            )
            decision_native, _ = ci_scope.evaluate_scope(repo, event="pull_request", base=base, head=head_native)
            self.assertTrue(decision_native.windows_ros2_native)
            self.assertFalse(decision_native.unity_required)

            # 3. unity-editmode lane edit triggers only unity_required.
            subprocess.run(["git", "switch", "--detach", "-q", base], cwd=repo, check=True)
            head_unity = _commit_changes(
                repo,
                {ci_scope.CATALOG_PATH: _catalog_json(editmode=["Edit.One", "Edit.Two"])},
            )
            decision_unity, _ = ci_scope.evaluate_scope(repo, event="pull_request", base=base, head=head_unity)
            self.assertFalse(decision_unity.windows_ros2_native)
            self.assertTrue(decision_unity.unity_required)

            # 3b. bridge-xunit lane edit stays hosted and skips both self-hosted lanes.
            subprocess.run(["git", "switch", "--detach", "-q", base], cwd=repo, check=True)
            head_bridge = _commit_changes(
                repo,
                {ci_scope.CATALOG_PATH: _catalog_json(bridge_xunit=["Bridge.One"])},
            )
            decision_bridge, _ = ci_scope.evaluate_scope(repo, event="pull_request", base=base, head=head_bridge)
            self.assertFalse(decision_bridge.windows_ros2_native)
            self.assertFalse(decision_bridge.unity_required)

            # 4. Exact-content rename emits D + A (--no-renames), so SDK test rename still triggers Unity.
            subprocess.run(["git", "switch", "--detach", "-q", base], cwd=repo, check=True)
            head_rename = _commit_changes(
                repo,
                {
                    "Packages/dev.unity2foxglove.sdk/Tests/Runtime/OldHelper.cs": None,
                    "Packages/dev.unity2foxglove.sdk/Tests/Runtime/RenamedHelper.cs": "same content\n" * 20,
                },
            )
            decision_rename, entries = ci_scope.evaluate_scope(repo, event="pull_request", base=base, head=head_rename)
            self.assertTrue(decision_rename.unity_required)
            self.assertTrue(all(not status.startswith("R") for status, _ in entries))

            # 5. Malformed JSON and valid JSON with invalid catalog structure must fail closed under -I -B.
            invalid_catalogs = (
                ("malformed json", "{not valid json"),
                ("unknown lane", json.dumps({"replacements": [], "required_behavior_runs": {"bogus-lane": ["A.B"]}})),
                ("invalid test name", json.dumps({"replacements": [], "required_behavior_runs": {"sdk-xunit": ["Unqualified"]}})),
                ("missing replacements key", json.dumps({"required_behavior_runs": {"sdk-xunit": ["A.B"]}})),
                ("unexpected top-level key", json.dumps({"replacements": [], "required_behavior_runs": {}, "extra": 1})),
                ("non-list lane value", json.dumps({"replacements": [], "required_behavior_runs": {"sdk-xunit": "A.B"}})),
            )
            for label, payload in invalid_catalogs:
                with self.subTest(invalid_catalog=label):
                    subprocess.run(["git", "switch", "--detach", "-q", base], cwd=repo, check=True)
                    head_bad = _commit_changes(repo, {ci_scope.CATALOG_PATH: payload})
                    bad = subprocess.run(
                        [
                            sys.executable,
                            "-I",
                            "-B",
                            str(CI_SCOPE_SCRIPT),
                            "--repo",
                            str(repo),
                            "--event",
                            "pull_request",
                            "--base",
                            base,
                            "--head",
                            head_bad,
                        ],
                        capture_output=True,
                        text=True,
                        check=False,
                    )
                    self.assertNotEqual(0, bad.returncode, label)

    def test_push_covered_root_push_workflow_dispatch_and_schedule_modes(self) -> None:
        """Push evidence skips self-hosted, root pushes inspect full tree, and schedule runs full matrix."""
        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp) / "repo"
            subprocess.run(["git", "init", "-q", str(repo)], check=True)
            base = _commit_changes(
                repo,
                {"Packages/dev.unity2foxglove.sdk/Runtime/Foo.cs": "v1\n"},
                "root",
            )
            head = _commit_changes(
                repo,
                {"Packages/dev.unity2foxglove.sdk/Runtime/Foo.cs": "v2\n"},
                "update",
            )

            covered, _ = ci_scope.evaluate_scope(
                repo, event="push", before=base, head=head, push_covered=True, lane="dotnet",
            )
            self.assertFalse(covered.windows_ros2_native)

            uncovered, _ = ci_scope.evaluate_scope(
                repo, event="push", before=base, head=head, push_covered=False, lane="dotnet",
            )
            self.assertTrue(uncovered.windows_ros2_native)

            root_push, _ = ci_scope.evaluate_scope(
                repo, event="push", before=ci_scope.ZERO_SHA, head=base, push_covered=False, lane="all",
            )
            self.assertTrue(root_push.windows_ros2_native)
            self.assertTrue(root_push.unity_required)

            dispatch_humble, _ = ci_scope.evaluate_scope(
                repo, event="workflow_dispatch", head=head, distro_input="humble", rerun_input="editor",
            )
            self.assertEqual("humble", dispatch_humble.distro_targets)
            self.assertEqual(("foxglove-only", "rerun-only"), dispatch_humble.rerun_modes)
            self.assertEqual("none", dispatch_humble.rerun_il2cpp)

            nightly, _ = ci_scope.evaluate_scope(repo, event="schedule", head=head)
            self.assertTrue(nightly.windows_ros2_native)
            self.assertTrue(nightly.unity_required)
            self.assertTrue(nightly.graphics_required)
            self.assertEqual("both", nightly.distro_targets)
            self.assertEqual(("foxglove-only", "rerun-only"), nightly.rerun_modes)
            self.assertEqual("all", nightly.rerun_il2cpp)

            output_file = Path(temp) / "github_output.txt"
            cli = subprocess.run(
                [
                    sys.executable,
                    "-I",
                    "-B",
                    str(CI_SCOPE_SCRIPT),
                    "--repo",
                    str(repo),
                    "--lane",
                    "dotnet",
                    "--event",
                    "pull_request",
                    "--base",
                    base,
                    "--head",
                    head,
                    "--github-output",
                    str(output_file),
                ],
                capture_output=True,
                text=True,
                check=False,
            )
            self.assertEqual(0, cli.returncode, cli.stderr)
            written = dict(
                line.split("=", 1) for line in output_file.read_text(encoding="utf-8").splitlines()
            )
            self.assertEqual("true", written["windows_ros2_native"])
            self.assertEqual("true", written["unity_required"])

    def test_unity_package_and_assembly_dependencies_keep_their_required_gates(self) -> None:
        """Resolve local package and assembly dependencies before checking Unity and Rerun routing."""
        tracked = subprocess.check_output(
            ["git", "ls-files", "-z", "--", "Packages", "Unity2Foxglove/Assets"], cwd=ROOT, encoding="utf-8",
        )
        paths = [Path(name) for name in tracked.split("\0") if name]
        manifests = {
            path.parts[1]: path for path in paths
            if len(path.parts) == 3 and path.parts[0] == "Packages" and path.name == "package.json"
        }
        assemblies = {path: json.loads((ROOT / path).read_text(encoding="utf-8-sig"))
                      for path in paths if path.suffix == ".asmdef"}
        assembly_paths = {}
        for path, assembly in assemblies.items():
            assembly_paths.setdefault(assembly["name"], set()).add(path)
            meta = ROOT / path.with_suffix(".asmdef.meta")
            if meta.is_file():
                for line in meta.read_text(encoding="utf-8-sig").splitlines():
                    if line.startswith("guid: "):
                        assembly_paths.setdefault(f"GUID:{line[6:].strip()}", set()).add(path)

        dependencies = {
            name: set(json.loads((ROOT / path).read_text(encoding="utf-8-sig")).get("dependencies", {})) & manifests.keys()
            for name, path in manifests.items()
        }
        project = json.loads((ROOT / "Unity2Foxglove/Packages/manifest.json").read_text(encoding="utf-8"))["dependencies"]
        local_project = {name for name, location in project.items() if location.startswith("file:")}
        self.assertTrue(local_project)
        self.assertLessEqual(local_project, manifests.keys())
        for path, assembly in assemblies.items():
            owner = path.parts[1] if path.parts[0] == "Packages" else None
            local_refs = {referenced.parts[1] for name in assembly.get("references", ())
                          for referenced in assembly_paths.get(name, ()) if referenced.parts[0] == "Packages"}
            (local_project if owner is None else dependencies[owner]).update(local_refs)

        rerun = "dev.unity2foxglove.rerun"
        reachable = set()
        pending = set(local_project)
        while pending:
            package = pending.pop()
            reachable.add(package)
            pending.update(dependencies[package] - reachable)

        def scope(path: Path) -> ci_scope.ScopeDecision:
            """Classify one concrete dependency as a Git modification."""
            with mock.patch.object(ci_scope, "_read_changed_entries", return_value=[("M", path.as_posix())]):
                decision, _ = ci_scope.evaluate_scope(ROOT, event="pull_request", base="base", head="head", lane="unity")
            return decision

        inputs = [path for path in paths if path.parts[0] == "Packages" and path.parts[1] in reachable
                  and (path.parts[2] in {"Runtime", "Editor", "Plugins", "package.json"} or path in assemblies)]
        missed = [path.as_posix() for path in inputs if not scope(path).unity_required]
        self.assertFalse(missed, missed[:10])

        self.assertNotIn(rerun, reachable)
        for path in (path for path in paths if path.parts[:2] == ("Packages", rerun)):
            decision = scope(path)
            document = path.parts[2] == "Documentation~" or (len(path.parts) == 3 and ".md" in path.suffixes)
            self.assertEqual(() if document else ("rerun-only",), decision.rerun_modes, path)
            self.assertFalse(decision.unity_required, path)

        for distro in ("humble", "jazzy", "lyrical"):
            for family in ("ros2forunity.runtime", "foxrun.ros2.interfaces.typesupport"):
                package = f"dev.unity2foxglove.{family}.{distro}.win64"
                for path in (manifests[package], *(p for p in assemblies if p.parts[:2] == ("Packages", package))):
                    with self.subTest(package=package, path=path):
                        decision = scope(path)
                        self.assertTrue(decision.unity_required)
                        self.assertTrue(decision.packaged_typesupport)
                        self.assertEqual("none" if distro == "jazzy" else distro, decision.distro_targets)

    def test_graphics_gate_covers_active_camera_and_rendering_inputs(self) -> None:
        """Verify the live camera, URP, project settings, and runner inputs trigger graphics acceptance."""
        for path in (
            "Unity2Foxglove/Assets/Tests/PlayMode/CameraGraphicsAcceptanceTests.cs",
            "Unity2Foxglove/Assets/Settings/PC_Renderer.asset",
            "Unity2Foxglove/Assets/Settings/PC_RPAsset.asset",
            "Unity2Foxglove/Packages/packages-lock.json",
            "Unity2Foxglove/ProjectSettings/GraphicsSettings.asset",
            "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraCaptureResources.cs",
            "Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs",
            "Scripts/release/push_evidence.py",
            "Scripts/release/ci_scope.py",
            ".github/workflows/unity-compile.yml",
        ):
            with self.subTest(path=path):
                self.assertTrue((ROOT / path).is_file())
                with mock.patch.object(ci_scope, "_read_changed_entries", return_value=[("M", path)]):
                    decision, _ = ci_scope.evaluate_scope(ROOT, event="pull_request", base="base", head="head", lane="unity")
                self.assertTrue(decision.unity_required)
                self.assertTrue(decision.graphics_required)

    def test_graphics_gate_covers_new_playmode_test_paths(self) -> None:
        """Route new, edited, and deleted PlayMode tests without requiring a specific filename."""
        playmode = "Unity2Foxglove/Assets/Tests/PlayMode/RenderingFixtures/FrameResizeCases.cs"
        source = (
            'using NUnit.Framework; [Category("GraphicsAcceptance")] public sealed class FrameResizeCases '
            '{ [Test] public void Resizes() {} }\n'
        )
        mcap = "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Common/McapCompression.cs"
        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp)
            subprocess.run(["git", "init", "-q", str(repo)], check=True)
            base = _commit_changes(repo, {mcap: "class McapCompression { }"})
            for label, changes, expected in (
                ("add PlayMode test", {playmode: source}, True),
                ("edit PlayMode test", {playmode: source.replace("Resizes", "ResizesWithoutErrors")}, True),
                ("delete PlayMode test", {playmode: None}, True),
                ("edit MCAP runtime", {mcap: "class McapCompression {}"}, False),
            ):
                with self.subTest(label=label):
                    head = _commit_changes(repo, changes, label)
                    decision, _ = ci_scope.evaluate_scope(repo, event="pull_request", base=base, head=head, lane="unity")
                    self.assertTrue(decision.unity_required)
                    self.assertEqual(expected, decision.graphics_required)
                base = head

    def test_cancel_closed_pr_runs_targets_only_matching_pull_request_runs(self) -> None:
        """Closed-PR cleanup respects explicit PR ownership, pagination, reopened PRs, and 409s."""
        calls: list[tuple[str, str]] = []

        def fake_api(path: str, *, method: str = "GET") -> tuple[int, str, str]:
            """Simulate GitHub Actions PR state, paginated list, and cancel API responses."""
            calls.append((method, path))
            if method == "GET" and path == "repos/owner/repo/pulls/952":
                return 0, json.dumps({"number": 952, "state": "closed"}), ""
            if method == "GET" and "dotnet-tests.yml" in path and "page=1" in path:
                payload = {
                    "total_count": 7,
                    "workflow_runs": [
                        {
                            "id": 1001,
                            "event": "pull_request",
                            "status": "queued",
                            "head_sha": "aaa111",
                            "pull_requests": [{"number": 952}],
                        },
                        {
                            "id": 1002,
                            "event": "pull_request",
                            "status": "in_progress",
                            "head_sha": "deadbeef",
                            "pull_requests": [],
                        },
                        {
                            "id": 1003,
                            "event": "push",
                            "status": "queued",
                            "head_sha": "deadbeef",
                            "pull_requests": [],
                        },
                        {
                            "id": 1004,
                            "event": "pull_request",
                            "status": "queued",
                            "head_sha": "deadbeef",
                            "pull_requests": [{"number": 999}],
                        },
                        {
                            "id": 1005,
                            "event": "pull_request",
                            "status": "completed",
                            "head_sha": "deadbeef",
                            "pull_requests": [{"number": 952}],
                        },
                        {
                            "id": 1006,
                            "event": "pull_request",
                            "status": "in_progress",
                            "head_sha": "deadbeef",
                            "pull_requests": [{"number": 952}],
                        },
                    ],
                }
                return 0, json.dumps(payload), ""
            if method == "GET" and "dotnet-tests.yml" in path and "page=2" in path:
                payload = {
                    "total_count": 7,
                    "workflow_runs": [
                        {
                            "id": 1007,
                            "event": "pull_request",
                            "status": "queued",
                            "head_sha": "older000",
                            "pull_requests": [{"number": 952}],
                        }
                    ],
                }
                return 0, json.dumps(payload), ""
            if method == "GET" and "unity-compile.yml" in path:
                payload = {
                    "total_count": 1,
                    "workflow_runs": [
                        {
                            "id": 2001,
                            "event": "pull_request",
                            "status": "queued",
                            "head_sha": "deadbeef",
                            "pull_requests": [{"number": 952}],
                        }
                    ],
                }
                return 0, json.dumps(payload), ""
            if method == "POST" and path.endswith("/1002/cancel"):
                return 1, "", "gh: HTTP 409: Cannot cancel a workflow run that is completed."
            if method == "POST":
                return 0, "", ""
            raise AssertionError(f"Unexpected call: {method} {path}")

        cancelled = cancel_closed_pr_runs.cancel_orphaned_runs(
            repository="owner/repo",
            pr_number=952,
            head_sha="deadbeef",
            head_branch="feature/plan227a/test",
            current_run_id=1006,
            per_page=6,
            api_call=fake_api,
        )
        # Run 1004 shares head_sha='deadbeef' but explicitly belongs to PR #999 -> must NOT be cancelled.
        # Run 1007 is on page 2 -> must be discovered and cancelled via pagination.
        self.assertEqual([1001, 1007, 2001], cancelled)
        self.assertIn(
            (
                "GET",
                "repos/owner/repo/actions/workflows/dotnet-tests.yml/runs"
                "?event=pull_request&branch=feature%2Fplan227a%2Ftest&per_page=6&page=1",
            ),
            calls,
        )
        self.assertIn(
            (
                "GET",
                "repos/owner/repo/actions/workflows/dotnet-tests.yml/runs"
                "?event=pull_request&branch=feature%2Fplan227a%2Ftest&per_page=6&page=2",
            ),
            calls,
        )
        posted = [path for method, path in calls if method == "POST"]
        self.assertEqual(
            [
                "repos/owner/repo/actions/runs/1001/cancel",
                "repos/owner/repo/actions/runs/1002/cancel",
                "repos/owner/repo/actions/runs/1007/cancel",
                "repos/owner/repo/actions/runs/2001/cancel",
            ],
            posted,
        )

        # Reopened PR must abort immediately before listing or cancelling any runs.
        reopen_calls: list[tuple[str, str]] = []

        def reopened_api(path: str, *, method: str = "GET") -> tuple[int, str, str]:
            """Simulate a pull request that was quickly reopened after closing."""
            reopen_calls.append((method, path))
            if method == "GET" and path == "repos/owner/repo/pulls/952":
                return 0, json.dumps({"number": 952, "state": "open"}), ""
            raise AssertionError(f"Must not query or cancel runs for reopened PR: {method} {path}")

        self.assertEqual(
            [],
            cancel_closed_pr_runs.cancel_orphaned_runs(
                repository="owner/repo",
                pr_number=952,
                head_sha="deadbeef",
                head_branch="feature/plan227a/test",
                api_call=reopened_api,
            ),
        )
        self.assertEqual([("GET", "repos/owner/repo/pulls/952")], reopen_calls)

    def test_closed_pr_and_dotnet_scope_workflows_remain_fail_closed(self) -> None:
        """Workflow wiring must avoid pull_request_target and enforce fail-closed dotnet scope."""
        cancel_text = CANCEL_WORKFLOW_PATH.read_text(encoding="utf-8")
        self.assertNotIn("pull_request_target", cancel_text)
        self.assertIn("types: [closed]", cancel_text)
        self.assertIn("pull-requests: read", cancel_text)
        self.assertIn("ref: ${{ github.event.repository.default_branch }}", cancel_text)
        self.assertIn("github.event.pull_request.head.repo.full_name == github.repository", cancel_text)
        cancel_jobs = parse_workflow_jobs(cancel_text)
        self.assertIn("cancel-orphaned-pr-runs", cancel_jobs)
        self.assertEqual(["ubuntu-latest"], cancel_jobs["cancel-orphaned-pr-runs"]["runs_on"])

        dotnet_text = DOTNET_WORKFLOW_PATH.read_text(encoding="utf-8")
        dotnet_jobs = parse_workflow_jobs(dotnet_text)
        evidence_steps = dotnet_jobs["push-evidence"]["steps"]
        self.assertTrue(
            any("Scripts/release/ci_scope.py" in str(step.get("run", "")) for step in evidence_steps)
        )
        self.assertIn("needs['push-evidence'].outputs.windows_ros2_native == 'true'", dotnet_text)
        self.assertIn("--emit-verified-base", dotnet_text)
        self.assertIn("BEFORE_SHA: ${{ steps.evidence.outputs.verified_base }}", dotnet_text)
        self.assertIn('if [ "$WINDOWS_ROS2_NATIVE_REQUIRED" != "true" ] && [ "$WINDOWS_ROS2_NATIVE_REQUIRED" != "false" ]', dotnet_text)

    def test_windows_ros2_native_patterns_cover_every_native_csproj_and_props_input(self) -> None:
        """Recursively verify every Compile, Import, ProjectReference, AdditionalFiles, Analyzer, and HintPath."""
        excluded_conditions = (
            "IncludeRos2Bridge",
            "IncludeManagerProductionBoundary",
            "IncludeOpenH264EditorSurface",
            "IncludeFoxRunEditorDiscoverySurface",
            "IncludeClientEventManagerSurface",
        )
        queue: list[Path] = [
            ROOT / "Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxgloveSdk.UnitTests.csproj",
            ROOT / "Packages/dev.unity2foxglove.sdk/Tests/Unit/Directory.Build.props",
        ]
        visited: set[Path] = set()
        checked_inputs: set[str] = set()
        while queue:
            project_file = queue.pop(0).resolve()
            if project_file in visited:
                continue
            visited.add(project_file)
            sibling_props = project_file.parent / "Directory.Build.props"
            if sibling_props.is_file() and sibling_props.resolve() not in visited:
                queue.append(sibling_props)
            rel_project = project_file.relative_to(ROOT.resolve()).as_posix()
            self.assertTrue(
                ci_scope.matches_windows_ros2_native(rel_project),
                f"{rel_project} is part of the MSBuild graph but not covered by ci_scope windows_ros2_native",
            )
            base_dir = project_file.parent.relative_to(ROOT.resolve()).as_posix()
            xml_root = ET.fromstring(project_file.read_text(encoding="utf-8"))
            for group in xml_root.findall("ItemGroup"):
                if group.get("Condition") == "'$(IncludeRos2ForUnityNative)' != 'true'":
                    xml_root.remove(group)
            for elem in xml_root.iter():
                tag = elem.tag.split("}")[-1]
                condition = elem.attrib.get("Condition", "")
                if any(marker in condition for marker in excluded_conditions):
                    continue
                raw_paths: list[tuple[str, str]] = []
                if tag in {"Compile", "AdditionalFiles", "Analyzer", "ProjectReference"} and elem.attrib.get("Include"):
                    raw_paths.extend(
                        (tag, item.strip())
                        for item in elem.attrib["Include"].split(";")
                        if item.strip()
                    )
                elif tag == "Import" and elem.attrib.get("Project"):
                    raw_paths.append((tag, elem.attrib["Project"].strip()))
                elif tag == "HintPath" and elem.text and elem.text.strip():
                    raw_paths.append((tag, elem.text.strip()))
                for item_tag, raw in raw_paths:
                    normalized = (
                        raw.replace("$(MSBuildThisFileDirectory)", "")
                        .replace("$(FoxDelegateTargetsRepoRoot)", "")
                        .replace("\\", "/")
                    )
                    if raw.startswith("$(FoxDelegateTargetsRepoRoot)"):
                        resolved = posixpath.normpath(normalized)
                    else:
                        resolved = posixpath.normpath(posixpath.join(base_dir, normalized))
                    sample = resolved.replace("**/*", "Sub/Sample").replace("*", "Sample")
                    checked_inputs.add(sample)
                    self.assertTrue(
                        ci_scope.matches_windows_ros2_native(sample),
                        f"{rel_project} ({item_tag}): {raw} -> {sample} is not covered by ci_scope windows_ros2_native",
                    )
                    if item_tag in {"Import", "ProjectReference"} and "*" not in resolved:
                        nested = ROOT / resolved
                        self.assertTrue(nested.is_file(), f"Missing transitive MSBuild file: {resolved}")
                        queue.append(nested)
        visited_rel = {path.relative_to(ROOT.resolve()).as_posix() for path in visited}
        self.assertIn("Tools/source_text_delegate_targets/FoxDelegateTargets.props", visited_rel)
        self.assertIn("Tools/source_text_delegate_targets/Directory.Build.props", visited_rel)
        self.assertIn("Tools/source_text_delegate_targets/Unity2Foxglove.SourceTextDelegateTargets.csproj", visited_rel)
        self.assertIn("Packages/dev.unity2foxglove.sdk/Tests/FoxgloveSdk.TestSurface.props", visited_rel)
        self.assertIn("Scripts/validation/source_text_delegate_targets.tsv", checked_inputs)
        self.assertTrue(ci_scope.matches_windows_ros2_native("NuGet.config"))
        self.assertGreater(len(checked_inputs), 60)


if __name__ == "__main__":
    unittest.main()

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
import subprocess
import sys
import tempfile
import unittest
from unittest import mock
import xml.etree.ElementTree as ET

from Scripts.release import ci_scope
from Scripts.release.regression_checks.test_release_tooling.foundation import parse_workflow_jobs


ROOT = Path(__file__).resolve().parents[3]
CI_SCOPE_SCRIPT = ROOT / "Scripts" / "release" / "ci_scope.py"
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
    """Build a minimal required_behavior_runs.json payload."""
    runs = {
        "unity-editmode": editmode if editmode is not None else ["Edit.One"],
        "unity-playmode": playmode if playmode is not None else ["Play.One"],
        "windows-ros2-native": windows_native if windows_native is not None else ["WinNative.One"],
        "sdk-xunit": sdk_xunit if sdk_xunit is not None else ["Sdk.One"],
    }
    if bridge_xunit is not None:
        runs["bridge-xunit"] = bridge_xunit
    return json.dumps(runs)


class CiScopeTests(unittest.TestCase):
    """Verify fail-closed core scope evaluation, catalog diffing, and dotnet routing."""

    def test_windows_ros2_native_routing_matches_real_compile_and_runtime_boundaries(self) -> None:
        """Non-ROS2 modules skip windows-ros2-native while every real input triggers it."""
        sdk = "Packages/backends/dev.terun.foxglove"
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
                f"{sdk}/Editor/Shared/TerunManifest/Manifest.cs",
                f"{sdk}/Editor/Shared/TerunDescriptor/Descriptor.cs",
                f"{sdk}/Editor/Shared/TerunServiceSourceEmitter/Emitter.cs",
                f"{sdk}/Editor/Shared/OpenH264/Helper.cs",
                f"{sdk}/Editor/SourceGenerators/src/Generator.cs",
                f"{sdk}/Editor/Terun/TerunManifestWriter.cs",
                f"{sdk}/Editor/Publishers/OpenH264OfficialBinaryManifest.cs",
                f"{sdk}/Tests/Unit/FoxgloveSdk.UnitTests.csproj",
                f"{sdk}/Tests/Unit/Harness/SharedHelper.cs",
                f"{sdk}/Tests/Unit/Harness/PointCloudPipelineReviewTests.cs",
                f"{sdk}/Tests/Unit/Sensors/RosSimulationTimestampContractTests.cs",
                f"{sdk}/Tests/Unit/Ros2ForUnity/TerunRos2CustomContractTests.cs",
                f"{sdk}/Tests/Unit/Decomposed/Harness/PointCloudContractTests.cs",
                f"{sdk}/Tests/FoxgloveSdk.TestSurface.props",
                f"{sdk}/Tests/AdapterCompileStubs/FoxgloveLogHubCompileStubs.cs",
                f"{sdk}/Tests/NativeCompileStubs/Ros2ForUnityNativeCompileStubs.cs",
                f"{sdk}/Tests/Unit/TestHelpers/McapRecordReader.cs",
                f"{sdk}/Tests/Unit/TestHelpers/Decomposed/TerunGenerationDescriptorJsonReader/Part.cs",
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityImuInboundBridge.cs",
                "Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Node.cs",
                "Packages/ros2/dev.terun.ros2.interfaces/Runtime/Msg.cs",
                "Packages/ros2/runtimes/dev.terun.ros2.interfaces.jazzy.win64/Runtime/Foo.dll",
                "NuGet.config",
                "Scripts/release/windows_ros2_native_filter.py",
                "Scripts/validation/verify_required_behavior_runs.py",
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
                "Scripts/validation/plan_audit/audit_lib.py",
                "Packages/backends/dev.terun.rerun/README.md",
                "Packages/backends/dev.terun.rerun/Runtime/Core/RerunRuntime.cs",
                "Packages/backends/dev.terun.rerun/Tests/Runtime/Unity.RerunSDK.Core.Tests/TransportTests.cs",
                "Scripts/smoke/ros2/pointcloud2_inbound_topic_switch/PointCloud2InboundTopicSwitchProbe/Host/LiveRos2Facades.cs",
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Bridge.cs",
                "Tools/ros2_bridge/unity2foxglove_ros2_bridge/README.md",
                "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/Gateway.cs",
                "Tools/foxglove-extensions/terun-publish-panel/package.json",
                "Packages/ros2/runtimes/dev.terun.ros2.runtime.humble.win64/Runtime/Foo.cs",
                "Packages/ros2/runtimes/dev.terun.ros2.runtime.lyrical.win64/Runtime/Foo.cs",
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

    def test_catalog_lane_diffing_rename_protection_and_fail_closed_errors(self) -> None:
        """Catalog edits target only changed lanes, renames stay visible, and bad JSON fails closed."""
        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp) / "repo"
            subprocess.run(["git", "init", "-q", str(repo)], check=True)
            base = _commit_changes(
                repo,
                {
                    ci_scope.CATALOG_PATH: _catalog_json(),
                    "Packages/backends/dev.terun.foxglove/Tests/Unit/OldHelper.cs": "same content\n" * 20,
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

            # 4. Exact-content rename emits D + A (--no-renames); SDK .cs test rename skips Unity while Bridge test rename triggers it.
            subprocess.run(["git", "switch", "--detach", "-q", base], cwd=repo, check=True)
            head_rename = _commit_changes(
                repo,
                {
                    "Packages/backends/dev.terun.foxglove/Tests/Unit/OldHelper.cs": None,
                    "Packages/backends/dev.terun.foxglove/Tests/Unit/RenamedHelper.cs": "same content\n" * 20,
                },
            )
            decision_rename, entries = ci_scope.evaluate_scope(repo, event="pull_request", base=base, head=head_rename)
            self.assertFalse(decision_rename.unity_required)
            self.assertTrue(all(not status.startswith("R") for status, _ in entries))

            subprocess.run(["git", "switch", "--detach", "-q", base], cwd=repo, check=True)
            head_folder_meta = _commit_changes(
                repo,
                {
                    "Packages/backends/dev.terun.foxglove/Tests/Unit/NewFolder.meta": "folder meta\n",
                },
            )
            decision_folder_meta, _ = ci_scope.evaluate_scope(repo, event="pull_request", base=base, head=head_folder_meta)
            self.assertTrue(decision_folder_meta.unity_required)

            # 5. Malformed JSON and valid JSON with invalid catalog structure must fail closed under -I -B.
            invalid_catalogs = (
                ("malformed json", "{not valid json"),
                ("unknown lane", json.dumps({"bogus-lane": ["A.B"]})),
                ("invalid test name", json.dumps({"sdk-xunit": ["Unqualified"]})),
                ("legacy replacements key", json.dumps({"replacements": [], "required_behavior_runs": {"sdk-xunit": ["A.B"]}})),
                ("empty lane list", json.dumps({"sdk-xunit": []})),
                ("duplicate test name", json.dumps({"sdk-xunit": ["A.B", "A.B"]})),
                ("non-list lane value", json.dumps({"sdk-xunit": "A.B"})),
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
                {"Packages/backends/dev.terun.foxglove/Runtime/Foo.cs": "v1\n"},
                "root",
            )
            head = _commit_changes(
                repo,
                {"Packages/backends/dev.terun.foxglove/Runtime/Foo.cs": "v2\n"},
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

    def test_dotnet_scope_workflow_remains_fail_closed(self) -> None:
        """Dotnet workflow wiring must enforce fail-closed scope evaluation."""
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
            "IncludeTerunEditorDiscoverySurface",
            "IncludeClientEventManagerSurface",
        )
        queue: list[Path] = [
            ROOT / "Packages/backends/dev.terun.foxglove/Tests/Unit/FoxgloveSdk.UnitTests.csproj",
            ROOT / "Packages/backends/dev.terun.foxglove/Tests/Unit/Directory.Build.props",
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
                        .replace("\\", "/")
                    )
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
        self.assertIn("Packages/backends/dev.terun.foxglove/Tests/FoxgloveSdk.TestSurface.props", visited_rel)
        self.assertTrue(ci_scope.matches_windows_ros2_native("NuGet.config"))
        self.assertGreater(len(checked_inputs), 60)

    def test_nested_package_folders_preserve_all_scope_gates(self) -> None:
        """Tiered package folders under Packages/ must trigger the same CI gates as flat folders."""
        sdk = "Packages/backends/dev.terun.foxglove"
        rerun = "Packages/backends/dev.terun.rerun"
        runtimes = "Packages/ros2/runtimes"
        cases = (
            ("M", "Packages/backends/dev.example.pkg/Runtime/Feature.cs", dict(unity_required=True)),
            ("M", f"{runtimes}/dev.example.pkg/package.json", dict(unity_required=True)),
            ("M", f"{sdk}/Runtime/IO/Mcap/Writer/McapWriter.cs", dict(windows_ros2_native=True, unity_required=True)),
            ("M", f"{sdk}/Runtime/Schemas/Camera/CameraModel.cs", dict(windows_ros2_native=True, unity_required=True, graphics_required=True)),
            ("M", f"{sdk}/package.json", dict(unity_required=True, graphics_required=True, rerun_modes=("foxglove-only",), rerun_il2cpp="all")),
            ("M", f"{sdk}/Tests/Unit/Harness/PointCloudPipelineContractsTests.cs", {}),
            ("A", f"{sdk}/Tests/Unit/Ros2ForUnity/NewNestedTests.cs", dict(windows_ros2_native=True)),
            ("M", f"{rerun}/Runtime/Core/RerunRuntime.cs", dict(rerun_modes=("rerun-only",), rerun_il2cpp="all", rrd_conformance=True)),
            ("M", f"{rerun}/Editor/RerunManagerEditor.cs", dict(rerun_modes=("rerun-only",))),
            ("M", f"{rerun}/README.md", {}),
            ("M", "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Bridge.cs", dict(windows_ros2_native=True, unity_required=True)),
            ("M", f"{runtimes}/dev.terun.ros2.runtime.humble.win64/Runtime/A.cs", dict(unity_required=True, packaged_typesupport=True, distro_targets="humble")),
            ("M", f"{runtimes}/dev.terun.ros2.interfaces.lyrical.win64/Runtime/A.cs", dict(unity_required=True, packaged_typesupport=True, distro_targets="lyrical")),
            ("M", f"{runtimes}/dev.terun.ros2.runtime.jazzy.win64/Runtime/A.cs", dict(windows_ros2_native=True, unity_required=True, packaged_typesupport=True)),
            ("M", f"{runtimes}/dev.terun.ros2.interfaces.jazzy.win64/Runtime/Foo.dll", dict(windows_ros2_native=True, unity_required=True, packaged_typesupport=True)),
            ("M", "Packages/ros2/dev.terun.ros2.interfaces/Runtime/Msg.cs", dict(windows_ros2_native=True, unity_required=True)),
        )
        for status, changed_path, expected in cases:
            with self.subTest(path=changed_path):
                with mock.patch.object(ci_scope, "_read_changed_entries", return_value=[(status, changed_path)]):
                    decision, _ = ci_scope.evaluate_scope(ROOT, event="pull_request", base="base", head="head", lane="all")
                self.assertEqual(ci_scope.ScopeDecision(**expected), decision, changed_path)

        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp) / "repo"
            subprocess.run(["git", "init", "-q", str(repo)], check=True)
            base = _commit_changes(repo, {"README.md": "base\n"}, "base")
            head = _commit_changes(repo, {"Packages/backends/dev.example.pkg/Runtime/Feature.cs": "class Feature {}\n"}, "nested")
            cli = subprocess.run(
                [sys.executable, "-I", "-B", str(CI_SCOPE_SCRIPT), "--repo", str(repo), "--event", "pull_request", "--base", base, "--head", head, "--json"],
                capture_output=True, text=True, check=False,
            )
            self.assertEqual(0, cli.returncode, cli.stderr)
            self.assertEqual("true", json.loads(cli.stdout)["unity_required"])

    def test_rrd_conformance_routing_covers_adapter_inputs_and_stays_isolated(self) -> None:
        """RRD conformance triggers on Rerun encoding/IO and spec rerun.rrd without triggering self-hosted Unity."""
        rerun = "Packages/backends/dev.terun.rerun"
        adapter_csproj = ROOT / f"{rerun}/Tests/Runtime/Unity.RerunSDK.RrdConformance/Unity.RerunSDK.RrdConformance.csproj"
        adapter_props = adapter_csproj.parent / "Directory.Build.props"
        for project_file in (adapter_csproj, adapter_props):
            rel = project_file.relative_to(ROOT).as_posix()
            self.assertTrue(ci_scope.matches_rrd_conformance(rel), rel)
        base_dir = adapter_csproj.parent.relative_to(ROOT).as_posix()
        xml_root = ET.fromstring(adapter_csproj.read_text(encoding="utf-8"))
        compiled = 0
        for elem in xml_root.iter():
            if elem.tag.split("}")[-1] == "Compile" and elem.attrib.get("Include"):
                raw = elem.attrib["Include"].replace("\\", "/")
                resolved = posixpath.normpath(posixpath.join(base_dir, raw))
                self.assertTrue(ci_scope.matches_rrd_conformance(resolved), resolved)
                compiled += 1
        self.assertGreater(compiled, 30)

        for trigger_path in (
            f"{rerun}/Runtime/Encoding/ManagedRerunEncoder.cs",
            f"{rerun}/Runtime/IO/Rrd/RrdWriter.cs",
            f"{rerun}/Runtime/IO/Rrd/Reading/RrdIndexedReader.cs",
            f"{rerun}/Tests/Runtime/Unity.RerunSDK.RrdConformance/Program.cs",
            "spec/chapters/rerun-rrd.md",
            "spec/vectors/rerun.rrd/container.json",
            "spec/vectors/rerun.rrd/files/official_sample.rrd",
            "spec/tools/compare_rrd.py",
            "spec/tools/test_compare_rrd.py",
            "Scripts/release/ci_scope.py",
            ".github/workflows/rrd-spec-conformance.yml",
        ):
            with self.subTest(trigger=trigger_path):
                with mock.patch.object(ci_scope, "_read_changed_entries", return_value=[("M", trigger_path)]):
                    decision, _ = ci_scope.evaluate_scope(ROOT, event="pull_request", base="base", head="head", lane="rrd")
                self.assertTrue(decision.rrd_conformance, trigger_path)
                if trigger_path.startswith("spec/"):
                    self.assertFalse(decision.unity_required, trigger_path)
                    self.assertFalse(decision.windows_ros2_native, trigger_path)
                    self.assertFalse(decision.rerun_integration, trigger_path)

        for skip_path in (
            "docs/guide.md",
            "spec/vectors/frames.foxglove/position.json",
            "spec/vectors/foxglove.mcap/container.json",
            "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Writer/McapWriter.cs",
            f"{rerun}/README.md",
            f"{rerun}/Editor/RerunManagerEditor.cs",
        ):
            with self.subTest(skip=skip_path):
                with mock.patch.object(ci_scope, "_read_changed_entries", return_value=[("M", skip_path)]):
                    decision, _ = ci_scope.evaluate_scope(ROOT, event="pull_request", base="base", head="head", lane="rrd")
                self.assertFalse(decision.rrd_conformance, skip_path)

        workflow_text = (ROOT / ".github/workflows/rrd-spec-conformance.yml").read_text(encoding="utf-8")
        self.assertIn("Scripts/release/ci_scope.py --lane rrd", workflow_text)
        self.assertIn("needs.rrd_scope.outputs.rrd_conformance == 'true'", workflow_text)
        self.assertIn("--no-deps", workflow_text)
        self.assertIn("rerun-sdk==0.31.4", workflow_text)
        self.assertIn("pyarrow==21.0.0", workflow_text)
        self.assertIn("numpy==2.3.5", workflow_text)


if __name__ == "__main__":
    unittest.main()

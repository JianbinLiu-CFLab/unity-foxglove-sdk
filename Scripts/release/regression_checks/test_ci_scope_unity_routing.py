#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Behavioral tests for Unity, graphics, distro, and Rerun CI scope routing.

"""Unity, graphics, distro-matrix, and Rerun routing tests for Scripts/release/ci_scope.py."""

from __future__ import annotations

import json
from pathlib import Path
import re
import shlex
import subprocess
import tempfile
import unittest
from unittest import mock

from Scripts.package.package_catalog import package_root_for_path
from Scripts.release import ci_scope
from Scripts.release.regression_checks.test_ci_scope import ROOT, _commit_changes
from Scripts.release.regression_checks.test_release_tooling.foundation import parse_workflow_jobs


class CiScopeUnityRoutingTests(unittest.TestCase):
    """Verify Unity compile, graphics, distro, and Rerun product scope routing."""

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
                    {"Packages/dev.terun.ros2.interfaces.typesupport.lyrical.win64/Runtime/A.cs": "x"},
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
                    {"Packages/dev.terun.ros2.interfaces.typesupport.jazzy.win64/Runtime/A.cs": "x"},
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
                    "Sensors/Imu/A", "Components/Publishing/FoxglovePublisherBase", "Components/Manager/TerunTransportCoordinator")),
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

    def test_unity_package_and_assembly_dependencies_keep_their_required_gates(self) -> None:
        """Resolve local package and assembly dependencies before checking Unity and Rerun routing."""
        tracked = subprocess.check_output(
            ["git", "ls-files", "-z", "--", "Packages", "Unity2Foxglove/Assets"], cwd=ROOT, encoding="utf-8",
        )
        paths = [Path(name) for name in tracked.split("\0") if name]

        def package_parts(path: Path) -> tuple[str, tuple[str, ...]] | None:
            """Return (package_id, inner_parts) for a path inside any package folder."""
            split = package_root_for_path(path.as_posix())
            if split is None:
                return None
            pkg_root, inner = split
            return Path(pkg_root).name, Path(inner).parts

        manifests = {
            info[0]: path for path in paths
            if (info := package_parts(path)) is not None and info[1] == ("package.json",)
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
            owner_info = package_parts(path)
            owner = owner_info[0] if owner_info is not None else None
            local_refs = {ref_info[0] for name in assembly.get("references", ())
                          for referenced in assembly_paths.get(name, ())
                          if (ref_info := package_parts(referenced)) is not None}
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

        inputs = [path for path in paths if (info := package_parts(path)) is not None and info[0] in reachable
                  and (info[1][0] in {"Runtime", "Editor", "Plugins", "package.json"} or path in assemblies)]
        missed = [path.as_posix() for path in inputs if not scope(path).unity_required]
        self.assertFalse(missed, missed[:10])

        self.assertNotIn(rerun, reachable)
        for path in paths:
            info = package_parts(path)
            if info is None or info[0] != rerun:
                continue
            decision = scope(path)
            inner = info[1]
            document = inner[0] == "Documentation~" or (len(inner) == 1 and ".md" in path.suffixes)
            self.assertEqual(() if document else ("rerun-only",), decision.rerun_modes, path)
            self.assertFalse(decision.unity_required, path)

        for distro in ("humble", "jazzy", "lyrical"):
            for family in ("unity2foxglove.ros2forunity.runtime", "terun.ros2.interfaces.typesupport"):
                package = f"dev.{family}.{distro}.win64"
                for path in (
                    manifests[package],
                    *(p for p in assemblies if (info := package_parts(p)) is not None and info[0] == package),
                ):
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


if __name__ == "__main__":
    unittest.main()

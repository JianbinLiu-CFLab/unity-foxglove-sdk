#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Compute fail-closed module-aware self-hosted CI scope from Git changes.

"""Single-authority module-aware scope classifier for self-hosted CI lanes.

All Git diff queries disable rename detection (`--no-renames`) and fail closed
on missing revisions, malformed diff output, or unreadable behavior catalogs.
"""

from __future__ import annotations

import argparse
from dataclasses import dataclass
import importlib.util
import json
import os
from pathlib import Path
import re
import subprocess
import sys


EMPTY_TREE_SHA = "4b825dc642cb6eb9a060e54bf8d69288fbee4904"
ZERO_SHA = "0" * 40
CATALOG_PATH = "Scripts/validation/source_text_ratchet_replacements.json"
UNITY_WORKFLOW_PATH = ".github/workflows/unity-compile.yml"

_WINDOWS_ROS2_NATIVE_PATTERNS = (
    re.compile(r"^Packages/dev\.unity2foxglove\.rerun/(?:Runtime/|Tests/Unit/)"),
    re.compile(r"^Scripts/release/regression_checks/test_release_tooling/rerun_dependency_lock\.json$"),
    re.compile(
        r"^Scripts/smoke/ros2/pointcloud2_inbound_topic_switch/"
        r"PointCloud2InboundTopicSwitchProbe/Host/(?:LiveRos2Facades|BridgeHarness)\.cs$"
    ),
    re.compile(r"^Packages/dev\.unity2foxglove\.sdk/Runtime/"),
    re.compile(
        r"^Packages/dev\.unity2foxglove\.sdk/Editor/"
        r"(?:Certificates/|Shared/|SourceGenerators/src/|FoxRun/|Publishers/OpenH264OfficialBinaryManifest\.cs$)"
    ),
    re.compile(
        r"^Packages/dev\.unity2foxglove\.sdk/Tests/"
        r"(?:Unit/|AdapterCompileStubs/|NativeCompileStubs/|FoxgloveSdk\.TestSurface\.props$)"
    ),
    re.compile(
        r"^Packages/dev\.unity2foxglove\.sdk/Tests/Runtime/"
        r"(?:(?:McapRecordReader|FoxgloveProtoSampleFactory|ValidationCategory|ValidationEvidence|"
        r"PhaseValidationCase|PhaseValidationSourceHelpers|PhaseRos2ForUnityValidationHelpers|"
        r"FoxRunGenerationDescriptorJsonReader|Ros2ForUnitySubscriptionHubSourceComposer)\.cs$|"
        r"Schemas/AllSchemasMcapGenerator\.cs$|"
        r"Decomposed/(?:PhaseValidationSourceHelpers|FoxRunGenerationDescriptorJsonReader)/)"
    ),
    re.compile(r"^Packages/dev\.unity2foxglove\.ros2forunity/"),
    re.compile(r"^Packages/dev\.unity2foxglove\.ros2forunity\.runtime\.jazzy\.win64/"),
    re.compile(r"^Packages/dev\.unity2foxglove\.foxrun\.ros2\.interfaces/"),
    re.compile(r"^Packages/dev\.unity2foxglove\.foxrun\.ros2\.interfaces\.typesupport\.jazzy\.win64/"),
    re.compile(r"^Tools/source_text_delegate_targets/"),
    re.compile(r"^Scripts/validation/source_text_delegate_targets\.tsv$"),
    re.compile(r"^NuGet\.config$"),
    re.compile(r"^Scripts/validation/source_text_inventory_behavior\.py$"),
    re.compile(r"^Scripts/release/(?:ci_scope|ci_scope_unit_native|push_evidence|windows_ros2_native_filter)\.py$"),
    re.compile(r"^\.github/workflows/(?:dotnet-tests|windows-ros2-native)\.yml$"),
)

_UNITY_IMPORT_SENSITIVE_PATTERN = re.compile(
    r"^(?:Packages/[^/]+/(?:Runtime|Editor|Plugins|Tests/(?:Runtime|Unit))/|"
    r"Packages/[^/]+/package\.json$|"
    r"Unity2Foxglove/(?:Assets|Packages|ProjectSettings)/|"
    r".*\.(?:asmdef|asmref|meta)$)"
)
_SDK_NON_IMPORT_TEST_PREFIXES = (
    "Packages/dev.unity2foxglove.sdk/Tests/Runtime/",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/",
)
_HUMBLE_DISTRO_PATTERN = re.compile(
    r"^Packages/dev\.unity2foxglove\."
    r"(?:ros2forunity\.runtime|foxrun\.ros2\.interfaces\.typesupport)\.humble\.win64/"
)
_LYRICAL_DISTRO_PATTERN = re.compile(
    r"^Packages/dev\.unity2foxglove\."
    r"(?:ros2forunity\.runtime|foxrun\.ros2\.interfaces\.typesupport)\.lyrical\.win64/"
)
_JAZZY_TYPESUPPORT_PATTERN = re.compile(
    r"^Packages/dev\.unity2foxglove\."
    r"(?:ros2forunity\.runtime|foxrun\.ros2\.interfaces\.typesupport)\.jazzy\.win64/"
)
_SHARED_TYPESUPPORT_PATTERN = re.compile(
    r"^Scripts/smoke/ros2/(?:packaged_typesupport/|run_packaged_typesupport\.py$)"
)
_UNITY_GATE_INPUTS = frozenset({
    UNITY_WORKFLOW_PATH,
    "Scripts/release/ci_scope.py",
    "Scripts/release/ci_scope_unit_native.py",
    "Scripts/release/push_evidence.py",
})
_SHARED_DISTRO_EXACT_PATHS = _UNITY_GATE_INPUTS | frozenset(
    {
        "Scripts/release/restore_unity_distro_workspace.py",
        "Scripts/release/run_unity_batch_compile.py",
        "Scripts/release/run_unity_tests.py",
        "Unity2Foxglove/Assets/Tests/EditMode/R2fuExecutorRace/R2fuShutdownReadinessTests.cs",
        "Unity2Foxglove/Assets/Tests/PlayMode/R2fuExecutorRace/R2fuExecutorRacePlayModeTests.cs",
    }
)
_GRAPHICS_ACCEPTANCE_PATTERNS = (
    re.compile(
        r"^Packages/dev\.unity2foxglove\.sdk/(?:Runtime|Editor|Plugins)/.*"
        r"(?:Camera|Video|Shader|Graphics|Material|Render|OpenH264|MediaFoundation|StbImageWriteSharp)",
        re.IGNORECASE,
    ),
    re.compile(r"^Packages/dev\.unity2foxglove\.sdk/Runtime/Components/"
               r"(?:Manager/(?:Decomposed/)?FoxgloveManager|Publishing/)"),
    re.compile(r"^Packages/dev\.unity2foxglove\.sdk/(?:package\.json$|Runtime/.*\.(?:asmdef|asmref)(?:\.meta)?$)"),
    re.compile(r"^(?:Unity2Foxglove/(?:Packages|ProjectSettings)/|"
               r"Unity2Foxglove/Assets/(?:Settings|Rendering|Shaders|Materials)/)"),
    re.compile(r"^Unity2Foxglove/Assets/.*\.(?:shader|shadergraph|hlsl|cginc|compute|mat)(?:\.meta)?$", re.IGNORECASE),
    re.compile(r"^Unity2Foxglove/Assets/Tests/PlayMode(?:/|\.meta$)"),
    re.compile(r"^Scripts/release/run_(?:unity_tests|unity_batch_compile)\.py$"),
)
_RERUN_EDITOR_PATTERN = re.compile(
    r"^Packages/dev\.unity2foxglove\.ros2bridge/(?:Runtime/|package\.json$)|"
    r"^Packages/dev\.unity2foxglove\.rerun/|"
    r"^Packages/dev\.unity2foxglove\.sdk/Runtime/(?:Sensors/(?:Imu|Lidar)/|"
    r"Schemas/(?:Camera|Imu|PointCloud|Proto/(?:Publishers|Builders))/|"
    r"Components/Publishing/FoxglovePublisherBase(?:\.\w+)?\.cs$)|"
    r"^Scripts/release/regression_checks/"
    r"(?:test_rerun_dependency_gates|test_rerun_sensor_evidence|"
    r"test_release_tooling/rerun_dependency_uniqueness_tests)\.py$"
)
_RERUN_COMBINED_IL2CPP_PATTERN = re.compile(
    r"^Packages/dev\.unity2foxglove\.rerun/(?:Runtime/|package\.json$)|"
    r"^Packages/dev\.unity2foxglove\.sdk/Runtime/Components/"
    r"(?:FoxRun/Transport/|Manager/(?:Decomposed/)?(?:FoxRunTransportCoordinator|"
    r"FoxgloveManager\.FoxRun(?:TransportProviders|Publishing))(?:\.cs$|/))"
)
_RERUN_ALL_IL2CPP_PATTERN = re.compile(
    r"^Packages/dev\.unity2foxglove\.sdk/(?:Plugins/|Runtime/Plugins/|package\.json$|"
    r"(?:Runtime|Editor)/.*\.(?:asmdef|asmref)(?:\.meta)?$)|"
    r"^Unity2Foxglove/ProjectSettings/Project(?:Settings\.asset|Version\.txt)$|"
    r"^Scripts/release/(?:run_rerun_integration_validation\.py|rerun_integration/[^/]+\.py|"
    r"regression_checks/test_release_tooling/rerun_dependency_lock\.json)$"
)


@dataclass(frozen=True)
class ScopeDecision:
    """Resolved fail-closed CI scope across dotnet and Unity self-hosted lanes."""

    windows_ros2_native: bool = False
    unity_required: bool = False
    graphics_required: bool = False
    packaged_typesupport: bool = False
    distro_targets: str = "none"
    rerun_integration: bool = False
    rerun_il2cpp: str = "none"

    @property
    def distro_compile(self) -> bool:
        """Return whether any non-Jazzy distro compile matrix leg must run."""
        return self.distro_targets != "none"

    def to_output_map(self) -> dict[str, str]:
        """Serialize every scope field as GitHub Actions lowercase string outputs."""
        matrix = ("humble", "lyrical") if self.distro_targets == "both" else (self.distro_targets,)
        return {
            "windows_ros2_native": str(self.windows_ros2_native).lower(),
            "unity_required": str(self.unity_required).lower(),
            "graphics_required": str(self.graphics_required).lower(),
            "packaged_typesupport": str(self.packaged_typesupport).lower(),
            "distro_compile": str(self.distro_compile).lower(),
            "distro_targets": self.distro_targets,
            "distro_matrix": json.dumps(matrix, separators=(",", ":")),
            "rerun_integration": str(self.rerun_integration).lower(),
            "rerun_il2cpp": self.rerun_il2cpp,
        }


def _run_git(repo: Path, arguments: list[str]) -> bytes:
    """Execute one Git command against repo and fail closed on nonzero exit."""
    completed = subprocess.run(
        ["git", *arguments],
        cwd=repo,
        capture_output=True,
        check=False,
        timeout=60,
    )
    if completed.returncode != 0:
        stderr = completed.stderr.decode("utf-8", errors="replace").strip()
        raise RuntimeError(f"git {' '.join(arguments)} failed ({completed.returncode}): {stderr}")
    return completed.stdout


def _read_changed_entries(repo: Path, diff_base: str, head: str) -> list[tuple[str, str]]:
    """Return (status, path) pairs between diff_base and head without rename detection."""
    raw = _run_git(repo, ["diff", "--no-renames", "--name-status", "-z", diff_base, head, "--"])
    if not raw:
        return []
    tokens = raw.split(b"\x00")
    if tokens and tokens[-1] == b"":
        tokens.pop()
    if len(tokens) % 2 != 0:
        raise RuntimeError("Malformed NUL-delimited git diff --name-status output.")
    entries: list[tuple[str, str]] = []
    for index in range(0, len(tokens), 2):
        status = tokens[index].decode("utf-8", errors="strict")
        path = tokens[index + 1].decode("utf-8", errors="strict")
        entries.append((status, path))
    return entries


def _load_unit_native_scope_helper():
    """Load ci_scope_unit_native without relying on sys.path."""
    helper_path = Path(__file__).resolve().parent / "ci_scope_unit_native.py"
    spec = importlib.util.spec_from_file_location("_u2f_ci_scope_unit_native", helper_path)
    if spec is None or spec.loader is None:
        raise RuntimeError(f"Unable to load unit native scope helper from {helper_path}")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _load_behavior_catalog_validator():
    """Load source_text_inventory_behavior read-only without relying on sys.path."""
    validator_path = Path(__file__).resolve().parents[1] / "validation" / "source_text_inventory_behavior.py"
    spec = importlib.util.spec_from_file_location("_u2f_source_text_inventory_behavior", validator_path)
    if spec is None or spec.loader is None:
        raise RuntimeError(f"Unable to load behavior catalog validator from {validator_path}")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _read_catalog_lanes(repo: Path, revision: str, exists: bool) -> dict[str, set[str]]:
    """Read and validate required_behavior_runs via source_text_inventory_behavior."""
    if not exists or revision == EMPTY_TREE_SHA:
        return {}
    validator = _load_behavior_catalog_validator()
    document = validator.approval_document(repo, revision)
    runs = validator.registered_runs(document)
    grouped: dict[str, set[str]] = {lane: set() for lane in validator.LANES}
    for lane, method_name in runs:
        grouped[lane].add(method_name)
    return grouped


def _rerun_workflow_build_inputs(workflow: str) -> tuple[str, ...] | None:
    """Read Rerun execution inputs from the checked-in workflow layout."""
    workflow = workflow.replace("\r\n", "\n")
    if re.search(r"(?m)^(?![ \t#]|[A-Za-z0-9_-]+:)\S", workflow):
        return None
    job = re.search(r"(?ms)^  unity_rerun_integration:[ \t]*\n(.*?)(?=^  \S|\Z)", workflow)
    if job is None:
        return None
    header, separator, steps = job[1].partition("\n    steps:\n")
    if not separator or "run_rerun_integration_validation.py" not in steps:
        return None
    inputs = [re.sub(r"(?m)^    (?:name|needs|if|concurrency):[^\n]*(?:\n {6,}[^\n]*)*", "", header)]
    for step in re.split(r"(?m)(?=^      - \S)", steps):
        if not re.search(r"(?m)^        uses: actions/upload-artifact@", step):
            inputs.append(re.sub(r"(?m)^      - name:[^\n]*", "      - name:", step).strip())
    inputs.extend(re.findall(r"(?ms)^(?:env|defaults|permissions):.*?(?=^\S|\Z)", workflow))
    for alias in re.findall(r"(?m)^      - \*([A-Za-z0-9_-]+)", steps):
        anchors = re.findall(rf"(?ms)^      - &{re.escape(alias)}\b[^\n]*\n.*?(?=^ {{0,6}}\S|\Z)", workflow)
        if not anchors:
            return None
        inputs.extend(anchors)
    return tuple(part.strip() for part in inputs)


def _rerun_workflow_build_changed(repo: Path, base: str, head: str, status: str) -> bool:
    """Require full Player validation for changed or unreadable Rerun build inputs."""
    if status != "M":
        return True
    try:
        old = _run_git(repo, ["show", f"{base}:{UNITY_WORKFLOW_PATH}"]).decode("utf-8")
        new = _run_git(repo, ["show", f"{head}:{UNITY_WORKFLOW_PATH}"]).decode("utf-8")
    except (OSError, RuntimeError, ValueError, subprocess.SubprocessError):
        return True
    old_inputs = _rerun_workflow_build_inputs(old)
    return old_inputs is None or old_inputs != _rerun_workflow_build_inputs(new)


def matches_windows_ros2_native(path: str) -> bool:
    """Return True when path is an input to Windows: ROS2 Native xUnit."""
    return any(pattern.search(path) for pattern in _WINDOWS_ROS2_NATIVE_PATTERNS)


def _is_sdk_non_import_test_change(status: str, path: str) -> bool:
    """Return whether a change stays within the exempted SDK unit/runtime test subset."""
    if not path.startswith(_SDK_NON_IMPORT_TEST_PREFIXES):
        return False
    suffix = Path(path).suffix.lstrip(".")
    return f"{status}:{suffix}" in {"M:cs", "M:csproj", "D:cs", "D:meta"}


def _resolve_distro_targets(humble: bool, lyrical: bool) -> str:
    """Combine per-distro trigger booleans into a canonical distro_targets token."""
    if humble and lyrical:
        return "both"
    if humble:
        return "humble"
    if lyrical:
        return "lyrical"
    return "none"


def evaluate_scope(
    repo: Path,
    *,
    event: str,
    head: str,
    base: str = "",
    before: str = "",
    distro_input: str = "both",
    rerun_input: str = "skip",
    push_covered: bool = False,
    lane: str = "all",
) -> tuple[ScopeDecision, list[tuple[str, str]]]:
    """Classify changed paths in repo into fail-closed self-hosted CI requirements."""
    if lane not in {"all", "dotnet", "unity"}:
        raise ValueError(f"Unsupported lane: {lane}")
    if event not in {"pull_request", "push", "workflow_dispatch", "schedule"}:
        raise ValueError(f"Unsupported GitHub event: {event}")

    if event == "schedule":
        return (
            ScopeDecision(
                windows_ros2_native=True,
                unity_required=True,
                graphics_required=True,
                packaged_typesupport=True,
                distro_targets="both",
                rerun_integration=True,
                rerun_il2cpp="all",
            ),
            [],
        )

    if event == "workflow_dispatch":
        distro_normalized = (distro_input or "both").strip()
        if distro_normalized not in {"none", "humble", "lyrical", "both"}:
            raise ValueError(f"Unsupported distro input: {distro_input}")
        rerun_normalized = (rerun_input or "skip").strip()
        if rerun_normalized not in {"skip", "editor", "il2cpp"}:
            raise ValueError(f"Unsupported rerun input: {rerun_input}")
        rerun_integration = rerun_normalized in {"editor", "il2cpp"}
        rerun_il2cpp = "all" if rerun_normalized == "il2cpp" else "none"
        return (
            ScopeDecision(
                windows_ros2_native=True,
                unity_required=True,
                graphics_required=True,
                packaged_typesupport=True,
                distro_targets=distro_normalized,
                rerun_integration=rerun_integration,
                rerun_il2cpp=rerun_il2cpp,
            ),
            [],
        )

    if not head.strip():
        raise ValueError("head revision is required.")

    if event == "push" and push_covered:
        return ScopeDecision(), []

    if event == "pull_request":
        diff_base = base.strip()
        if not diff_base or diff_base == ZERO_SHA:
            raise ValueError("pull_request scope requires a non-empty base SHA.")
    else:
        diff_base = before.strip()
        if not diff_base or diff_base == ZERO_SHA:
            diff_base = EMPTY_TREE_SHA

    entries = _read_changed_entries(repo, diff_base, head.strip())
    windows_ros2_native = False
    unity_required = False
    graphics_required = False
    packaged_typesupport = False
    humble_distro = False
    lyrical_distro = False
    rerun_integration = False
    rerun_il2cpp = "none"
    catalog_status: str | None = None
    unit_native_candidates: list[tuple[str, str]] = []
    unit_native_helper = _load_unit_native_scope_helper()

    for status, path in entries:
        if path == CATALOG_PATH:
            catalog_status = status

        if matches_windows_ros2_native(path):
            if unit_native_helper.is_sdk_unit_cs_or_meta(path):
                unit_native_candidates.append((status, path))
            else:
                windows_ros2_native = True

        if not _is_sdk_non_import_test_change(status, path) and _UNITY_IMPORT_SENSITIVE_PATTERN.search(path):
            unity_required = True

        if path in _UNITY_GATE_INPUTS or any(pattern.search(path) for pattern in _GRAPHICS_ACCEPTANCE_PATTERNS):
            graphics_required = True

        if _HUMBLE_DISTRO_PATTERN.search(path):
            humble_distro = True
            packaged_typesupport = True
            unity_required = True
        if _LYRICAL_DISTRO_PATTERN.search(path):
            lyrical_distro = True
            packaged_typesupport = True
            unity_required = True
        if _JAZZY_TYPESUPPORT_PATTERN.search(path):
            packaged_typesupport = True
            unity_required = True
        if _SHARED_TYPESUPPORT_PATTERN.search(path) or path in _SHARED_DISTRO_EXACT_PATHS:
            humble_distro = True
            lyrical_distro = True
            packaged_typesupport = True
            unity_required = True

        if path in _UNITY_GATE_INPUTS or _RERUN_EDITOR_PATTERN.search(path):
            rerun_integration = True
        if _RERUN_COMBINED_IL2CPP_PATTERN.search(path):
            rerun_integration = True
            if rerun_il2cpp != "all":
                rerun_il2cpp = "combined-positive"
        if _RERUN_ALL_IL2CPP_PATTERN.search(path) or (
            path == UNITY_WORKFLOW_PATH and _rerun_workflow_build_changed(repo, diff_base, head.strip(), status)
        ):
            rerun_integration = True
            rerun_il2cpp = "all"

    if catalog_status is not None:
        base_runs = _read_catalog_lanes(repo, diff_base, catalog_status != "A")
        head_runs = _read_catalog_lanes(repo, head.strip(), catalog_status != "D")
        if (
            base_runs.get("unity-editmode", set()) != head_runs.get("unity-editmode", set())
            or base_runs.get("unity-playmode", set()) != head_runs.get("unity-playmode", set())
        ):
            unity_required = True
        if base_runs.get("windows-ros2-native", set()) != head_runs.get("windows-ros2-native", set()):
            windows_ros2_native = True
        registered_native_runs: set[str] | None = (
            base_runs.get("windows-ros2-native", set())
            | head_runs.get("windows-ros2-native", set())
        )
    else:
        registered_native_runs = None

    if not windows_ros2_native and unit_native_candidates:
        if registered_native_runs is None:
            try:
                registered_native_runs = _read_catalog_lanes(repo, head.strip(), True).get(
                    "windows-ros2-native", set()
                )
            except Exception:
                registered_native_runs = None
        if unit_native_helper.any_candidate_requires_native(
            repo, diff_base, head.strip(), unit_native_candidates, registered_native_runs
        ):
            windows_ros2_native = True

    if rerun_integration or graphics_required:
        unity_required = True

    decision = ScopeDecision(
        windows_ros2_native=windows_ros2_native,
        unity_required=unity_required,
        graphics_required=graphics_required,
        packaged_typesupport=packaged_typesupport,
        distro_targets=_resolve_distro_targets(humble_distro, lyrical_distro),
        rerun_integration=rerun_integration,
        rerun_il2cpp=rerun_il2cpp,
    )
    return decision, entries


def _write_github_output(output_path: Path, values: dict[str, str]) -> None:
    """Append resolved key=value outputs to the GitHub Actions output file."""
    with output_path.open("a", encoding="utf-8") as handle:
        for key, value in values.items():
            handle.write(f"{key}={value}\n")


def main(argv: list[str] | None = None) -> int:
    """CLI entrypoint for evaluating self-hosted CI scope."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repo", type=Path, default=Path("."))
    parser.add_argument("--lane", choices=("all", "dotnet", "unity"), default="all")
    parser.add_argument("--event", required=True)
    parser.add_argument("--head", default="")
    parser.add_argument("--base", default="")
    parser.add_argument("--before", default="")
    parser.add_argument("--distro-input", default="both")
    parser.add_argument("--rerun-input", default="skip")
    parser.add_argument("--push-covered", default="false")
    parser.add_argument("--github-output", default=os.environ.get("GITHUB_OUTPUT", ""))
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args(argv)

    push_covered = args.push_covered.strip().lower() == "true"
    decision, entries = evaluate_scope(
        args.repo,
        event=args.event.strip(),
        head=args.head,
        base=args.base,
        before=args.before,
        distro_input=args.distro_input,
        rerun_input=args.rerun_input,
        push_covered=push_covered,
        lane=args.lane,
    )
    outputs = decision.to_output_map()
    if args.github_output:
        _write_github_output(Path(args.github_output), outputs)

    if args.json:
        print(json.dumps(outputs, indent=2, sort_keys=True))
    else:
        print(f"Changed paths ({len(entries)}):")
        for status, path in entries:
            print(f"  - {status} {path}")
        for key, value in outputs.items():
            print(f"{key}={value}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

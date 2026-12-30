#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Synchronize the Full Demo Visualization source files between
# the live Unity2Foxglove demo project, the package Samples~ source, and
# an optional Unity project that has imported the sample.
# Usage: python Scripts/samples/sync_full_demo.py --dry-run
# Inputs: Live demo assets, package Samples~ target, optional Unity project/sample path.
# Outputs: Copies or reports changed Full Demo sample files.

from __future__ import annotations

import argparse
import filecmp
import re
import shutil
import sys
from dataclasses import dataclass
from pathlib import Path


# Number of parent directories between this script and the repository root.
REPO_ROOT_PARENT_DEPTH = 2

# Process exit codes returned by this synchronization CLI.
EXIT_SUCCESS = 0
EXIT_FAILURE = 1

# Candidate list handling for imported sample auto-discovery.
MAX_AUTODETECTED_IMPORTED_SAMPLE_ROOTS = 1
FIRST_CANDIDATE_INDEX = 0

# Counters used in the final sync summary.
INITIAL_CHANGED_COUNT = 0
CHANGE_INCREMENT = 1

ROOT = Path(__file__).resolve().parents[REPO_ROOT_PARENT_DEPTH]

# Source roots in the live Unity demo project.
DEMO_ASSETS = ROOT / "Unity2Foxglove" / "Assets"
DEMO_CONFIGS = ROOT / "Unity2Foxglove" / "Configs"
FULL_DEMO_VISUALIZATION_SCRIPTS = DEMO_ASSETS / "Scripts" / "FullDemoVisualization"
TERUN_SCRIPTS = DEMO_ASSETS / "Scripts" / "Terun"

# Destination root for the package sample that is shipped to Unity users.
PACKAGE_SAMPLE = ROOT / "Packages" / "backends" / "dev.terun.foxglove" / "Samples~" / "FullDemoVisualization"

# Fields that are useful in the live demo during local acceptance testing but
# must stay portable in the packaged/imported sample.
PORTABLE_FULL_DEMO_SCENE_OVERRIDES = (
    ("_transportMode", "_transportMode: 0"),
    ("_replayFilePath", "_replayFilePath:"),
    ("_recordingDirectory", "_recordingDirectory:"),
    ("_certificatePfxPath", "_certificatePfxPath:"),
    ("_certificatePassword", "_certificatePassword:"),
    ("_rootCaDistributorEnabled", "_rootCaDistributorEnabled: 0"),
    ("_rootCaFilePath", "_rootCaFilePath:"),
    ("_sharedToken", "_sharedToken:"),
)
FOXGLOVE_MANAGER_SCRIPT_GUID = "afc2d6291bf7eb743b8c49690ebc3c6f"
FOXGLOVE_MANAGER_SCRIPT_MARKER = f"guid: {FOXGLOVE_MANAGER_SCRIPT_GUID},"
UNITY_DOCUMENT_SPLIT_PATTERN = re.compile(r"(?=^--- !u!)", re.MULTILINE)
PORTABLE_FULL_DEMO_SCENE_FIELD_PATTERN = re.compile(r"^(\s*)(_[A-Za-z0-9]+):")
PORTABLE_FULL_DEMO_SCENE_EXPECTED_VALUES = {
    field: replacement.split(":", 1)[1].strip()
    for field, replacement in PORTABLE_FULL_DEMO_SCENE_OVERRIDES
}


@dataclass(frozen=True)
class FileMap:
    """Maps one live-demo source file to its packaged sample destination."""

    demo: Path
    sample: Path


# Canonical list of files mirrored between the live demo and package sample.
FILE_MAPS = (
    FileMap(DEMO_CONFIGS / "FoxgloveFullLayout.json", PACKAGE_SAMPLE / "FoxgloveFullLayout.json"),
    FileMap(DEMO_ASSETS / "Scenes" / "SampleScene.unity", PACKAGE_SAMPLE / "Scenes" / "FullDemoVisualization.unity"),
    FileMap(DEMO_ASSETS / "Scenes" / "SampleScene.unity.meta", PACKAGE_SAMPLE / "Scenes" / "FullDemoVisualization.unity.meta"),
    FileMap(FULL_DEMO_VISUALIZATION_SCRIPTS / "FoxgloveDemoSetup.cs", PACKAGE_SAMPLE / "Scripts" / "FoxgloveDemoSetup.cs"),
    FileMap(FULL_DEMO_VISUALIZATION_SCRIPTS / "FoxgloveDemoSetup.cs.meta", PACKAGE_SAMPLE / "Scripts" / "FoxgloveDemoSetup.cs.meta"),
    FileMap(FULL_DEMO_VISUALIZATION_SCRIPTS / "MouseDragCube.cs", PACKAGE_SAMPLE / "Scripts" / "MouseDragCube.cs"),
    FileMap(FULL_DEMO_VISUALIZATION_SCRIPTS / "MouseDragCube.cs.meta", PACKAGE_SAMPLE / "Scripts" / "MouseDragCube.cs.meta"),
    FileMap(FULL_DEMO_VISUALIZATION_SCRIPTS / "TestLog.cs", PACKAGE_SAMPLE / "Scripts" / "TestLog.cs"),
    FileMap(FULL_DEMO_VISUALIZATION_SCRIPTS / "TestLog.cs.meta", PACKAGE_SAMPLE / "Scripts" / "TestLog.cs.meta"),
    FileMap(
        FULL_DEMO_VISUALIZATION_SCRIPTS / "TestLog.MessagePack.cs",
        PACKAGE_SAMPLE / "Scripts" / "TestLog.MessagePack.cs",
    ),
    FileMap(
        FULL_DEMO_VISUALIZATION_SCRIPTS / "TestLog.MessagePack.cs.meta",
        PACKAGE_SAMPLE / "Scripts" / "TestLog.MessagePack.cs.meta",
    ),
    FileMap(
        TERUN_SCRIPTS / "TerunTriggerTelemetrySmoke.cs",
        PACKAGE_SAMPLE / "Scripts" / "TerunTriggerTelemetrySmoke.cs",
    ),
    FileMap(
        TERUN_SCRIPTS / "TerunTriggerTelemetrySmoke.cs.meta",
        PACKAGE_SAMPLE / "Scripts" / "TerunTriggerTelemetrySmoke.cs.meta",
    ),
    FileMap(DEMO_ASSETS / "Settings" / "DefaultVolumeProfile.asset", PACKAGE_SAMPLE / "Settings" / "DefaultVolumeProfile.asset"),
    FileMap(DEMO_ASSETS / "Settings" / "DefaultVolumeProfile.asset.meta", PACKAGE_SAMPLE / "Settings" / "DefaultVolumeProfile.asset.meta"),
    FileMap(DEMO_ASSETS / "Settings" / "Mobile_Renderer.asset", PACKAGE_SAMPLE / "Settings" / "Mobile_Renderer.asset"),
    FileMap(DEMO_ASSETS / "Settings" / "Mobile_Renderer.asset.meta", PACKAGE_SAMPLE / "Settings" / "Mobile_Renderer.asset.meta"),
    FileMap(DEMO_ASSETS / "Settings" / "Mobile_RPAsset.asset", PACKAGE_SAMPLE / "Settings" / "Mobile_RPAsset.asset"),
    FileMap(DEMO_ASSETS / "Settings" / "Mobile_RPAsset.asset.meta", PACKAGE_SAMPLE / "Settings" / "Mobile_RPAsset.asset.meta"),
    FileMap(DEMO_ASSETS / "Settings" / "PC_Renderer.asset", PACKAGE_SAMPLE / "Settings" / "PC_Renderer.asset"),
    FileMap(DEMO_ASSETS / "Settings" / "PC_Renderer.asset.meta", PACKAGE_SAMPLE / "Settings" / "PC_Renderer.asset.meta"),
    FileMap(DEMO_ASSETS / "Settings" / "PC_RPAsset.asset", PACKAGE_SAMPLE / "Settings" / "PC_RPAsset.asset"),
    FileMap(DEMO_ASSETS / "Settings" / "PC_RPAsset.asset.meta", PACKAGE_SAMPLE / "Settings" / "PC_RPAsset.asset.meta"),
    FileMap(DEMO_ASSETS / "Settings" / "SampleSceneProfile.asset", PACKAGE_SAMPLE / "Settings" / "SampleSceneProfile.asset"),
    FileMap(DEMO_ASSETS / "Settings" / "SampleSceneProfile.asset.meta", PACKAGE_SAMPLE / "Settings" / "SampleSceneProfile.asset.meta"),
    FileMap(DEMO_ASSETS / "Settings" / "UniversalRenderPipelineGlobalSettings.asset", PACKAGE_SAMPLE / "Settings" / "UniversalRenderPipelineGlobalSettings.asset"),
    FileMap(DEMO_ASSETS / "Settings" / "UniversalRenderPipelineGlobalSettings.asset.meta", PACKAGE_SAMPLE / "Settings" / "UniversalRenderPipelineGlobalSettings.asset.meta"),
)


def rel(path: Path, root: Path = ROOT) -> str:
    """Format a path relative to a root when possible."""
    try:
        return path.resolve().relative_to(root.resolve()).as_posix()
    except ValueError:
        return str(path)


def resolve_path(path: str | None, base: Path = ROOT) -> Path | None:
    """Resolve an optional CLI path relative to a base directory."""
    if path is None:
        return None
    p = Path(path)
    if not p.is_absolute():
        p = base / p
    return p.resolve()


def imported_sample_root(target_project: Path | None, explicit_path: Path | None) -> Path:
    """Locate the imported Full Demo sample root in an external Unity project."""
    if explicit_path is not None:
        return explicit_path
    if target_project is None:
        raise ValueError("--target-project is required when --imported-sample-path is omitted")

    samples_root = target_project / "Assets" / "Samples"
    if not samples_root.exists():
        raise FileNotFoundError(f"Imported sample root was not found: {samples_root}")

    candidates = []
    for scene in samples_root.rglob("FullDemoVisualization.unity"):
        root = scene.parent.parent
        if (root / "Scripts" / "MouseDragCube.cs").exists():
            candidates.append(root)

    if not candidates:
        raise FileNotFoundError(
            "Could not find an imported Full Demo Visualization sample under "
            f"{samples_root}. Re-import the sample or pass --imported-sample-path."
        )
    if len(candidates) > MAX_AUTODETECTED_IMPORTED_SAMPLE_ROOTS:
        joined = ", ".join(str(p) for p in candidates)
        raise RuntimeError(f"Multiple imported Full Demo samples found; pass --imported-sample-path. Candidates: {joined}")
    return candidates[FIRST_CANDIDATE_INDEX]


def sample_relative(sample_path: Path) -> Path:
    """Return a package-sample path relative to the sample root."""
    return sample_path.relative_to(PACKAGE_SAMPLE)


def imported_maps(imported_root: Path, source: str) -> list[tuple[Path, Path]]:
    """Build copy pairs for syncing files into an imported sample."""
    pairs = []
    for item in FILE_MAPS:
        sample_rel = sample_relative(item.sample)
        src = item.sample if source == "package" else item.demo
        dst = imported_root / sample_rel
        pairs.append((src, dst))
    return pairs


def is_demo_scene_to_sample_copy(src: Path, dst: Path) -> bool:
    """Return true when copying the live demo scene into a sample location."""
    demo_scene = DEMO_ASSETS / "Scenes" / "SampleScene.unity"
    return src.resolve() == demo_scene.resolve() and dst.name == "FullDemoVisualization.unity"


def with_line_ending(line: str, content: str) -> str:
    """Return content with the original line ending from line."""
    if line.endswith("\r\n"):
        return content + "\r\n"
    if line.endswith("\n"):
        return content + "\n"
    return content


def portable_full_demo_scene_payload(src: Path) -> bytes:
    """Read the demo scene and rewrite local-only defaults for sample users."""
    documents = UNITY_DOCUMENT_SPLIT_PATTERN.split(src.read_text(encoding="utf-8"))
    rewritten_documents = []
    for document in documents:
        if FOXGLOVE_MANAGER_SCRIPT_MARKER not in document:
            rewritten_documents.append(document)
            continue
        rewritten_lines = []
        for line in document.splitlines(keepends=True):
            body = line.rstrip("\r\n")
            replacement = None
            match = PORTABLE_FULL_DEMO_SCENE_FIELD_PATTERN.match(body)
            for field, value in PORTABLE_FULL_DEMO_SCENE_OVERRIDES:
                if match and match.group(2) == field:
                    replacement = match.group(1) + value
                    break
            rewritten_lines.append(with_line_ending(line, replacement if replacement is not None else body))
        rewritten_documents.append("".join(rewritten_lines))
    text = "".join(rewritten_documents)
    validate_portable_full_demo_scene_payload(text)
    return text.encode("utf-8")


def validate_portable_full_demo_scene_payload(text: str) -> None:
    """Reject missing or unsafe portable defaults on the Foxglove Manager."""
    manager_documents = [
        document
        for document in UNITY_DOCUMENT_SPLIT_PATTERN.split(text)
        if FOXGLOVE_MANAGER_SCRIPT_MARKER in document
    ]
    if len(manager_documents) != 1:
        raise ValueError(
            "Portable Full Demo scene must contain exactly one Foxglove Manager "
            f"component; found {len(manager_documents)}."
        )

    observed: dict[str, list[tuple[int, str]]] = {
        field: [] for field in PORTABLE_FULL_DEMO_SCENE_EXPECTED_VALUES
    }
    for line_number, line in enumerate(manager_documents[0].splitlines(), start=1):
        match = PORTABLE_FULL_DEMO_SCENE_FIELD_PATTERN.match(line)
        if match and match.group(2) in observed:
            observed[match.group(2)].append((line_number, line.split(":", 1)[1].strip()))

    for field, expected in PORTABLE_FULL_DEMO_SCENE_EXPECTED_VALUES.items():
        values = observed[field]
        if len(values) != 1:
            raise ValueError(
                f"Portable Full Demo Foxglove Manager must contain exactly one {field}; "
                f"found {len(values)}."
            )
        line_number, actual = values[0]
        if actual != expected:
            raise ValueError(
                f"Portable Full Demo scene has unsafe value for {field} on manager line "
                f"{line_number}: expected {expected!r}, found {actual!r}."
            )


def build_pairs(args: argparse.Namespace) -> list[tuple[Path, Path]]:
    """Build ordered source/destination pairs for the selected sync mode."""
    mode = args.mode
    if mode == "validate":
        return [(m.demo, m.sample) for m in FILE_MAPS]
    if mode == "demo-to-package":
        return [(m.demo, m.sample) for m in FILE_MAPS]
    if mode == "package-to-demo":
        return [(m.sample, m.demo) for m in FILE_MAPS]

    explicit = resolve_path(args.imported_sample_path)
    target_project = resolve_path(args.target_project)
    imported_root = imported_sample_root(target_project, explicit)

    if mode == "package-to-imported":
        return imported_maps(imported_root, "package")
    if mode == "demo-to-imported":
        return imported_maps(imported_root, "demo")

    raise ValueError(f"Unsupported mode: {mode}")


def validate_file_maps(pairs: list[tuple[Path, Path]]) -> list[str]:
    """Return validation errors for configured source and destination content."""
    errors = []
    for src, dst in pairs:
        if not src.exists():
            errors.append(f"missing source: {rel(src)}")
            continue
        if not dst.parent.exists():
            errors.append(f"missing destination parent: {rel(dst.parent)}")
            continue
        if not dst.exists():
            errors.append(f"missing destination: {rel(dst)}")
            continue

        try:
            expected = portable_full_demo_scene_payload(src) if is_demo_scene_to_sample_copy(src, dst) else src.read_bytes()
        except ValueError as exc:
            errors.append(f"invalid source: {rel(src)} ({exc})")
            continue
        if dst.read_bytes() != expected:
            errors.append(f"stale destination: {rel(dst)}")
    return errors


def copy_file(src: Path, dst: Path, dry_run: bool) -> str:
    """Copy one file if content differs, returning a printable status label."""
    if not src.exists():
        raise FileNotFoundError(f"Source file missing: {rel(src)}")

    portable_payload = portable_full_demo_scene_payload(src) if is_demo_scene_to_sample_copy(src, dst) else None
    if portable_payload is not None:
        if dst.exists() and dst.read_bytes() == portable_payload:
            return "unchanged"
        if dry_run:
            return "would copy"
        dst.parent.mkdir(parents=True, exist_ok=True)
        dst.write_bytes(portable_payload)
        return "copied"

    if dst.exists() and filecmp.cmp(src, dst, shallow=False):
        return "unchanged"

    if dry_run:
        return "would copy"

    dst.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(src, dst)
    return "copied"


def copy_pairs_transaction(pairs: tuple[tuple[Path, Path], ...] | list[tuple[Path, Path]], dry_run: bool) -> list[str]:
    """Apply a batch of copies and restore every destination if one fails."""
    if dry_run:
        return [copy_file(src, dst, True) for src, dst in pairs]

    snapshots: dict[Path, tuple[bool, bytes, int]] = {}
    for _, dst in pairs:
        if dst in snapshots:
            continue
        if dst.exists():
            stat = dst.stat()
            snapshots[dst] = (True, dst.read_bytes(), stat.st_mode)
        else:
            snapshots[dst] = (False, b"", 0)

    statuses: list[str] = []
    try:
        for src, dst in pairs:
            statuses.append(copy_file(src, dst, False))
    except Exception:
        for dst, (existed, payload, mode) in snapshots.items():
            if existed:
                dst.parent.mkdir(parents=True, exist_ok=True)
                dst.write_bytes(payload)
                if mode:
                    dst.chmod(mode)
            elif dst.exists():
                dst.unlink()
        raise
    return statuses


def parse_args() -> argparse.Namespace:
    """Parse CLI arguments for sample synchronization."""
    parser = argparse.ArgumentParser(
        description="Synchronize Full Demo Visualization files using repo-relative paths by default."
    )
    parser.add_argument(
        "--mode",
        choices=("demo-to-package", "package-to-demo", "package-to-imported", "demo-to-imported", "validate"),
        default="demo-to-package",
        help=(
            "Synchronization direction. package-to-demo intentionally replaces "
            "the live demo scene, including its local-only settings. Default: demo-to-package."
        ),
    )
    parser.add_argument(
        "--target-project",
        help="Unity project root for imported-sample modes. Relative paths are resolved from the repo root.",
    )
    parser.add_argument(
        "--imported-sample-path",
        help="Exact imported Full Demo sample root. Relative paths are resolved from the repo root.",
    )
    parser.add_argument(
        "--dry-run",
        action="store_true",
        help="Print planned copies without writing files.",
    )
    return parser.parse_args()


def main() -> int:
    """Run the selected sample synchronization mode."""
    args = parse_args()
    try:
        pairs = build_pairs(args)
        if args.mode == "validate":
            errors = validate_file_maps(pairs)
            if errors:
                for error in errors:
                    print(f"[error] {error}", file=sys.stderr)
                return EXIT_FAILURE
            print(f"sync_full_demo: validated {len(pairs)} file map(s).")
            return EXIT_SUCCESS

        changed = INITIAL_CHANGED_COUNT
        statuses = copy_pairs_transaction(pairs, args.dry_run)
        for (src, dst), status in zip(pairs, statuses):
            if status != "unchanged":
                changed += CHANGE_INCREMENT
            print(f"[{status}] {rel(src)} -> {rel(dst)}")
        verb = "would update" if args.dry_run else "updated"
        print(f"\nsync_full_demo: {verb} {changed} file(s); checked {len(pairs)} file(s).")
        return EXIT_SUCCESS
    except Exception as exc:
        print(f"sync_full_demo: {exc}", file=sys.stderr)
        return EXIT_FAILURE


if __name__ == "__main__":
    raise SystemExit(main())

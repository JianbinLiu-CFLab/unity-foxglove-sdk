#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Inspect a ROS2 For Unity standalone runtime artifact and write a compliance inventory.
# Usage: python Scripts/ros2forunity/windows/humble/inspect_r2fu_runtime_artifact.py
# Inputs: r2fu-runtime-artifacts/humble/windows_x86_64/Ros2ForUnity_humble_standalone_windows_x86_64.zip and optional sha256 sidecar.
# Outputs: Packages/dev.unity2foxglove.ros2forunity/Compliance/r2fu-humble-win64-runtime-inventory.json

"""Inspect the local ROS2 For Unity Humble Windows runtime artifact."""

from __future__ import annotations

import argparse
import hashlib
import json
import sys
import zipfile
from collections import Counter
from dataclasses import dataclass
from pathlib import Path
from typing import Iterable


REPO_ROOT_PARENT_DEPTH = 4
EXIT_SUCCESS = 0
EXIT_FAILURE = 1

ROOT = Path(__file__).resolve().parents[REPO_ROOT_PARENT_DEPTH]
if not (ROOT / "Packages").is_dir():
    raise RuntimeError(f"Computed repository root is invalid: {ROOT}")
DEFAULT_ARTIFACT = (
    ROOT
    / "r2fu-runtime-artifacts"
    / "humble"
    / "windows_x86_64"
    / "Ros2ForUnity_humble_standalone_windows_x86_64.zip"
)
DEFAULT_SHA256 = (
    ROOT
    / "r2fu-runtime-artifacts"
    / "humble"
    / "windows_x86_64"
    / "Ros2ForUnity_humble_standalone_windows_x86_64.sha256.txt"
)
DEFAULT_OUTPUT = (
    ROOT
    / "Packages"
    / "dev.unity2foxglove.ros2forunity"
    / "Compliance"
    / "r2fu-humble-win64-runtime-inventory.json"
)

ARTIFACT_NAME = "Ros2ForUnity_humble_standalone_windows_x86_64.zip"
ARTIFACT_ID = "r2fu-humble-win64"
CRITICAL_FILES = (
    "rcl.dll",
    "yaml.dll",
    "spdlog.dll",
    "rosgraph_msgs_assembly.dll",
    "fmt.dll",
)


@dataclass(frozen=True)
class ArtifactPaths:
    """Resolved paths used by the artifact inspection."""

    artifact: Path
    sha256_file: Path
    output: Path
    force: bool = False


def parse_args(argv: list[str]) -> ArtifactPaths:
    """Parse command-line arguments into resolved artifact paths."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--zip", type=Path, default=DEFAULT_ARTIFACT, help="Runtime zip artifact to inspect.")
    parser.add_argument("--sha256-file", type=Path, default=DEFAULT_SHA256, help="Optional sha256 sidecar file.")
    parser.add_argument("--out", type=Path, default=DEFAULT_OUTPUT, help="Inventory JSON output path.")
    parser.add_argument("--force", action="store_true", help="Regenerate the inventory even when the artifact hash matches the existing output.")
    args = parser.parse_args(argv)
    return ArtifactPaths(args.zip.resolve(), args.sha256_file.resolve(), args.out.resolve(), args.force)


def sha256_file(path: Path) -> str:
    """Return the hexadecimal SHA-256 digest for a local file."""
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def sha256_zip_entry(archive: zipfile.ZipFile, info: zipfile.ZipInfo) -> str:
    """Return the hexadecimal SHA-256 digest for one zip entry."""
    digest = hashlib.sha256()
    with archive.open(info) as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def read_sidecar_sha256(path: Path) -> str:
    """Read a sha256 sidecar in the common '<hash>  <file>' format."""
    if not path.exists():
        return ""
    text = path.read_text(encoding="utf-8", errors="replace").strip()
    if not text:
        return ""
    return text.split()[0].lstrip("\ufeff").lower()


def classify_file(name: str) -> str:
    """Classify one zip entry into the runtime inventory categories."""
    lower = name.lower()
    file_name = Path(name).name.lower()
    suffix = Path(name).suffix.lower()

    if file_name.endswith("_assembly.dll") or file_name.endswith("_assembly.deps.json"):
        return "generated_message_assemblies"
    if "/plugins/windows/x86_64/" in lower and suffix == ".dll":
        return "native_libraries"
    if "/plugins/" in lower and suffix == ".dll":
        return "managed_assemblies"
    if suffix in {".json", ".xml", ".meta"}:
        return "metadata_files"
    if suffix == ".md" or "license" in file_name or "notice" in file_name:
        return "licenses_notices"
    return "other_support_files"


def summarize_components(file_names: Iterable[str]) -> list[dict[str, object]]:
    """Summarize recognizable runtime component families from file names."""
    names = list(file_names)
    lower_names = [(name, name.lower()) for name in names]
    component_patterns = [
        ("RobotecAI ROS2 For Unity", ("ros2forunity/",)),
        ("ros2cs", ("ros2cs",)),
        ("ROS2 core native runtime", ("rcl.dll", "rcutils.dll", "rmw_")),
        ("Fast DDS / Fast CDR", ("fastrtps", "fastcdr", "fastdds")),
        ("RMW FastRTPS", ("rmw_fastrtps",)),
        ("ROSIDL generated message support", ("rosidl", "__rosidl_", "_native.dll")),
        ("Pixi runtime closure DLLs", ("yaml.dll", "spdlog.dll", "fmt.dll")),
    ]

    components: list[dict[str, object]] = []
    for label, patterns in component_patterns:
        matches = [name for name, lower in lower_names if any(pattern in lower for pattern in patterns)]
        if matches:
            components.append(
                {
                    "name": label,
                    "matchCount": len(matches),
                    "examples": matches[:12],
                }
            )
    return components


def inspect_zip(paths: ArtifactPaths) -> dict[str, object]:
    """Inspect the zip artifact and return a JSON-serializable inventory."""
    if not paths.artifact.exists():
        raise FileNotFoundError(f"Missing artifact: {paths.artifact}")

    artifact_hash = sha256_file(paths.artifact)
    inspector_hash = sha256_file(Path(__file__).resolve())
    sidecar_hash = read_sidecar_sha256(paths.sha256_file)
    if sidecar_hash and sidecar_hash != artifact_hash:
        raise ValueError(f"sha256 sidecar mismatch: {sidecar_hash} != {artifact_hash}")

    cached_inventory = (
        read_cached_inventory(paths.output, paths.artifact, artifact_hash, inspector_hash)
        if not paths.force
        else None
    )
    if cached_inventory is not None:
        return cached_inventory

    files: list[dict[str, object]] = []
    with zipfile.ZipFile(paths.artifact) as archive:
        infos = sorted((info for info in archive.infolist() if not info.is_dir()), key=lambda item: item.filename)
        for info in infos:
            files.append(
                {
                    "path": info.filename,
                    "category": classify_file(info.filename),
                    "size": info.file_size,
                    "compressedSize": info.compress_size,
                    "sha256": sha256_zip_entry(archive, info),
                }
            )

    category_counts = Counter(str(item["category"]) for item in files)
    names = [str(item["path"]) for item in files]
    critical = [
        {
            "name": critical,
            "present": any(Path(name).name.lower() == critical for name in names),
            "paths": [name for name in names if Path(name).name.lower() == critical],
        }
        for critical in CRITICAL_FILES
    ]

    return {
        "schemaVersion": 1,
        "runtimeId": ARTIFACT_ID,
        "artifactName": paths.artifact.name,
        "artifactSize": paths.artifact.stat().st_size,
        "sha256": artifact_hash,
        "inspectorSha256": inspector_hash,
        "sha256Sidecar": paths.sha256_file.name if paths.sha256_file.exists() else "",
        "source": {
            "upstream": "RobotecAI/ros2-for-unity",
            "basis": "local Humble rebuild from R2FU and ros2cs sources",
        },
        "rosDistro": "humble",
        "defaultRmwImplementation": "rmw_fastrtps_cpp",
        "supportedRmwImplementations": ["rmw_fastrtps_cpp"],
        "platform": "win64",
        "buildType": "standalone",
        "inventoryScope": "upstream_archive",
        "redistributionStatus": "candidate_not_published",
        "fileCount": len(files),
        "categoryCounts": dict(sorted(category_counts.items())),
        "knownCriticalFiles": critical,
        "detectedComponents": summarize_components(names),
        "knownCaveats": [
            "This inventory is generated from a local runtime artifact that is not committed to git.",
            "This is an engineering inventory, not a complete legal audit.",
            "The Humble package must include transitive DLLs such as yaml.dll, spdlog.dll, and fmt.dll or Unity may fail to load rcl.dll.",
            "Windows Firewall may block inbound Fast DDS UDP discovery; configure allow rules for DDS ports. Windows ROS2 Humble, properly firewalled WSL2, or a real remote Linux topology should be used for acceptance.",
        ],
        "files": files,
    }


def read_cached_inventory(
    path: Path,
    artifact: Path,
    artifact_hash: str,
    inspector_hash: str,
) -> dict[str, object] | None:
    """Return an inventory only when artifact and inspector identities match."""
    if not path.exists():
        return None
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except (json.JSONDecodeError, ValueError, KeyError):
        return None
    if not (isinstance(data, dict)
            and data.get("sha256") == artifact_hash
            and data.get("inspectorSha256") == inspector_hash):
        return None
    entries = data.get("files")
    if not isinstance(entries, list):
        return None
    try:
        with zipfile.ZipFile(artifact) as archive:
            actual = {info.filename: sha256_zip_entry(archive, info)
                      for info in archive.infolist() if not info.is_dir()}
    except (OSError, zipfile.BadZipFile):
        return None
    if len(entries) != len(actual):
        return None
    for entry in entries:
        if not isinstance(entry, dict):
            return None
        name = entry.get("path")
        digest = entry.get("sha256")
        if not isinstance(name, str) or actual.get(name) != digest:
            return None
    return data


def write_inventory(paths: ArtifactPaths, inventory: dict[str, object]) -> None:
    """Write the inventory JSON to disk with stable formatting."""
    paths.output.parent.mkdir(parents=True, exist_ok=True)
    paths.output.write_text(json.dumps(inventory, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def main(argv: list[str]) -> int:
    """Run artifact inspection from command-line arguments."""
    paths = parse_args(argv)
    try:
        inventory = inspect_zip(paths)
        write_inventory(paths, inventory)
    except Exception as exc:
        print(f"[FAIL] {exc}", file=sys.stderr)
        return EXIT_FAILURE
    try:
        display_output = paths.output.relative_to(ROOT)
    except ValueError:
        display_output = paths.output
    print(f"[PASS] wrote {display_output}")
    print(f"[PASS] files={inventory['fileCount']} sha256={inventory['sha256']}")
    return EXIT_SUCCESS


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))

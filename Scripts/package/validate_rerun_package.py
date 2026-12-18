#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Validate the optional Rerun adapter package boundary and release contents."""

from __future__ import annotations

import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
PACKAGE = ROOT / "Packages" / "dev.unity2foxglove.rerun"
SAMPLE = PACKAGE / "Samples~" / "MultiEndpointTelemetry"
LOCK_PATH = ROOT / "Scripts/release/regression_checks/test_release_tooling/rerun_dependency_lock.json"
GUID_RE = re.compile(r"(?m)^guid:\s*([0-9a-f]{32})\s*$")
FILE_FORMAT_RE = re.compile(r"(?m)^fileFormatVersion:\s*2\s*$")
FOLDER_ASSET_RE = re.compile(r"(?m)^folderAsset:\s*yes\s*$")
UNITY_ASSET_EXTENSIONS = {".asmdef", ".asset", ".cs", ".json", ".prefab", ".shader", ".unity", ".xml"}
FORBIDDEN_PARTS = {"Library", "Logs", "Temp", "build", "bin", "obj", "__pycache__"}
REQUIRED_FILES = (
    "package.json", "package.json.meta", "README.md", "README.md.meta",
    "LICENSE.md", "LICENSE.md.meta", "THIRD_PARTY_NOTICES.md", "THIRD_PARTY_NOTICES.md.meta",
    "Runtime/Unity.FoxgloveSDK.Rerun.asmdef", "Runtime/Unity.FoxgloveSDK.Rerun.asmdef.meta",
    "Editor/Unity.FoxgloveSDK.Rerun.Editor.asmdef", "Editor/Unity.FoxgloveSDK.Rerun.Editor.asmdef.meta",
    "Editor/RerunTransportProviderEditor.cs", "Editor/RerunTransportProviderEditor.cs.meta",
    "Samples~/MultiEndpointTelemetry/MultiEndpointTelemetry.unity",
    "Samples~/MultiEndpointTelemetry/MultiEndpointTelemetry.unity.meta",
    "Samples~/MultiEndpointTelemetry/MultiEndpointTelemetry.asmdef",
    "Samples~/MultiEndpointTelemetry/MultiEndpointTelemetry.asmdef.meta",
    "Samples~/MultiEndpointTelemetry/MultiEndpointTelemetry.cs",
    "Samples~/MultiEndpointTelemetry/MultiEndpointTelemetry.cs.meta",
    "Samples~/MultiEndpointTelemetry/link.xml", "Samples~/MultiEndpointTelemetry/link.xml.meta",
    "Samples~/MultiEndpointTelemetry/README.md", "Samples~/MultiEndpointTelemetry/README.md.meta",
)
NOTICE_TOKENS = ("Unity2Rerun SDK", "Apache.Arrow", "Grpc.Core.Api", "Google.Protobuf", "K4os.Compression.LZ4", "Cysharp YetAnotherHttpHandler")
RERUN_COMMIT_RE = re.compile(r"unity-rerun-sdk(?:\.git)?(?:/tree/|[^\s#]*#)([0-9a-f]{7,40})", re.IGNORECASE)


def _result(name: str, ok: bool, detail: str) -> tuple[str, bool, str]:
    """Build one stable validation result."""
    return name, ok, detail


def _load_manifest(results: list[tuple[str, bool, str]]) -> dict:
    """Load and identify the adapter manifest."""
    path = PACKAGE / "package.json"
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, ValueError) as error:
        results.append(_result("manifest parses", False, f"{path}: {error}"))
        return {}
    valid = isinstance(data, dict) and data.get("name") == "dev.unity2foxglove.rerun" and data.get("version") == "0.1.0" and data.get("license") == "Apache-2.0"
    results.append(_result("manifest identity", valid, str(path)))
    return data if isinstance(data, dict) else {}


def _check_manifest_samples(results: list[tuple[str, bool, str]], manifest: dict) -> None:
    """Ensure the declared sample is the shipped sample and has a root."""
    expected = [{"displayName": "Multi-Endpoint Telemetry", "description": "Switch between Foxglove with Rerun, Rerun alone and optional ROS2 Native output on a rotating sensor rig.", "path": "Samples~/MultiEndpointTelemetry"}]
    results.append(_result("sample declaration", manifest.get("samples") == expected and SAMPLE.is_dir(), str(SAMPLE)))


def _check_dependencies(results: list[tuple[str, bool, str]], manifest: dict) -> None:
    """Ensure the adapter depends on the tested package identities."""
    expected = {"dev.unity2foxglove.sdk": "1.9.7", "dev.unity2rerun.sdk": "0.4.0"}
    actual = manifest.get("dependencies")
    results.append(_result("dependency pins", actual == expected, repr(actual)))


def _check_required_files(results: list[tuple[str, bool, str]]) -> None:
    """Check release-critical adapter, documentation, and sample files."""
    missing = [path for path in REQUIRED_FILES if not (PACKAGE / path).is_file()]
    results.append(_result("required files", not missing, ", ".join(missing) or "complete"))


def _iter_meta_scope() -> list[Path]:
    """Return adapter assets requiring Unity metadata."""
    return sorted(path for path in PACKAGE.rglob("*") if path.is_file() and not path.name.endswith(".meta") and "Documentation~" not in path.parts and path.suffix.casefold() in UNITY_ASSET_EXTENSIONS)


def _check_meta_files(results: list[tuple[str, bool, str]]) -> None:
    """Validate sidecar existence, YAML identity, and unique GUIDs."""
    missing: list[str] = []
    malformed: list[str] = []
    guids: dict[str, str] = {}
    for asset in _iter_meta_scope():
        meta = Path(str(asset) + ".meta")
        if not meta.is_file():
            missing.append(str(asset.relative_to(PACKAGE)))
            continue
        text = meta.read_text(encoding="utf-8", errors="replace")
        match = GUID_RE.search(text)
        if FILE_FORMAT_RE.search(text) is None or match is None:
            malformed.append(str(meta.relative_to(PACKAGE)))
            continue
        guid = match.group(1).lower()
        if guid in guids:
            malformed.append(f"{meta.relative_to(PACKAGE)} duplicates {guids[guid]}")
        else:
            guids[guid] = str(meta.relative_to(ROOT))
    for directory in PACKAGE.rglob("*"):
        if not directory.is_dir() or directory == PACKAGE or "Documentation~" in directory.parts or "Samples~" in directory.parts:
            continue
        meta = Path(str(directory) + ".meta")
        if not meta.is_file():
            missing.append(str(meta.relative_to(PACKAGE)))
            continue
        text = meta.read_text(encoding="utf-8", errors="replace")
        if FILE_FORMAT_RE.search(text) is None or GUID_RE.search(text) is None or FOLDER_ASSET_RE.search(text) is None:
            malformed.append(str(meta.relative_to(PACKAGE)))
    offenders = missing + malformed
    results.append(_result("Unity metadata", not offenders, ", ".join(offenders[:12]) if offenders else f"{len(guids)} unique asset GUIDs"))


def _check_content(results: list[tuple[str, bool, str]]) -> None:
    """Reject generated directories, local outputs, and public placeholders."""
    forbidden: list[str] = []
    forbidden_names = {part.casefold() for part in FORBIDDEN_PARTS}
    for path in PACKAGE.rglob("*"):
        if any(part.casefold() in forbidden_names for part in path.relative_to(PACKAGE).parts):
            forbidden.append(str(path.relative_to(PACKAGE)))
    public_files = [PACKAGE / "README.md", PACKAGE / "THIRD_PARTY_NOTICES.md", *PACKAGE.joinpath("Documentation~").rglob("*.md"), SAMPLE / "README.md"]
    for path in public_files:
        if path.is_file() and re.search(r"\b(?:TODO|FIXME|TBD)\b|\b[A-Za-z]:[\\/]|!\[\[", path.read_text(encoding="utf-8", errors="replace")):
            forbidden.append(str(path.relative_to(ROOT)))
    results.append(_result("package content hygiene", not forbidden, ", ".join(forbidden[:12]) or "clean"))


def _check_notice(results: list[tuple[str, bool, str]]) -> None:
    """Ensure third-party attribution covers each external runtime family."""
    path = PACKAGE / "THIRD_PARTY_NOTICES.md"
    text = path.read_text(encoding="utf-8", errors="replace") if path.is_file() else ""
    missing = [token for token in NOTICE_TOKENS if token not in text]
    results.append(_result("third-party notices", not missing, ", ".join(missing) or str(path)))


def _check_dependency_revision(results: list[tuple[str, bool, str]]) -> None:
    """Require public Rerun commit references to match the dependency lock."""
    try:
        lock = json.loads(LOCK_PATH.read_text(encoding="utf-8"))
        expected = lock["rerun_repository"]["commit"].lower()
    except (OSError, KeyError, TypeError, ValueError) as error:
        results.append(_result("Rerun dependency revision", False, f"{LOCK_PATH}: {error}"))
        return
    references: list[tuple[str, str]] = []
    public_files = [PACKAGE / "README.md", PACKAGE / "THIRD_PARTY_NOTICES.md", *PACKAGE.joinpath("Documentation~").rglob("*.md"), SAMPLE / "README.md"]
    for path in public_files:
        if path.is_file():
            for match in RERUN_COMMIT_RE.finditer(path.read_text(encoding="utf-8", errors="replace")):
                try:
                    display_path = str(path.relative_to(ROOT))
                except ValueError:
                    display_path = str(path)
                references.append((display_path, match.group(1).lower()))
    invalid = [f"{path}={commit}" for path, commit in references if commit != expected]
    results.append(_result(
        "Rerun dependency revision",
        bool(references) and not invalid,
        ", ".join(invalid) if invalid else f"{len(references)} references match {expected}"))


def validate() -> list[tuple[str, bool, str]]:
    """Run all Rerun package release checks."""
    results: list[tuple[str, bool, str]] = []
    manifest = _load_manifest(results)
    _check_dependencies(results, manifest)
    _check_manifest_samples(results, manifest)
    _check_required_files(results)
    _check_meta_files(results)
    _check_content(results)
    _check_notice(results)
    _check_dependency_revision(results)
    return results


def main() -> int:
    """Print validation results and return a process status."""
    results = validate()
    for name, ok, detail in results:
        print(f"[{'PASS' if ok else 'FAIL'}] {name}: {detail}")
    return 0 if all(ok for _name, ok, _detail in results) else 1


if __name__ == "__main__":
    raise SystemExit(main())

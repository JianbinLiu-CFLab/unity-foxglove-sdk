#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Validate the standalone Rerun package boundary and release contents."""

from __future__ import annotations

import argparse
import json
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
if str(ROOT) not in sys.path:
    sys.path.insert(0, str(ROOT))

from Scripts.package.package_catalog import PACKAGES, iter_package_roots  # noqa: E402

PACKAGE = ROOT / PACKAGES["dev.terun.rerun"].directory
PACKAGE_VERSION = "0.4.0"
FOXGLOVE_PACKAGE = "dev.terun.foxglove"
FORMER_FOXGLOVE_PACKAGE = "dev.unity2foxglove.sdk"
FOXGLOVE_DEFINE = "TERUN_FOXGLOVE_BACKEND_INSTALLED"
GENERATOR_PROJECT = PACKAGE / "Editor/SourceGenerators/TerunSourceGenerator.csproj"
GENERATOR = PACKAGE / "Editor/SourceGenerators/analyzers/dotnet/cs/TerunSourceGenerator.dll"
GUID_RE = re.compile(r"(?m)^guid:\s*([0-9a-f]{32})\s*$")
FILE_FORMAT_RE = re.compile(r"(?m)^fileFormatVersion:\s*2\s*$")
FOLDER_ASSET_RE = re.compile(r"(?m)^folderAsset:\s*yes\s*$")
UNITY_ASSET_EXTENSIONS = {".asmdef", ".asset", ".cs", ".dll", ".json", ".prefab", ".shader", ".unity", ".xml"}
FORBIDDEN_PARTS = {"Library", "Logs", "Temp", "build", "bin", "obj", "__pycache__"}
REQUIRED_FILES = tuple(name + suffix for name in (
    "package.json", "README.md", "CHANGELOG.md", "LICENSE", "THIRD_PARTY_NOTICES.md",
    "Runtime/Unity.RerunSDK.asmdef", "Runtime/PackageExclusivity.cs", "Runtime/link.xml",
    "Runtime/Components/RerunManager.cs", "Editor/Unity.RerunSDK.Editor.asmdef",
    "Editor/SourceGenerators/analyzers/dotnet/cs/TerunSourceGenerator.dll",
) for suffix in ("", ".meta"))
NOTICE_TOKENS = ("Rerun", "Apache Arrow", "Google.Protobuf", "grpc-dotnet", "K4os.Compression.LZ4")


def _result(name: str, ok: bool, detail: str) -> tuple[str, bool, str]:
    """Build one stable validation result."""
    return name, ok, detail


def _load_manifest(results: list[tuple[str, bool, str]]) -> dict:
    """Load and identify the package manifest."""
    path = PACKAGE / "package.json"
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, ValueError) as error:
        results.append(_result("manifest parses", False, f"{path}: {error}"))
        return {}
    valid = isinstance(data, dict) and data.get("name") == "dev.terun.rerun" and data.get("version") == PACKAGE_VERSION and data.get("license") == "Apache-2.0"
    results.append(_result("manifest identity", valid, str(path)))
    return data if isinstance(data, dict) else {}


def _check_manifest_samples(results: list[tuple[str, bool, str]], manifest: dict) -> None:
    """Ensure the manifest declares exactly the shipped sample folders."""
    declared = sorted(sample["path"] for sample in manifest.get("samples", ()))
    shipped = sorted(f"Samples~/{path.name}" for path in PACKAGE.glob("Samples~/*") if path.is_dir())
    results.append(_result("sample declaration", bool(declared) and declared == shipped, f"declared={declared} shipped={shipped}"))


def _check_dependencies(results: list[tuple[str, bool, str]], manifest: dict) -> None:
    """Ensure the package depends only on the tested Unity package and on the physics module, which a replay pauses."""
    actual = manifest.get("dependencies")
    expected = {"com.unity.collections": "2.5.7", "com.unity.modules.physics": "1.0.0"}
    results.append(_result("dependency pins", actual == expected, repr(actual)))


def _check_exclusivity(results: list[tuple[str, bool, str]], manifest: dict) -> None:
    """Ensure the Foxglove SDK is blocked in the compiler and in the manifest composer."""
    asmdef = json.loads((PACKAGE / "Runtime/Unity.RerunSDK.asmdef").read_text(encoding="utf-8"))
    detected = {
        entry.get("name") for entry in asmdef.get("versionDefines", ())
        if entry.get("expression") == "" and entry.get("define") == FOXGLOVE_DEFINE}
    guarded = {FOXGLOVE_PACKAGE, FORMER_FOXGLOVE_PACKAGE} <= detected
    conflicts = manifest.get("terunConflicts")
    results.append(_result(
        "package exclusivity", guarded and conflicts == [FOXGLOVE_PACKAGE],
        f"versionDefines={guarded} terunConflicts={conflicts}"))


def find_cross_references(packages: Path) -> list[str]:
    """Return every package or assembly reference that crosses the Rerun package boundary."""
    owners: dict[str, tuple[str, str]] = {}
    edges: list[tuple[str, Path, str]] = []
    for root in iter_package_roots(packages):
        package = root.name
        manifest = root / "package.json"
        owners[package] = (package, package)
        dependencies = json.loads(manifest.read_text(encoding="utf-8")).get("dependencies") or {}
        edges.extend((package, manifest, name) for name in dependencies)
        for path in root.rglob("*.asmdef"):
            assembly = json.loads(path.read_text(encoding="utf-8-sig"))
            owners[assembly["name"]] = (package, assembly["name"])
            meta = Path(str(path) + ".meta")
            guid = GUID_RE.search(meta.read_text(encoding="utf-8")) if meta.is_file() else None
            if guid:
                owners["guid:" + guid.group(1)] = (package, assembly["name"])
            edges.extend((package, path, name) for name in assembly.get("references") or ())
        for path in root.rglob("*.asmref"):
            edges.append((package, path, json.loads(path.read_text(encoding="utf-8-sig"))["reference"]))
    offenders = []
    for source, path, name in edges:
        key = name.lower() if name.lower().startswith("guid:") else name
        target, label = owners.get(key, (source, name))
        if source != target and PACKAGE.name in (source, target):
            offenders.append(f"{path.relative_to(packages).as_posix()} -> {label}")
    return sorted(offenders)


def _check_required_files(results: list[tuple[str, bool, str]]) -> None:
    """Check release-critical package files and their Unity metadata."""
    missing = [path for path in REQUIRED_FILES if not (PACKAGE / path).is_file()]
    results.append(_result("required files", not missing, ", ".join(missing) or "complete"))


def _iter_meta_scope() -> list[Path]:
    """Return package assets requiring Unity metadata."""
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
    public_files = [PACKAGE / "README.md", PACKAGE / "THIRD_PARTY_NOTICES.md", *PACKAGE.joinpath("Documentation~").rglob("*.md"), *PACKAGE.glob("Samples~/*/README.md")]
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


def validate() -> list[tuple[str, bool, str]]:
    """Run all Rerun package release checks."""
    results: list[tuple[str, bool, str]] = []
    manifest = _load_manifest(results)
    _check_dependencies(results, manifest)
    _check_exclusivity(results, manifest)
    _check_manifest_samples(results, manifest)
    _check_required_files(results)
    _check_meta_files(results)
    _check_content(results)
    _check_notice(results)
    crossing = find_cross_references(ROOT / "Packages")
    results.append(_result("package isolation", not crossing, ", ".join(crossing) or "no cross-package references"))
    return results


def check_generator(update: bool) -> int:
    """Compare the source generator that Unity loads with a fresh Release build, or replace it."""
    with tempfile.TemporaryDirectory() as output:
        subprocess.run(
            ["dotnet", "build", str(GENERATOR_PROJECT), "-c", "Release", "--no-incremental", "-o", output, "-v:minimal"],
            cwd=ROOT, check=True)
        built = Path(output) / GENERATOR.name
        if update:
            shutil.copyfile(built, GENERATOR)
        current = built.read_bytes() == GENERATOR.read_bytes()
    print(f"[{'PASS' if current else 'FAIL'}] source generator matches its sources: {GENERATOR}")
    if not current:
        print("       Run: python -B Scripts/package/validate_rerun_package.py --generator update")
    return 0 if current else 1


def main(argv: list[str] | None = None) -> int:
    """Print validation results and return a process status."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--generator", choices=("check", "update"),
        help="build the [Terun] source generator and compare it with, or copy it over, the checked-in DLL")
    args = parser.parse_args(argv)
    if args.generator:
        return check_generator(args.generator == "update")
    results = validate()
    for name, ok, detail in results:
        print(f"[{'PASS' if ok else 'FAIL'}] {name}: {detail}")
    return 0 if all(ok for _name, ok, _detail in results) else 1


if __name__ == "__main__":
    raise SystemExit(main())

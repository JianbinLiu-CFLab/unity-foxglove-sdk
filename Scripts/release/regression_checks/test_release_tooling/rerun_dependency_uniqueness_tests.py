"""Validate shared Rerun/Foxglove dependency identity and Unity activation."""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
from pathlib import Path
from typing import Iterable, Mapping

try:
    import dnfile
except ImportError:  # pragma: no cover - CI installs the pinned parser dependency.
    dnfile = None


_REPO_ROOT = Path(__file__).resolve().parents[4]
_LOCK_PATH = Path(__file__).with_name("rerun_dependency_lock.json")
_RUNTIME_DIRECTORIES = (Path("Runtime/Plugins"), Path("Plugins"))
_ANALYZER_MARKERS = ("/Editor/", "/analyzers/", "/SourceGenerators/")
_RUNTIME_PLATFORM_NAMES = {
    "Any",
    "Standalone",
    "Win",
    "Win64",
    "Linux64",
    "OSXUniversal",
    "Android",
    "iOS",
    "WebGL",
    "WindowsStoreApps",
}


def _normalise_package_roots(
    package_roots: Mapping[str, Path] | Iterable[Path],
) -> dict[str, Path]:
    """Validate and normalize one or more Unity package root paths."""
    if isinstance(package_roots, Mapping):
        roots = {str(label): Path(root) for label, root in package_roots.items()}
    else:
        roots = {f"package_{index}": Path(root) for index, root in enumerate(package_roots)}
    if not roots:
        raise ValueError("At least one package root is required")
    for label, root in roots.items():
        if not root.is_dir():
            raise ValueError(f"Package root does not exist: {label}: {root}")
        if not (root / "package.json").is_file():
            raise ValueError(f"Package root is not a Unity package: {label}: {root}")
    return roots


def load_dependency_lock(lock_path: Path = _LOCK_PATH) -> dict:
    """Load and validate the shared Rerun/Foxglove dependency lock manifest."""
    try:
        lock = json.loads(lock_path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as error:
        raise AssertionError(f"Unable to read dependency lock {lock_path}: {error}") from error
    if lock.get("schema_version") != 1:
        raise AssertionError("Unsupported Rerun dependency lock schema")
    records = lock.get("shared_assemblies")
    if not isinstance(records, list) or not records:
        raise AssertionError("Dependency lock has no shared assemblies")
    return lock


def _assembly_identity(path: Path) -> tuple[str, str, str]:
    """Read managed Assembly name, version, and public key token via PE metadata."""
    if dnfile is None:
        raise AssertionError("dnfile is required for assembly identity validation")
    pe = None
    try:
        pe = dnfile.dnPE(str(path))
        rows = list(pe.net.mdtables.Assembly.rows)
        if len(rows) != 1:
            raise AssertionError(f"Expected one Assembly metadata row in {path}")
        row = rows[0]
        public_key = bytes(row.PublicKey.value) if row.PublicKey else b""
        token = hashlib.sha1(public_key).digest()[-8:][::-1].hex() if public_key else ""
        version = f"{row.MajorVersion}.{row.MinorVersion}.{row.BuildNumber}.{row.RevisionNumber}"
        return str(row.Name), version, token
    except AssertionError:
        raise
    except Exception as error:  # pragma: no cover - parser-specific diagnostics.
        raise AssertionError(f"Unable to parse managed assembly {path}: {error}") from error
    finally:
        if pe is not None:
            pe.close()


def file_sha256(path: Path) -> str:
    """Return the uppercase SHA-256 hex digest of a file."""
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest().upper()


def _declared_nuget_versions(package_root: Path, assembly_name: str) -> set[str]:
    """Collect declared PackageReference versions for an assembly inside a package."""
    versions: set[str] = set()
    pattern = re.compile(
        rf'<PackageReference\s+[^>]*Include=["\']{re.escape(assembly_name)}["\'][^>]*Version=["\']([^"\']+)["\']'
    )
    reverse_pattern = re.compile(
        rf'<PackageReference\s+[^>]*Version=["\']([^"\']+)["\'][^>]*Include=["\']{re.escape(assembly_name)}["\']'
    )
    for path in package_root.rglob("*"):
        if path.suffix not in {".csproj", ".props", ".targets"}:
            continue
        try:
            text = path.read_text(encoding="utf-8", errors="replace")
        except OSError:
            continue
        versions.update(pattern.findall(text))
        versions.update(reverse_pattern.findall(text))
    return versions


def validate_dependency_consistency(
    package_roots: Mapping[str, Path] | Iterable[Path],
    lock_path: Path = _LOCK_PATH,
) -> None:
    """Validate locked identity, bytes, and declared NuGet versions across packages."""
    roots = _normalise_package_roots(package_roots)
    lock = load_dependency_lock(lock_path)
    errors: list[str] = []
    for record in lock["shared_assemblies"]:
        name = record["assembly_name"]
        paths = record["paths"]
        observed_hashes: set[str] = set()
        for label, relative_path in paths.items():
            root = roots.get(label)
            if root is None:
                errors.append(f"{name}: missing package root {label}")
                continue
            path = root / relative_path
            if not path.is_file():
                errors.append(f"{name}: missing DLL {label}: {path}")
                continue
            observed_name, observed_version, observed_token = _assembly_identity(path)
            observed_hash = file_sha256(path)
            observed_hashes.add(observed_hash)
            if observed_name != name:
                errors.append(f"{path}: assembly name {observed_name!r} != {name!r}")
            if observed_version != record["assembly_version"]:
                errors.append(
                    f"{path}: assembly version {observed_version} != {record['assembly_version']}"
                )
            if observed_token != record["public_key_token"]:
                errors.append(
                    f"{path}: public key token {observed_token} != {record['public_key_token']}"
                )
            if observed_hash != record["sha256"]:
                errors.append(f"{path}: sha256 {observed_hash} != {record['sha256']}")
            declared = _declared_nuget_versions(root, name)
            if declared and declared != {record["nuget_version"]}:
                errors.append(
                    f"{root}: {name} declares {sorted(declared)}, expected only {record['nuget_version']}"
                )
        if len(observed_hashes) > 1:
            errors.append(f"{name}: package DLL bytes differ across owners")
    if errors:
        raise AssertionError("Shared dependency consistency failed:\n- " + "\n- ".join(errors))


def _define_constraints(meta_text: str) -> list[str]:
    """Extract PluginImporter defineConstraints entries from Unity .meta YAML."""
    constraints: list[str] = []
    in_constraints = False
    for line in meta_text.splitlines():
        stripped = line.strip()
        if stripped == "defineConstraints:":
            in_constraints = True
            continue
        if in_constraints:
            if stripped.startswith("-"):
                value = stripped[1:].strip().strip("'\"")
                if value:
                    constraints.append(value)
                continue
            if stripped:
                break
    return constraints


def _runtime_platform_enabled(meta_text: str) -> bool:
    """Return whether a Unity PluginImporter .meta enables at least one runtime platform."""
    if "platformData:" not in meta_text:
        return True
    entries = re.findall(
        r"(?ms)^\s{4}([A-Za-z0-9]+):\s*\n\s+enabled:\s*([01])\b",
        meta_text[meta_text.index("platformData:") :],
    )
    if not entries:
        return True
    enabled = {name for name, value in entries if value == "1"}
    return bool(enabled & _RUNTIME_PLATFORM_NAMES)


def _plugin_is_active(path: Path, defines: set[str]) -> bool:
    """Evaluate whether a plugin DLL is active under the supplied scripting defines."""
    meta = Path(str(path) + ".meta")
    if not meta.is_file():
        return True
    text = meta.read_text(encoding="utf-8", errors="replace")
    for constraint in _define_constraints(text):
        if constraint.startswith("!"):
            if constraint[1:] in defines:
                return False
        elif constraint not in defines:
            return False
    return _runtime_platform_enabled(text)


def runtime_dlls(
    package_root: Path,
    defines: Iterable[str] = (),
) -> dict[str, list[Path]]:
    """Return active runtime DLL paths grouped by file name."""
    root = _normalise_package_roots({"package": package_root})["package"]
    active: dict[str, list[Path]] = {}
    define_set = set(defines)
    for relative_directory in _RUNTIME_DIRECTORIES:
        directory = root / relative_directory
        if not directory.is_dir():
            continue
        for path in directory.rglob("*.dll"):
            normalized = "/" + path.relative_to(root).as_posix()
            if any(marker in normalized for marker in _ANALYZER_MARKERS):
                continue
            if _plugin_is_active(path, define_set):
                active.setdefault(path.name, []).append(path)
    return active


def duplicate_runtime_dlls(
    package_roots: Mapping[str, Path] | Iterable[Path],
    defines: Iterable[str] = (),
) -> dict[str, list[Path]]:
    """Return active runtime DLLs with more than one package or path owner."""
    roots = _normalise_package_roots(package_roots)
    owners: dict[str, list[Path]] = {}
    for root in roots.values():
        for name, paths in runtime_dlls(root, defines).items():
            owners.setdefault(name, []).extend(paths)
    return {name: sorted(paths) for name, paths in owners.items() if len(paths) > 1}


def validate_active_assembly_uniqueness(
    package_roots: Mapping[str, Path] | Iterable[Path],
    defines: Iterable[str] = (),
) -> None:
    """Reject duplicate active runtime assembly names with deterministic evidence."""
    duplicates = duplicate_runtime_dlls(package_roots, defines)
    if not duplicates:
        return
    lines = ["Duplicate active runtime DLLs detected:"]
    for name, paths in sorted(duplicates.items()):
        lines.append(f"- {name}")
        for path in paths:
            lines.append(f"  {path} sha256={file_sha256(path)}")
    raise AssertionError("\n".join(lines))


def validate_unique_runtime_dlls(
    package_roots: Mapping[str, Path] | Iterable[Path],
) -> None:
    """Compatibility wrapper for the original runtime-only gate."""
    validate_active_assembly_uniqueness(package_roots)


def default_rerun_root() -> Path:
    """Resolve the Unity2Rerun checkout directory for CI or local validation."""
    candidates: list[Path] = []
    configured = os.environ.get("UNITY2RERUN_ROOT")
    if configured:
        candidates.append(Path(configured))
    candidates.extend(
        (
            _REPO_ROOT / "build/external/unity-rerun-sdk",
            _REPO_ROOT.parent / "unity-rerun-sdk",
            _REPO_ROOT.parent.parent / "Unity2Rerun" / _REPO_ROOT.name,
        )
    )
    for candidate in candidates:
        if (candidate / "Packages/dev.unity2rerun.sdk/package.json").is_file():
            return candidate
    return candidates[0]


def main() -> int:
    """CLI entrypoint validating active runtime assembly uniqueness."""
    parser = argparse.ArgumentParser()
    parser.add_argument("package_roots", nargs="*", type=Path)
    parser.add_argument("--define", action="append", default=[])
    args = parser.parse_args()
    roots: Mapping[str, Path] | Iterable[Path]
    if args.package_roots:
        roots = args.package_roots
    else:
        roots = {
            "foxglove": _REPO_ROOT / "Packages/dev.unity2foxglove.sdk",
            "rerun": default_rerun_root() / "Packages/dev.unity2rerun.sdk",
        }
    validate_active_assembly_uniqueness(roots, args.define)
    print("RERUN_ACTIVE_ASSEMBLY_UNIQUENESS_OK")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

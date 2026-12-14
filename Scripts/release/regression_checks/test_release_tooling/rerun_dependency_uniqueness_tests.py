"""Validate shared Rerun/Foxglove dependency identity and per-target Unity activation."""

from __future__ import annotations

import argparse
from dataclasses import dataclass
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
from typing import Iterable, Mapping
import xml.etree.ElementTree as ET

try:
    import dnfile
except ImportError:  # pragma: no cover - CI installs the pinned parser dependency.
    dnfile = None


_REPO_ROOT = Path(__file__).resolve().parents[4]
_LOCK_PATH = Path(__file__).with_name("rerun_dependency_lock.json")
_PLUGIN_DIRECTORIES = (Path("Runtime/Plugins"), Path("Plugins"))
_ANALYZER_MARKERS = ("/Editor/", "/analyzers/", "/SourceGenerators/")
VALIDATION_TARGETS = ("Editor", "Win64", "Linux64")
_SIMPLE_DEFINE_RE = re.compile(r"^!?[A-Za-z_][A-Za-z0-9_]*$")


@dataclass(frozen=True)
class PluginBinaryInfo:
    """Identity metadata extracted from one Unity plugin DLL."""

    path: Path
    owner_label: str
    is_managed: bool
    key: str
    assembly_name: str | None
    assembly_version: str | None
    public_key_token: str | None
    sha256: str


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


def file_sha256(path: Path) -> str:
    """Return the uppercase SHA-256 hex digest of a file."""
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest().upper()


def inspect_plugin_binary(path: Path, owner_label: str = "package") -> PluginBinaryInfo:
    """Inspect a DLL via PE metadata, returning managed Assembly identity or native file key."""
    if dnfile is None:
        raise AssertionError("dnfile is required for assembly identity validation")
    digest = file_sha256(path)
    pe = None
    try:
        pe = dnfile.dnPE(str(path), clr_lazy_load=True)
        net = getattr(pe, "net", None)
        mdtables = getattr(net, "mdtables", None) if net is not None else None
        asm_table = getattr(mdtables, "Assembly", None) if mdtables is not None else None
        if asm_table is not None:
            rows = list(asm_table.rows)
            if len(rows) != 1:
                raise AssertionError(f"Expected one Assembly metadata row in {path}")
            row = rows[0]
            public_key = bytes(row.PublicKey.value) if row.PublicKey else b""
            token = hashlib.sha1(public_key).digest()[-8:][::-1].hex() if public_key else ""
            version = f"{row.MajorVersion}.{row.MinorVersion}.{row.BuildNumber}.{row.RevisionNumber}"
            name = str(row.Name)
            return PluginBinaryInfo(
                path=path,
                owner_label=owner_label,
                is_managed=True,
                key=f"managed:{name}",
                assembly_name=name,
                assembly_version=version,
                public_key_token=token,
                sha256=digest,
            )
        return PluginBinaryInfo(
            path=path,
            owner_label=owner_label,
            is_managed=False,
            key=f"native:{path.name.lower()}",
            assembly_name=None,
            assembly_version=None,
            public_key_token=None,
            sha256=digest,
        )
    except AssertionError:
        raise
    except Exception as error:  # pragma: no cover - parser-specific diagnostics.
        raise AssertionError(f"Unable to parse PE binary {path}: {error}") from error
    finally:
        if pe is not None:
            pe.close()


def _declared_nuget_versions(package_root: Path, assembly_name: str) -> set[str]:
    """Collect declared PackageReference versions for an assembly via XML parsing."""
    versions: set[str] = set()
    for path in sorted(package_root.rglob("*")):
        if path.suffix not in {".csproj", ".props", ".targets"}:
            continue
        try:
            root = ET.parse(path).getroot()
        except (OSError, ET.ParseError) as error:
            raise AssertionError(f"Unable to parse MSBuild project file {path}: {error}") from error
        for element in root.iter():
            if element.tag.rsplit("}", 1)[-1] != "PackageReference":
                continue
            include = element.attrib.get("Include") or element.attrib.get("Update")
            if include != assembly_name:
                continue
            version = element.attrib.get("Version")
            if version is None:
                for child in element:
                    if child.tag.rsplit("}", 1)[-1] == "Version" and child.text:
                        version = child.text.strip()
                        break
            if version:
                versions.add(version)
    return versions


def validate_dependency_consistency(
    package_roots: Mapping[str, Path] | Iterable[Path],
    lock_path: Path = _LOCK_PATH,
) -> None:
    """Validate locked PE identity, SHA-256 bytes, and declared NuGet versions across packages."""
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
            info = inspect_plugin_binary(path, owner_label=label)
            observed_hashes.add(info.sha256)
            if not info.is_managed or info.assembly_name != name:
                errors.append(f"{path}: assembly name {info.assembly_name!r} != {name!r}")
            if info.assembly_version != record["assembly_version"]:
                errors.append(
                    f"{path}: assembly version {info.assembly_version} != {record['assembly_version']}"
                )
            if info.public_key_token != record["public_key_token"]:
                errors.append(
                    f"{path}: public key token {info.public_key_token} != {record['public_key_token']}"
                )
            if info.sha256 != record["sha256"]:
                errors.append(f"{path}: sha256 {info.sha256} != {record['sha256']}")
            declared = _declared_nuget_versions(root, name)
            if declared and declared != {record["nuget_version"]}:
                errors.append(
                    f"{root}: {name} declares {sorted(declared)}, expected only {record['nuget_version']}"
                )
        if len(observed_hashes) > 1:
            errors.append(f"{name}: package DLL bytes differ across owners")
    if errors:
        raise AssertionError("Shared dependency consistency failed:\n- " + "\n- ".join(errors))


def _define_constraints(meta_text: str, meta_label: str = "<meta>") -> list[str]:
    """Extract and validate PluginImporter defineConstraints entries from Unity .meta YAML."""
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
                    if not _SIMPLE_DEFINE_RE.match(value):
                        raise ValueError(
                            f"Unsupported defineConstraint expression in {meta_label}: {value!r}"
                        )
                    constraints.append(value)
                continue
            if stripped:
                break
    return constraints


def _parse_platform_data(meta_text: str, meta_label: str = "<meta>") -> dict[str, tuple[bool, dict[str, str]]] | None:
    """Parse PluginImporter serializedVersion 3 platformData mapping; fail closed on unsupported formats."""
    lines = meta_text.splitlines()
    start_idx = None
    for idx, line in enumerate(lines):
        if line.strip() == "platformData:":
            start_idx = idx + 1
            break
    if start_idx is None:
        return None
    block: list[str] = []
    for line in lines[start_idx:]:
        stripped = line.strip()
        if stripped.startswith("- first:"):
            raise ValueError(f"Unsupported legacy platformData sequence format in {meta_label}")
        if stripped and not line.startswith("    "):
            break
        block.append(line)
    if not any(line.strip() for line in block):
        return None

    platforms: dict[str, tuple[bool, dict[str, str]]] = {}
    current_platform: str | None = None
    in_settings = False
    for line in block:
        stripped = line.strip()
        if not stripped:
            continue
        indent = len(line) - len(line.lstrip(" "))
        if indent == 4 and stripped.endswith(":"):
            current_platform = stripped[:-1].strip()
            platforms[current_platform] = (False, {})
            in_settings = False
        elif current_platform is not None and indent == 6:
            if stripped.startswith("enabled:"):
                enabled_val = stripped.split(":", 1)[1].strip()
                if enabled_val not in {"0", "1"}:
                    raise ValueError(f"Unsupported enabled value in {meta_label}: {enabled_val!r}")
                _, settings = platforms[current_platform]
                platforms[current_platform] = (enabled_val == "1", settings)
                in_settings = False
            elif stripped == "settings:":
                in_settings = True
            elif stripped.startswith("settings:"):
                in_settings = False
        elif current_platform is not None and in_settings and indent >= 8 and ":" in stripped:
            key, val = stripped.split(":", 1)
            platforms[current_platform][1][key.strip()] = val.strip().strip("'\"")
    if not platforms:
        raise ValueError(f"Unsupported platformData format in {meta_label}")
    return platforms


def _platform_enabled_for_target(
    platforms: dict[str, tuple[bool, dict[str, str]]] | None,
    target: str,
) -> bool:
    """Evaluate whether parsed platformData activates a plugin for one Unity target."""
    if platforms is None:
        return True
    if target not in VALIDATION_TARGETS:
        raise ValueError(f"Unsupported activation target: {target!r}")
    any_entry = platforms.get("Any")
    if any_entry is not None and any_entry[0]:
        settings = any_entry[1]
        if target == "Editor":
            return settings.get("Exclude Editor") != "1"
        if target == "Win64":
            return (
                settings.get("Exclude Win64") != "1"
                and settings.get("Exclude Win") != "1"
                and settings.get("Exclude Standalone") != "1"
            )
        return (
            settings.get("Exclude Linux64") != "1"
            and settings.get("Exclude Standalone") != "1"
        )
    if target == "Editor":
        editor = platforms.get("Editor")
        return bool(editor and editor[0])
    specific = platforms.get(target)
    if specific is not None:
        return specific[0]
    if target == "Win64":
        win = platforms.get("Win")
        if win is not None:
            return win[0]
    standalone = platforms.get("Standalone")
    return bool(standalone and standalone[0])


def _plugin_is_active(path: Path, defines: set[str], target: str) -> bool:
    """Evaluate whether a plugin DLL is active for a specific target and define set."""
    meta = Path(str(path) + ".meta")
    if not meta.is_file():
        return True
    text = meta.read_text(encoding="utf-8", errors="replace")
    if "PluginImporter:" not in text:
        return True
    for constraint in _define_constraints(text, str(meta)):
        if constraint.startswith("!"):
            if constraint[1:] in defines:
                return False
        elif constraint not in defines:
            return False
    platforms = _parse_platform_data(text, str(meta))
    return _platform_enabled_for_target(platforms, target)


def active_plugins(
    package_root: Path,
    defines: Iterable[str] = (),
    target: str = "Win64",
    owner_label: str = "package",
) -> dict[str, list[PluginBinaryInfo]]:
    """Return active plugin binaries grouped by managed assembly name or native file name."""
    root = _normalise_package_roots({owner_label: package_root})[owner_label]
    active: dict[str, list[PluginBinaryInfo]] = {}
    define_set = set(defines)
    for relative_directory in _PLUGIN_DIRECTORIES:
        directory = root / relative_directory
        if not directory.is_dir():
            continue
        for path in sorted(directory.rglob("*.dll")):
            normalized = "/" + path.relative_to(root).as_posix()
            if any(marker in normalized for marker in _ANALYZER_MARKERS):
                continue
            if _plugin_is_active(path, define_set, target):
                info = inspect_plugin_binary(path, owner_label=owner_label)
                active.setdefault(info.key, []).append(info)
    return active


def runtime_dlls(
    package_root: Path,
    defines: Iterable[str] = (),
    target: str = "Win64",
) -> dict[str, list[Path]]:
    """Return active plugin DLL paths grouped by identity key for one target."""
    return {
        key: [entry.path for entry in entries]
        for key, entries in active_plugins(package_root, defines=defines, target=target).items()
    }


def _format_binary(entry: PluginBinaryInfo) -> str:
    """Format diagnostic metadata for one plugin binary."""
    if entry.is_managed:
        return (
            f"{entry.owner_label}:{entry.path} "
            f"assembly={entry.assembly_name} version={entry.assembly_version} "
            f"token={entry.public_key_token} sha256={entry.sha256}"
        )
    return f"{entry.owner_label}:{entry.path} native sha256={entry.sha256}"


def _collect_target_owners(
    roots: Mapping[str, Path],
    defines: Iterable[str],
    target: str,
) -> dict[str, list[PluginBinaryInfo]]:
    """Collect active plugin binaries across all roots for one Unity target."""
    owners: dict[str, list[PluginBinaryInfo]] = {}
    for label, root in roots.items():
        for key, entries in active_plugins(root, defines=defines, target=target, owner_label=label).items():
            owners.setdefault(key, []).extend(entries)
    return owners


def _duplicate_errors_for_target(
    target: str,
    owners: Mapping[str, list[PluginBinaryInfo]],
) -> list[str]:
    """Build duplicate-owner error lines for one Unity target."""
    errors: list[str] = []
    for key, entries in sorted(owners.items()):
        if len(entries) > 1:
            errors.append(f"[{target}] duplicate active {key}:")
            for entry in sorted(entries, key=lambda item: str(item.path)):
                errors.append(f"  - {_format_binary(entry)}")
    return errors


def validate_active_assembly_uniqueness(
    package_roots: Mapping[str, Path] | Iterable[Path],
    defines: Iterable[str] = (),
    targets: Iterable[str] = VALIDATION_TARGETS,
) -> None:
    """Reject duplicate active managed assemblies or native DLLs on every requested target."""
    roots = _normalise_package_roots(package_roots)
    target_list = tuple(targets)
    if not target_list:
        raise ValueError("At least one activation target is required")
    errors: list[str] = []
    for target in target_list:
        errors.extend(_duplicate_errors_for_target(target, _collect_target_owners(roots, defines, target)))
    if errors:
        raise AssertionError("Duplicate active plugin binaries detected:\n" + "\n".join(errors))


def validate_required_assembly_owners(
    package_roots: Mapping[str, Path],
    expected_owner: str,
    defines: Iterable[str] = (),
    targets: Iterable[str] = VALIDATION_TARGETS,
    lock_path: Path = _LOCK_PATH,
) -> None:
    """Assert each locked shared assembly has exactly one active owner matching expected_owner on every target."""
    roots = _normalise_package_roots(package_roots)
    lock = load_dependency_lock(lock_path)
    target_list = tuple(targets)
    if not target_list:
        raise ValueError("At least one activation target is required")
    duplicate_errors: list[str] = []
    owner_errors: list[str] = []
    for target in target_list:
        owners = _collect_target_owners(roots, defines, target)
        duplicate_errors.extend(_duplicate_errors_for_target(target, owners))
        for record in lock["shared_assemblies"]:
            name = record["assembly_name"]
            entries = owners.get(f"managed:{name}", [])
            if len(entries) != 1:
                owner_errors.append(
                    f"[{target}] {name}: expected exactly 1 active owner ({expected_owner!r}), found {len(entries)}"
                )
                continue
            entry = entries[0]
            if entry.owner_label != expected_owner:
                owner_errors.append(
                    f"[{target}] {name}: wrong active owner {entry.owner_label!r} ({entry.path}), "
                    f"expected {expected_owner!r}"
                )
            elif (
                entry.assembly_version != record["assembly_version"]
                or entry.public_key_token != record["public_key_token"]
                or entry.sha256 != record["sha256"]
            ):
                owner_errors.append(
                    f"[{target}] {name}: active binary does not match lock ({_format_binary(entry)})"
                )
    if duplicate_errors:
        raise AssertionError("Duplicate active plugin binaries detected:\n" + "\n".join(duplicate_errors))
    if owner_errors:
        raise AssertionError("Required Route A assembly ownership failed:\n- " + "\n- ".join(owner_errors))


def validate_unique_runtime_dlls(
    package_roots: Mapping[str, Path] | Iterable[Path],
) -> None:
    """Compatibility wrapper for the original uniqueness gate."""
    validate_active_assembly_uniqueness(package_roots)


def resolve_git_head(repo_root: Path) -> str:
    """Return the full Git HEAD commit SHA for a repository checkout."""
    result = subprocess.run(
        ["git", "-C", str(repo_root), "rev-parse", "HEAD"],
        capture_output=True,
        text=True,
        check=False,
    )
    if result.returncode != 0:
        raise AssertionError(f"Unable to read git HEAD for {repo_root}: {result.stderr.strip()}")
    return result.stdout.strip()


def validate_rerun_checkout_commit(
    rerun_root: Path,
    lock_path: Path = _LOCK_PATH,
    *,
    strict: bool | None = None,
) -> str:
    """Validate that rerun_root Git HEAD matches the locked commit unless unlocked local mode is requested."""
    lock = load_dependency_lock(lock_path)
    expected = lock["rerun_repository"]["commit"]
    actual = resolve_git_head(rerun_root)
    if strict is None:
        strict = os.environ.get("UNITY2RERUN_ALLOW_UNLOCKED_CHECKOUT") != "1"
    if actual != expected and strict:
        raise AssertionError(
            f"Unity2Rerun checkout at {rerun_root} is at {actual}, expected locked commit {expected} "
            "(set UNITY2RERUN_ALLOW_UNLOCKED_CHECKOUT=1 for local unpinned development)."
        )
    return actual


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
    """CLI entrypoint validating active assembly uniqueness across Editor, Win64, and Linux64."""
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

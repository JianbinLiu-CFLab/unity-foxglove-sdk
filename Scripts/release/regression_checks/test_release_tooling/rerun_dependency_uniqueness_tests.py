"""Validate that optional Rerun runtime packages do not activate duplicate DLLs."""

from __future__ import annotations

import argparse
import hashlib
from pathlib import Path
from typing import Iterable


RUNTIME_DIRECTORIES = ("Runtime/Plugins", "Plugins")
ANALYZER_MARKERS = ("/Editor/", "/analyzers/", "/SourceGenerators/")


def runtime_dlls(package_root: Path) -> dict[str, Path]:
    """Return active runtime DLLs for one Unity package."""
    result: dict[str, Path] = {}
    for relative_directory in RUNTIME_DIRECTORIES:
        directory = package_root / Path(relative_directory)
        if not directory.is_dir():
            continue
        for path in directory.rglob("*.dll"):
            normalized = "/" + path.as_posix().replace("\\", "/")
            if any(marker in normalized for marker in ANALYZER_MARKERS):
                continue
            result.setdefault(path.name, path)
    return result


def duplicate_runtime_dlls(package_roots: Iterable[Path]) -> dict[str, list[Path]]:
    """Return active runtime DLL names present in more than one package."""
    owners: dict[str, list[Path]] = {}
    for package_root in package_roots:
        for name, path in runtime_dlls(package_root).items():
            owners.setdefault(name, []).append(path)
    return {
        name: sorted(paths)
        for name, paths in owners.items()
        if len(paths) > 1
    }


def file_sha256(path: Path) -> str:
    """Return the SHA-256 digest of one runtime DLL."""
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest().upper()


def validate_unique_runtime_dlls(package_roots: Iterable[Path]) -> None:
    """Raise with deterministic evidence when active runtime DLLs overlap."""
    duplicates = duplicate_runtime_dlls(package_roots)
    if not duplicates:
        return
    lines = ["Duplicate active runtime DLLs detected:"]
    for name, paths in sorted(duplicates.items()):
        lines.append(f"- {name}")
        for path in paths:
            lines.append(f"  {path} sha256={file_sha256(path)}")
    raise AssertionError("\n".join(lines))


def test_core_runtime_plugins_are_unique() -> None:
    """The core package alone has one owner per active runtime DLL."""
    repository_root = Path(__file__).resolve().parents[4]
    validate_unique_runtime_dlls(
        [repository_root / "Packages/dev.unity2foxglove.sdk"]
    )


def test_duplicate_detection_rejects_two_package_owners(tmp_path: Path) -> None:
    """Two active owners fail even when their bytes are identical."""
    first = tmp_path / "first" / "Runtime" / "Plugins"
    second = tmp_path / "second" / "Runtime" / "Plugins"
    first.mkdir(parents=True)
    second.mkdir(parents=True)
    (first / "Google.Protobuf.dll").write_bytes(b"same")
    (second / "Google.Protobuf.dll").write_bytes(b"same")

    try:
        validate_unique_runtime_dlls([first.parents[1], second.parents[1]])
    except AssertionError as error:
        assert "Google.Protobuf.dll" in str(error)
        assert "sha256=" in str(error)
    else:
        raise AssertionError("Expected duplicate runtime DLL validation to fail")


def main() -> int:
    """Validate package roots supplied on the command line."""
    parser = argparse.ArgumentParser()
    parser.add_argument("package_roots", nargs="+", type=Path)
    args = parser.parse_args()
    validate_unique_runtime_dlls(args.package_roots)
    print("RERUN_RUNTIME_DLL_UNIQUENESS_OK")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

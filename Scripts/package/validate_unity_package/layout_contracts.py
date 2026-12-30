"""Filesystem layout and package folder identity checks under Packages/."""

from __future__ import annotations

from Scripts.package.package_catalog import iter_package_roots

from .foundation import *

PACKAGES_ROOT_ALLOWED_FILES = frozenset({"README.md"})
PACKAGES_ROOT_ALLOWED_DIRS = frozenset({"core", "backends", "ros2"})


def _layout_path(path: Path, packages_root: Path) -> str:
    """Format a layout path relative to the Packages/ parent when possible."""
    anchor = packages_root.parent if packages_root.name == "Packages" else packages_root
    try:
        return path.relative_to(anchor).as_posix()
    except ValueError:
        return rel(path)


def _category_meta_offenders(directory: Path, packages_root: Path) -> list[str]:
    """Find .meta entries directly inside category directories without entering packages."""
    try:
        entries = sorted(directory.iterdir())
    except OSError as exc:
        return [f"{_layout_path(directory, packages_root)}: {exc}"]

    offenders: list[str] = []
    for entry in entries:
        if entry.name.casefold().endswith(".meta"):
            offenders.append(_layout_path(entry, packages_root))
        elif entry.is_dir() and not (entry / "package.json").is_file():
            offenders.extend(_category_meta_offenders(entry, packages_root))
    return offenders


def check_packages_root_layout(
    results: list[CheckResult],
    packages_root: Path | None = None,
) -> None:
    """Verify Packages/ root entries and forbid direct .meta files in category directories."""
    root = packages_root if packages_root is not None else ROOT / "Packages"
    if not root.is_dir():
        add(
            results,
            "Packages/ root layout and category .meta hygiene",
            False,
            f"missing packages directory: {_layout_path(root, root)}",
        )
        return

    try:
        entries = sorted(root.iterdir())
    except OSError as exc:
        add(
            results,
            "Packages/ root layout and category .meta hygiene",
            False,
            f"{_layout_path(root, root)}: {exc}",
        )
        return

    offenders: list[str] = []
    for entry in entries:
        if entry.name in PACKAGES_ROOT_ALLOWED_FILES and entry.is_file():
            continue
        if entry.name in PACKAGES_ROOT_ALLOWED_DIRS and entry.is_dir():
            offenders.extend(_category_meta_offenders(entry, root))
            continue
        offenders.append(_layout_path(entry, root))

    add(
        results,
        "Packages/ root layout and category .meta hygiene",
        not offenders,
        ", ".join(offenders)
        if offenders
        else "allowed root entries only and no category .meta files",
    )


def check_package_directory_names(
    results: list[CheckResult],
    packages_root: Path | None = None,
) -> None:
    """Verify every package folder name under Packages/ matches its package.json name."""
    root = packages_root if packages_root is not None else ROOT / "Packages"
    if not root.is_dir():
        add(
            results,
            "package directory names match package.json name",
            False,
            f"missing packages directory: {_layout_path(root, root)}",
        )
        return

    try:
        package_dirs = list(iter_package_roots(root))
    except OSError as exc:
        add(
            results,
            "package directory names match package.json name",
            False,
            f"{_layout_path(root, root)}: {exc}",
        )
        return

    if not package_dirs:
        add(
            results,
            "package directory names match package.json name",
            False,
            f"no packages found under {_layout_path(root, root)}",
        )
        return

    offenders: list[str] = []
    for package_dir in package_dirs:
        manifest = package_dir / "package.json"
        try:
            data = json.loads(manifest.read_text(encoding="utf-8"))
        except (OSError, UnicodeDecodeError, json.JSONDecodeError) as exc:
            offenders.append(f"{_layout_path(manifest, root)}: {exc}")
            continue
        if not isinstance(data, dict):
            offenders.append(f"{_layout_path(manifest, root)}: JSON root is not an object")
            continue
        manifest_name = data.get("name")
        if not isinstance(manifest_name, str) or not manifest_name:
            offenders.append(
                f"{_layout_path(manifest, root)}: missing or invalid name {manifest_name!r}"
            )
            continue
        if package_dir.name != manifest_name:
            offenders.append(
                f"{_layout_path(package_dir, root)} (package.json name={manifest_name!r})"
            )

    add(
        results,
        "package directory names match package.json name",
        not offenders,
        "; ".join(offenders)
        if offenders
        else f"{len(package_dirs)} package folder name(s) match package.json",
    )


__all__ = [
    "PACKAGES_ROOT_ALLOWED_DIRS",
    "PACKAGES_ROOT_ALLOWED_FILES",
    "check_package_directory_names",
    "check_packages_root_layout",
]

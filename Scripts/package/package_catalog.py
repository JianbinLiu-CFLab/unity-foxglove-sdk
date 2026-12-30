# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Name every Unity package of this repository and find packages at any folder depth."""

from __future__ import annotations

from collections.abc import Iterator
from dataclasses import dataclass
from pathlib import Path


@dataclass(frozen=True)
class PackageEntry:
    """Describe one package: its ID, its layer, and its repository folder, which is named after the ID."""

    package_id: str
    layer: str
    directory: str


PACKAGES = {
    entry.package_id: entry
    for entry in (
        PackageEntry("dev.unity2foxglove.sdk", "backends", "Packages/dev.unity2foxglove.sdk"),
        PackageEntry(
            "dev.unity2foxglove.remotegateway.win64", "backends", "Packages/dev.unity2foxglove.remotegateway.win64"
        ),
        PackageEntry("dev.unity2foxglove.rerun", "backends", "Packages/dev.unity2foxglove.rerun"),
        PackageEntry("dev.unity2foxglove.ros2bridge", "ros2", "Packages/dev.unity2foxglove.ros2bridge"),
        PackageEntry("dev.unity2foxglove.ros2forunity", "ros2", "Packages/dev.unity2foxglove.ros2forunity"),
        PackageEntry("dev.terun.ros2.interfaces", "ros2", "Packages/dev.terun.ros2.interfaces"),
        *(
            PackageEntry(package_id, "ros2/runtimes", f"Packages/{package_id}")
            for distro in ("humble", "jazzy", "lyrical")
            for package_id in (
                f"dev.unity2foxglove.ros2forunity.runtime.{distro}.win64",
                f"dev.terun.ros2.interfaces.typesupport.{distro}.win64",
            )
        ),
    )
}


def iter_package_roots(packages_root: Path) -> Iterator[Path]:
    """Yield every folder with a package.json, registered or not, without searching inside a package."""
    for child in sorted(packages_root.iterdir()):
        if not child.is_dir():
            continue
        if (child / "package.json").is_file():
            yield child
        else:
            yield from iter_package_roots(child)


def resolve_package_dir(packages_root: Path, package_id: str) -> Path:
    """Return the only package folder that is named after an ID."""
    matches = [root for root in iter_package_roots(packages_root) if root.name == package_id]
    if len(matches) != 1:
        raise LookupError(f"expected one {package_id} folder in {packages_root}, found {len(matches)}")
    return matches[0]


def package_root_for_path(rel_path: str) -> tuple[str, str] | None:
    """Split a repository path into its package folder and the path inside the package.

    A package ID contains a dot and a layer folder does not, so this also works for a package
    that is not registered and for a path from another revision.
    """
    parts = rel_path.split("/")
    if parts[0] != "Packages":
        return None
    for index in range(1, len(parts) - 1):
        if "." in parts[index]:
            return "/".join(parts[: index + 1]), "/".join(parts[index + 1 :])
    return None

# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

from __future__ import annotations
from .version_bump import *
_PHASE192_FACADE_FILE = __import__("pathlib").Path(__file__).resolve().parents[1] / "bump_version.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _PHASE192_FACADE_FILE

RERUN_PACKAGE = PACKAGES["dev.unity2foxglove.rerun"].directory


class RerunVersionBump(VersionBump):
    """Coordinates the edits for one release of the Rerun package, which has its own versions and tags."""

    def package_json_path(self) -> Path:
        """Return the package.json path of the Rerun package."""
        return self.root / RERUN_PACKAGE / "package.json"

    def update_files(self) -> None:
        """Make or plan all edits of the release."""
        old_version = self.package_version()
        old_numbers, new_numbers = (tuple(map(int, version.split("."))) for version in (old_version, self.version))
        if new_numbers <= old_numbers:
            raise ValueError(f"{self.version} is not newer than {old_version}.")
        self.replace_version_property(old_version)
        self.update_package_check(old_version)
        self.update_changelog()

    def update_package_check(self, old_version: str) -> None:
        """Update the version that the package check expects."""
        path = self.root / "Scripts/package/validate_rerun_package.py"
        text = self.sub_exactly_once(
            path,
            self.read(path),
            rf'(?m)^PACKAGE_VERSION = "{re.escape(old_version)}"$',
            f'PACKAGE_VERSION = "{self.version}"',
            f"package version {old_version}",
        )
        self.write_if_changed(path, text, f"expect package version {self.version}")

    def update_changelog(self) -> None:
        """Move the Unreleased notes of the package into a section for the target version."""
        path = self.root / RERUN_PACKAGE / "CHANGELOG.md"
        text = self.read(path)
        unreleased = re.search(r"(?ms)^## Unreleased[ \t]*\n(?P<notes>.*?)(?=^## |\Z)", text)
        if unreleased is None or not unreleased.group("notes").strip():
            raise ValueError(f"There are no notes under '## Unreleased' in {self.rel(path)}.")
        start = unreleased.start("notes")
        text = f"{text[:start]}\n## {self.version} - {self.release_date}\n{text[start:]}"
        self.write_if_changed(path, text, f"promote Unreleased notes to {self.version}")

    def run(self) -> int:
        """Apply or report the edits and name the tag of the release."""
        code = super().run()
        tag = f"rerun-v{self.version}"
        print(f"After the merge into main, create the tag {tag}. Users can then install "
              f"https://github.com/Brotarbeiter/csharp-terun-sdk.git?path=/{RERUN_PACKAGE}#{tag}")
        return code


__all__ = [name for name in globals() if not name.startswith("__")]

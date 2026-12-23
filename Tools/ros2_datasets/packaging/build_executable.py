#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Build the converter window as one executable that needs no Python.
# Usage:   python Tools/ros2_datasets/packaging/build_executable.py

"""Build the executable for this system and pack it with the licenses of everything in it."""

from __future__ import annotations

import os
import re
import shutil
from importlib import metadata
from pathlib import Path

from packaging.requirements import Requirement

HERE = Path(__file__).resolve().parent
TOOLS = HERE.parent
REPO_ROOT = TOOLS.parents[1]
NAME = "ros-bag-converter"
LICENSE_FILE = re.compile(r"licen[cs]e|copying|notice", re.IGNORECASE)


def bundled_packages() -> list[metadata.Distribution]:
    """Return the packages in the requirements files and everything that those need."""
    texts = [
        (TOOLS / name).read_text(encoding="utf-8") for name in ("requirements.txt", "requirements-gui.txt")
    ]
    # PyInstaller adds its own start program, but not the packages that it needs.
    found = {"pyinstaller": metadata.distribution("pyinstaller")}
    names = re.findall(r"^([\w.-]+)==", "\n".join(texts), re.MULTILINE)
    while names:
        package = metadata.distribution(names.pop())
        if found.setdefault(package.name.lower(), package) is package:
            requirements = [Requirement(text) for text in package.requires or []]
            names += [r.name for r in requirements if not r.marker or r.marker.evaluate({"extra": ""})]
    return [found[name] for name in sorted(found)]


def license_texts() -> str:
    """Return the licenses of Python and all packages; fail if one of them has none."""
    library = Path(os.__file__).parent
    # Anaconda has no such file, and its libraries have licenses of their own.
    python = next((p for p in (library / "LICENSE.txt", library.parent / "LICENSE.txt") if p.is_file()), None)
    if not python:
        raise SystemExit(f"{library.parent} has no LICENSE.txt; use Python from python.org")
    texts = [("Python", python.read_text(encoding="utf-8"))]
    for package in bundled_packages():
        files = [f for f in package.files if ".dist-info" in f.parts[0] and LICENSE_FILE.search(str(f.name))]
        if not files:
            raise SystemExit(f"{package.name} has no license file")
        for file in files:
            title = f"{package.name} {package.version}: {file.relative_to(file.parts[0])}"
            texts.append((title, file.read_text(encoding="utf-8")))
    texts.append(("Libraries in wxPython", (HERE / "WXPYTHON_LIBRARIES.txt").read_text(encoding="utf-8")))
    line = "=" * 80
    return "\n".join(f"{line}\n{title}\n{line}\n\n{text.strip()}\n" for title, text in texts)


def main() -> None:
    from PyInstaller.__main__ import run

    folder = TOOLS / "bin" / NAME
    shutil.rmtree(folder, ignore_errors=True)
    licenses = license_texts()
    work = REPO_ROOT / "build" / NAME
    run([str(HERE / "bag_converter.spec"), "--noconfirm", "--distpath", str(folder), "--workpath", str(work)])
    shutil.copy(REPO_ROOT / "LICENSE", folder)
    (folder / "THIRD_PARTY_LICENSES.txt").write_text(licenses, encoding="utf-8")
    system, archive = ("windows", "zip") if os.name == "nt" else ("ubuntu", "gztar")
    print(shutil.make_archive(f"{folder}-{system}-x64", archive, folder.parent, NAME))


if __name__ == "__main__":
    main()

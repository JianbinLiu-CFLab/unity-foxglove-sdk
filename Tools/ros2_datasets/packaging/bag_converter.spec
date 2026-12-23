# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: PyInstaller settings for the converter window; build_executable.py uses them.

import os
from pathlib import Path

from PyInstaller.utils.hooks import collect_data_files, collect_submodules

TOOLS = Path(SPECPATH).parent

analysis = Analysis(
    [str(TOOLS / "bag_converter_gui.py")],
    pathex=[str(TOOLS), str(TOOLS.parents[1] / "Scripts" / "smoke" / "ros2")],
    datas=collect_data_files("gooey"),
    # rosbags imports its message types by name.
    hiddenimports=collect_submodules("rosbags"),
    excludes=["tkinter", "gooey.tests"],
)
if os.name != "nt":
    # The libraries of Ubuntu, such as GTK, have their own licenses, and every desktop has them.
    system = ("/lib/", "/usr/lib/x86_64-linux-gnu/")
    analysis.binaries = [
        entry for entry in analysis.binaries if "libpython" in entry[0] or not entry[1].startswith(system)
    ]
    # wxPython brings its own JBIG-KIT, which is under the GPL. GTK needs the one of Ubuntu anyway.
    # The rule covers every package, so that no other copy can get in.
    analysis.binaries = [
        (name, "/usr/lib/x86_64-linux-gnu/libjbig.so.0", "SYMLINK")
        if "jbig" in name
        else (name, source, kind)
        for name, source, kind in analysis.binaries
    ]

EXE(
    PYZ(analysis.pure),
    analysis.scripts,
    # The same options as in _gooey_window.window_options().
    [("X utf8", None, "OPTION"), ("u", None, "OPTION")],
    analysis.binaries,
    analysis.datas,
    name="ros-bag-converter",
    console=False,
    upx=False,
)

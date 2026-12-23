# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Show an argument parser as a window, with fixes for Gooey 1.0.8.2."""

from __future__ import annotations

import atexit
import os
import shutil
import subprocess
import sys
import tempfile
import time
from collections.abc import Callable
from pathlib import Path
from types import SimpleNamespace

from gooey import Gooey, GooeyParser
from gooey.gui import formatters, processor

STOP_SECONDS = 8.0
KILL_SECONDS = 3.0
WINDOWS = os.name == "nt"


def show(
    title: str, build_parser: Callable[[GooeyParser], object], script: Path, stop_variable: str
) -> None:
    """Show the window. Start runs script with the values of the form as arguments.

    Stop creates the file that the environment variable stop_variable names. A script that does not
    react is killed. Then the window deletes the folder that the script has written to the file
    "unfinished" next to the stop file.
    """
    fix_process_control(stop_variable)
    fix_dropdowns()
    fix_bold_text()
    window = Gooey(program_name=title, **window_options(script))
    window(lambda: build_parser(GooeyParser()).parse_args())()


def window_options(script: Path) -> dict:
    # rosbags reads metadata.yaml with the system encoding, which is not UTF-8 on Windows.
    command = [sys.executable, "-X", "utf8", "-u", str(script)]
    return {
        "target": " ".join(formatters.quote(part) for part in command),
        "suppress_gooey_flag": True,
        # The Windows shell would change paths that contain "%".
        "requires_shell": not WINDOWS,
        "navigation": "TABBED",
        "default_size": (760, 640),
        "required_cols": 1,
        "optional_cols": 1,
        "progress_regex": r"^progress: (\d+)%",
        "hide_progress_msg": True,
        "show_success_modal": False,
        "show_failure_modal": False,
        "show_stop_warning": False,
        "clear_before_run": True,
    }


def fix_process_control(stop_variable: str) -> None:
    """Let a run finish cleanly on Stop, and accept every path and every output."""
    folder = tempfile.mkdtemp(prefix="bag-gui-")
    atexit.register(shutil.rmtree, folder, ignore_errors=True)
    stop_file, unfinished = Path(folder) / "stop", Path(folder) / "unfinished"
    os.environ[stop_variable] = str(stop_file)
    controller = processor.ProcessController
    run, forward = controller.run, controller._forward_stdout

    def clean_run(self, command):
        stop_file.unlink(missing_ok=True)
        unfinished.unlink(missing_ok=True)
        run(self, command)

    def stop(self):
        """Gooey only kills the program, which leaves partial files behind."""
        if not self.running():
            return
        self.wasForcefullyStopped = True
        stop_file.touch()
        try:
            self._process.wait(STOP_SECONDS)
        except subprocess.TimeoutExpired:
            processor.taskkill(self._process.pid)
            if unfinished.is_file():
                delete_folder(Path(unfinished.read_text(encoding="utf-8")))

    def forward_any_text(self, process):
        """One undecodable byte would end the output, and the window would never show the end."""

        def readline() -> bytes:
            return process.stdout.readline().decode("utf-8", "replace").encode("utf-8")

        forward(self, SimpleNamespace(stdout=SimpleNamespace(readline=readline)))

    controller.run, controller.stop = clean_run, stop
    controller._forward_stdout = forward_any_text
    if WINDOWS:
        # Gooey writes D:\ as "D:\", where the last quote belongs to the path.
        formatters.quote = lambda value: subprocess.list2cmdline([str(value)])


def delete_folder(folder: Path) -> None:
    """Delete the folder of a killed program, which can keep its files open for a moment."""
    deadline = time.monotonic() + KILL_SECONDS
    while folder.exists() and time.monotonic() < deadline:
        shutil.rmtree(folder, ignore_errors=True)
        time.sleep(0.05)


def fix_dropdowns() -> None:
    """The mouse wheel must scroll the form, not change a choice without notice."""
    import wx
    from gooey.gui.components.widgets.dropdown import Dropdown

    create = Dropdown.getWidget

    def without_wheel(self, parent, *args, **options):
        widget = create(self, parent, *args, **options)
        widget.Bind(wx.EVT_MOUSEWHEEL, lambda event: None)
        return widget

    Dropdown.getWidget = without_wheel


def fix_bold_text() -> None:
    """Gooey picks another font for bold text, which looks wrong on some Windows languages."""
    import wx
    from gooey.gui.util import wx_util

    def header(parent, label, _style):
        text = wx.StaticText(parent, label=label)
        text.SetFont(text.GetFont().Scaled(1.2).Bold())
        return text

    wx_util.make_bold = lambda label: label.SetFont(label.GetFont().Bold())
    wx_util._header = header

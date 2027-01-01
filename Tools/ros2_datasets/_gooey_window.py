# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Show an argument parser as a window, with fixes for Gooey 1.0.8.2."""

from __future__ import annotations

import atexit
import contextlib
import os
import shutil
import subprocess
import sys
import tempfile
import threading
from collections.abc import Callable
from pathlib import Path
from types import SimpleNamespace

import psutil
from gooey import Gooey, GooeyParser
from gooey.gui import formatters, processor

from _dataset_root import FROZEN

STOP_SECONDS = 8.0
KILL_SECONDS = 3.0
WINDOWS = os.name == "nt"


def show(
    title: str,
    build_parser: Callable[[GooeyParser], object],
    script: Path,
    stop_variable: str,
    after_kill: Callable[[], None],
) -> None:
    """Show the window. Start runs script with the values of the form as arguments.

    Stop creates the file that the environment variable stop_variable names. A script that does not
    react is killed, and after_kill is called when it has ended.
    """
    fix_process_control(stop_variable, after_kill)
    fix_dropdowns()
    fix_bold_text()
    fix_button_labels()
    window = Gooey(program_name=title, **window_options(script))
    window(lambda: build_parser(GooeyParser()).parse_args())()


def window_options(script: Path) -> dict:
    # rosbags reads metadata.yaml with the system encoding, which is not UTF-8 on Windows.
    command = [sys.executable] if FROZEN else [sys.executable, "-X", "utf8", "-u", str(script)]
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


def fix_process_control(stop_variable: str, after_kill: Callable[[], None]) -> None:
    """Let a run finish cleanly on Stop, and accept every path and every output."""
    folder = tempfile.mkdtemp(prefix="bag-gui-")
    atexit.register(shutil.rmtree, folder, ignore_errors=True)
    stop_file = Path(folder) / "stop"
    os.environ[stop_variable] = str(stop_file)
    controller = processor.ProcessController
    run, forward = controller.run, controller._forward_stdout

    def clean_run(self, command):
        if self.stopping:
            self.stopping.join()
        for file in Path(folder).iterdir():
            file.unlink()
        run(self, command)

    def stop(self):
        """Gooey only kills the program, which leaves partial files behind."""
        if self.running() and not self.wasForcefullyStopped:
            self.wasForcefullyStopped = True
            stop_file.touch()
            # The window stays usable meanwhile. If it is closed, Python still waits for the thread.
            self.stopping = threading.Thread(target=wait_or_kill, args=(self._process,))
            self.stopping.start()

    def wait_or_kill(process):
        try:
            process.wait(STOP_SECONDS)
        except subprocess.TimeoutExpired:
            if kill(process.pid):
                after_kill()

    def forward_any_text(self, process):
        """One undecodable byte would end the output, and the window would never show the end."""

        def readline() -> bytes:
            return process.stdout.readline().decode("utf-8", "replace").encode("utf-8")

        forward(self, SimpleNamespace(stdout=SimpleNamespace(readline=readline)))

    controller.run, controller.stop, controller.stopping = clean_run, stop, None
    controller._forward_stdout = forward_any_text
    if WINDOWS:
        # Gooey writes D:\ as "D:\", where the last quote belongs to the path.
        formatters.quote = lambda value: subprocess.list2cmdline([str(value)])


def kill(pid: int) -> bool:
    """Kill a program with everything it has started, and return whether all of it has ended."""
    try:
        program = psutil.Process(pid)
        processes = [program, *program.children(recursive=True)]
    except psutil.NoSuchProcess:
        # It has ended by itself just now, so it has also cleaned up.
        return False
    for process in processes:
        with contextlib.suppress(psutil.Error):
            process.kill()
    return not psutil.wait_procs(processes, KILL_SECONDS)[1]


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


def fix_button_labels() -> None:
    """Label the button that returns to the form as Back instead of Edit."""
    from gooey.gui.lang import i18n

    load = i18n.load

    def load_with_back(*args, **kwargs):
        load(*args, **kwargs)
        if i18n._DICTIONARY is not None and "edit" in i18n._DICTIONARY:
            i18n._DICTIONARY["edit"] = "Back"

    i18n.load = load_with_back

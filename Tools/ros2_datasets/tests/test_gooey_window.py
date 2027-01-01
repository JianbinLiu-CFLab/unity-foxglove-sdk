# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Tests for the fixes to Gooey; they need Gooey but no display."""

from __future__ import annotations

import importlib.util
import json
import os
import subprocess
import sys
import tempfile
import threading
import time
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import bag_converter_gui as gui
from tests import bag_fixtures as bags

STOP_FILE = "U2F_TEST_STOP_FILE"

HANG = "import time; print('progress: 5%', flush=True); time.sleep(60)"


@unittest.skipUnless(importlib.util.find_spec("gooey"), "Gooey is not installed")
class GooeyWindowTests(unittest.TestCase):
    def setUp(self):
        import _gooey_window
        from gooey.gui import cli, events, formatters, processor

        self.window, self.cli, self.formatters = _gooey_window, cli, formatters
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name).resolve()
        controller, self.last_event = processor.ProcessController, events.EXECUTION_COMPLETE
        for patch in (
            mock.patch.dict(os.environ),
            mock.patch.object(gui, "STOP_FILE", STOP_FILE),
            mock.patch.object(controller, "run", controller.run),
            mock.patch.object(controller, "stop", controller.stop),
            mock.patch.object(controller, "_forward_stdout", controller._forward_stdout),
            mock.patch.object(formatters, "quote", formatters.quote),
            mock.patch.object(processor.pub, "send_message", self.receive),
        ):
            patch.start()
            self.addCleanup(patch.stop)
        self.text, self.progress, self.complete = "", [], False
        self.window.fix_process_control(STOP_FILE, gui.delete_unfinished)
        self.new_controller = lambda: controller(r"^progress: (\d+)%", None, True, "utf-8", os.name != "nt")

    def receive(self, event, **values):
        self.text += values.get("msg", "")
        if values.get("progress") is not None:
            self.progress.append(values["progress"])
        self.complete |= event == self.last_event

    def start(self, code: str, *arguments: str):
        script = self.root / "a script.py"
        script.write_text(code, encoding="utf-8")
        target = self.window.window_options(script)["target"]
        controller = self.new_controller()
        controller.run(self.cli.buildCliString(target, "page", [], arguments, suppress_gooey_flag=True))
        self.addCleanup(self.stop, controller)
        return controller

    def stop(self, controller):
        """Stop the program and wait for its last event, which the next test must not receive."""
        controller.stop()
        for thread in threading.enumerate():
            if thread is not threading.current_thread():
                thread.join()

    def kill_after(self, seconds: float):
        patch = mock.patch.object(self.window, "STOP_SECONDS", seconds)
        patch.start()
        self.addCleanup(patch.stop)

    def wait_until(self, condition):
        deadline = time.monotonic() + 10
        while not condition():
            self.assertLess(time.monotonic(), deadline, self.text)
            time.sleep(0.02)

    def test_the_form_has_both_pages_and_the_defaults(self):
        from gooey import GooeyParser
        from gooey.python_bindings import config_generator

        roots = ["D:\\humble", "D:\\jazzy"]
        with (
            mock.patch.object(gui, "PLAYBACK", True),
            mock.patch.object(gui, "installed_ros2", return_value=roots),
            mock.patch.dict(os.environ),
        ):
            os.environ.pop("U2F_DATASET_ROOT", None)
            parser = gui.build_parser(GooeyParser())
            spec = config_generator.create_from_parser(
                parser, "gui.py", **self.window.window_options(Path("gui.py"))
            )
        json.dumps(spec)
        fields = {
            item["data"]["display_name"]: item
            for page in spec["widgets"].values()
            for group in page["contents"]
            for item in group["items"]
        }
        self.assertEqual(
            list(fields),
            [
                "Source",
                "Convert to",
                "Save in",
                "Images",
                "Replace existing",
                "ROS 2 bag",
                "ROS 2 installation",
                "Repeat",
            ],
        )
        self.assertEqual(fields["Source"]["type"], "FileChooser")
        self.assertEqual(fields["Save in"]["data"]["default"], str(Path("datasets/mcap")))
        self.assertEqual(fields["Convert to"]["data"]["choices"], list(gui.TARGETS))
        self.assertEqual(fields["ROS 2 installation"]["data"]["default"], roots[1])

    def test_edit_button_is_labeled_back(self):
        from gooey.gui.lang import i18n
        from gooey.gui.util.freeze import getResourcePath

        with (
            mock.patch.object(i18n, "load", i18n.load),
            mock.patch.object(i18n, "_DICTIONARY", i18n._DICTIONARY),
        ):
            self.window.fix_button_labels()
            i18n.load(getResourcePath("languages"), "english", "utf-8")
            self.assertEqual(i18n._("edit"), "Back")
            self.assertEqual(i18n._("restart"), "Restart")

    def test_the_executable_starts_itself(self):
        with mock.patch.object(self.window, "FROZEN", True), mock.patch.object(sys, "executable", "/a b/gui"):
            target = self.window.window_options(Path("gui.py"))["target"]
        self.assertEqual(target, self.formatters.quote("/a b/gui"))

    def test_every_value_of_the_form_reaches_the_program(self):
        values = ["D:\\", "D:\\my data\\", "/a b/100%PATH%/x&y/$HOME", "it's", "\u6570\u636e/\u00e4.bag"]
        arguments = [
            self.formatters.general({"commands": ["--value"], "nargs": ""}, value) for value in values
        ]
        self.start("import json, sys; print(json.dumps(sys.argv[1:]))", *arguments)
        self.wait_until(lambda: self.complete)
        self.assertEqual(json.loads(self.text), ["page", *(x for v in values for x in ("--value", v))])

    def test_stop_lets_the_program_finish_its_work(self):
        code = f"""
import os, pathlib, time
print("progress: 5%", flush=True)
while not os.path.exists(os.environ[{STOP_FILE!r}]):
    time.sleep(0.01)
print("cleaned up")
raise SystemExit(1)
"""
        for _ in range(2):
            self.text, self.progress, self.complete = "", [], False
            controller = self.start(code)
            self.wait_until(lambda: self.progress)
            self.assertTrue(controller.running())
            controller.stop()
            self.wait_until(lambda: self.complete)
            self.assertEqual((self.text.strip(), self.progress), ("cleaned up", [5.0]))
            self.assertTrue(controller.wasForcefullyStopped)
            self.assertFalse(controller.was_success())

    def test_a_program_that_ignores_stop_is_killed(self):
        self.kill_after(0.5)
        controller = self.start(HANG)
        self.wait_until(lambda: self.progress)
        for _ in range(2):
            controller.stop()
            # The window must not wait for the program, or it cannot react to the user.
            self.assertTrue(controller.running())
        self.wait_until(lambda: not controller.running())

    def test_a_killed_program_is_cleaned_up_before_the_next_one_starts(self):
        def clean_up():
            time.sleep(0.5)
            cleaned.append(controller.running())

        cleaned = []
        self.window.fix_process_control(STOP_FILE, clean_up)
        self.kill_after(0.1)
        controller = self.start(HANG)
        self.wait_until(lambda: self.progress)
        controller.stop()
        self.wait_until(lambda: self.complete)
        controller.run(controller._process.args)
        self.assertEqual(cleaned, [False])

    def test_a_program_starts_without_files_of_the_previous_one(self):
        code = f"""
import os, pathlib
folder = pathlib.Path(os.environ[{STOP_FILE!r}]).parent
print([path.name for path in folder.iterdir()])
(folder / "unfinished").touch()
"""
        for _ in range(2):
            self.text, self.complete = "", False
            self.start(code)
            self.wait_until(lambda: self.complete)
            self.assertEqual(self.text.strip(), "[]")

    def test_a_part_that_has_just_ended_does_not_save_the_others(self):
        Process = self.window.psutil.Process
        with subprocess.Popen([sys.executable, "-c", "input()"], stdin=subprocess.PIPE) as part:
            ended = Process(part.pid)
            part.communicate(b"\n")
        controller, children = self.start(HANG), Process.children
        self.wait_until(lambda: self.progress)
        with mock.patch.object(Process, "children", lambda *a, **k: [ended, *children(*a, **k)]):
            self.assertTrue(self.window.kill(controller._process.pid))
        self.wait_until(lambda: self.complete)

    def test_a_killed_conversion_leaves_no_unfinished_bag(self):
        """The conversion hangs, so only the window can delete what it has written."""
        bags.write_bag(self.root / "drive.bag", [("/imu", float(i), bags.imu()) for i in range(3)])
        source, output = self.root / "drive.bag", self.root / "out"
        self.kill_after(0.3)
        for place in ("open", "write", "close"):
            code = f"""
import sys, time
from unittest import mock
sys.path.insert(0, {str(Path(gui.__file__).parent)!r})
import bag_converter_gui as gui
def hang(*args, **options):
    print("progress: 50%", flush=True)
    time.sleep(60)
gui.STOP_FILE = {STOP_FILE!r}
with mock.patch("rosbags.rosbag2.Writer.{place}", hang):
    gui.main(["convert", "--source", {str(source)!r}, "--output-folder", {str(output)!r}])
"""
            with self.subTest(place):
                self.text, self.progress, self.complete = "", [], False
                controller = self.start(code)
                self.wait_until(lambda: 50.0 in self.progress)
                self.assertEqual([path.name for path in output.iterdir()], [".drive.partial"])
                self.stop(controller)
                self.wait_until(lambda: self.complete)
                self.assertEqual(list(output.iterdir()), [])
                self.assertTrue(source.is_file())

    def test_nothing_is_deleted_while_a_part_of_the_program_still_runs(self):
        deleted = []
        self.window.fix_process_control(STOP_FILE, lambda: deleted.append(True))
        self.kill_after(0.3)
        controller = self.start(HANG)
        self.wait_until(lambda: self.progress)
        with mock.patch.object(self.window.psutil, "wait_procs", return_value=([], ["running"])):
            self.stop(controller)
        self.assertEqual(deleted, [])

    def test_output_that_is_not_utf8_does_not_end_the_log(self):
        self.start("import sys; sys.stdout.buffer.write(b'a \\xc4\\xe3 b\\nlast\\n')")
        self.wait_until(lambda: self.complete)
        self.assertIn("last", self.text)


if __name__ == "__main__":
    unittest.main()

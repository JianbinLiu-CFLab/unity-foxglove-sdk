# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Tests for the built executable; they are skipped unless U2F_BAG_CONVERTER names it."""

from __future__ import annotations

import ctypes
import os
import shutil
import subprocess
import sys
import tempfile
import time
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from tests import bag_fixtures as bags

PROGRAM = os.environ.get("U2F_BAG_CONVERTER", "")
TITLE = "ROS Bag Converter"
START_AND_LEAVE = "import subprocess, sys; sys.exit(subprocess.Popen(sys.argv[1:], stdout=1, stderr=1).pid)"
FAKE_RVIZ = """
import ctypes, os, sys, time
if sys.executable.endswith("rviz2.exe"):
    time.sleep(3)
    ctypes.windll.user32.CreateWindowExW(0, "STATIC", "Fake RViz2", 0x10000000, 0, 0, 300, 200, 0, 0, 0, 0)
    time.sleep(6)
    os._exit(0)
"""
FAKE_ROS2 = """
import ctypes, sys
console = ctypes.windll.kernel32.GetConsoleWindow()
print("fake ros2", sys.argv[1:3], "visible console:", ctypes.windll.user32.IsWindowVisible(console))
"""


def find_window() -> int:
    """Return the handle of the converter window on Windows, elsewhere 1 for an open window, or 0."""
    if os.name == "nt":
        return ctypes.windll.user32.FindWindowW(None, TITLE)
    return int(subprocess.run(["xwininfo", "-name", TITLE], capture_output=True).returncode == 0)


def end_program(process: subprocess.Popen) -> None:
    if os.name == "nt":
        # The window belongs to a child process.
        subprocess.run(["taskkill", "/T", "/F", "/PID", str(process.pid)], capture_output=True)
    process.kill()
    process.wait()


@unittest.skipUnless(PROGRAM, "U2F_BAG_CONVERTER does not name an executable")
class ExecutableTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory(ignore_cleanup_errors=True)
        self.addCleanup(folder.cleanup)
        # The repository is not around this copy, and the path is not plain ASCII.
        self.home = Path(folder.name).resolve() / "Gr\u00f6\u00dfe \u6570\u636e"
        self.home.mkdir()
        self.program = Path(shutil.copy(PROGRAM, self.home))
        self.environment = {k: v for k, v in os.environ.items() if not k.startswith(("U2F_", "PYTHON"))}

    def run_page(self, *arguments: str) -> str:
        """Run a page as the window does, from another folder, and return the output."""
        log = self.home / "output.txt"
        with log.open("wb") as output:
            # With a pipe, a program that hangs would also keep the test waiting after the timeout.
            result = subprocess.run(
                [self.program, *arguments],
                cwd=tempfile.gettempdir(),
                env=self.environment,
                stdout=output,
                stderr=subprocess.STDOUT,
                timeout=60,
            )
        self.code = result.returncode
        return log.read_text(encoding="utf-8")

    def ros1_bag(self) -> None:
        events = [("/imu", 0.5 * i, bags.imu(float(i))) for i in range(3)]
        pixels = bags.image(bags.red(), "rgb8")
        bags.write_bag(self.home / "drive.bag", [*events, ("/camera", 2.0, pixels)])

    def test_every_conversion_works_beside_the_program(self):
        self.ros1_bag()
        steps = (
            ("drive.bag", "ROS 2 MCAP", "datasets/mcap", "datasets/mcap/drive"),
            ("datasets/mcap/drive/drive.mcap", "ROS 2 SQLite (.db3)", "sqlite", "sqlite/drive"),
            ("sqlite/drive/drive.db3", "ROS 1 bag", "back", "back/drive.bag"),
        )
        for source, target, folder, result in steps:
            with self.subTest(target):
                options = ["--output-folder", folder] if folder != "datasets/mcap" else []
                output = self.run_page("convert", "--source", source, "--format", target, *options)
                self.assertEqual(self.code, 0, output)
                self.assertIn(f"Saved to {self.home / result}", output)
                messages = bags.read_bag(self.home / result)
                self.assertEqual([m[0] for m in messages[:3]], ["/imu"] * 3)
                self.assertCountEqual([m[0] for m in messages[3:]], ["/camera", "/camera/compressed"])
                self.assertEqual([m[2].angular_velocity.x for m in messages[:3]], [0.0, 1.0, 2.0])

    @unittest.skipUnless(os.name == "nt", "playback is only available on Windows")
    def test_playback_explains_that_ros2_is_missing(self):
        self.ros1_bag()
        self.run_page("convert", "--source", "drive.bag")
        output = self.run_page("play", "--bag", "datasets/mcap/drive/drive.mcap", "--ros2", "no ros2")
        self.assertEqual(self.code, 1, output)
        self.assertIn("Failed: ", output)
        self.assertIn(str(self.home / "no ros2"), output)

    @unittest.skipUnless(os.name == "nt", "playback is only available on Windows")
    def test_playback_opens_no_consoles_and_shows_the_messages_of_ros2(self):
        import psutil

        self.ros1_bag()
        self.run_page("convert", "--source", "drive.bag")
        root = self.fake_ros2()
        # After a double click, no process above the program has a console that ROS 2 could use.
        page = [self.program, "play", "--bag", "datasets/mcap/drive/drive.mcap", "--ros2", root]
        log = self.home / "playback.txt"
        with log.open("wb") as file:
            starter = subprocess.run(
                [sys.executable, "-c", START_AND_LEAVE, *page],
                env=self.environment,
                stdout=file,
                stderr=subprocess.STDOUT,
                creationflags=subprocess.DETACHED_PROCESS,
            )
        exit_code = psutil.Process(starter.returncode).wait(60)
        output = log.read_text(encoding="utf-8")
        self.assertEqual(exit_code, 0, output)
        self.assertIn("title=Fake RViz2", output)
        self.assertIn("fake ros2 ['bag', 'play'] visible console: 0", output)

    def fake_ros2(self) -> str:
        """Create an installation whose programs are copies of this Python."""
        root = self.home / "ros2_jazzy" / "ros2-windows"
        base = Path(sys.base_prefix)
        for folder, name in (
            (root / ".pixi" / "envs" / "default", "python.exe"),
            (root / "bin", "rviz2.exe"),
        ):
            folder.mkdir(parents=True)
            shutil.copy(base / "python.exe", folder / name)
            for library in base.glob("*.dll"):
                shutil.copy(library, folder)
            (folder / "pyvenv.cfg").write_text(f"home = {base}\n", encoding="utf-8")
        for file, text in (
            ("Lib/site-packages/sitecustomize.py", FAKE_RVIZ),
            ("Scripts/ros2-script.py", FAKE_ROS2),
        ):
            (root / file).parent.mkdir(parents=True)
            (root / file).write_text(text, encoding="utf-8")
        return str(root)

    def test_the_window_opens_and_closes(self):
        self.assertFalse(find_window(), "another converter window is open")
        process = subprocess.Popen([self.program], env=self.environment)
        self.addCleanup(end_program, process)
        end = time.monotonic() + 60
        while not (window := find_window()):
            self.assertIsNone(process.poll(), "the program ended")
            self.assertLess(time.monotonic(), end, "no window")
            time.sleep(0.5)
        self.assertTrue((self.home / "datasets" / "rosbag1").is_dir())
        if os.name == "nt":
            ctypes.windll.user32.PostMessageW(window, 0x0010, 0, 0)  # WM_CLOSE
            self.assertEqual(process.wait(timeout=30), 0)
        else:
            process.terminate()
            process.wait(timeout=30)
        self.assertFalse(find_window())


if __name__ == "__main__":
    unittest.main()

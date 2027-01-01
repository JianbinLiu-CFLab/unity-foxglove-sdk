# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Tests for what the window runs; they need neither Gooey nor a display."""

from __future__ import annotations

import contextlib
import io
import os
import re
import shutil
import sqlite3
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from rosbags.typesys import Stores, get_types_from_msg, get_typestore

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import _dataset_root
import bag_converter_gui as gui
from tests import bag_fixtures as bags


def link_folder(target: Path, link: Path) -> None:
    """Create a junction on Windows, where a symbolic link needs special rights."""
    if os.name == "nt":
        import _winapi

        _winapi.CreateJunction(str(target), str(link))
    else:
        link.symlink_to(target, target_is_directory=True)


class WindowTestCase(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.repo = Path(folder.name).resolve()
        (self.repo / "datasets" / "rosbag1").mkdir(parents=True)
        self.stop_file = self.repo / "stop"
        without = {k: v for k, v in os.environ.items() if k not in ("U2F_DATASET_ROOT", "ROS_DOMAIN_ID")}
        for patch in (
            mock.patch.object(gui, "REPO_ROOT", self.repo),
            mock.patch.object(gui, "PLAYBACK", True),
            mock.patch.object(gui, "ROS2_PARENT", self.repo),
            mock.patch.dict(os.environ, {**without, gui.STOP_FILE: str(self.stop_file)}, clear=True),
        ):
            patch.start()
            self.addCleanup(patch.stop)

    def run_page(self, *argv: str) -> int:
        with contextlib.redirect_stdout(io.StringIO()) as output:
            code = gui.main(list(argv))
        self.output = output.getvalue()
        return code

    def ros1_bag(self, *more) -> str:
        """Write a bag to the default source folder and return its path from the repository root."""
        events = [("/imu", 0.5 * i, bags.imu(float(i))) for i in range(3)]
        bags.write_bag(self.repo / "datasets" / "rosbag1" / "drive.bag", [*events, *more])
        return "datasets/rosbag1/drive.bag"

    def ros2_bag(self, *events, storage: str = "mcap", typestore=None) -> str:
        folder = self.repo / "datasets" / "mcap" / "record"
        bags.write_ros2_bag(folder, storage, events, typestore=typestore)
        return f"datasets/mcap/record/record.{'mcap' if storage == 'mcap' else 'db3'}"


class StartTests(WindowTestCase):
    def test_the_executable_uses_the_repository_around_it_or_its_own_folder(self):
        program = self.repo / "Tools" / "ros2_datasets" / "bin" / "converter.exe"
        self.assertEqual(_dataset_root.program_root(program), program.parent)
        (self.repo / "Tools" / "ros2_datasets").mkdir(parents=True)
        self.assertEqual(_dataset_root.program_root(program), self.repo)

    def test_opening_the_window_creates_the_default_folders(self):
        for root in (None, self.repo / "other"):
            with self.subTest(root), mock.patch.dict(os.environ, {"U2F_DATASET_ROOT": str(root or "")}):
                window = mock.Mock()
                with mock.patch.dict(sys.modules, {"_gooey_window": window}):
                    self.assertEqual(self.run_page(), 0)
                window.show.assert_called_once()
                folders = sorted(path.name for path in (root or self.repo / "datasets").iterdir())
                self.assertEqual(folders, ["mcap", "rosbag1"])

    def test_source_gui_import_error_keeps_pip_hint_and_skips_desktop_notify(self):
        error = ImportError("No module named 'wx'")
        stderr = io.StringIO()
        with (
            mock.patch.object(gui, "FROZEN", False),
            mock.patch.dict(sys.modules, {"_gooey_window": None}),
            mock.patch("builtins.__import__", side_effect=self._fail_gooey_import(error)),
            mock.patch.object(gui, "notify_startup_error", create=True) as notify,
            mock.patch.object(gui, "write_startup_error_log", create=True) as write_log,
            contextlib.redirect_stderr(stderr),
        ):
            self.assertEqual(self.run_page(), 1)
        self.assertIn("No module named 'wx'", stderr.getvalue())
        self.assertIn("pip install -r Tools/ros2_datasets/requirements-gui.txt", stderr.getvalue())
        notify.assert_not_called()
        write_log.assert_not_called()

    def test_frozen_linux_gui_import_error_shows_apt_hint_writes_log_and_notifies(self):
        error = ImportError("libSDL2-2.0.so.0: cannot open shared object file: No such file or directory")
        stderr = io.StringIO()
        state_home = self.repo / "xdg-state"
        with (
            mock.patch.object(gui, "FROZEN", True),
            mock.patch.object(sys, "platform", "linux"),
            mock.patch.dict(os.environ, {"XDG_STATE_HOME": str(state_home), "DISPLAY": ":0"}),
            mock.patch("builtins.__import__", side_effect=self._fail_gooey_import(error)),
            mock.patch("shutil.which", side_effect=lambda name: f"/usr/bin/{name}" if name == "zenity" else None),
            mock.patch("subprocess.run", return_value=mock.Mock(returncode=0)) as run,
            contextlib.redirect_stderr(stderr),
        ):
            self.assertEqual(self.run_page(), 1)
        text = stderr.getvalue()
        self.assertIn("libSDL2-2.0.so.0", text)
        self.assertIn("sudo apt install libgtk-3-0t64 libsdl2-2.0-0 libnotify4", text)
        self.assertNotIn("pip install -r", text)
        log_path = state_home / "ros-bag-converter" / "startup-error.log"
        self.assertTrue(log_path.is_file())
        log_text = log_path.read_text(encoding="utf-8")
        self.assertIn("libSDL2-2.0.so.0", log_text)
        self.assertIn("sudo apt install libgtk-3-0t64 libsdl2-2.0-0 libnotify4", log_text)
        self.assertIn(str(log_path), text)
        run.assert_called_once()
        cmd = run.call_args.args[0]
        self.assertEqual(cmd[0], "/usr/bin/zenity")
        self.assertIn(str(log_path), " ".join(cmd))

    def test_frozen_linux_notify_falls_back_when_dialog_tool_fails(self):
        error = ImportError("libSDL2-2.0.so.0: cannot open shared object file")
        state_home = self.repo / "xdg-state"
        called = []

        def fake_run(cmd, **_kwargs):
            called.append(cmd[0])
            return mock.Mock(returncode=1 if cmd[0].endswith("zenity") else 0)

        with (
            mock.patch.object(gui, "FROZEN", True),
            mock.patch.object(sys, "platform", "linux"),
            mock.patch.dict(os.environ, {"XDG_STATE_HOME": str(state_home), "WAYLAND_DISPLAY": "wayland-0"}),
            mock.patch("builtins.__import__", side_effect=self._fail_gooey_import(error)),
            mock.patch("shutil.which", side_effect=lambda name: f"/usr/bin/{name}" if name in ("zenity", "notify-send") else None),
            mock.patch("subprocess.run", side_effect=fake_run),
            contextlib.redirect_stderr(io.StringIO()),
        ):
            self.assertEqual(self.run_page(), 1)
        self.assertEqual(called, ["/usr/bin/zenity", "/usr/bin/notify-send"])

    def test_frozen_linux_notify_restores_ld_library_path_for_subprocess(self):
        error = ImportError("libSDL2-2.0.so.0: cannot open shared object file")
        state_home = self.repo / "xdg-state"
        with (
            mock.patch.object(gui, "FROZEN", True),
            mock.patch.object(sys, "platform", "linux"),
            mock.patch.dict(
                os.environ,
                {
                    "XDG_STATE_HOME": str(state_home),
                    "DISPLAY": ":0",
                    "LD_LIBRARY_PATH": "/tmp/_MEI123",
                    "LD_LIBRARY_PATH_ORIG": "/usr/local/lib",
                },
            ),
            mock.patch("builtins.__import__", side_effect=self._fail_gooey_import(error)),
            mock.patch("shutil.which", side_effect=lambda name: f"/usr/bin/{name}" if name == "zenity" else None),
            mock.patch("subprocess.run", return_value=mock.Mock(returncode=0)) as run_with_orig,
            contextlib.redirect_stderr(io.StringIO()),
        ):
            self.assertEqual(self.run_page(), 1)
            self.assertEqual(os.environ["LD_LIBRARY_PATH"], "/tmp/_MEI123")
        self.assertEqual(run_with_orig.call_args.kwargs["env"]["LD_LIBRARY_PATH"], "/usr/local/lib")

        with (
            mock.patch.object(gui, "FROZEN", True),
            mock.patch.object(sys, "platform", "linux"),
            mock.patch.dict(
                os.environ,
                {
                    "XDG_STATE_HOME": str(state_home),
                    "DISPLAY": ":0",
                    "LD_LIBRARY_PATH": "/tmp/_MEI123",
                },
                clear=False,
            ),
            mock.patch("builtins.__import__", side_effect=self._fail_gooey_import(error)),
            mock.patch("shutil.which", side_effect=lambda name: f"/usr/bin/{name}" if name == "zenity" else None),
            mock.patch("subprocess.run", return_value=mock.Mock(returncode=0)) as run_without_orig,
            contextlib.redirect_stderr(io.StringIO()),
        ):
            os.environ.pop("LD_LIBRARY_PATH_ORIG", None)
            self.assertEqual(self.run_page(), 1)
            self.assertEqual(os.environ["LD_LIBRARY_PATH"], "/tmp/_MEI123")
        self.assertNotIn("LD_LIBRARY_PATH", run_without_orig.call_args.kwargs["env"])

    def test_frozen_linux_notify_skips_dialog_without_display_or_on_timeout(self):
        error = ImportError("libSDL2-2.0.so.0: cannot open shared object file")
        state_home = self.repo / "xdg-state"
        with (
            mock.patch.object(gui, "FROZEN", True),
            mock.patch.object(sys, "platform", "linux"),
            mock.patch.dict(os.environ, {"XDG_STATE_HOME": str(state_home)}, clear=False),
            mock.patch("builtins.__import__", side_effect=self._fail_gooey_import(error)),
            mock.patch("shutil.which", return_value="/usr/bin/zenity"),
            mock.patch("subprocess.run") as run,
            contextlib.redirect_stderr(io.StringIO()),
        ):
            os.environ.pop("DISPLAY", None)
            os.environ.pop("WAYLAND_DISPLAY", None)
            self.assertEqual(self.run_page(), 1)
        run.assert_not_called()

        with (
            mock.patch.object(gui, "FROZEN", True),
            mock.patch.object(sys, "platform", "linux"),
            mock.patch.dict(os.environ, {"XDG_STATE_HOME": str(state_home), "DISPLAY": ":0"}),
            mock.patch("builtins.__import__", side_effect=self._fail_gooey_import(error)),
            mock.patch("shutil.which", return_value="/usr/bin/zenity"),
            mock.patch("subprocess.run", side_effect=gui.subprocess.TimeoutExpired("zenity", 30)) as run_timeout,
            contextlib.redirect_stderr(io.StringIO()),
        ):
            self.assertEqual(self.run_page(), 1)
        run_timeout.assert_called_once()

    def test_frozen_non_linux_gui_import_error_omits_pip_and_apt_hints(self):
        error = ImportError("DLL load failed while importing _core")
        stderr = io.StringIO()
        state_home = self.repo / "xdg-state"
        with (
            mock.patch.object(gui, "FROZEN", True),
            mock.patch.object(sys, "platform", "win32"),
            mock.patch.dict(os.environ, {"XDG_STATE_HOME": str(state_home)}),
            mock.patch("builtins.__import__", side_effect=self._fail_gooey_import(error)),
            mock.patch("subprocess.run") as run,
            contextlib.redirect_stderr(stderr),
        ):
            self.assertEqual(self.run_page(), 1)
        text = stderr.getvalue()
        self.assertIn("DLL load failed while importing _core", text)
        self.assertNotIn("pip install -r", text)
        self.assertNotIn("apt install", text)
        run.assert_not_called()

    @staticmethod
    def _fail_gooey_import(error: ImportError):
        real_import = __import__

        def importer(name, *args, **kwargs):
            if name == "_gooey_window":
                raise error
            return real_import(name, *args, **kwargs)

        return importer


class ConvertPageTests(WindowTestCase):
    def test_a_bag_is_converted_with_the_defaults_of_the_form(self):
        self.assertEqual(self.run_page("convert", "--source", self.ros1_bag()), 0)
        output = self.repo / "datasets" / "mcap" / "drive"
        self.assertEqual(len(bags.read_bag(output)), 3)
        self.assertIn(f"Saved to {output}", self.output)
        self.assertRegex(self.output, re.compile(r"^progress: 100%$", re.MULTILINE))

    def test_overwrite_replaces_an_existing_converted_bag(self):
        source = self.ros1_bag()
        output = self.repo / "datasets" / "mcap" / "drive"
        self.assertEqual(self.run_page("convert", "--source", source), 0)
        self.assertEqual(len(bags.read_bag(output)), 3)
        self.assertEqual(self.run_page("convert", "--source", source), 1)
        self.assertIn("already exists", self.output)
        source = self.ros1_bag(("/imu", 2.0, bags.imu(8.0)))
        self.assertEqual(self.run_page("convert", "--source", source, "--overwrite"), 0, self.output)
        self.assertEqual(len(bags.read_bag(output)), 4)

        ros2 = self.ros2_bag(("/imu", 0.0, bags.imu(1.0)))
        sqlite_out = self.repo / "out" / "record"
        page = ("convert", "--source", ros2, "--format", "ROS 2 SQLite (.db3)", "--output-folder", "out")
        self.assertEqual(self.run_page(*page), 0, self.output)
        self.assertEqual(self.run_page(*page), 1)
        self.assertIn("already exists", self.output)
        shutil.rmtree((self.repo / ros2).parent)
        ros2 = self.ros2_bag(("/imu", 0.0, bags.imu(7.0)))
        self.assertEqual(self.run_page(*page, "--overwrite"), 0, self.output)
        messages = bags.read_bag(sqlite_out)
        self.assertEqual(len(messages), 1)
        self.assertEqual(messages[0][2].angular_velocity.x, 7.0)

    def test_every_format_can_be_chosen(self):
        for title, target in gui.TARGETS.items():
            source = self.ros2_bag(("/imu", 0.0, bags.imu())) if target == "bag" else self.ros1_bag()
            with self.subTest(title):
                page = ("convert", "--source", source, "--format", title)
                self.assertEqual(self.run_page(*page, "--output-folder", f"out/{target}"), 0)
        names = sorted(path.name for path in (self.repo / "out").rglob("*") if path.is_file())
        self.assertEqual(
            names, ["drive.db3", "drive.mcap", "metadata.yaml", "metadata.yaml", "record.bag"]
        )

    def test_a_converted_bag_can_be_converted_back_and_again(self):
        raw = bags.image(bags.red(), "rgb8")
        source = self.ros1_bag(("/cam", 2.0, raw))
        self.assertEqual(self.run_page("convert", "--source", source, "--output-folder", "a"), 0)
        first = {topic: message for topic, _, message in bags.read_bag(self.repo / "a" / "drive")}
        page = ("convert", "--source", "a/drive/drive.mcap", "--format", "ROS 1 bag")
        self.assertEqual(self.run_page(*page, "--output-folder", "b"), 0)
        for option, expected in (([], ["/cam", "/cam/compressed"]), (["--jpeg-only"], ["/cam/compressed"])):
            with self.subTest(option):
                page = ("convert", "--source", "b/drive.bag", "--output-folder", f"c{len(option)}", *option)
                self.assertEqual(self.run_page(*page), 0, self.output)
                again = bags.read_bag(self.repo / f"c{len(option)}" / "drive")
                images = {topic: message for topic, _, message in again if topic != "/imu"}
                self.assertEqual(sorted(images), expected)
                for topic, message in images.items():
                    self.assertEqual(message.data.tobytes(), first[topic].data.tobytes())

    def test_paths_can_be_absolute_and_copied_with_quotes(self):
        source = f'"{self.repo / self.ros1_bag()}"'
        target = self.repo / "elsewhere"
        self.assertEqual(self.run_page("convert", "--source", source, "--output-folder", str(target)), 0)
        self.assertEqual(len(bags.read_bag(target / "drive")), 3)

    def test_the_dataset_root_variable_replaces_the_default_folder(self):
        root = self.repo / "other"
        source = self.ros1_bag()
        with mock.patch.dict(os.environ, {"U2F_DATASET_ROOT": str(root)}):
            self.assertEqual(self.run_page("convert", "--source", source), 0)
        self.assertEqual(len(bags.read_bag(root / "mcap" / "drive")), 3)

    def test_skipped_topics_are_listed_at_the_end(self):
        strings = bags.T["std_msgs/msg/String"](data="text")
        self.assertEqual(self.run_page("convert", "--source", self.ros1_bag(("/note", 0.0, strings))), 0)
        end = self.output.split("progress: 100%")[1]
        self.assertRegex(end, r"type is not supported:\n  /note  std_msgs/msg/String\n")

    def test_lost_fields_are_listed_at_the_end(self):
        message = bags.range_message(bags.ROS2, range=2.5, variance=1.25)
        source = self.ros2_bag(("/sonar", 0.0, message), typestore=bags.ROS2)
        self.assertEqual(self.run_page("convert", "--source", source, "--format", "ROS 1 bag"), 0)
        self.assertRegex(self.output, r"these fields:\n  sensor_msgs/msg/Range\.variance\n")

    def test_livox_clouds_that_rviz_cannot_show_are_mentioned(self):
        cloud = ("/livox", 0.0, bags.livox([(0, 1.0, 2.0, 3.0, 4, 0, 0)]))
        page = ("convert", "--source", self.ros2_bag(cloud), "--output-folder", "out")
        self.run_page(*page, "--format", "ROS 2 SQLite (.db3)")
        self.assertIn("RViz2 cannot show the Livox", self.output)
        self.run_page("convert", "--source", self.ros1_bag(cloud))
        self.assertNotIn("RViz2 cannot show the Livox", self.output)

    def test_other_types_with_the_name_of_a_livox_type_are_not_mentioned(self):
        types, name = get_typestore(Stores.ROS2_HUMBLE), "my_robot/msg/CustomMsg"
        types.register(get_types_from_msg("int32 value", name))
        source = self.ros2_bag(("/state", 0.0, types.types[name](value=1)), typestore=types)
        page = ("convert", "--source", source, "--output-folder", "out")
        self.assertEqual(self.run_page(*page, "--format", "ROS 2 SQLite (.db3)"), 0)
        self.assertNotIn("Livox", self.output)

    def test_an_empty_path_is_not_the_repository(self):
        source = self.ros1_bag()
        for text in ('""', " "):
            with self.subTest(text):
                self.assertEqual(self.run_page("convert", "--source", source, "--output-folder", text), 1)
                self.assertIn("Failed: a path is empty", self.output)
        self.assertEqual([path.name for path in self.repo.iterdir()], ["datasets"])

    def test_a_problem_is_explained_without_a_traceback(self):
        self.assertEqual(self.run_page("convert", "--source", "missing.bag"), 1)
        self.assertRegex(self.output, r"^Failed: .*missing\.bag does not exist\n$")

    def test_a_late_stop_is_not_missed(self):
        """Stop must also work while the last messages are converted and the file is closed."""
        for source in (self.ros1_bag(), self.ros2_bag(("/imu", 0.0, bags.imu()), ("/imu", 1.0, bags.imu()))):
            page = ("convert", "--source", source, "--format", "ROS 2 SQLite (.db3)", "--output-folder", "out")
            for close in (False, True):
                with self.subTest(source, close=close):
                    self.stop_file.unlink(missing_ok=True)
                    owner, name = (bags.rosbag2.Writer, "close") if close else (gui.time, "monotonic")
                    original = getattr(owner, name)
                    calls = []

                    def stop_late(*args):
                        calls.append(args)
                        if close or len(calls) > 1:
                            self.stop_file.touch()
                        return original(*args) if close else 0.1

                    with mock.patch.object(owner, name, stop_late):
                        self.assertEqual(self.run_page(*page), 1)
                    self.assertIn("Stopped.", self.output)
                    self.assertEqual(list((self.repo / "out").iterdir()), [])

    def kill_a_conversion(self, *not_reached: str) -> Path:
        """Leave everything as it is when the program is killed before it does these last steps."""
        with (
            contextlib.ExitStack() as patches,
            mock.patch("rosbags.rosbag2.Writer.write", side_effect=KeyboardInterrupt),
            self.assertRaises(KeyboardInterrupt),
        ):
            for name in not_reached or ("move_away", "delete_moved"):
                patches.enter_context(mock.patch(f"_bag_output.{name}"))
            self.run_page("convert", "--source", self.ros1_bag())
        return self.repo / "datasets" / "mcap" / ".drive.partial"

    def test_after_a_kill_the_window_deletes_the_unfinished_bag(self):
        for not_reached in ((), ("delete_moved",)):
            with self.subTest(not_reached):
                folder = self.kill_a_conversion(*not_reached).parent
                self.assertEqual(len(list(folder.iterdir())), 1)
                gui.delete_unfinished()
                self.assertEqual(list(folder.iterdir()), [])

    def test_an_incomplete_record_deletes_nothing(self):
        partial = self.kill_a_conversion()
        record = self.stop_file.with_name("unfinished")
        text = record.read_text(encoding="utf-8")
        work = self.repo / "work"
        work.mkdir()
        (work / "mine.txt").touch()
        with contextlib.chdir(work):
            for length in range(len(text)):
                record.write_text(text[:length], encoding="utf-8")
                gui.delete_unfinished()
            record.unlink()
            gui.delete_unfinished()
        self.assertTrue((work / "mine.txt").is_file())
        self.assertTrue(partial.is_dir())

    def test_the_folder_of_another_run_is_not_deleted(self):
        """The other run can take the name before or after the killed run has created its folder."""
        partial = self.kill_a_conversion()
        shutil.rmtree(partial)
        with mock.patch("_bag_output.RUN_ID", "other"):
            self.kill_a_conversion()
            record = self.stop_file.with_name("unfinished")
        self.assertEqual(self.run_page("convert", "--source", self.ros1_bag()), 1)
        self.assertIn("another run is writing this bag", self.output)
        self.assertNotIn("other", record.read_text(encoding="utf-8"))
        before = sorted(partial.rglob("*"))
        gui.delete_unfinished()
        self.assertEqual(sorted(partial.rglob("*")), before)

    def test_another_run_can_start_while_the_window_deletes(self):
        partial = self.kill_a_conversion()
        remove, calls = shutil.rmtree, []

        def start_the_other_run(folder, *args, **options):
            calls.append(folder)
            remove(folder, *args, **options)
            partial.mkdir()
            raise PermissionError("in use")

        with mock.patch("_bag_output.shutil.rmtree", start_the_other_run):
            gui.delete_unfinished()
        self.assertTrue(calls)
        self.assertNotIn(partial, calls)
        self.assertEqual(list(partial.parent.iterdir()), [partial])

    def test_stop_deletes_the_unfinished_bag(self):
        self.stop_file.touch()
        self.assertEqual(self.run_page("convert", "--source", self.ros1_bag()), 1)
        self.assertTrue(self.output.endswith("Stopped. The unfinished bag was deleted.\n"))
        self.assertEqual(list((self.repo / "datasets" / "mcap").iterdir()), [])


class PlayPageTests(WindowTestCase):
    def play(self, bag: str, *argv: str, exit_code: int = 0) -> int:
        with mock.patch.object(gui.replay_bag_rviz, "run", return_value=exit_code) as run:
            code = self.run_page("play", "--bag", bag, "--ros2", str(self.repo / "ros2"), *argv)
        self.args = run.call_args.args[0] if run.called else None
        return code

    def test_the_selected_file_is_played_in_the_frame_of_its_first_cloud(self):
        bag = self.ros2_bag(("/imu", 0.0, bags.imu()), ("/points", 0.5, bags.cloud(frame_id="lidar")))
        self.assertEqual(self.play(bag), 0)
        self.assertEqual(Path(self.args.bag), self.repo / "datasets" / "mcap" / "record")
        self.assertEqual(self.args.ros2_root, self.repo / "ros2")
        self.assertEqual((self.args.fixed_frame, self.args.rviz, self.args.loop), ("lidar", True, False))
        self.play(bag, "--repeat")
        self.assertTrue(self.args.loop)

    def test_a_bag_without_clouds_can_be_played(self):
        self.play(self.ros2_bag(("/imu", 0.0, bags.imu())))
        self.assertEqual(self.args.fixed_frame, "map")

    def test_clouds_without_a_frame_are_skipped(self):
        clouds = [("/points", 0.1 * i, bags.cloud(frame_id=name)) for i, name in enumerate(("", "lidar"))]
        self.play(self.ros2_bag(*clouds))
        self.assertEqual(self.args.fixed_frame, "lidar")

    def test_a_bag_that_only_ros2_can_read_is_played(self):
        damaged = self.ros2_bag(("/points", 0.0, bags.cloud(frame_id="lidar")), storage="sqlite3")
        # rosbags reads "%41" as "A", which would be the wrong bag.
        special, _ = (shutil.copytree((self.repo / damaged).parent, self.repo / n) for n in ("%41", "A"))
        with contextlib.closing(sqlite3.connect(self.repo / damaged)) as database, database:
            database.execute("UPDATE messages SET data = x'00010000'")
        for bag in (damaged, str(special / "record.db3")):
            with self.subTest(bag):
                self.assertEqual(self.play(bag), 0, self.output)
                self.assertEqual(self.args.fixed_frame, "map")
                self.assertIn("Fixed Frame", self.output)

    def test_the_frame_that_the_converter_stored_is_kept(self):
        self.run_page("convert", "--source", self.ros1_bag(("/points", 0.5, bags.cloud(frame_id="os"))))
        self.play("datasets/mcap/drive/drive.mcap")
        self.assertIsNone(self.args.fixed_frame)

    def test_images_that_rviz_cannot_show_are_mentioned(self):
        source = self.ros1_bag(("/cam", 0.5, bags.image(bags.red(), "rgb8")))
        for options, topics in ([], {"/cam", "/cam/compressed"}), (["--jpeg-only"], {"/cam/compressed"}):
            with self.subTest(options):
                folder = f"out{len(options)}"
                self.run_page("convert", "--source", source, "--output-folder", folder, *options)
                images = {topic for topic, *_ in bags.read_bag(self.repo / folder / "drive")} - {"/imu"}
                self.assertEqual(images, topics)
                self.assertEqual(self.play(f"{folder}/drive/drive.mcap"), 0)
                self.assertEqual("RViz2 cannot show" in self.output, "/cam" not in topics)
                self.assertEqual("/cam/compressed" in self.output, "/cam" not in topics)

    def test_only_topics_with_messages_count_as_images(self):
        raw, jpeg = bags.image(bags.red(), "rgb8"), bags.T["sensor_msgs/msg/CompressedImage"]
        jpeg = jpeg(bags.header(), "jpeg", raw.data)
        topics = {"/a": raw, "/a/compressed": jpeg, "/b": raw, "/b/compressed": jpeg}
        bag = self.ros2_bag(*((topic, 0.0, message) for topic, message in topics.items()))
        for empty, mentioned in (((), ()), (("/a",), ("/a/compressed",)), (("/a", "/a/compressed"), ())):
            with self.subTest(empty):

                def change(metadata):
                    for entry in metadata["topics_with_message_count"]:
                        entry["message_count"] = int(entry["topic_metadata"]["name"] not in empty)

                bags.edit_metadata(self.repo / "datasets" / "mcap" / "record", change)
                self.assertEqual(self.play(bag), 0)
                self.assertEqual(tuple(name for name in topics if f"  {name}\n" in self.output), mentioned)

    def test_the_domain_of_the_user_is_used(self):
        bag = self.ros2_bag(("/imu", 0.0, bags.imu()))
        self.play(bag)
        self.assertEqual(self.args.domain_id, "0")
        with mock.patch.dict(os.environ, {"ROS_DOMAIN_ID": "7"}):
            self.play(bag)
        self.assertEqual(self.args.domain_id, "7")

    def test_files_that_cannot_be_played_are_explained(self):
        self.assertEqual(self.play(self.ros1_bag()), 1)
        self.assertIn("Convert it first", self.output)
        bag = self.repo / self.ros2_bag(("/imu", 0.0, bags.imu()))
        for name in ("missing.mcap", "record.db3"):
            self.assertEqual(self.play(str(bag.with_name(name))), 1)
            self.assertRegex(self.output, rf"^Failed: .*{name} does not exist\n$")
        other = bag.with_name("other.mcap")
        other.touch()
        self.assertEqual(self.play(str(other)), 1)
        self.assertIn("does not list other.mcap", self.output)
        bag.with_name("metadata.yaml").unlink()
        self.assertEqual(self.play(str(bag)), 1)
        self.assertIn("metadata.yaml is missing", self.output)
        self.assertIsNone(self.args)

    def test_an_error_of_ros2_and_a_stop_are_told_apart(self):
        bag = self.ros2_bag(("/imu", 0.0, bags.imu()))
        self.assertEqual(self.play(bag, exit_code=3), 1)
        self.assertIn("Failed: ROS 2 could not play this bag", self.output)
        self.stop_file.touch()
        self.assertEqual(self.play(bag, exit_code=130), 1)
        self.assertEqual(self.output, "Stopped.\n")

    def test_only_complete_installations_are_offered(self):
        for name in ("ros2_humble", "ros2_jazzy", "ros2_lyrical"):
            root = self.repo / name / "ros2-windows"
            root.mkdir(parents=True)
            if name != "ros2_lyrical":
                python = gui.replay_bag_rviz.pixi_python(root)
                python.parent.mkdir(parents=True)
                python.touch()
        found = [str(self.repo / f"ros2_{name}" / "ros2-windows") for name in ("humble", "jazzy")]
        self.assertEqual(gui.installed_ros2(), found)
        args = gui.build_parser().parse_args(["play", "--bag", "a.mcap", "--ros2", "D:/my/ros2_jazzy"])
        self.assertEqual(args.ros2, "D:/my/ros2_jazzy")

    def test_supported_and_linked_installations_are_offered(self):
        places = ["ros2_Jazzy/ros2-windows", "ros2_humble/ros2-windows", "ros2_rolling/ros2-windows"]
        for place in (*places, "elsewhere/lyrical"):
            python = gui.replay_bag_rviz.pixi_python(self.repo / place)
            python.parent.mkdir(parents=True)
            python.touch()
        links = self.repo / "ros2-windows"
        links.mkdir()
        for name, place in (("ros2_jazzy", places[0]), ("ros2_lyrical", "elsewhere/lyrical")):
            link_folder(self.repo / place, links / name)
        found = [str(self.repo / place) for place in ("elsewhere/lyrical", *places[:2])]
        self.assertEqual(sorted(gui.installed_ros2()), sorted(found))
        args = gui.build_parser().parse_args(["play", "--bag", "a.mcap"])
        self.assertEqual(args.ros2, str(self.repo / places[0]))


if __name__ == "__main__":
    unittest.main()

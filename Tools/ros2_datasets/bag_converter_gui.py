#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Convert bags between ROS 1, MCAP and SQLite in a window, and play them in RViz2.
# Usage:   python Tools/ros2_datasets/bag_converter_gui.py

"""Window for converting bags and playing them. Start runs this file again with arguments."""

from __future__ import annotations

import argparse
import contextlib
import ctypes
import json
import os
import shutil
import subprocess
import sys
import time
from collections.abc import Callable
from itertools import chain, islice
from pathlib import Path

from rosbags.highlevel import AnyReader
from rosbags.typesys import Stores, get_typestore

import replay_bag_rviz
from _bag_jobs import Cancelled, check_storage_files, convert_file, output_path, read_metadata
from _bag_output import RUN_ID, delete_partial
from _converters import CLOUD, COMPRESSED_IMAGE, IMAGE
from _dataset_root import FROZEN, REPO_ROOT
from convert_bag import LIVOX

TARGETS = {"ROS 2 MCAP": "mcap", "ROS 2 SQLite (.db3)": "sqlite3", "ROS 1 bag": "bag"}
ROS2_PARENT = Path("C:/")
# The window creates the file that this variable names to stop a run.
STOP_FILE = "U2F_BAG_GUI_STOP_FILE"
PLAYBACK = os.name == "nt"
UBUNTU_GUI_LIBS_COMMAND = "sudo apt install libgtk-3-0t64 libsdl2-2.0-0 libnotify4"
STARTUP_ERROR_LOG_NAME = "startup-error.log"


def dataset_root() -> Path:
    """Paths in the window start at the repository root, so the default can stay short."""
    root = os.environ.get("U2F_DATASET_ROOT")
    return Path(root).resolve() if root else Path("datasets")


def from_repo(text: str) -> Path:
    """Read a path from the form; Windows copies paths with quotes around them."""
    path = text.strip().strip('"')
    if not path:
        raise ValueError("a path is empty")
    return (REPO_ROOT / path).resolve()


def installed_ros2() -> list[str]:
    """Return the installations in C:/ and the linked ones, if they are complete and supported."""
    linked = (REPO_ROOT / "ros2-windows").glob("ros2_*")
    found = []
    for root in sorted({path.resolve() for path in chain(ROS2_PARENT.glob("ros2_*/ros2-windows"), linked)}):
        with contextlib.suppress(ValueError):
            replay_bag_rviz.ros2env.infer_ros_distro(root)
            found += [str(root)] * replay_bag_rviz.pixi_python(root).is_file()
    return found


def build_parser(window: argparse.ArgumentParser | None = None) -> argparse.ArgumentParser:
    """Define both pages. window is a GooeyParser, which also takes widgets and their options."""
    parser = window or argparse.ArgumentParser(description=__doc__)
    pages = parser.add_subparsers(dest="page", required=not window)
    root = REPO_ROOT / dataset_root()

    def add(page, name: str, in_window: dict | None = None, **options) -> None:
        if window:
            options.update(in_window or {})
        elif options.get("default"):
            # The form marks these fields as required, but on the command line they are optional.
            options["required"] = False
        page.add_argument(name, **options)

    def file_chooser(folder: str, *suffixes: str) -> dict:
        pattern = ";".join(f"*{suffix}" for suffix in suffixes)
        choose = {"wildcard": f"Bags ({pattern})|{pattern}", "default_dir": str(root / folder)}
        return {"widget": "FileChooser", "gooey_options": choose}

    page = pages.add_parser("convert", prog="Convert").add_argument_group("Convert a bag")
    add(
        page,
        "--source",
        file_chooser("rosbag1", ".bag", ".mcap", ".db3"),
        metavar="Source",
        required=True,
        help="A ROS 1 .bag file, or the .mcap or .db3 file inside a ROS 2 bag folder",
    )
    add(
        page,
        "--format",
        metavar="Convert to",
        required=True,
        choices=list(TARGETS),
        default=next(iter(TARGETS)),
    )
    add(
        page,
        "--output-folder",
        {"widget": "DirChooser", "gooey_options": {"default_path": str(root / "mcap")}},
        metavar="Save in",
        required=True,
        default=str(dataset_root() / "mcap"),
        help="The new bag gets the name of the source",
    )
    add(
        page,
        "--jpeg-only",
        {"metavar": "Images"},
        action="store_true",
        help="Store raw images of a ROS 1 bag only as JPEG (smaller file, but RViz2 cannot show them)",
    )
    add(
        page,
        "--overwrite",
        {"metavar": "Replace existing"},
        action="store_true",
        help="Replace an existing ROS 2 bag that this converter created",
    )

    if PLAYBACK:
        page = pages.add_parser("play", prog="Play in RViz2 (optional)")
        page = page.add_argument_group("Play a bag")
        add(
            page,
            "--bag",
            file_chooser("mcap", ".mcap", ".db3"),
            metavar="ROS 2 bag",
            required=True,
            help="The .mcap or .db3 file inside the bag folder",
        )
        found = installed_ros2()
        jazzy = next((root for root in found if "jazzy" in root.lower()), found[-1] if found else None)
        add(
            page,
            "--ros2",
            {"choices": found} if found else {"widget": "DirChooser"},
            metavar="ROS 2 installation",
            required=True,
            default=jazzy,
            help="The ros2-windows folder of ROS 2 Humble, Jazzy or Lyrical",
        )
        add(
            page,
            "--repeat",
            {"metavar": "Repeat"},
            action="store_true",
            help="Play again until Stop",
        )
    return parser


def stop_requested() -> bool:
    path = os.environ.get(STOP_FILE)
    return bool(path) and os.path.exists(path)


def unfinished_record() -> Path | None:
    """Return the file that tells the window which bag a run is writing."""
    path = os.environ.get(STOP_FILE)
    return Path(path).with_name("unfinished") if path else None


def delete_unfinished() -> None:
    """Delete the unfinished bag of a run that the window had to kill."""
    try:
        output, run_id = json.loads(unfinished_record().read_text(encoding="utf-8"))
    except (OSError, ValueError):
        # Without a complete record, the run has not created anything yet.
        return
    delete_partial(Path(output), run_id)


def progress_printer() -> Callable[[int, int], None]:
    """Return a callback that reports the progress and stops the conversion when asked to."""
    next_time = 0.0

    def on_progress(done: int, total: int) -> None:
        nonlocal next_time
        # Look at the clock first, because looking for the file after each message is slow.
        if (now := time.monotonic()) < next_time and done < total:
            return
        next_time = now + 0.2
        if stop_requested():
            raise Cancelled
        # The bag is complete only after the last message.
        print(f"progress: {min(99, done * 100 // max(1, total))}%", flush=True)

    return on_progress


def convert(args: argparse.Namespace) -> None:
    source, target = from_repo(args.source), TARGETS[args.format]
    folder = from_repo(args.output_folder)
    if record := unfinished_record():
        output = str(output_path(source, folder, target))
        record.write_text(json.dumps([output, RUN_ID]), encoding="utf-8")
    result = convert_file(
        source, folder, target, not args.jpeg_only, progress_printer(), overwrite=args.overwrite
    )
    print("progress: 100%")
    if result.skipped_topics:
        print("\nNot in the new bag, because the type is not supported:")
        for topic in result.skipped_topics:
            print(f"  {topic['topic']}  {topic['type']}")
    if result.lost_fields:
        print("\nNot in the new bag, because ROS 1 does not have these fields:")
        for field in result.lost_fields:
            print(f"  {field}")
    if target != "bag" and any(name in metadata_text(result.output) for name in LIVOX):
        print("\nRViz2 cannot show the Livox CustomMsg topics of this bag.")
    print(f"\nSaved to {result.output}")


def metadata_text(bag: Path) -> str:
    return (bag / "metadata.yaml").read_text(encoding="utf-8")


def first_cloud_frame(file: Path, metadata: dict) -> str:
    """Return the first frame that one of the first point clouds has, or an empty string."""
    try:
        check_storage_files(file, metadata)
        with AnyReader([file.parent], default_typestore=get_typestore(Stores.ROS2_HUMBLE)) as reader:
            clouds = [c for c in reader.connections if c.msgtype == CLOUD]
            for connection, _, data in islice(reader.messages(clouds), 100) if clouds else ():
                if frame := reader.deserialize(data, connection.msgtype).header.frame_id:
                    return frame
    except Exception as error:
        # ROS 2 can also play bags that rosbags cannot read.
        print(f"The frame of the clouds is unknown ({error}).")
        print("If RViz2 does not show them, change its Fixed Frame.")
    return ""


def hidden_images(metadata: dict) -> list[str]:
    """Return the topics with compressed images that the bag does not also have uncompressed."""
    entries = metadata["topics_with_message_count"]
    topics = [entry["topic_metadata"] for entry in entries if int(entry["message_count"])]
    raw = {topic["name"] for topic in topics if topic["type"] == IMAGE}
    compressed = [topic["name"] for topic in topics if topic["type"] == COMPRESSED_IMAGE]
    return [name for name in compressed if name.removesuffix("/compressed") not in raw]


def prepare_executable() -> None:
    """Let ROS 2 run as if Python had started it."""
    kernel32 = ctypes.windll.kernel32
    # Otherwise ROS 2 looks for its libraries in the executable first.
    kernel32.SetDllDirectoryW(None)
    # The executable has no console, so each program of ROS 2 would open one and write its messages there.
    # Instead, they share the console of this command, which has no window and stays when the command ends.
    with subprocess.Popen(
        [os.environ["COMSPEC"], "/d"],
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        creationflags=subprocess.CREATE_NO_WINDOW,
    ) as command:
        command.stdout.readline()
        kernel32.AttachConsole(command.pid)


def play(args: argparse.Namespace) -> None:
    file = from_repo(args.bag)
    if file.suffix.lower() == ".bag":
        raise ValueError("RViz2 cannot play a ROS 1 bag. Convert it first.")
    if not file.is_file():
        raise ValueError(f"{file} does not exist")
    bag = file.parent
    if not (bag / "metadata.yaml").is_file():
        raise ValueError(f"metadata.yaml is missing in {bag}, so this is not a complete ROS 2 bag")
    # ROS 2 plays the files that the metadata lists, which must include the selected one.
    metadata = read_metadata(file)
    options = ["--bag", str(bag), "--ros2-root", str(from_repo(args.ros2)), "--rviz"]
    options += ["--loop"] * args.repeat
    options += ["--domain-id", os.environ.get("ROS_DOMAIN_ID") or "0"]
    if not replay_bag_rviz.stored_fixed_frame(metadata_text(bag)):
        options += ["--fixed-frame", first_cloud_frame(file, metadata) or "map"]
    if hidden := hidden_images(metadata):
        print("RViz2 cannot show the compressed images of this bag:", *hidden, sep="\n  ")
        print(
            'Foxglove can. To see the raw images of a ROS 1 bag, convert it again with "Images" unticked.\n'
        )
    if FROZEN:
        prepare_executable()
    exit_code = replay_bag_rviz.run(replay_bag_rviz.parse_args(options), stop_requested)
    if stop_requested():
        raise Cancelled
    if exit_code:
        raise ValueError("ROS 2 could not play this bag, or RViz2 has crashed; see the messages above")


def main(argv: list[str] | None = None) -> int:
    argv = sys.argv[1:] if argv is None else argv
    if not argv:
        return show_window()
    args = build_parser().parse_args(argv)
    try:
        {"convert": convert, "play": play}[args.page](args)
    except Cancelled:
        print("Stopped." + " The unfinished bag was deleted." * (args.page == "convert"))
        return 1
    except Exception as error:
        # A damaged bag can cause almost any error inside rosbags.
        print(f"Failed: {error}")
        return 1
    return 0


def format_gui_import_error(
    error: BaseException,
    *,
    frozen: bool | None = None,
    platform: str | None = None,
) -> str:
    """Format a GUI import failure for source or packaged execution."""
    is_frozen = FROZEN if frozen is None else frozen
    target_platform = sys.platform if platform is None else platform
    if not is_frozen:
        return f"{error}; run: python -m pip install -r Tools/ros2_datasets/requirements-gui.txt"
    if target_platform.startswith("linux"):
        return f"{error}\nInstall the required system libraries on Ubuntu 24.04:\n{UBUNTU_GUI_LIBS_COMMAND}"
    return str(error)


def write_startup_error_log(message: str) -> Path | None:
    """Write a packaged GUI startup error to a per-user state log."""
    state_home = os.environ.get("XDG_STATE_HOME")
    base = Path(state_home) if state_home else Path.home() / ".local" / "state"
    log_path = base / "ros-bag-converter" / STARTUP_ERROR_LOG_NAME
    try:
        log_path.parent.mkdir(parents=True, exist_ok=True)
        if log_path.is_symlink():
            return None
        log_path.write_text(message + "\n", encoding="utf-8")
    except OSError:
        return None
    return log_path


def notify_startup_error(message: str, *, title: str = "ROS Bag Converter") -> None:
    """Show a best-effort desktop dialog or notification on Linux when a display is present."""
    if not sys.platform.startswith("linux"):
        return
    if not (os.environ.get("DISPLAY") or os.environ.get("WAYLAND_DISPLAY")):
        return
    candidates = (
        ("zenity", ["--error", "--no-markup", "--title", title, "--text", message]),
        ("kdialog", ["--title", title, "--error", message]),
        ("notify-send", ["--urgency=critical", title, message]),
    )
    env = os.environ.copy()
    original = env.get("LD_LIBRARY_PATH_ORIG")
    if original is not None:
        env["LD_LIBRARY_PATH"] = original
    else:
        env.pop("LD_LIBRARY_PATH", None)
    for executable, args in candidates:
        resolved = shutil.which(executable)
        if not resolved:
            continue
        try:
            result = subprocess.run(
                [resolved, *args],
                env=env,
                stdin=subprocess.DEVNULL,
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
                check=False,
                timeout=30,
            )
        except subprocess.TimeoutExpired:
            return
        except (OSError, subprocess.SubprocessError):
            continue
        if result.returncode == 0:
            return


def show_window() -> int:
    try:
        import _gooey_window
    except ImportError as error:
        message = format_gui_import_error(error)
        if FROZEN:
            if log_path := write_startup_error_log(message):
                message = f"{message}\nStartup error log: {log_path}"
            print(message, file=sys.stderr)
            notify_startup_error(message)
        else:
            print(message, file=sys.stderr)
        return 1
    for folder in ("rosbag1", "mcap"):
        # A file dialog opens somewhere else if its folder does not exist.
        with contextlib.suppress(OSError):
            (REPO_ROOT / dataset_root() / folder).mkdir(parents=True, exist_ok=True)
    _gooey_window.show(
        "ROS Bag Converter", build_parser, Path(__file__).resolve(), STOP_FILE, delete_unfinished
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

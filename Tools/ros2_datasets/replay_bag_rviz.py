#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Play a ROS 2 bag with ROS 2 for Windows, optionally with RViz2.
# Usage:   python Tools/ros2_datasets/replay_bag_rviz.py --bag <name> --rviz

"""Play a ROS 2 bag as if its sensors were online, and optionally show it in RViz2."""

from __future__ import annotations

import argparse
import contextlib
import json
import re
import subprocess
import sys
import tempfile
from collections.abc import Callable
from pathlib import Path

from _dataset_root import FROZEN, REPO_ROOT, resolve_dataset

if not FROZEN:
    sys.path.insert(0, str(REPO_ROOT / "Scripts" / "smoke" / "ros2"))

import _ros2_windows_env as ros2env

STOPPED = 130
LOG_PREFIX = "play-dataset"
VIEW_FOLDER = (
    Path(tempfile.gettempdir(), "ros-bag-converter") if FROZEN else REPO_ROOT / "build" / "ros2_datasets"
)
TRANSFORMS = "tf2_msgs/msg/TFMessage"
BAG_TIME = ("--ros-args", "-p", "use_sim_time:=true")
DISPLAYS = {
    "sensor_msgs/msg/PointCloud2": {
        "Class": "rviz_default_plugins/PointCloud2",
        "Style": "Points",
        "Size (Pixels)": 2,
        "Color Transformer": "Intensity",
    },
    "sensor_msgs/msg/Image": {"Class": "rviz_default_plugins/Image"},
}


def parse_args(argv: list[str]) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bag", required=True, help="ROS 2 bag folder, relative to the dataset root")
    parser.add_argument(
        "--dataset-root", help="folder with the bags; default: U2F_DATASET_ROOT or <repo>/datasets"
    )
    parser.add_argument(
        "--ros2-root",
        type=Path,
        default=ros2env.DEFAULT_JAZZY_ROS2_ROOT,
        help="ROS 2 Humble, Jazzy or Lyrical for Windows; default: ros2-windows/ros2_jazzy",
    )
    parser.add_argument("--info-only", action="store_true", help="print 'ros2 bag info' and exit")
    parser.add_argument("--rate", type=float, default=1.0, help="playback speed")
    parser.add_argument("--loop", action="store_true", help="repeat until Ctrl+C")
    parser.add_argument("--delay-sec", type=float, help="wait before the first message")
    parser.add_argument("--domain-id", help="ROS_DOMAIN_ID; default: 0")
    parser.add_argument("--rmw", help="RMW implementation; Unity needs rmw_fastrtps_cpp")
    parser.add_argument(
        "--fastdds-transports", help="FASTDDS_BUILTIN_TRANSPORTS, for example DEFAULT; default: UDPv4"
    )
    parser.add_argument("--qos-profile-overrides-path", type=Path)
    parser.add_argument("--rviz", action="store_true", help="open RViz2 before playback")
    view = parser.add_mutually_exclusive_group()
    view.add_argument("--fixed-frame", help="RViz2 fixed frame; default: the frame of the first cloud")
    view.add_argument("--rviz-config", type=Path, help="use this RViz2 file instead of a generated view")
    return parser.parse_args(argv)


def stored_fixed_frame(metadata: str) -> str:
    """Return the frame that convert_bag.py stored in metadata.yaml, or an empty string."""
    match = re.search(r"^ +fixed_frame: *['\"]?(.*?)['\"]? *$", metadata, re.MULTILINE)
    return match[1] if match else ""


def rviz_config(metadata: str, fixed_frame: str, any_qos: bool = False) -> dict:
    """Build a view with TF and every point cloud and raw image topic of the bag."""
    displays = [
        {"Class": "rviz_default_plugins/Grid", "Name": "Grid", "Enabled": True},
        {"Class": "rviz_default_plugins/TF", "Name": "TF", "Enabled": True},
    ]
    for topic in metadata.split("topic_metadata:")[1:]:
        name = re.search(r"^ +name: *(\S+)", topic, re.MULTILINE)
        msgtype = re.search(r"^ +type: *(\S+)", topic, re.MULTILINE)
        if not (name and msgtype and msgtype[1] in DISPLAYS):
            continue
        # A reliable subscriber receives nothing from a best-effort publisher.
        best_effort = any_qos or re.search(r"reliability: *(best_effort|2)\b", topic)
        displays.append(
            {
                **DISPLAYS[msgtype[1]],
                "Name": name[1],
                "Enabled": True,
                "Topic": {
                    "Value": name[1],
                    "Depth": 5,
                    "History Policy": "Keep Last",
                    "Reliability Policy": "Best Effort" if best_effort else "Reliable",
                    "Durability Policy": "Volatile",
                },
            }
        )
    return {
        "Panels": [{"Class": "rviz_common/Displays", "Name": "Displays"}],
        "Visualization Manager": {
            "Class": "",
            "Displays": displays,
            "Global Options": {"Fixed Frame": fixed_frame, "Background Color": "48; 48; 48"},
            "Tools": [{"Class": "rviz_default_plugins/MoveCamera"}],
            "Views": {
                "Current": {
                    "Class": "rviz_default_plugins/Orbit",
                    "Name": "Current View",
                    "Distance": 30,
                    "Pitch": 0.6,
                    "Yaw": 3.14,
                }
            },
        },
        "Window Geometry": {"Width": 1440, "Height": 900},
    }


def write_view(bag: Path, config: dict) -> Path:
    """Write the generated RViz2 file (RViz2 reads JSON as YAML).

    Every run gets its own, because another run may play a bag with the same name.
    """
    VIEW_FOLDER.mkdir(parents=True, exist_ok=True)
    options = {"prefix": f"{bag.name}-", "suffix": ".rviz", "dir": VIEW_FOLDER, "delete": False}
    with tempfile.NamedTemporaryFile("w", encoding="utf-8", **options) as file:
        json.dump(config, file, indent=2)
    return Path(file.name)


def frame_command(fixed_frame: str) -> list[str]:
    """Make the fixed frame known to RViz2, which warns when a bag has no transforms.

    The sensor frame is the parent, so a localization program can still place it.
    """
    return [
        *("run", "tf2_ros", "static_transform_publisher"),
        *("--frame-id", fixed_frame, "--child-frame-id", f"{fixed_frame}_rviz"),
    ]


def play_command(args: argparse.Namespace, bag: Path, distro: str) -> list[str]:
    command = ["bag", "play", str(bag), "--rate", str(args.rate)]
    if args.loop:
        command.append("--loop")
        if args.rviz:
            # Each pass jumps back in time. RViz2 must notice that to drop its old transforms.
            command.append("--clock")
    if distro == "lyrical" and not sys.stdout.isatty():
        # Its progress bar moves the cursor, which fills a log with control characters.
        command += ["--progress-bar-update-rate", "0"]
    if args.delay_sec is not None:
        command += ["--delay", str(args.delay_sec)]
    if args.qos_profile_overrides_path:
        command += ["--qos-profile-overrides-path", str(args.qos_profile_overrides_path.resolve())]
    return command


def pixi_python(ros2_root: Path) -> Path:
    return ros2_root / ".pixi" / "envs" / "default" / "python.exe"


def ros2_distro(ros2_root: Path, metadata: str) -> str:
    """Return the ROS 2 release of an installation, after checking that it can play the bag."""
    if (ros2_root / "pixi.toml").is_file() and not pixi_python(ros2_root).is_file():
        raise FileNotFoundError(
            f"{ros2_root} is extracted, but the Python that it needs is missing; "
            f"run: pixi install --manifest-path {ros2_root / 'pixi.toml'}"
        )
    distro = ros2env.infer_ros_distro(ros2_root)
    version = re.search(r"^ +version: *(\d+)", metadata, re.MULTILINE)
    if distro == "humble" and version and int(version[1]) > 8:
        raise ValueError(
            "Humble cannot read this bag, because a newer ROS 2 release has written it; "
            "convert it to another format, or play it with Jazzy or Lyrical"
        )
    return distro


def wait_for(process: subprocess.Popen, should_stop: Callable[[], bool] | None = None) -> int:
    try:
        while should_stop:
            try:
                return process.wait(timeout=0.2)
            except subprocess.TimeoutExpired:
                if should_stop():
                    ros2env.terminate_owned_process(process)
                    return STOPPED
        return process.wait()
    except KeyboardInterrupt:
        # ros2 receives the same Ctrl+C; give it time to close before stopping it.
        try:
            process.wait(timeout=5)
        except subprocess.TimeoutExpired:
            ros2env.terminate_owned_process(process)
        return 130


def run(args: argparse.Namespace, should_stop: Callable[[], bool] | None = None) -> int:
    """Play the bag. With should_stop, closing RViz2 also ends playback, and RViz2 never stays open."""
    bag = resolve_dataset(args.bag, args.dataset_root)
    metadata_path = bag / "metadata.yaml"
    if not metadata_path.is_file():
        raise FileNotFoundError(f"{bag} is not a ROS 2 bag folder (metadata.yaml is missing)")
    metadata = metadata_path.read_text(encoding="utf-8")

    ros2_root = args.ros2_root.resolve()
    distro = ros2_distro(ros2_root, metadata)
    python, ros2_script = ros2env.validate_ros2_root(ros2_root)
    env = ros2env.build_ros_env(
        ros2_root,
        rmw_implementation=args.rmw,
        domain_id=args.domain_id,
        ros_distro=distro,
        fastdds_builtin_transports=args.fastdds_transports,
    )
    ros2 = [str(python), str(ros2_script)]
    if args.info_only:
        return wait_for(subprocess.Popen([*ros2, "bag", "info", str(bag)], env=env))

    print(f"[{LOG_PREFIX}] Using ROS 2 {distro.capitalize()}", flush=True)
    frame_publisher = rviz = generated = None
    started: list[subprocess.Popen] = []
    try:
        if args.rviz:
            fixed_frame = args.fixed_frame or stored_fixed_frame(metadata)
            if not (args.rviz_config or fixed_frame):
                raise ValueError(
                    f"{bag.name} does not name a frame for RViz2; add --fixed-frame <frame_id>"
                )
            any_qos = args.qos_profile_overrides_path is not None
            if not args.rviz_config:
                generated = write_view(bag, rviz_config(metadata, fixed_frame, any_qos))
            with ros2env.cleanup_owned_processes_on_error(started):
                rviz = ros2env.launch_rviz(
                    ros2_root,
                    (args.rviz_config or generated).resolve(),
                    env,
                    LOG_PREFIX,
                    window_wait_seconds=30.0,
                    owned_processes=started,
                    extra_args=BAG_TIME if args.loop else (),
                    should_stop=should_stop,
                )
            if should_stop and should_stop():
                return STOPPED
            if not args.rviz_config and TRANSFORMS not in metadata:
                frame_publisher = subprocess.Popen(
                    [*ros2, *frame_command(fixed_frame)], env=env, stdout=subprocess.DEVNULL
                )
        player = subprocess.Popen([*ros2, *play_command(args, bag, distro)], env=env)
        if not (should_stop and rviz):
            return wait_for(player, should_stop)
        exit_code = wait_for(player, lambda: should_stop() or rviz.poll() is not None)
        if exit_code == 0:
            print(f"[{LOG_PREFIX}] Playback finished; close RViz2 or press Stop", flush=True)
            exit_code = wait_for(rviz, should_stop)
        elif exit_code == STOPPED and rviz.poll() is not None:
            # Closing RViz2 has stopped playback, which is only an error if RViz2 has crashed.
            exit_code = rviz.poll()
        if exit_code != STOPPED and rviz.poll():
            print(f"[{LOG_PREFIX}] RViz2 ended with error {rviz.poll()}", flush=True)
        return exit_code
    finally:
        if frame_publisher:
            ros2env.terminate_owned_process(frame_publisher)
        if should_stop and rviz:
            ros2env.terminate_owned_process(rviz)
        if should_stop and generated:
            with contextlib.suppress(OSError):
                generated.unlink()


def main(argv: list[str] | None = None) -> int:
    try:
        return run(parse_args(sys.argv[1:] if argv is None else argv))
    except (OSError, RuntimeError, ValueError) as error:
        print(f"[{LOG_PREFIX}] FAIL: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())

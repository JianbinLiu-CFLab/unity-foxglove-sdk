"""Exercise checked-in Windows R2FU typesupport without add-on PATH entries."""

from __future__ import annotations

import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile


ROOT = Path(__file__).resolve().parents[3]
DISTROS = ("humble", "jazzy", "lyrical")
PLUGIN_PATH = Path("Runtime/Ros2ForUnity/Plugins/Windows/x86_64")
ROS_ENV_PREFIXES = ("ROS_", "ROS2CS_", "RMW_", "AMENT_", "COLCON_", "RCUTILS_", "FASTDDS_", "FASTRTPS_", "ZENOH_")


def sized_plugin_directory(parent: Path, length: int, label: str) -> Path:
    """Create one directory whose absolute path has the requested length."""
    name_length = length - len(str(parent)) - 1
    if name_length < len(label) or len(label) > 255:
        raise ValueError(f"Cannot create a {length}-character {label} directory below {parent}.")
    while name_length > 255:
        segment_length = min(255, name_length - len(label) - 1)
        if segment_length < 1:
            raise ValueError(f"Cannot create a {length}-character {label} directory below {parent}.")
        parent = parent / ("x" * segment_length)
        name_length -= segment_length + 1
    path = parent / label.ljust(name_length, "x")
    path.mkdir(parents=True)
    return path


def probe_environment(distro: str, rmw: str, runtime: Path, logs: Path) -> dict[str, str]:
    """Keep the selected runtime ahead of system DLLs and isolate ROS settings."""
    system = Path(os.environ["SystemRoot"])
    env = {
        key: value for key, value in os.environ.items()
        if key.upper() != "PATH" and not key.upper().startswith(ROS_ENV_PREFIXES)
    }
    env.update(
        PATH=os.pathsep.join(map(str, (runtime, system / "System32", system))),
        ROS_DISTRO=distro,
        RMW_IMPLEMENTATION=rmw,
        ROS_DOMAIN_ID="169",
        ROS_AUTOMATIC_DISCOVERY_RANGE="LOCALHOST",
        FASTDDS_BUILTIN_TRANSPORTS="UDPv4",
        AMENT_PREFIX_PATH=str(runtime),
        ROS_LOG_DIR=str(logs),
    )
    if distro == "lyrical":
        env["ROS2CS_SPIN_FALLBACK"] = "direct"
    return env


def run(distro: str) -> None:
    """Build one probe and run each supported RMW in a fresh process."""
    build_root = (ROOT / "build").resolve()
    build_root.relative_to(ROOT)
    output = build_root / "smoke/ros2/packaged-typesupport" / distro
    output.mkdir(parents=True, exist_ok=True)
    packages = ROOT / "Packages"
    installed_runtime = packages / f"dev.unity2foxglove.ros2forunity.runtime.{distro}.win64" / PLUGIN_PATH
    addon = packages / f"dev.unity2foxglove.foxrun.ros2.interfaces.typesupport.{distro}.win64" / PLUGIN_PATH
    project = Path(__file__).with_name("packaged_typesupport") / "PackagedTypesupportProbe.csproj"
    dotnet = shutil.which("dotnet")
    if dotnet is None:
        raise RuntimeError("The .NET SDK is required to build the typesupport probe.")
    artifacts = output / "artifacts"
    probe = artifacts / "bin/PackagedTypesupportProbe/debug/PackagedTypesupportProbe.dll"
    with (output / "build.log").open("wb") as log:
        subprocess.run(
            [dotnet, "build", str(project), f"-p:Distro={distro}", "--artifacts-path", str(artifacts)],
            cwd=ROOT, stdout=log, stderr=subprocess.STDOUT, timeout=180, check=True,
        )

    with tempfile.TemporaryDirectory(prefix="r2fu-probe-", dir=build_root) as temporary:
        scratch = Path(temporary).resolve()
        scratch.relative_to(build_root)
        runtime = sized_plugin_directory(scratch, len(str(installed_runtime)), "runtime")
        service = sized_plugin_directory(scratch, 300, "services")
        shutil.copytree(installed_runtime / "share", runtime / "share")
        for file in installed_runtime.iterdir():
            if file.is_file():
                target = service if file.name.lower().startswith("example_interfaces_") else runtime
                shutil.copyfile(file, target / file.name)
        rmws = ("rmw_fastrtps_cpp", "rmw_zenoh_cpp") if distro == "lyrical" else ("rmw_fastrtps_cpp",)
        for rmw in rmws:
            env = probe_environment(distro, rmw, runtime, output)
            if rmw == "rmw_zenoh_cpp":
                config = installed_runtime.parents[2] / (
                    "StreamingAssets/Ros2ForUnity/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5"
                )
                env["ZENOH_SESSION_CONFIG_URI"] = str(config)
                env["ZENOH_CONFIG_OVERRIDE"] = "connect/endpoints=[];scouting/multicast/enabled=false"
                env["ZENOH_ROUTER_CHECK_ATTEMPTS"] = "-1"
            log_path = output / f"{rmw}.log"
            with log_path.open("wb") as log:
                child = subprocess.run(
                    [dotnet, str(probe), str(runtime), str(addon), str(service), rmw],
                    cwd=scratch, env=env, stdout=log, stderr=subprocess.STDOUT, timeout=90, check=False,
                )
            print(log_path.read_text(encoding="utf-8", errors="replace"), end="", flush=True)
            child.check_returncode()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--distro", choices=DISTROS, required=True)
    run(parser.parse_args().distro)

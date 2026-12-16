# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Run the manual Windows Jazzy endpoint matrix from the repository root."""

import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

from Scripts.release.rerun_integration.checks import (
    parse_nunit_results, resolve_rerun_cli, validate_three_package_dependency_gates,
)
from Scripts.release.rerun_integration.common import (
    DEFAULT_UNITY, MACRO, REPO_ROOT, STANDARD_UNITY_MODULES, run_logged, write_json,
)
from Scripts.release.rerun_integration.project_files import enable_sensor_bridge, write_project_settings
from Scripts.smoke.ros2.packaged_message_lifetime.probe_packaged_message_lifetime import distro_environment
from .verify import verify_capture


PACKAGE = "dev.unity2foxglove.rerun"
JAZZY_RUNTIME = "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64"
MATRIX = {
    "NativeAlone": "native", "WithWebSocket": "ws", "WithoutWebSocket": "hero",
    "AllOutputs": "all", "RetireWebSocket": "stop-web", "RetireRerun": "stop-rr",
    "BusyPort": "busy", "LostWebSocket": "lost", "ViewerRestart": "disconnect",
    "BlockedDisk": "stalled", "InvalidFile": "invalid",
}
OBSERVER = "Scripts.smoke.ros2.rerun_endpoints.observer"


def http_dependencies(cache: Path) -> dict:
    """Resolve the HTTP handler and its declared NuGet dependencies from a Unity cache."""
    packages = {}
    required = {"com.cysharp.yetanotherhttphandler": "1.11.5",
                "com.cysharp.yetanotherhttphandler.dependencies": "0.1.0"}
    for directory in cache.iterdir():
        if directory.name.startswith(("com.cysharp.yetanotherhttphandler@",
                                      "com.cysharp.yetanotherhttphandler.dependencies@", "org.nuget.")):
            manifest = json.loads((directory / "package.json").read_text(encoding="utf-8-sig"))
            key = (manifest["name"], manifest["version"])
            if key in packages:
                raise ValueError(f"Ambiguous cached version of {key}")
            packages[key] = (directory, manifest.get("dependencies") or {})
    selected = {}
    while required:
        name, version = required.popitem()
        if (name, version) not in packages:
            raise ValueError(f"Missing {name} {version} in {cache}")
        directory, dependencies = packages[name, version]
        if name in selected:
            if selected[name] != "file:" + directory.as_posix():
                raise ValueError(f"Conflicting versions of {name}")
            continue
        selected[name] = "file:" + directory.as_posix()
        for dependency, target in dependencies.items():
            if dependency in required and required[dependency] != target:
                raise ValueError(f"Conflicting versions of {dependency}")
            required[dependency] = target
    return selected


def prepare(project: Path, upstream: Path, cache: Path) -> None:
    """Add the real optional providers and the probe to a fresh graphics project."""
    settings = REPO_ROOT / "Unity2Foxglove/ProjectSettings"
    (project / "Assets").mkdir(parents=True)
    write_project_settings(settings / "ProjectSettings.asset", project / "ProjectSettings/ProjectSettings.asset",
                           (MACRO, "UNITY2FOXGLOVE_ROS2_FOR_UNITY"))
    shutil.copy2(settings / "ProjectVersion.txt", project / "ProjectSettings")
    package = REPO_ROOT / "Packages" / PACKAGE
    adapter = project / "PackageSources" / PACKAGE
    shutil.copytree(package / "Runtime", adapter / "Runtime")
    shutil.copy2(package / "package.json", adapter)
    play = adapter / "Tests/PlayMode"
    play.mkdir(parents=True)
    assembly = package / "Tests/PlayMode/Unity.FoxgloveSDK.Rerun.PlayModeTests.asmdef"
    definition = json.loads(assembly.read_text(encoding="utf-8-sig"))
    definition["references"].extend([
        "Unity2Foxglove.Ros2ForUnity.Native", "Unity2Foxglove.Ros2ForUnity", "Unity2Foxglove.Ros2ForUnity.Runtime",
    ])
    write_json(play / assembly.name, definition)
    shutil.copy2(Path(__file__).with_name("NativeEndpointMatrix.cs"), play)
    for name in ("BridgeRecordingTests.cs", "RerunSensorBridgeProbe.cs", "EndpointSceneLifetimeTests.cs"):
        shutil.copy2(assembly.parent / name, play)
    dependencies = {**STANDARD_UNITY_MODULES, **http_dependencies(cache)}
    for key in ("dev.unity2foxglove.sdk", "dev.unity2foxglove.ros2forunity"):
        dependencies[key] = "file:" + (REPO_ROOT / "Packages" / key).as_posix()
    runtime = project.parent / "Packages" / JAZZY_RUNTIME
    shutil.copytree(REPO_ROOT / "Packages" / JAZZY_RUNTIME, runtime)
    dependencies[JAZZY_RUNTIME] = "file:" + runtime.as_posix()
    dependencies["dev.unity2rerun.sdk"] = "file:" + (upstream / "Packages/dev.unity2rerun.sdk").as_posix()
    dependencies[PACKAGE] = "file:" + adapter.as_posix()
    write_json(project / "Packages/manifest.json", {"dependencies": dependencies, "testables": [PACKAGE]})
    enable_sensor_bridge(project)


def main() -> None:
    """Run the requested scenes and decode every resulting recording before reporting success."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rerun-root", type=Path, required=True)
    parser.add_argument("--cache", type=Path)
    parser.add_argument("--unity", type=Path, default=DEFAULT_UNITY)
    parser.add_argument("--case", choices=sorted(MATRIX))
    args = parser.parse_args()
    if not __debug__:
        raise RuntimeError("Run Python without optimization so the capture assertions are active.")
    upstream = args.rerun_root.resolve()
    cache = (args.cache or upstream / "Unity2Rerun/Library/PackageCache").resolve()
    revision = validate_three_package_dependency_gates(upstream, strict_commit=True)
    env = distro_environment(REPO_ROOT, "jazzy")
    cli = resolve_rerun_cli()
    base = REPO_ROOT / "build/rr"
    base.mkdir(parents=True, exist_ok=True)
    root = Path(tempfile.mkdtemp(dir=base, prefix=""))
    project = root / "unity"
    print(f"Results: {root}", flush=True)
    prepare(project, upstream, cache)
    env.update(MATRIX_DESTINATION=str(root), ROS_LOG_DIR=str(root / "ros"), ROS_DOMAIN_ID="84",
               ROS_AUTOMATIC_DISCOVERY_RANGE="LOCALHOST", RERUN_CLI=cli, RERUN_ANALYTICS_ENABLED="false")
    cases = [args.case] if args.case else list(MATRIX)
    markers = cases if args.case else cases + [
        "SceneUnloadRetiresAllRecordingGenerations", "BridgeAndRerunShareACloudWithWebSocketOff",
    ]
    tests = root / "results.xml"
    log = root / "editor.log"
    command = [
        str(args.unity.resolve()), "-batchmode", "-runTests", "-testPlatform", "PlayMode",
        "-assemblyNames", "Unity.FoxgloveSDK.Rerun.PlayModeTests", "-testFilter", ";".join(markers),
        "-testResults", str(tests), "-projectPath", str(project), "-logFile", str(log),
    ]
    with (root / "observer.log").open("w", encoding="utf-8") as output:
        watcher = subprocess.Popen(
            [sys.executable, "-B", "-m", OBSERVER, str(root)], cwd=REPO_ROOT,
            stdout=output, stderr=subprocess.STDOUT,
        )
        try:
            code, _ = run_logged(command, log, env, 900)
        finally:
            (root / "matrix-done").touch()
            try:
                observer_code = watcher.wait(timeout=15)
            except subprocess.TimeoutExpired:
                watcher.kill()
                watcher.wait()
                raise
    if code or observer_code:
        raise RuntimeError(f"Unity returned {code}, observer returned {observer_code}. Inspect {root}")
    summary = parse_nunit_results(tests, required_markers=tuple(markers))
    if summary["passed"] != len(markers):
        raise RuntimeError(f"Unexpected set of tests in {tests}")
    results = {name: verify_capture(root / MATRIX[name]) for name in cases}
    write_json(root / "verified.json", {"upstream": revision, "tests": summary, "endpoints": results})
    print(f"Verified {len(cases)} Native cases, {len(markers)} tests. See {root / 'verified.json'}")


if __name__ == "__main__":
    main()

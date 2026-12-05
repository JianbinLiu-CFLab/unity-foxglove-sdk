# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

from pathlib import Path


def prepare_rc_runtime_sources(scripts: Path) -> None:
    """Separate RC shutdown methods and retain volatile reads in the Unity compiler."""
    main = scripts / "ROS2ForUnity.cs"
    text = main.read_text(encoding="utf-8")
    declaration = "internal class ROS2ForUnity : IDisposable"
    shutdown = "    private static void ShutdownShared()\n"
    namespace = "namespace ROS2\n{\n"
    closing = "}\n\n}  // namespace ROS2\n"
    if any(text.count(anchor) != 1 for anchor in (declaration, shutdown, namespace)) or not text.endswith(closing):
        raise ValueError("Unexpected ROS2ForUnity declaration or shutdown section in the RC")

    header, body = text.split(namespace)
    context, shutdown_methods = body.split(shutdown)
    section_name = "ROS2ForUnity.Shutdown.cs"
    section_directory = scripts / "Decomposed" / "ROS2ForUnity"
    section_directory.mkdir(parents=True, exist_ok=True)
    section = section_directory / section_name
    if section.exists():
        raise ValueError(f"Refusing to overwrite upstream shutdown section: {section}")
    readiness = (
        "#if UNITY_EDITOR\n"
        "    internal static bool IsShutdownCompleteForEditor()\n"
        "    {\n"
        "        lock (initMutex)\n"
        "            return lifecycleState == LifecycleState.Uninitialized;\n"
        "    }\n"
        "#endif\n\n"
    )
    section.write_text(header + namespace + "\ninternal partial class ROS2ForUnity\n{\n"
                       + readiness + shutdown + shutdown_methods, encoding="utf-8", newline="\n")
    facade = f"/// <remarks>Phase192 source sections: {section_name}</remarks>\ninternal partial class ROS2ForUnity : IDisposable"
    main.write_text(header + namespace + context.replace(declaration, facade) + closing, encoding="utf-8", newline="\n")

    executor = scripts / "ROS2ExecutorLifecycle.cs"
    text = executor.read_text(encoding="utf-8")
    if "private volatile bool quitting;" not in text or text.count("Volatile.Read(ref quitting)") != 2:
        raise ValueError("Unexpected volatile executor stop flag in the RC")
    executor.write_text(text.replace("Volatile.Read(ref quitting)", "quitting"), encoding="utf-8", newline="\n")

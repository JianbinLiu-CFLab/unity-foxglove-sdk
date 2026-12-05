# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

from pathlib import Path


def _clock_edit(source: str, before: str, after: str) -> str:
    if source.count(before) != 1:
        raise ValueError(f"Unexpected RC clock source at {before.splitlines()[0]!r}")
    return source.replace(before, after)


def _preserve_clock_lifetime(path: Path) -> None:
    source = path.read_text(encoding="utf-8")
    if "using System.Threading;" not in source:
        source = _clock_edit(source, "using System;", "using System;\nusing System.Threading;")
    field = "  private ROS2.Clock clock;"
    source = _clock_edit(source, field, field + "\n  private volatile bool clockDisposed;\n  private int unavailableWarning;")
    unavailable = """    if (!ROS2.Ros2cs.Ok())
    {
      seconds = 0;
      nanoseconds = 0;
      Debug.LogWarning("Cannot acquire valid ros time, ros either not initialized or shut down already");
      return false;
    }"""
    source = _clock_edit(source, unavailable, """    seconds = 0;
    nanoseconds = 0;
    if (clockDisposed)
      return false;
    if (!ROS2.Ros2cs.Ok())
    {
      if (Interlocked.Exchange(ref unavailableWarning, 1) == 0)
        Debug.LogWarning("Cannot acquire valid ros time, ros either not initialized or shut down already");
      return false;
    }
    if (Volatile.Read(ref unavailableWarning) != 0)
      Interlocked.Exchange(ref unavailableWarning, 0);""")
    dispose = "  public void Dispose()\n  {\n    lock (clockMutex)\n    {"
    source = _clock_edit(source, dispose, dispose + "\n      clockDisposed = true;")
    if path.name == "ROS2TimeSource.cs":
        acquire = "    RosTime now;\n    lock (clockMutex)\n    {"
        source = _clock_edit(source, acquire, acquire + "\n      if (clockDisposed)\n        return false;")
    else:
        source = _clock_edit(source, "    bool scaleChangedAtRead;", "    bool scaleChangedAtRead;\n    bool needsOffset;")
        source = _clock_edit(source, "      scaleChangedAtRead = timeScaleChanged;",
                             "      scaleChangedAtRead = timeScaleChanged;\n      needsOffset = !rosUnityTimeOffsetAcquired;")
        source = _clock_edit(source, "      GetRosNow(out seconds, out nanoseconds);",
                             "      if (!TryReadRosClock(out var now))\n        return false;\n      seconds = now.sec;\n      nanoseconds = now.nanosec;")
        source = _clock_edit(source, "      double adjustedTime;", """      RosTime now = default;
      if (needsOffset && !TryReadRosClock(out now))
        return false;
      double adjustedTime;""")
        source = _clock_edit(source, "GetRosNowSeconds() - readingSecs", "now.Seconds - readingSecs")
        begin = source.index("  private double GetRosNowSeconds()")
        end = source.index("  private void UpdateUnityTimeSnapshot()", begin)
        source = source[:begin] + """  private bool TryReadRosClock(out RosTime now)
  {
    lock (clockMutex)
    {
      now = default;
      if (clockDisposed)
        return false;
      if (clock == null)
        clock = new ROS2.Clock();
      now = clock.Now;
      return true;
    }
  }

""" + source[end:]
    path.write_text(source, encoding="utf-8", newline="\n")


def prepare_rc_runtime_sources(scripts: Path) -> None:
    """Adapt RC sources for SDK shutdown, clock ownership and the Unity compiler."""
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
    for clock_name in ("ROS2TimeSource.cs", "ROS2ScalableTimeSource.cs"):
        _preserve_clock_lifetime(scripts / "Time" / clock_name)

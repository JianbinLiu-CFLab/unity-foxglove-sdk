# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

from pathlib import Path

try:
    from .upstream_source_backports import apply_upstream_source_backports
except ImportError:
    from upstream_source_backports import apply_upstream_source_backports


def _replace_rc_anchor(source: str, before: str, after: str) -> str:
    """Require a unique RC source anchor before replacing it."""
    if source.count(before) != 1:
        raise ValueError(f"Unexpected RC source at {before.splitlines()[0]!r}")
    return source.replace(before, after)


def _preserve_clock_lifetime(path: Path) -> None:
    """Keep disposal terminal and sample ROS time outside the snapshot lock."""
    source = path.read_text(encoding="utf-8")
    if "using System.Threading;" not in source:
        source = _replace_rc_anchor(source, "using System;", "using System;\nusing System.Threading;")
    field = "  private ROS2.Clock clock;"
    source = _replace_rc_anchor(source, field, field + "\n  private volatile bool clockDisposed;\n  private int unavailableWarning;")
    unavailable = """    if (!ROS2.Ros2cs.Ok())
    {
      seconds = 0;
      nanoseconds = 0;
      Debug.LogWarning("Cannot acquire valid ros time, ros either not initialized or shut down already");
      return false;
    }"""
    source = _replace_rc_anchor(source, unavailable, """    seconds = 0;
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
    source = _replace_rc_anchor(source, dispose, dispose + "\n      clockDisposed = true;")
    if path.name == "ROS2TimeSource.cs":
        acquire = "    RosTime now;\n    lock (clockMutex)\n    {"
        source = _replace_rc_anchor(source, acquire, acquire + "\n      if (clockDisposed)\n        return false;")
    else:
        source = _replace_rc_anchor(source, "    bool scaleChangedAtRead;", "    bool scaleChangedAtRead;\n    bool needsOffset;")
        source = _replace_rc_anchor(source, "      scaleChangedAtRead = timeScaleChanged;",
                             "      scaleChangedAtRead = timeScaleChanged;\n      needsOffset = !rosUnityTimeOffsetAcquired;")
        source = _replace_rc_anchor(source, "      GetRosNow(out seconds, out nanoseconds);",
                             "      if (!TryReadRosClock(out var now))\n        return false;\n      seconds = now.sec;\n      nanoseconds = now.nanosec;")
        source = _replace_rc_anchor(source, "      double adjustedTime;", """      RosTime now = default;
      if (needsOffset && !TryReadRosClock(out now))
        return false;
      double adjustedTime;""")
        source = _replace_rc_anchor(source, "GetRosNowSeconds() - readingSecs", "now.Seconds - readingSecs")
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


def _preserve_clock_source_ownership(path: Path) -> None:
    """Serialize timestamp reads with release of the injected time source."""
    source = path.read_text(encoding="utf-8")
    source = _replace_rc_anchor(source, "2026 Jianbin Liu.", "2026 Jianbin Liu and Unity2Foxglove contributors.")
    source = _replace_rc_anchor(source, "using System;", "using System;\nusing System.Threading;")
    source = _replace_rc_anchor(source, "    private bool disposed;",
                                "    private readonly object timeSourceGate = new object();\n    private int disposed;")
    read = """        if (disposed || _timeSource == null)
        {
            throw new ObjectDisposedException(nameof(ROS2Clock));
        }
        if (!_timeSource.GetTime(out seconds, out nanoseconds))
        {
            throw new InvalidOperationException("Cannot acquire valid ROS2 time from the configured time source.");
        }"""
    guarded = read.replace("disposed ||", "Volatile.Read(ref disposed) != 0 ||")
    source = _replace_rc_anchor(source, read, "        lock (timeSourceGate)\n        {\n"
                                + "\n".join("    " + line for line in guarded.splitlines()) + "\n        }")
    source = _replace_rc_anchor(source, "        if (disposed)", "        if (Interlocked.Exchange(ref disposed, 1) != 0)")
    release = """        IDisposable disposableTimeSource = _timeSource as IDisposable;
        if (disposableTimeSource != null)
        {
            disposableTimeSource.Dispose();
        }
        _timeSource = null;
        disposed = true;"""
    source = _replace_rc_anchor(source, release, """        lock (timeSourceGate)
        {
            var timeSource = Interlocked.Exchange(ref _timeSource, null);
            (timeSource as IDisposable)?.Dispose();
        }""")
    path.write_text(source, encoding="utf-8", newline="\n")


def split_rc_context_source(main: Path) -> None:
    """Split the patched context at the ownership boundary and verify both emitted files."""
    original = main.read_bytes()
    eol = b"\r\n" if b"\r\n" in original else b"\n"
    declaration = b"internal class ROS2ForUnity : IDisposable"
    namespace = b"namespace ROS2" + eol + b"{" + eol
    closing = b"}" + eol * 2 + b"}  // namespace ROS2" + eol
    anchor = b"    internal static ROS2ForUnity AcquireContextOwner("
    if original.count(anchor) != 1:
        raise ValueError("Expected exactly one AcquireContextOwner declaration")
    cut = original.index(anchor)
    if original.count(declaration) != 1 or original.count(namespace) != 1 or not original.endswith(closing):
        raise ValueError("Unexpected ROS2ForUnity class or namespace")
    lines = original[:cut].splitlines(keepends=True)
    while lines and lines[-1].startswith(b"    ///"):
        cut -= len(lines.pop())
    if (not original[:cut].endswith(eol) or declaration not in original[:cut]
            or sum(line.lstrip().startswith(b"#if ") for line in lines)
            != sum(line.strip() == b"#endif" for line in lines)):
        raise ValueError("AcquireContextOwner must start at an unconditional member boundary")

    section = main.parent / "Decomposed" / "ROS2ForUnity" / "ROS2ForUnity.Lifecycle.cs"
    if section.exists():
        raise ValueError(f"Refusing to overwrite upstream lifecycle section: {section}")
    section.parent.mkdir(parents=True, exist_ok=True)
    header = original[:original.index(namespace) + len(namespace)]
    section_header = header + eol + b"internal partial class ROS2ForUnity" + eol + b"{" + eol
    partial = declaration.replace(b"internal class", b"internal partial class")
    main.write_bytes(original[:cut].replace(declaration, partial) + closing)
    section.write_bytes(section_header + original[cut:])

    facade = main.read_bytes()
    lifecycle = section.read_bytes()
    if (not facade.endswith(closing) or not lifecycle.startswith(section_header) or facade.count(partial) != 1
            or facade[:-len(closing)].replace(partial, declaration) + lifecycle[len(section_header):] != original):
        raise ValueError("ROS2ForUnity lifecycle split failed byte-for-byte round trip")


def _standalone_rmw_guard(source: str, supported: tuple[str, ...]) -> str:
    """Check requested and loaded middleware against the standalone package contents."""
    guard = "    private static void SetStandaloneRmwImplementation()\n"
    selection = "                SetStandaloneRosDistro(currentRos2Version);"
    reported = "                string rmwImpl = Ros2cs.GetRMWImplementation();"
    if any(source.count(anchor) != 1 for anchor in (guard, selection, reported)):
        raise ValueError("Unexpected standalone initialization or native RMW lookup in the RC")
    allowed = " || ".join(f'implementation == "{value}"' for value in supported)
    method = f"""    private static void ValidateStandaloneRmw(string implementation)
    {{
        if ({allowed})
            return;
        throw new InvalidOperationException("The standalone package only includes {', '.join(supported)}; RMW implementation was '" + implementation + "'.");
    }}

"""
    source = source.replace(guard, method + guard)
    source = source.replace(selection, """                string requestedRmw = Environment.GetEnvironmentVariable("RMW_IMPLEMENTATION");
                if (!String.IsNullOrEmpty(requestedRmw))
                    ValidateStandaloneRmw(requestedRmw);
""" + selection)
    return source.replace(reported, reported + "\n                if (standaloneBuild)\n                    ValidateStandaloneRmw(rmwImpl);")


def prepare_rc_runtime_sources(scripts: Path, supported_rmw: tuple[str, ...]) -> None:
    """Adapt RC sources for SDK shutdown, clock ownership and the Unity compiler."""
    apply_upstream_source_backports(scripts)
    main = scripts / "ROS2ForUnity.cs"
    text = _standalone_rmw_guard(main.read_text(encoding="utf-8"), supported_rmw)
    plugin_root = "        string ros2ForUnityPath = GetRos2ForUnityPath();\n        string path = ros2ForUnityPath;"
    if text.count(plugin_root) != 1:
        raise ValueError("Unexpected native plugin path in the RC")
    text = text.replace(plugin_root, """        string path = !InEditor() && GetOS() == Platform.Windows
            ? Application.dataPath
            : GetRos2ForUnityPath();""")
    shutdown = "    private static void ShutdownShared()\n"
    if text.count(shutdown) != 1:
        raise ValueError("Unexpected ROS2ForUnity shutdown section in the RC")
    readiness = (
        "#if UNITY_EDITOR\n"
        "    internal static bool IsShutdownCompleteForEditor()\n"
        "    {\n"
        "        lock (initMutex)\n"
        "            return lifecycleState == LifecycleState.Uninitialized;\n"
        "    }\n"
        "#endif\n\n"
    )
    main.write_text(text.replace(shutdown, readiness + shutdown), encoding="utf-8", newline="\n")
    split_rc_context_source(main)

    executor = scripts / "ROS2ExecutorLifecycle.cs"
    text = executor.read_text(encoding="utf-8")
    if "private volatile bool quitting;" not in text or text.count("Volatile.Read(ref quitting)") != 2:
        raise ValueError("Unexpected volatile executor stop flag in the RC")
    executor.write_text(text.replace("Volatile.Read(ref quitting)", "quitting"), encoding="utf-8", newline="\n")
    for clock_name in ("ROS2TimeSource.cs", "ROS2ScalableTimeSource.cs"):
        _preserve_clock_lifetime(scripts / "Time" / clock_name)
    _preserve_clock_source_ownership(scripts / "Time" / "ROS2Clock.cs")
    sensor = scripts / "Sensor.cs"
    source = _replace_rc_anchor(sensor.read_text(encoding="utf-8"), 'agentName.Replace(" ", "_")',
                                '(agentName ?? String.Empty).Replace(" ", "_")')
    source = _replace_rc_anchor(source, "2026 Jianbin Liu.", "2026 Jianbin Liu and Unity2Foxglove contributors.")
    frequency_bounds = """        double maxFrameFreq = 1.0 / Time.fixedDeltaTime;
        if (desiredUpdateFreq > maxFrameFreq)
        {
            Debug.LogWarning("Desired frame rate of " + desiredUpdateFreq + " can't be met, "
                            + "physics frequency is " + maxFrameFreq);
            desiredUpdateFreq = maxFrameFreq;  //Can't go faster than physics
        }
        if (desiredUpdateFreq < MinimumFrequencyHz)
        {
            Debug.LogWarning("Minimum frequency of " + MinimumFrequencyHz
                             + " applied instead of " + desiredUpdateFreq);
            desiredUpdateFreq = MinimumFrequencyHz;
        }
        desiredFrameTime = 1.0 / desiredUpdateFreq;"""
    source = _replace_rc_anchor(source, frequency_bounds,
                                "        var clampedUpdateFreq = desiredUpdateFreq;\n" +
                                frequency_bounds.replace("desiredUpdateFreq", "clampedUpdateFreq"))
    sensor.write_text(source, encoding="utf-8", newline="\n")

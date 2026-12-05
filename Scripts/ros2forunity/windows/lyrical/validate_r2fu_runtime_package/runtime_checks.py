from __future__ import annotations

from section_manifest import load_section_names

def check_runtime_files(results: list[CheckResult]) -> None:
    """Validate critical runtime files and package layout."""
    for dll in CRITICAL_PLUGIN_DLLS:
        path = PLUGIN_ROOT / dll
        add(results, f"critical DLL present: {dll}", path.exists(), rel(path))
    add(
        results,
        "critical managed assembly present: rosgraph_msgs_assembly.dll",
        (RUNTIME_ROOT / "Plugins" / "rosgraph_msgs_assembly.dll").exists(),
        rel(RUNTIME_ROOT / "Plugins" / "rosgraph_msgs_assembly.dll"),
    )
    for path in ZENOH_CONFIG_FILES:
        add(results, f"Zenoh config present: {path.name}", path.exists(), rel(path))
    for plugin_config, streaming_assets_config in ZENOH_CONFIG_MIRRORS:
        add(
            results,
            f"Zenoh config mirror matches StreamingAssets: {plugin_config.name}",
            plugin_config.exists()
            and streaming_assets_config.exists()
            and plugin_config.read_bytes() == streaming_assets_config.read_bytes(),
            f"{rel(plugin_config)} <-> {rel(streaming_assets_config)}",
        )

    for path in [item for item in ZENOH_CONFIG_FILES if item.name == "DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5"]:
        text = path.read_text(encoding="utf-8") if path.exists() else ""
        add(
            results,
            f"Zenoh session listen failure is non-fatal: {path.parent.parent.name}/{path.name}",
            "exit_on_failure: false" in text,
            rel(path),
        )
        add(
            results,
            f"Zenoh session RX defragmentation buffer is bounded: {path.parent.parent.name}/{path.name}",
            "max_message_size: 134217728" in text and "max_message_size: 1073741824" not in text,
            rel(path),
        )
        adminspace_index = text.find("adminspace:")
        adminspace = text[adminspace_index:] if adminspace_index >= 0 else ""
        add(
            results,
            f"Zenoh session adminspace disabled by default: {path.parent.parent.name}/{path.name}",
            "enabled: false" in adminspace and "read: false" in adminspace,
            rel(path),
        )

    for path in [item for item in ZENOH_CONFIG_FILES if item.name == "DEFAULT_RMW_ZENOH_ROUTER_CONFIG.json5"]:
        text = path.read_text(encoding="utf-8") if path.exists() else ""
        add(
            results,
            f"Zenoh router open-listen profile is documented: {path.parent.parent.name}/{path.name}",
            '      "tcp/127.0.0.1:7447"' in text
            and "without authentication or ACLs" in text
            and "External peers require an explicit ACL-protected deployment profile." in text,
            rel(path),
        )
        add(
            results,
            f"Zenoh router high connection limits are documented: {path.parent.parent.name}/{path.name}",
            "accept_pending: 10000" in text
            and "max_sessions: 10000" in text
            and "high development default is unsuitable" in text,
            rel(path),
        )

    dlls = list(PLUGIN_ROOT.glob("*.dll")) if PLUGIN_ROOT.exists() else []
    managed_dlls = list((RUNTIME_ROOT / "Plugins").glob("*.dll")) if (RUNTIME_ROOT / "Plugins").exists() else []
    plugin_dlls = sorted({*dlls, *managed_dlls}, key=lambda path: path.as_posix())
    add(results, "Windows x86_64 DLL payload", len(dlls) >= 700, f"dll_count={len(dlls)}")
    plugin_meta_failures = []
    for dll in plugin_dlls:
        meta = dll.with_name(dll.name + ".meta")
        if "PluginImporter:" not in read_optional_text(meta):
            plugin_meta_failures.append(rel(meta))
    add(
        results,
        "Runtime DLL metas use PluginImporter",
        len(dlls) >= 700 and not plugin_meta_failures,
        ", ".join(plugin_meta_failures[:8]),
    )

    for seed in RMW_DEPENDENCY_CLOSURE_SEEDS:
        seed_path = PLUGIN_ROOT / seed
        missing = missing_package_dll_imports(seed_path)
        detail = "; ".join(
            f"{parent} -> {', '.join(children)}"
            for parent, children in sorted(missing.items())
        )
        add(
            results,
            f"native DLL dependency closure: {seed}",
            not missing,
            detail or rel(seed_path),
        )

    add(results, "no root zip sidecar copied", not any(PACKAGE.glob("*.zip")) and not any(PACKAGE.glob("*.sha256")), rel(PACKAGE))

    copied_paths = [path.relative_to(PACKAGE).as_posix() for path in iter_files(PACKAGE)]
    sample_hits = [path for path in copied_paths if "Phase110Ros2ForUnity" in path or "External Adapter" in path]
    add(results, "runtime package does not duplicate adapter samples", not sample_hits, ", ".join(sample_hits[:8]))

    unexpected_platforms = [
        path
        for path in copied_paths
        if path.startswith("Runtime/Ros2ForUnity/Plugins/")
        and ("/Linux/" in path or "/Mac" in path or "/macOS/" in path)
    ]
    add(results, "runtime plugin payload limited to Windows", not unexpected_platforms, ", ".join(unexpected_platforms[:8]))

    scripts = RUNTIME_ROOT / "Scripts"
    leaky_examples = [name for name in LEAKY_UPSTREAM_EXAMPLES if (scripts / name).exists()]
    add(results, "leaky upstream examples pruned", not leaky_examples, ", ".join(leaky_examples))


def check_managed_deps_consistency(results: list[CheckResult]) -> None:
    """Validate known managed .deps.json dependency corrections."""
    managed_plugin_root = RUNTIME_ROOT / "Plugins"
    for name in ("stereo_msgs_assembly", "visualization_msgs_assembly"):
        path = managed_plugin_root / f"{name}.deps.json"
        data = load_json(path, results, f"{name}.deps.json parses")
        target = data.get("targets", {}).get(".NETStandard,Version=v2.0/", {})
        entry = target.get(f"{name}/1.0.0", {})
        dependencies = entry.get("dependencies", {})
        libraries = data.get("libraries", {})
        add(
            results,
            f"{name}.deps.json does not declare spurious service_msgs dependency",
            "service_msgs_assembly" not in dependencies
            and "service_msgs_assembly/0.0.0.0" not in target
            and "service_msgs_assembly/0.0.0.0" not in libraries,
            rel(path),
        )


def check_package_path_patch(results: list[CheckResult]) -> None:
    """Validate the ROS2ForUnity.cs package path patch."""
    source = RUNTIME_ROOT / "Scripts" / "ROS2ForUnity.cs"
    text = source.read_text(encoding="utf-8", errors="replace") if source.exists() else ""
    required = [
        "Unity2Foxglove package path support",
        PACKAGE_NAME,
        "PackageInfo.FindForAssetPath",
        "resolvedPath",
        "unity2FoxgloveRuntimePackageAssetPath",
        'Path.Combine(',
        '"Packages"',
        '"Runtime"',
        "Directory.Exists(packagePath)",
        "return assetPath;",
    ]
    for token in required:
        add(results, f"ROS2ForUnity.cs contains {token}", token in text, token)
    add(
        results,
        "UnityEditor using guarded",
        guarded_unity_editor_using(text),
        "ROS2ForUnity.cs",
    )
    add(
        results,
        "PackageManager lookup guarded",
        re.search(
            r"#if\s+UNITY_EDITOR[\s\S]{0,1200}UnityEditor\.PackageManager\.PackageInfo\.FindForAssetPath[\s\S]{0,1200}#endif",
            text,
        ) is not None,
        "ROS2ForUnity.cs",
    )


def check_runtime_asmdef(results: list[CheckResult]) -> None:
    """Validate the runtime assembly definition is safe for Editor and Player."""
    path = RUNTIME_ROOT / "Scripts" / "Unity2Foxglove.Ros2ForUnity.Runtime.LyricalWin64.asmdef"
    data = load_json(path, results, "runtime asmdef parses")
    add(results, "runtime asmdef name", data.get("name") == "Unity2Foxglove.Ros2ForUnity.Runtime", f"name={data.get('name')!r}")
    add(
        results,
        "runtime asmdef targets Windows runtime and editor",
        data.get("includePlatforms") == ["Editor", "WindowsStandalone64"],
        f"includePlatforms={data.get('includePlatforms')!r}",
    )
    add(results, "runtime asmdef auto-referenced", data.get("autoReferenced") is True, f"autoReferenced={data.get('autoReferenced')!r}")
    add(
        results,
        "runtime asmdef has Windows define gate",
        data.get("defineConstraints") == ["UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN"],
        f"defineConstraints={data.get('defineConstraints')!r}",
    )


def check_runtime_source_patches(results: list[CheckResult]) -> None:
    """Validate the RC runtime contracts and the small package-specific patches."""
    scripts = RUNTIME_ROOT / "Scripts"
    for relative in PATCHED_VENDOR_FILES:
        path = scripts / relative
        text = path.read_text(encoding="utf-8", errors="replace") if path.exists() else ""
        add(results, f"vendored RC file exists: {relative}", path.exists(), rel(path))
        add(results, f"vendored attribution: {relative}", MODIFICATIONS_COPYRIGHT in text, relative)

    node = read_optional_text(scripts / "ROS2Node.cs")
    add(results, "ROS2Node implements IDisposable", "class ROS2Node : IDisposable" in node and "public void Dispose()" in node, "ROS2Node.cs")
    add(results, "ROS2Node avoids finalizer native cleanup", "~ROS2Node" not in node, "ROS2Node.cs")
    add(results, "ROS2Node removed UnityEditor using", "using UnityEditor;" not in node, "ROS2Node.cs")

    executor = read_optional_text(scripts / "ROS2ExecutorLifecycle.cs")
    add(
        results,
        "RC executor owns the bounded snapshot spin lifecycle",
        "class ROS2ExecutorLifecycle" in executor
        and "internal object SpinGate" in executor
        and "private Thread executorThread" in executor
        and "private volatile bool quitting" in executor
        and "threadToJoin.Join(ExecutorJoinTimeout)" in executor
        and "Ros2cs.SpinOnce(snapshot.Nodes, spinTimeout)" in executor,
        "ROS2ExecutorLifecycle.cs",
    )

    component = read_optional_text(scripts / "ROS2UnityComponent.cs")
    add(
        results,
        "ROS2UnityComponent uses the RC executor and snapshot contract",
        "ROS2ExecutorLifecycle" in component
        and "CaptureSnapshot" in component
        and "executor.Start()" in component
        and "StopExecutor()" in component
        and "TryRelease()" in component
        and "OnDestroy()" in component
        and "OnApplicationQuit()" in component,
        "ROS2UnityComponent.cs",
    )
    add(
        results,
        "ROS2UnityComponent preserves deferred shutdown ownership",
        "MarkRuntimeShutdownPendingExecutor()" in component
        and "ROS2ForUnity.RetryPendingShutdown()" in component
        and "instance.DestroyROS2ForUnity()" in component,
        "ROS2UnityComponent.cs",
    )
    add(results, "ROS2UnityComponent does not shutdown on ordinary disable", "void OnDisable()" not in component, "ROS2UnityComponent.cs")

    core = read_optional_text(scripts / "ROS2UnityCore.cs")
    add(
        results,
        "ROS2UnityCore uses the RC executor and snapshot contract",
        "IDisposable" in core
        and "ROS2ExecutorLifecycle" in core
        and "CaptureSnapshot" in core
        and "executor.Start()" in core
        and "StopExecutor()" in core
        and "public void Dispose()" in core
        and "RetryPendingContextShutdown" in core,
        "ROS2UnityCore.cs",
    )

    runtime = read_optional_text(scripts / "ROS2ForUnity.cs")
    runtime += "\n" + read_optional_text(scripts / "Decomposed" / "ROS2ForUnity" / "ROS2ForUnity.Shutdown.cs")
    add(
        results,
        "ROS2ForUnity uses RC lifecycle ownership",
        "enum LifecycleState" in runtime
        and "referenceCount" in runtime
        and "AcquireContextOwner" in runtime
        and "RetryPendingNativeShutdown" in runtime
        and "LastContextShutdownResult" in runtime
        and "AssemblyReloadEvents.beforeAssemblyReload" in runtime,
        "ROS2ForUnity.cs",
    )
    add(results, "ROS2ForUnity avoids finalizer shutdown", "~ROS2ForUnity" not in runtime, "ROS2ForUnity.cs")
    add(
        results,
        "ROS2ForUnity keeps package-specific environment and metadata patches",
        "Ros2csLogger.SetCallback" in runtime
        and "SetProcessEnvironmentVariable" in runtime
        and "StandaloneDistroOwnerEnvVar" in runtime
        and "SetStandalonePrefixPath" in runtime
        and "SetStandaloneRmwImplementation" in runtime
        and "_wputenv_s" in runtime
        and "PrewarmUnityMainThreadPaths" in runtime
        and "GetRos2ForUnityPath() + separator + \"metadata_ros2cs.xml\"" in runtime,
        "ROS2ForUnity.cs",
    )
    if "DEFAULT_RMW_IMPLEMENTATION" in globals():
        add(
            results,
            "ROS2ForUnity preserves supported Lyrical RMW selection",
            "defaultRmwImplementation" in runtime
            and "zenohRmwImplementation" in runtime
            and "IsSupportedRmwImplementation" in runtime
            and "ValidateRmwImplementation" in runtime
            and DEFAULT_RMW_IMPLEMENTATION in runtime
            and ZENOH_RMW_IMPLEMENTATION in runtime,
            "ROS2ForUnity.cs",
        )
    else:
        add(
            results,
            "ROS2ForUnity preserves caller-selected RMW",
            "SetStandaloneRmwImplementation" in runtime
            and "String.IsNullOrEmpty(Environment.GetEnvironmentVariable(\"RMW_IMPLEMENTATION\"))" in runtime
            and "ValidateRmwImplementation" not in runtime
            and "expectedRmwImplementation" not in runtime,
            "ROS2ForUnity.cs",
        )

    dotnet_time = read_optional_text(scripts / "Time" / "DotnetTimeSource.cs")
    add(
        results,
        "DotnetTimeSource uses monotonic Stopwatch time",
        "Stopwatch.Frequency" in dotnet_time
        and "ElapsedTicks" in dotnet_time
        and "hasLastReading" in dotnet_time
        and "lastReadingNanoseconds" in dotnet_time
        and "readingNanoseconds < lastReadingNanoseconds" in dotnet_time,
        "DotnetTimeSource.cs",
    )
    itime_source = read_optional_text(scripts / "Time" / "ITimeSource.cs")
    add(results, "ITimeSource documents the bool timestamp contract", "Interface for acquiring ROS-compatible timestamp fields" in itime_source and "bool GetTime" in itime_source, "ITimeSource.cs")
    unity_time = read_optional_text(scripts / "Time" / "UnityTimeSource.cs")
    add(
        results,
        "UnityTimeSource uses a main-thread snapshot for background callers",
        "mainThreadId" in unity_time
        and "lastReadingSecs" in unity_time
        and "background callers receive" in unity_time.lower(),
        "UnityTimeSource.cs",
    )

    for relative in ("Time/ROS2TimeSource.cs", "Time/ROS2ScalableTimeSource.cs"):
        source = read_optional_text(scripts / relative)
        add(
            results,
            f"{relative} implements bool ITimeSource.GetTime",
            "public bool GetTime(out int seconds, out uint nanoseconds)" in source
            and "public void GetTime(out int seconds, out uint nanoseconds)" not in source,
            relative,
        )
        add(results, f"{relative} reports unavailable ROS time", "return false;" in source and "return true;" in source, relative)
        add(results, f"{relative} protects lazy ROS clock access", "clockMutex" in source and "lock (clockMutex)" in source, relative)

    time_utils = read_optional_text(scripts / "Time" / "TimeUtils.cs")
    add(
        results,
        "TimeUtils normalizes nanoseconds and rejects invalid input",
        "Math.Floor(secondsIn)" in time_utils
        and "wholeNanoseconds >= NanosecondsPerSecond" in time_utils
        and "Double.IsNaN(secondsIn)" in time_utils
        and "Int32.MaxValue" in time_utils,
        "TimeUtils.cs",
    )

    sensor = read_optional_text(scripts / "Sensor.cs")
    add(
        results,
        "Sensor owns readings and publishers through the RC lifecycle",
        "readings == null || !publishing || publisherOwnership == null" in sensor
        and "DisposeReading(readingToPublish)" in sensor
        and "UnregisterExecutable" in sensor
        and "OnSensorDisable" in sensor
        and "OnSensorDestroy" in sensor,
        "Sensor.cs",
    )

def check_generator_alignment(results: list[CheckResult]) -> None:
    """Validate the generator knows about the lifecycle-patched package shape."""
    generator_path = ROOT / "Scripts" / "ros2forunity" / "windows" / "lyrical" / "build_r2fu_runtime_package.py"
    try:
        generator = generator_path.read_text(encoding="utf-8", errors="replace")
    except OSError as exc:
        add(results, "runtime package generator script readable", False, f"{rel(generator_path)}: {exc}")
        return

    add(results, "runtime package generator script readable", True, rel(generator_path))
    generator_sources = [generator_path]
    section_dir = generator_path.with_name("Decomposed") / generator_path.stem
    try:
        section_names = load_section_names(section_dir)
    except (OSError, ValueError) as exc:
        add(results, "runtime package generator section manifest valid", False, str(exc))
        section_names = ()
    for section_name in section_names:
        section_path = section_dir / section_name
        try:
            generator_sources.append(section_path)
            section_path.read_text(encoding="utf-8", errors="replace")
        except OSError as exc:
            add(results, "runtime package generator section readable", False, f"{rel(section_path)}: {exc}")
    generator = "\n".join(
        source.read_text(encoding="utf-8", errors="replace")
        for source in generator_sources
        if source.is_file()
    )
    required = (
        "collect_local_patch_overlays",
        "apply_local_patch_overlays",
        "collect_meta_overlays",
        "apply_meta_overlays",
        "LOCAL_PATCH_OVERLAY_FILES",
        "patch_ros_time_source_contract",
        "LEAKY_UPSTREAM_EXAMPLES",
        "runtime_asmdef",
        "validate_ros2cs_metadata_descriptions",
        "make_writable",
        "windows_long_path",
        "PackageInfo.FindForAssetPath",
        "UNITY_EDITOR",
        "Application.streamingAssetsPath",
    )
    for token in required:
        add(results, f"runtime package generator token: {token}", token in generator, token)

__all__ = []

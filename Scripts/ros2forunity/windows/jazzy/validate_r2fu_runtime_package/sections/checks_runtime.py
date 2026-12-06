from __future__ import annotations
import importlib as _importlib

_foundation = _importlib.import_module(f"{__package__}.checks_foundation")
annotations = _foundation.annotations
json = _foundation.json
argparse = _foundation.argparse
os = _foundation.os
hashlib = _foundation.hashlib
re = _foundation.re
sys = _foundation.sys
subprocess = _foundation.subprocess
ElementTree = _foundation.ElementTree
dataclass = _foundation.dataclass
Path = _foundation.Path
PurePosixPath = _foundation.PurePosixPath
Iterable = _foundation.Iterable
REPO_ROOT_PARENT_DEPTH = _foundation.REPO_ROOT_PARENT_DEPTH
EXIT_SUCCESS = _foundation.EXIT_SUCCESS
EXIT_FAILURE = _foundation.EXIT_FAILURE
ROOT = _foundation.ROOT
PACKAGE_NAME = _foundation.PACKAGE_NAME
PACKAGE = _foundation.PACKAGE
ADAPTER_PACKAGE = _foundation.ADAPTER_PACKAGE
CORE_PACKAGE = _foundation.CORE_PACKAGE
RUNTIME_ROOT = _foundation.RUNTIME_ROOT
PLUGIN_ROOT = _foundation.PLUGIN_ROOT
MANIFEST = _foundation.MANIFEST
INVENTORY = _foundation.INVENTORY
ARTIFACT_NAME = _foundation.ARTIFACT_NAME
EXPECTED_ARTIFACT_SHA256 = _foundation.EXPECTED_ARTIFACT_SHA256
EXPECTED_RMW_IMPLEMENTATION = _foundation.EXPECTED_RMW_IMPLEMENTATION
CRITICAL_DLLS = _foundation.CRITICAL_DLLS
PHASE161_ADDED_DLLS = _foundation.PHASE161_ADDED_DLLS
PHASE161_SUPPLEMENTAL_RUNTIME_DLLS = _foundation.PHASE161_SUPPLEMENTAL_RUNTIME_DLLS
V083_EXCLUDED_TEST_TYPESUPPORT_DLLS = _foundation.V083_EXCLUDED_TEST_TYPESUPPORT_DLLS
PHASE161_ASSET_CRITICAL_BASELINE = _foundation.PHASE161_ASSET_CRITICAL_BASELINE
MODIFICATIONS_COPYRIGHT = _foundation.MODIFICATIONS_COPYRIGHT
LOCAL_PATCH_MARKER = _foundation.LOCAL_PATCH_MARKER
LEAKY_UPSTREAM_EXAMPLES = _foundation.LEAKY_UPSTREAM_EXAMPLES
PATCHED_VENDOR_FILES = _foundation.PATCHED_VENDOR_FILES
PUBLIC_DOCS = _foundation.PUBLIC_DOCS
INTERNAL_TOKENS = _foundation.INTERNAL_TOKENS
CheckResult = _foundation.CheckResult
rel = _foundation.rel
add = _foundation.add
iter_files = _foundation.iter_files
load_json = _foundation.load_json
read_optional_text = _foundation.read_optional_text
file_sha256 = _foundation.file_sha256
is_sha256 = _foundation.is_sha256
unity_editor_using_is_guarded = _foundation.unity_editor_using_is_guarded
check_package_metadata = _foundation.check_package_metadata
check_required_files = _foundation.check_required_files
check_ros2cs_metadata_portability = _foundation.check_ros2cs_metadata_portability
check_runtime_manifest = _foundation.check_runtime_manifest
inventory_category_counts_match = _foundation.inventory_category_counts_match
fresh_project_acceptance_status = _foundation.fresh_project_acceptance_status
published_runtime_is_not_prototype = _foundation.published_runtime_is_not_prototype
fresh_project_acceptance_passed = _foundation.fresh_project_acceptance_passed
_manifest_without_acceptance = _foundation._manifest_without_acceptance
acceptance_commit_is_ancestor_and_package_unchanged = _foundation.acceptance_commit_is_ancestor_and_package_unchanged
fresh_project_acceptance_binding_matches_manifest = _foundation.fresh_project_acceptance_binding_matches_manifest
fresh_project_acceptance_record_is_valid = _foundation.fresh_project_acceptance_record_is_valid
check_inventory = _foundation.check_inventory
def check_runtime_files(results: list[CheckResult]) -> None:
    """Validate critical runtime files and package layout."""
    for dll in CRITICAL_DLLS:
        path = PLUGIN_ROOT / dll
        add(results, f"critical DLL present: {dll}", path.exists(), rel(path))

    for runtime_path in PHASE161_SUPPLEMENTAL_RUNTIME_DLLS:
        path = PACKAGE / "Runtime" / Path(runtime_path)
        add(results, f"supplemental runtime DLL present: {Path(runtime_path).name}", path.exists(), rel(path))

    dlls = list(PLUGIN_ROOT.glob("*.dll")) if PLUGIN_ROOT.exists() else []
    managed_dlls = list((RUNTIME_ROOT / "Plugins").glob("*.dll")) if (RUNTIME_ROOT / "Plugins").exists() else []
    plugin_dlls = sorted({*dlls, *managed_dlls}, key=lambda path: path.as_posix())
    add(results, "Windows x86_64 DLL payload", len(dlls) >= 900, f"dll_count={len(dlls)}")
    plugin_meta_failures = []
    for dll in plugin_dlls:
        meta = dll.with_name(dll.name + ".meta")
        text = read_optional_text(meta)
        if "PluginImporter:" not in text:
            plugin_meta_failures.append(rel(meta))
    add(
        results,
        "Runtime DLL metas use PluginImporter",
        len(dlls) >= 900 and not plugin_meta_failures,
        ", ".join(plugin_meta_failures[:8]),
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


def check_package_path_patch(results: list[CheckResult]) -> None:
    """Validate the ROS2ForUnity.cs package path patch."""
    source = RUNTIME_ROOT / "Scripts" / "ROS2ForUnity.cs"
    text = source.read_text(encoding="utf-8", errors="replace") if source.exists() else ""
    text += "\n" + read_optional_text(source.parent / "Decomposed/ROS2ForUnity/ROS2ForUnity.Lifecycle.cs")
    required = [
        "Unity2Foxglove package path support",
        PACKAGE_NAME,
        "PackageInfo.FindForAssetPath",
        "resolvedPath",
        "unity2FoxgloveRuntimePackageAssetPath",
        "SetEnvPathVariable();",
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
        unity_editor_using_is_guarded(text),
        "ROS2ForUnity.cs",
    )
    add(
        results,
        "PackageManager lookup guarded",
        re.search(
            r"#if\s+UNITY_EDITOR\s+UnityEditor\.PackageManager\.PackageInfo\s+\w+\s*="
            r"\s*UnityEditor\.PackageManager\.PackageInfo\.FindForAssetPath",
            text,
            re.S,
        )
        is not None,
        "ROS2ForUnity.cs",
    )
    add(
        results,
        "standalone PATH update reaches native environment",
        "Environment.SetEnvironmentVariable(GetEnvPathVariableName()," not in text,
        "ROS2ForUnity.cs",
    )


def check_runtime_asmdef(results: list[CheckResult]) -> None:
    """Validate the runtime assembly definition is safe for Editor and Player."""
    path = RUNTIME_ROOT / "Scripts" / "Unity2Foxglove.Ros2ForUnity.Runtime.JazzyWin64.asmdef"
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
    runtime += "\n" + read_optional_text(scripts / "Decomposed" / "ROS2ForUnity" / "ROS2ForUnity.Lifecycle.cs")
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
    selection = runtime.find("ValidateStandaloneRmw(requestedRmw);")
    native_init = runtime.find("Ros2cs.Init();")
    reported = runtime.find("ValidateStandaloneRmw(rmwImpl);")
    add(
        results,
        "Standalone runtime checks requested and reported RMW",
        0 <= selection < native_init < reported
        and all(f'implementation == "{name}"' in runtime for name in (EXPECTED_RMW_IMPLEMENTATION,)),
        "ROS2ForUnity.cs and ROS2ForUnity.Lifecycle.cs",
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
        add(results, f"{relative} locks lazy ROS clock access", "private readonly object clockMutex" in source and "lock (clockMutex)" in source, relative)

    scalable_path = "Time/ROS2ScalableTimeSource.cs"
    scalable = read_optional_text(scripts / scalable_path)
    add(results, "ROS2ScalableTimeSource locks Unity time snapshot state",
        re.search(r"void\s+UpdateUnityTimeSnapshot\(\)\s*\{\s*lock\s*\(mutex\)", scalable) is not None,
        scalable_path)
    add(results, "ROS2ScalableTimeSource locks lazy ROS clock creation",
        re.search(r"bool\s+TryReadRosClock\(out RosTime now\)\s*\{\s*lock\s*\(clockMutex\)"
                  r"\s*\{[^{}]*clock = new ROS2\.Clock\(\);[^{}]*now = clock\.Now;", scalable) is not None,
        scalable_path)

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
    generator_path = ROOT / "Scripts" / "ros2forunity" / "windows" / "jazzy" / "build_r2fu_runtime_package.py"
    try:
        generator = generator_path.read_text(encoding="utf-8", errors="replace")
        section_dir = generator_path.parent / "Decomposed" / generator_path.stem
        if section_dir.is_dir():
            for section in sorted(section_dir.glob("*.py"), key=lambda path: path.name.casefold()):
                generator += "\n" + section.read_text(encoding="utf-8", errors="replace")
    except OSError as exc:
        add(results, "runtime package generator script readable", False, f"{rel(generator_path)}: {exc}")
        return

    add(results, "runtime package generator script readable", True, rel(generator_path))
    required = (
        "collect_local_patch_overlays",
        "apply_local_patch_overlays",
        "collect_meta_overlays",
        "apply_meta_overlays",
        "LOCAL_PATCH_OVERLAY_FILES",
        "patch_ros_time_source_contract",
        "LEAKY_UPSTREAM_EXAMPLES",
        "runtime_asmdef",
        "make_writable",
        "windows_long_path",
        "PackageInfo.FindForAssetPath",
        "UNITY_EDITOR",
        "Application.streamingAssetsPath",
    )
    for token in required:
        add(results, f"runtime package generator token: {token}", token in generator, token)


def check_public_docs(results: list[CheckResult], manifest: dict) -> None:
    """Validate public runtime docs avoid internal planning names."""
    combined = ""
    for path in PUBLIC_DOCS:
        combined += "\n" + path.read_text(encoding="utf-8", errors="replace") if path.exists() else ""
    hits = sorted({token for token in INTERNAL_TOKENS if token in combined})
    add(results, "runtime public docs avoid internal planning names", not hits, ", ".join(hits) if hits else "clean")

    readme = (PACKAGE / "README.md").read_text(encoding="utf-8", errors="replace") if (PACKAGE / "README.md").exists() else ""
    add(
        results,
        "README documents standalone and combined behavior",
        "runtime.jazzy.win64" in readme and "adapter" in readme and "combined Unity2Foxglove workflow" in readme,
        "README.md",
    )
    add(
        results,
        "README documents one-runtime policy",
        "Install only one" in readme and ("ros2forunity.runtime." in readme or "runtime packages" in readme),
        "README.md",
    )
    artifact_sha = str(manifest.get("artifactSha256", "")).strip()
    add(
        results,
        "README documents artifact SHA-256",
        is_sha256(artifact_sha) and artifact_sha in readme,
        "README.md",
    )
    notices = (PACKAGE / "THIRD_PARTY_NOTICES.md").read_text(encoding="utf-8", errors="replace") if (PACKAGE / "THIRD_PARTY_NOTICES.md").exists() else ""
    add(
        results,
        "THIRD_PARTY_NOTICES documents artifact SHA-256",
        is_sha256(artifact_sha) and artifact_sha in notices,
        "THIRD_PARTY_NOTICES.md",
    )
    add(
        results,
        "README documents WSL2 NAT topology limit",
        "WSL2 NAT" in readme and "diagnostic-only" in readme and "Windows Defender Firewall" in readme,
        "README.md",
    )


def check_package_boundaries(results: list[CheckResult]) -> None:
    """Validate the SDK and adapter package dependency boundaries."""
    sdk_package = load_json(CORE_PACKAGE / "package.json", results, "core package.json parses")
    adapter_package = load_json(ADAPTER_PACKAGE / "package.json", results, "adapter package.json parses")

    sdk_deps = json.dumps(sdk_package.get("dependencies", {}), sort_keys=True)
    adapter_deps = json.dumps(adapter_package.get("dependencies", {}), sort_keys=True)
    add(results, "core SDK does not depend on runtime package", PACKAGE_NAME not in sdk_deps, sdk_deps)
    add(results, "adapter does not hard-depend on runtime package", PACKAGE_NAME not in adapter_deps, adapter_deps)

    add(
        results,
        "core SDK runtime remains ROS2 For Unity free",
        not core_runtime_has_forbidden_tokens(),
        "core runtime scan",
    )


def core_runtime_has_forbidden_tokens() -> bool:
    """Return True when the core SDK Runtime contains R2FU-only tokens."""
    tokens = ("ROS2UnityComponent", "ros2forunity.runtime")
    for path in iter_files(CORE_PACKAGE / "Runtime"):
        text = path.read_text(encoding="utf-8", errors="ignore")
        if any(token in text for token in tokens):
            return True
    return False


def run_checks(release_gate: bool = False, skip_dll_hash: bool = False) -> list[CheckResult]:
    """Run all runtime package checks."""
    results: list[CheckResult] = []
    check_package_metadata(results)
    check_required_files(results)
    check_ros2cs_metadata_portability(results)
    manifest = load_json(MANIFEST, results, "runtime manifest parses")
    check_runtime_manifest(results, manifest)
    check_inventory(results, manifest, release_gate=release_gate, skip_dll_hash=skip_dll_hash)
    check_runtime_files(results)
    check_package_path_patch(results)
    check_runtime_asmdef(results)
    check_runtime_source_patches(results)
    check_generator_alignment(results)
    check_public_docs(results, manifest)
    check_package_boundaries(results)
    return results


def print_results(results: list[CheckResult]) -> None:
    """Print validation results in a compact PASS/FAIL format."""
    for result in results:
        status = "PASS" if result.ok else "FAIL"
        detail = f": {result.detail}" if result.detail else ""
        print(f"[{status}] {result.name}{detail}")


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    """Parse validator command-line arguments."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--release-gate",
        action="store_true",
        help="Require redistributionStatus=published before release publication.",
    )
    parser.add_argument(
        "--fast",
        action="store_true",
        help="Skip per-DLL SHA-256 verification for faster routine validation; ignored by --release-gate.",
    )
    parser.add_argument(
        "--skip-dll-hash",
        action="store_true",
        help="Alias for --fast.",
    )
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    """Run validation and return a process exit code."""
    args = parse_args(argv)
    skip_dll_hash = (args.fast or args.skip_dll_hash) and not args.release_gate
    results = run_checks(release_gate=args.release_gate, skip_dll_hash=skip_dll_hash)
    print_results(results)
    failures = [result for result in results if not result.ok]
    if failures:
        print(f"\n{len(failures)} check(s) failed.", file=sys.stderr)
        return EXIT_FAILURE
    print(f"\nRuntime package validation passed: {len(results)} checks.")
    return EXIT_SUCCESS




__all__ = ['ADAPTER_PACKAGE', 'ARTIFACT_NAME', 'CORE_PACKAGE', 'CRITICAL_DLLS', 'CheckResult', 'EXIT_FAILURE', 'EXIT_SUCCESS', 'EXPECTED_ARTIFACT_SHA256', 'EXPECTED_RMW_IMPLEMENTATION', 'ElementTree', 'INTERNAL_TOKENS', 'INVENTORY', 'Iterable', 'LEAKY_UPSTREAM_EXAMPLES', 'LOCAL_PATCH_MARKER', 'MANIFEST', 'MODIFICATIONS_COPYRIGHT', 'PACKAGE', 'PACKAGE_NAME', 'PATCHED_VENDOR_FILES', 'PHASE161_ADDED_DLLS', 'PHASE161_ASSET_CRITICAL_BASELINE', 'PHASE161_SUPPLEMENTAL_RUNTIME_DLLS', 'PLUGIN_ROOT', 'PUBLIC_DOCS', 'Path', 'PurePosixPath', 'REPO_ROOT_PARENT_DEPTH', 'ROOT', 'RUNTIME_ROOT', 'V083_EXCLUDED_TEST_TYPESUPPORT_DLLS', '_manifest_without_acceptance', 'acceptance_commit_is_ancestor_and_package_unchanged', 'add', 'annotations', 'argparse', 'check_generator_alignment', 'check_inventory', 'check_package_boundaries', 'check_package_metadata', 'check_package_path_patch', 'check_public_docs', 'check_required_files', 'check_ros2cs_metadata_portability', 'check_runtime_asmdef', 'check_runtime_files', 'check_runtime_manifest', 'check_runtime_source_patches', 'core_runtime_has_forbidden_tokens', 'dataclass', 'file_sha256', 'fresh_project_acceptance_binding_matches_manifest', 'fresh_project_acceptance_passed', 'fresh_project_acceptance_record_is_valid', 'fresh_project_acceptance_status', 'hashlib', 'inventory_category_counts_match', 'is_sha256', 'iter_files', 'json', 'load_json', 'main', 'os', 'parse_args', 'print_results', 'published_runtime_is_not_prototype', 're', 'read_optional_text', 'rel', 'run_checks', 'subprocess', 'sys', 'unity_editor_using_is_guarded']

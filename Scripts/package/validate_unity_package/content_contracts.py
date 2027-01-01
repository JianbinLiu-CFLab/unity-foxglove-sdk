"""Public-content, sample-hygiene, and naming checks."""

from __future__ import annotations

from Scripts.package.package_catalog import iter_package_roots

from .foundation import *

PACKAGE_MANIFEST_MILESTONE_PATTERN = re.compile(r"(?i)\b(?:phase|plan)\s*\d+")


def check_forbidden_public_content(
    results: list[CheckResult],
    samples_files: list[Path] | None = None,
    docs_files: list[Path] | None = None,
) -> None:
    """Scan public docs, samples, and package manifest descriptions for forbidden markers."""
    samples_files = samples_files if samples_files is not None else list(iter_files(SAMPLES))
    docs_files = docs_files if docs_files is not None else list(iter_files(DOCS))
    package_readme = PACKAGE / "README.md"
    offenders: list[str] = []
    paths = samples_files + docs_files
    if package_readme.is_file():
        paths.append(package_readme)
    for path in paths:
        if path.suffix.lower() not in {".md", ".json", ".cs", ".unity", ".asset", ".inputactions", ".xml"}:
            continue
        text = path.read_text(encoding="utf-8", errors="replace")
        for match in FORBIDDEN_PUBLIC_SCAN_PATTERN.finditer(text):
            label = FORBIDDEN_PUBLIC_LABELS_BY_GROUP.get(match.lastgroup or "", "forbidden marker")
            offenders.append(f"{rel(path)} ({label})")
    packages_dir = ROOT / "Packages"
    package_roots = (
        list(iter_package_roots(packages_dir))
        if packages_dir.is_dir() and path_is_relative_to(PACKAGE, packages_dir)
        else ([PACKAGE] if (PACKAGE / "package.json").is_file() else [])
    )
    for pkg_root in package_roots:
        manifest_path = pkg_root / "package.json"
        if not manifest_path.is_file():
            continue
        try:
            manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        except (OSError, json.JSONDecodeError):
            continue
        if not isinstance(manifest, dict):
            continue
        display_path = rel(manifest_path) if path_is_relative_to(manifest_path, ROOT) else manifest_path.name
        if PACKAGE_MANIFEST_MILESTONE_PATTERN.search(str(manifest.get("description", ""))):
            offenders.append(f"{display_path} (internal milestone number in description)")
        samples = manifest.get("samples", [])
        if isinstance(samples, list):
            for sample in samples:
                if isinstance(sample, dict) and PACKAGE_MANIFEST_MILESTONE_PATTERN.search(
                    str(sample.get("description", ""))
                ):
                    offenders.append(f"{display_path} (internal milestone number in sample description)")
    add(
        results,
        "public docs/samples have no forbidden markers",
        not offenders,
        "; ".join(offenders[:MAX_REPORTED_OFFENDERS]) if offenders else "no forbidden markers found",
    )


def check_forbidden_sample_artifacts(results: list[CheckResult], samples_entries: list[Path] | None = None) -> None:
    """Reject generated, local, or benchmark files from package samples."""
    samples_entries = samples_entries if samples_entries is not None else list(SAMPLES.rglob("*"))
    offenders: set[Path] = set()
    for path in samples_entries:
        relative_parts = path.relative_to(SAMPLES).parts
        forbidden_index = next(
            (index for index, part in enumerate(relative_parts) if part in FORBIDDEN_SAMPLE_PARTS),
            None,
        )
        if forbidden_index is not None:
            offenders.add(SAMPLES.joinpath(*relative_parts[: forbidden_index + 1]))
            continue
        if path.name in FORBIDDEN_SAMPLE_NAMES:
            offenders.add(path)
            continue
        if any(pattern.match(path.name) for pattern in FORBIDDEN_SAMPLE_NAME_PATTERNS):
            offenders.add(path)
    offender_list = sorted(rel(path) for path in offenders)
    add(
        results,
        "samples contain no generated/local artifacts",
        not offender_list,
        "; ".join(offender_list[:MAX_REPORTED_OFFENDERS]) if offender_list else "no forbidden sample artifacts",
    )


def check_package_build_artifacts(results: list[CheckResult], package_entries: list[Path] | None = None) -> None:
    """Reject build/cache directories from the release package tree."""
    package_entries = package_entries if package_entries is not None else list(PACKAGE.rglob("*"))
    forbidden_dirs = PACKAGE_BUILD_DIRECTORY_NAMES
    offenders: list[str] = []
    for path in package_entries:
        if path.name.casefold() in forbidden_dirs and path.is_dir():
            offenders.append(rel(path))
    add(
        results,
        "package contains no build/cache directories",
        not offenders,
        "; ".join(offenders[:MAX_REPORTED_OFFENDERS]) if offenders else "no build/cache directories",
    )


def check_manual_phase_service_guards(results: list[CheckResult], demo_entries: list[Path] | None = None) -> None:
    """Reject active phase-only TerunService demo endpoints in committed Unity project scripts."""
    demo_entries = demo_entries if demo_entries is not None else list(UNITY_DEMO_SCRIPTS.rglob("*.cs"))
    offenders: list[str] = []
    for path in demo_entries:
        if not path.is_file():
            continue
        text = path.read_text(encoding="utf-8", errors="replace")
        for line_number, line in enumerate(text.splitlines(), start=1):
            stripped = line.lstrip()
            if stripped.startswith("//"):
                continue
            if '[TerunService("/phase141d/' in stripped:
                offenders.append(f"{rel(path)}:{line_number}")
    add(
        results,
        "manual phase TerunService demos stay disabled",
        not offenders,
        "; ".join(offenders[:MAX_REPORTED_OFFENDERS]) if offenders else "no active phase-only TerunService demos",
    )


def check_validation_naming(results: list[CheckResult], package_files: list[Path] | None = None) -> None:
    """Reject new Phase-number-prefixed runtime validation source filenames."""
    runtime_tests = PACKAGE / "Tests" / "Runtime"
    if package_files is None:
        runtime_files = list(iter_files(runtime_tests))
    else:
        runtime_files = [
            path
            for path in package_files
            if path.is_file() and path_is_relative_to(path, runtime_tests)
        ]

    offenders: list[str] = []
    for path in runtime_files:
        match = VALIDATION_PHASE_FILENAME_RE.match(path.name)
        if match is None:
            continue

        phase = int(match.group("phase"))
        trailing = match.group("trailing")
        index_match = VALIDATION_PHASE_FILENAME_INDEX_RE.match(trailing)
        index = int(index_match.group("index")) if index_match is not None else None
        if phase > LEGACY_VALIDATION_FILENAME_CUTOFF_PHASE:
            offenders.append(rel(path))
        elif phase == LEGACY_VALIDATION_FILENAME_CUTOFF_PHASE and (
            trailing == "" or index is None or index >= LEGACY_VALIDATION_FILENAME_CUTOFF_INDEX
        ):
            offenders.append(rel(path))

    add(
        results,
        "runtime validation source filenames are descriptive",
        not offenders,
        "; ".join(offenders[:MAX_REPORTED_OFFENDERS])
        if offenders
        else "no new Phase-number-prefixed validation filenames",
    )


def check_google_protobuf_collision(results: list[CheckResult]) -> None:
    """Ensure Google.Protobuf plugin asmdefs do not collide with DLL names."""
    plugin_dir = PACKAGE / "Plugins" / "Google.Protobuf"
    dll_stems = {
        p.stem.casefold()
        for p in plugin_dir.iterdir()
        if p.is_file() and p.suffix.casefold() == ".dll"
    }
    asmdef_files = [
        p
        for p in plugin_dir.iterdir()
        if p.is_file() and p.suffix.casefold() == ".asmdef"
    ]
    filename_collisions = [
        rel(p) for p in asmdef_files if p.stem.casefold() in dll_stems
    ]

    name_collisions: list[str] = []
    for asmdef in asmdef_files:
        try:
            name = json.loads(asmdef.read_text(encoding="utf-8")).get("name")
        except Exception:
            continue
        if isinstance(name, str) and name.casefold() in dll_stems:
            name_collisions.append(f"{rel(asmdef)} name={name}")

    offenders = filename_collisions + name_collisions
    add(results, "Google.Protobuf DLL/asmdef naming", not offenders, "; ".join(offenders) if offenders else "no collision")



def _read_text_with_bom_detection(path: Path) -> str:
    """Read text matching C# File.ReadAllText BOM detection for UTF-32, UTF-16, and UTF-8."""
    raw = path.read_bytes()
    if raw.startswith((b"\x00\x00\xfe\xff", b"\xff\xfe\x00\x00")):
        return raw.decode("utf-32")
    if raw.startswith((b"\xff\xfe", b"\xfe\xff")):
        return raw.decode("utf-16")
    if raw.startswith(b"\xef\xbb\xbf"):
        return raw.decode("utf-8-sig")
    return raw.decode("utf-8")


def check_sample_hygiene_and_layout(results: list[CheckResult]) -> None:
    """Verify sample file layout, forbidden directories, generated files, and absolute-path hygiene."""
    basic = SAMPLES / "BasicVisualization"
    full = SAMPLES / "FullDemoVisualization"
    maze = SAMPLES / "Virtual LiDAR Maze Demo"
    bridge_sample = ROS2_BRIDGE_PACKAGE / "Samples~" / "Ros2BridgeSample"

    missing_required: list[str] = []
    for path in (
        basic / "README.md",
        basic / "Scenes" / "BasicVisualization.unity",
        full / "README.md",
        bridge_sample / "README.md",
        bridge_sample / "FoxgloveRos2BridgeLayout.json",
        bridge_sample / "Scripts" / "Ros2BridgeSampleController.cs",
        bridge_sample / "Scripts" / "Ros2BridgeSampleLaserScan.cs",
        bridge_sample / "Scripts" / "Ros2BridgeSamplePointCloud.cs",
        maze / "README.md",
    ):
        if not path.is_file():
            missing_required.append(rel(path))
    add(
        results,
        "samples include required layout and guide files",
        not missing_required,
        "; ".join(missing_required) if missing_required else "all sample guides, layouts, and scripts present",
    )

    legacy_basic_layout = basic / "FoxgloveLayout.json"
    add(
        results,
        "Basic sample omits legacy FoxgloveLayout.json",
        not legacy_basic_layout.exists(),
        rel(legacy_basic_layout) if legacy_basic_layout.exists() else "legacy layout absent",
    )

    full_scene = full / "Scenes" / "FullDemoVisualization.unity"
    has_trigger = (
        full_scene.is_file()
        and "Assembly-CSharp::TerunTriggerTelemetrySmoke" in full_scene.read_text(encoding="utf-8", errors="replace")
    )
    add(
        results,
        "FullDemo scene references TerunTriggerTelemetrySmoke",
        has_trigger,
        rel(full_scene) if has_trigger else f"missing TerunTriggerTelemetrySmoke in {rel(full_scene)}",
    )

    common_forbidden_dirs = ("Generated", "TutorialInfo", "Plugins", "Library", "Logs", "Recordings")
    editor_free_samples = (basic, full)
    all_samples = (basic, full, bridge_sample, maze)
    hygiene_offenders: list[str] = []
    for sample_dir in all_samples:
        forbidden_dirs = (*common_forbidden_dirs, "Editor") if sample_dir in editor_free_samples else common_forbidden_dirs
        for name in forbidden_dirs:
            candidate = sample_dir / name
            if candidate.exists():
                hygiene_offenders.append(rel(candidate))
        if sample_dir.is_dir():
            for cs_file in sample_dir.rglob("*.cs"):
                if "_Terun" in cs_file.name:
                    hygiene_offenders.append(rel(cs_file))
    add(
        results,
        "samples omit forbidden directories and _Terun scripts",
        not hygiene_offenders,
        "; ".join(hygiene_offenders[:MAX_REPORTED_OFFENDERS]) if hygiene_offenders else "no forbidden sample dirs or _Terun scripts",
    )

    abs_extensions = {
        ".asmdef", ".asset", ".controller", ".cs", ".inputactions", ".json",
        ".mat", ".md", ".meta", ".prefab", ".txt", ".unity", ".xml",
    }
    windows_root = str(ROOT).replace("/", "\\")
    unix_root = str(ROOT).replace("\\", "/")
    demo_root = ROOT / "Unity2Foxglove"
    scan_targets = (
        *all_samples,
        demo_root / "README.md",
        demo_root / "Assets",
        demo_root / "Packages",
        demo_root / "ProjectSettings",
        demo_root / "Configs",
        demo_root / "Docs",
    )
    abs_offenders: list[str] = []
    for target in scan_targets:
        if not target.exists():
            continue
        files = (target,) if target.is_file() else (p for p in target.rglob("*") if p.is_file())
        for path in files:
            if path.suffix.lower() not in abs_extensions:
                continue
            try:
                text = _read_text_with_bom_detection(path)
            except (OSError, UnicodeDecodeError):
                continue
            if windows_root in text or unix_root in text:
                abs_offenders.append(rel(path))
    add(
        results,
        "samples and demo project omit repo-root absolute paths",
        not abs_offenders,
        "; ".join(abs_offenders[:MAX_REPORTED_OFFENDERS]) if abs_offenders else "no repo-root absolute paths found",
    )


_COMMITTED_SECRET_FIELDS = (
    "_certificatePassword",
    "_sharedToken",
    "_replayCursorBridgeToken",
)
_SERIALIZED_UNITY_ASSET_EXTENSIONS = frozenset({".unity", ".prefab", ".asset"})


def check_committed_manager_secrets(results: list[CheckResult]) -> None:
    """Reject plaintext manager tokens or passwords serialized in Unity assets."""
    search_roots = (
        ROOT / "Assets",
        ROOT / "Packages",
        ROOT / "ProjectSettings",
        ROOT / "Unity2Foxglove" / "Assets",
        ROOT / "Unity2Foxglove" / "Packages",
        ROOT / "Unity2Foxglove" / "ProjectSettings",
    )
    found_root = False
    checked_any = False
    offenders: list[str] = []
    for search_root in search_roots:
        if not search_root.is_dir():
            continue
        found_root = True
        for path in search_root.rglob("*"):
            if not path.is_file() or path.suffix.lower() not in _SERIALIZED_UNITY_ASSET_EXTENSIONS:
                continue
            try:
                text = _read_text_with_bom_detection(path)
            except (OSError, UnicodeDecodeError) as exc:
                offenders.append(f"{rel(path)} (unreadable: {exc.__class__.__name__})")
                continue
            checked_any = True
            for line in text.splitlines():
                trimmed = line.strip()
                for field in _COMMITTED_SECRET_FIELDS:
                    prefix = field + ":"
                    if not trimmed.startswith(prefix):
                        continue
                    value = trimmed[len(prefix):].strip()
                    if value and value != '""':
                        offenders.append(f"{rel(path)} ({field})")
    add(
        results,
        "serialized Unity assets omit committed manager secrets",
        found_root and checked_any and not offenders,
        "; ".join(offenders[:MAX_REPORTED_OFFENDERS])
        if offenders
        else (
            "no committed manager secrets found"
            if found_root and checked_any
            else "no serialized Unity asset roots or assets scanned"
        ),
    )


def check_source_utf8_hygiene(results: list[CheckResult]) -> None:
    """Reject UTF-8 BOMs, placeholder XML tokens, and known mojibake in source files."""
    extensions = {".cs", ".py", ".md"}
    forbidden = (
        "Summary text" + " for this member",
        "TODO " + "XML",
        "TODO " + "placeholder",
        "\ufffd",
        "\u922b",
        "\u951f",
    )
    bom_files: list[str] = []
    polluted: list[str] = []
    unreadable: list[str] = []
    for search_root in (ROOT / "Packages", ROOT / "Scripts", ROOT / "Unity2Foxglove" / "Assets" / "Samples"):
        if not search_root.is_dir():
            continue
        for path in search_root.rglob("*"):
            if not path.is_file() or path.suffix.lower() not in extensions:
                continue
            try:
                raw = path.read_bytes()
            except OSError as exc:
                unreadable.append(f"READ_ERROR:{rel(path)} ({exc.__class__.__name__})")
                continue
            if raw.startswith(b"\xef\xbb\xbf"):
                bom_files.append(rel(path))
            text = raw.decode("utf-8", errors="replace")
            if any(token in text for token in forbidden):
                polluted.append(rel(path))
    offenders = (
        [f"BOM:{p}" for p in bom_files[:MAX_REPORTED_OFFENDERS]]
        + [f"TOKEN:{p}" for p in polluted[:MAX_REPORTED_OFFENDERS]]
        + unreadable[:MAX_REPORTED_OFFENDERS]
    )
    add(
        results,
        "tracked source files omit UTF-8 BOM and mojibake tokens",
        not bom_files and not polluted and not unreadable,
        "; ".join(offenders[:MAX_REPORTED_OFFENDERS]) if offenders else "no BOM or mojibake tokens found",
    )


__all__ = [
    'check_committed_manager_secrets',
    'check_source_utf8_hygiene',
    'check_forbidden_public_content',
    'check_forbidden_sample_artifacts',
    'check_google_protobuf_collision',
    'check_manual_phase_service_guards',
    'check_package_build_artifacts',
    'check_sample_hygiene_and_layout',
    'check_validation_naming',
]

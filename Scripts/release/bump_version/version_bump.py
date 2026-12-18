from __future__ import annotations
from .foundation import *
_PHASE192_FACADE_FILE = __import__("pathlib").Path(__file__).resolve().parents[1] / "bump_version.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _PHASE192_FACADE_FILE

class VersionBump:
    """Coordinates all package-version edits for one target release."""

    RELEASE_PIN_EXCLUSIONS = {
        "docs/releases",
        "Scripts/release/regression_checks/test_release_tooling/version_bump_tests.py",
    }

    def __init__(self, root: Path, version: str, release_date: str, dry_run: bool) -> None:
        """Store the release context and initialize the change log."""
        self.root = root
        self.version = version
        self.release_date = release_date
        self.dry_run = dry_run
        self.changes: list[PlannedChange] = []
        self._original_files: dict[Path, bytes | None] = {}

    def rel(self, path: Path) -> str:
        """Format a path relative to the repository root for console output."""
        return path.relative_to(self.root).as_posix()

    def read(self, path: Path) -> str:
        """Read a UTF-8 text file."""
        return path.read_text(encoding="utf-8")

    def write_if_changed(self, path: Path, content: str, action: str) -> None:
        """Record and optionally write a file when the generated content differs."""
        original = self.read(path) if path.exists() else None
        if original == content:
            return

        self.changes.append(PlannedChange(path, action))
        if not self.dry_run:
            self._original_files.setdefault(path, path.read_bytes() if path.is_file() else None)
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(content, encoding="utf-8", newline="\n")

    def find_unplanned_release_pins(self, old_version: str) -> list[str]:
        """Find old-version references outside the planned release update set."""
        planned = {self.rel(change.path) for change in self.changes}
        unplanned: list[str] = []
        try:
            repository_root = subprocess.run(
                ["git", "-C", str(self.root), "rev-parse", "--show-toplevel"],
                check=True,
                capture_output=True,
                text=True,
                encoding="utf-8",
            ).stdout.strip()
            if Path(repository_root).resolve() != self.root.resolve():
                raise subprocess.CalledProcessError(1, "git rev-parse")
            tracked = subprocess.run(
                ["git", "-C", str(self.root), "ls-files", "-z"],
                check=True,
                capture_output=True,
            ).stdout.split(b"\0")
            paths = [self.root / Path(item.decode("utf-8")) for item in tracked if item]
        except (OSError, subprocess.CalledProcessError, UnicodeDecodeError):
            paths = [path for path in self.root.rglob("*") if path.is_file()]
        for path in paths:
            relative = self.rel(path)
            if relative == "build" or relative.startswith("build/") or relative.startswith(".git/"):
                continue
            if relative.startswith("Plan/"):
                continue
            if any(relative == excluded or relative.startswith(excluded + "/") for excluded in self.RELEASE_PIN_EXCLUSIONS):
                continue
            try:
                data = path.read_bytes()
                if b"\0" in data:
                    continue
                text = data.decode("utf-8")
            except (OSError, UnicodeDecodeError):
                continue
            if re.search(rf"(?<![0-9.]){re.escape(old_version)}(?![0-9.])", text) and relative not in planned:
                unplanned.append(relative)
        return sorted(unplanned)

    def _restore_on_failure(self) -> None:
        """Restore every file touched by a failed non-dry bump."""
        if self.dry_run:
            return
        for path, original in reversed(tuple(self._original_files.items())):
            if original is None:
                try:
                    path.unlink()
                except FileNotFoundError:
                    pass
            else:
                path.write_bytes(original)

    def sub_exactly_once(self, path: Path, text: str, pattern: str, replacement: str, label: str) -> str:
        """Apply one regex replacement and fail loudly when the target is ambiguous."""
        hits = list(re.finditer(pattern, text))
        if len(hits) != SINGLE_REPLACEMENT:
            raise ValueError(f"Expected one {label} in {self.rel(path)}, found {len(hits)}.")
        return re.sub(pattern, replacement, text, count=SINGLE_REPLACEMENT)

    def package_json_path(self) -> Path:
        """Return the canonical package.json path."""
        return self.root / "Packages/dev.unity2foxglove.sdk/package.json"

    def package_version(self, text: str | None = None, path: Path | None = None) -> str:
        """Read the current semantic version from package.json."""
        path = path or self.package_json_path()
        text = self.read(path) if text is None else text
        data = json.loads(text)
        version = data.get("version")
        if not isinstance(version, str) or not VERSION_RE.match(version):
            raise ValueError(f"Cannot read semantic version from {self.rel(path)}")
        return version

    def replace_version_property(self, old_version: str, text: str | None = None, path: Path | None = None) -> None:
        """Replace the canonical package.json version property."""
        path = path or self.package_json_path()
        text = self.read(path) if text is None else text
        pattern = re.compile(r'("version"\s*:\s*")(\d+\.\d+\.\d+)(")')
        updated, count = pattern.subn(
            lambda m: f"{m.group(VERSION_PROPERTY_PREFIX_GROUP)}{self.version}{m.group(VERSION_PROPERTY_SUFFIX_GROUP)}",
            text,
            count=SINGLE_REPLACEMENT,
        )
        if count != SINGLE_REPLACEMENT:
            raise ValueError(f"Expected one version property in {self.rel(path)}")
        self.write_if_changed(path, updated, f"set package version {old_version} -> {self.version}")

    def update_adapter_dependency(self) -> None:
        """Update every optional package dependency on the core SDK package."""
        for relative in SDK_DEPENDENT_PACKAGE_MANIFESTS:
            path = self.root / relative
            text = self.read(path)
            text = self.sub_exactly_once(
                path,
                text,
                r'("dev\.unity2foxglove\.sdk"\s*:\s*")(\d+\.\d+\.\d+)(")',
                rf"\g<1>{self.version}\g<3>",
                "optional package SDK dependency version",
            )
            self.write_if_changed(
                path,
                text,
                f"update optional package SDK dependency to {self.version}",
            )

    def update_optional_package_readmes(self) -> None:
        """Update optional package README examples that pin the core SDK version."""
        for relative in SDK_DEPENDENT_PACKAGE_READMES:
            path = self.root / relative
            text = self.read(path)
            text = self.sub_exactly_once(
                path,
                text,
                r'("dev\.unity2foxglove\.sdk"\s*:\s*")(\d+\.\d+\.\d+)(")',
                rf"\g<1>{self.version}\g<3>",
                "optional package README SDK dependency version",
            )
            self.write_if_changed(
                path,
                text,
                f"update optional package README SDK dependency to {self.version}",
            )

    def update_phase16_assertions(self) -> None:
        """Update release metadata assertions used by the runtime package validator."""
        adapter_pattern = r'(\\\"dev\.unity2foxglove\.sdk\\\": \\\")([0-9]+\.[0-9]+\.[0-9]+)(\\\")'
        phase16_paths = (
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase16Validation.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Phase16Validation/IsPythonDocstringLine.cs",
        )
        matches = []
        for path in phase16_paths:
            if not path.is_file():
                continue
            text = self.read(path)
            if re.search(adapter_pattern, text) and re.search(r'(version: \\")([0-9]+\.[0-9]+\.[0-9]+)(\\")', text):
                matches.append((path, text))
        if len(matches) != SINGLE_REPLACEMENT:
            raise ValueError("Expected one Phase16 release assertion file, found " + str(len(matches)) + ".")

        path, text = matches[0]
        text = self.sub_exactly_once(
            path,
            text,
            adapter_pattern,
            rf"\g<1>{self.version}\g<3>",
            "Phase16 ROS2 adapter dependency assertion",
        )
        text = self.sub_exactly_once(
            path,
            text,
            r'(version: \\")([0-9]+\.[0-9]+\.[0-9]+)(\\")',
            rf"\g<1>{self.version}\g<3>",
            "Phase16 CITATION version assertion",
        )
        text = self.sub_exactly_once(
            path,
            text,
            r'(date-released: \\")([0-9]{4}-[0-9]{2}-[0-9]{2})(\\")',
            rf"\g<1>{self.release_date}\g<3>",
            "Phase16 CITATION release date assertion",
        )
        self.write_if_changed(path, text, f"update Phase16 release assertions to {self.version}")

    def update_core_sdk_dependency_assertions(self) -> None:
        """Update validation anchors that assert the adapter's SDK dependency."""
        bracket_assertion_paths = [
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase107Validation.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase108Validation.cs",
        ]
        for path in bracket_assertion_paths:
            text = self.read(path)
            text = self.sub_exactly_once(
                path,
                text,
                r'(\["dev\.unity2foxglove\.sdk"\]\s*==\s*")(\d+\.\d+\.\d+)(")',
                rf"\g<1>{self.version}\g<3>",
                "core SDK dependency assertion",
            )
            self.write_if_changed(path, text, f"update core SDK dependency assertion to {self.version}")

        literal_assertion_paths = [
            (
                self.root / "Scripts/ros2forunity/windows/humble/validate_ros2forunity_package.py",
                self.root / "Scripts/ros2forunity/windows/humble/validate_ros2forunity_package/package_metadata.py",
            ),
            (
                self.root / "Scripts/ros2forunity/windows/jazzy/validate_ros2forunity_package.py",
                self.root / "Scripts/ros2forunity/windows/jazzy/validate_ros2forunity_package/package_metadata.py",
            ),
            (
                self.root / "Scripts/ros2forunity/windows/lyrical/validate_ros2forunity_package.py",
                self.root / "Scripts/ros2forunity/windows/lyrical/validate_ros2forunity_package/package_metadata.py",
            ),
        ]
        literal_pattern = r'("dev\.unity2foxglove\.sdk": ")([0-9]+\.[0-9]+\.[0-9]+)(")'
        for candidates in literal_assertion_paths:
            matches = []
            for path in candidates:
                if not path.is_file():
                    continue
                text = self.read(path)
                if re.search(literal_pattern, text):
                    matches.append((path, text))
            if len(matches) != SINGLE_REPLACEMENT:
                raise ValueError("Expected one ROS2 For Unity package metadata file, found " + str(len(matches)) + ".")

            path, text = matches[0]
            text = self.sub_exactly_once(
                path,
                text,
                literal_pattern,
                rf"\g<1>{self.version}\g<3>",
                "core SDK dependency literal assertion",
            )
            self.write_if_changed(path, text, f"update core SDK dependency literal to {self.version}")

    def update_package_matrix_assertions(self, old_version: str) -> None:
        """Update package-matrix validators that pin the current SDK release."""
        paths = (
            self.root / "Scripts/package/validate_unity_package/package_contracts.py",
            self.root / "Scripts/package/validate_phase186_package_matrix.py",
            self.root / "Scripts/package/validate_rerun_package.py",
            self.root / "Scripts/package/regression_checks/test_validate_unity_package/package_structure_tests.py",
            self.root / "Scripts/package/regression_checks/test_validate_phase186_package_matrix/package_manifest_tests.py",
            self.root / "Scripts/package/regression_checks/test_validate_phase186_package_matrix/cross_package_boundary_tests.py",
            self.root / "Scripts/package/regression_checks/test_validate_rerun_package.py",
        )
        pattern = re.compile(rf"(?<![0-9.]){re.escape(old_version)}(?![0-9.])")
        for path in paths:
            if not path.is_file():
                continue
            text = self.read(path)
            updated, count = pattern.subn(self.version, text)
            if count == 0:
                if re.search(rf"(?<![0-9.]){re.escape(self.version)}(?![0-9.])", text):
                    continue
                raise ValueError(f"Expected one package-matrix version set in {self.rel(path)}, found 0.")
            self.write_if_changed(path, updated, f"update package-matrix SDK version to {self.version}")

    def update_packages_lock(self) -> None:
        """Synchronize local Unity consumer SDK dependency pins in packages-lock.json."""
        path = self.root / "Unity2Foxglove/Packages/packages-lock.json"
        try:
            data = json.loads(self.read(path))
        except (OSError, json.JSONDecodeError) as exc:
            raise ValueError(f"Cannot parse {self.rel(path)}: {exc}") from exc
        dependencies = data.get("dependencies") if isinstance(data, dict) else None
        if not isinstance(dependencies, dict):
            raise ValueError(f"Expected dependencies object in {self.rel(path)}")

        package_names = (
            "dev.unity2foxglove.ros2bridge",
            "dev.unity2foxglove.ros2forunity",
        )
        for package_name in package_names:
            package_data = dependencies.get(package_name)
            package_dependencies = package_data.get("dependencies") if isinstance(package_data, dict) else None
            if not isinstance(package_dependencies, dict) or "dev.unity2foxglove.sdk" not in package_dependencies:
                raise ValueError(
                    f"Expected {package_name} SDK dependency in {self.rel(path)}"
                )
            package_dependencies["dev.unity2foxglove.sdk"] = self.version

        updated = json.dumps(data, indent=2, ensure_ascii=False) + "\n"
        self.write_if_changed(path, updated, f"update Unity consumer lockfile SDK dependencies to {self.version}")

    def update_imported_sample_paths(self, old_version: str) -> None:
        """Update maintained Unity sample references to the released version path."""
        paths = (
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138Validation.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138HValidation.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138IValidation.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138MValidation.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxRunMessagePackArtifactAcceptanceValidation.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Unit/Architecture/UnityDemoSamplesAssetsTests.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/EditorSchemaAndSampleReviewTests.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/WorkstreamFClosureTests.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Unit/SdkRosBoundaryValidation/RosFreeCoreProductionBoundaryTests.cs",
            self.root / "Scripts/samples/regression_checks/test_sample_sync_tooling/bridge_sample_tests.py",
        )
        del old_version
        maze_path_pattern = re.compile(
            r"(Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/)"
            r"\d+\.\d+\.\d+"
            r"(/Virtual LiDAR Maze Demo)"
        )
        maze_segments_pattern = re.compile(
            r'("Unity2Foxglove SDK",\s*")\d+\.\d+\.\d+('
            r'"\s*,\s*"Virtual LiDAR Maze Demo")'
        )
        full_demo_path_pattern = re.compile(
            r"(build/phase185/imported-full-demo/Assets/Samples/Unity2Foxglove SDK/)"
            r"\d+\.\d+\.\d+"
            r"(/Full Demo Visualization/Scripts)"
        )
        for path in paths:
            if not path.is_file():
                continue
            text = self.read(path)
            updated = maze_path_pattern.sub(rf"\g<1>{self.version}\g<2>", text)
            updated = maze_segments_pattern.sub(rf"\g<1>{self.version}\g<2>", updated)
            updated = full_demo_path_pattern.sub(rf"\g<1>{self.version}\g<2>", updated)
            self.write_if_changed(
                path,
                updated,
                f"update imported sample path to {self.version}",
            )

    # README exposes only the current release; historical notes remain in docs/releases.
    KEEP_RELEASE_NOTES = 1

    def update_readme(self, old_version: str) -> None:
        """Update root README badges and release-note links for the target version."""
        path = self.root / "README.md"
        text = self.read(path)
        old = re.escape(old_version)
        text = self.sub_exactly_once(
            path,
            text,
            rf"(?m)^(\[!\[Release\]\(https://img\.shields\.io/badge/release-)v{old}(-green\)\]\([^)]+\))$",
            rf"\g<1>v{self.version}\g<2>",
            "README release badge",
        )
        text = self.sub_exactly_once(
            path,
            text,
            rf"(?m)^(.*Windows is verified for )v{old}(;.*)$",
            rf"\g<1>v{self.version}\g<2>",
            "README verified Windows version note",
        )

        release_note_link = (
            r"\[v(?P<ver>\d+\.\d+\.\d+) release notes\]"
            r"\(docs/releases/RELEASE_NOTES_v(?P=ver)\.md\)"
        )
        release_note_re = re.compile(release_note_link)
        current_release_note = (
            f"[v{self.version} release notes]"
            f"(docs/releases/RELEASE_NOTES_v{self.version}.md)"
        )
        text = self.sub_exactly_once(
            path,
            text,
            rf"\[v{old} release notes\]"
            rf"\(docs/releases/RELEASE_NOTES_v{old}\.md\)",
            current_release_note,
            "README current release-note link",
        )

        # Keep the first link in place (inline navigation or a legacy bullet) and
        # remove only historical standalone bullets. Ambiguous inline duplicates
        # fail closed instead of silently corrupting prose.
        hits = list(release_note_re.finditer(text))
        if len(hits) > self.KEEP_RELEASE_NOTES:
            for hit in reversed(hits[self.KEEP_RELEASE_NOTES :]):
                line_start = text.rfind("\n", 0, hit.start()) + 1
                line_end = text.find("\n", hit.end())
                if line_end < 0:
                    line_end = len(text)
                line = text[line_start:line_end].rstrip("\r")
                if line != "- " + hit.group(0):
                    raise ValueError(
                        "Historical README release-note links must be standalone bullets "
                        f"in {self.rel(path)}."
                    )
                remove_end = line_end + (1 if line_end < len(text) else 0)
                text = text[:line_start] + text[remove_end:]

        text = re.sub(
            r"(?m)^- \[Release notes archive\]\(docs/releases/\)\r?\n?",
            "",
            text,
        )

        self.write_if_changed(path, text, f"update README version references to {self.version}")

    def update_package_readme(self, old_version: str) -> None:
        """Update the package README verified-version note."""
        path = self.root / "Packages/dev.unity2foxglove.sdk/README.md"
        text = self.read(path)
        text = self.sub_exactly_once(
            path,
            text,
            rf"(?m)^(- Editor \+ Standalone Player\. Windows is verified for )v{re.escape(old_version)}(;.*)$",
            rf"\g<1>v{self.version}\g<2>",
            "package README verified Windows version note",
        )
        self.write_if_changed(path, text, f"update package README verified version to {self.version}")

    def update_citation(self) -> None:
        """Update software citation release metadata."""
        path = self.root / "CITATION.cff"
        text = self.read(path)
        text = self.sub_exactly_once(
            path,
            text,
            r'(?m)^version:\s*"[0-9]+\.[0-9]+\.[0-9]+"\s*$',
            f'version: "{self.version}"',
            "CITATION.cff version",
        )
        text = self.sub_exactly_once(
            path,
            text,
            r'(?m)^date-released:\s*"[0-9]{4}-[0-9]{2}-[0-9]{2}"\s*$',
            f'date-released: "{self.release_date}"',
            "CITATION.cff release date",
        )
        self.write_if_changed(path, text, f"update CITATION.cff metadata to {self.version}")

    def update_changelog(self) -> None:
        """Promote Unreleased notes or insert a stub for the target version."""
        path = self.root / "CHANGELOG.md"
        text = self.read(path)
        heading = f"## {self.version} - "
        if heading in text:
            return

        stub_entry = (
            f"## {self.version} - {self.release_date}\n\n"
            "### Added\n\n"
            "- Version prepared for the next Unity2Foxglove package release.\n\n"
            "### Changed\n\n"
            "- Release notes and package metadata are synchronized for this version.\n\n"
            "### Verified\n\n"
            "- Runtime validation suite should be run before tagging this release.\n"
            "- Release package validation should be run before tagging this release.\n\n"
        )

        unreleased = re.search(
            r"(?ms)^## Unreleased[ \t]*\r?\n(?P<body>.*?)(?=^## \d+\.\d+\.\d+ - )",
            text,
        )
        if unreleased is not None:
            body = unreleased.group("body").strip()
            entry = (
                f"## {self.version} - {self.release_date}\n\n{body}\n\n"
                if body
                else stub_entry
            )
            replacement = "## Unreleased\n\n" + entry
            text = text[: unreleased.start()] + replacement + text[unreleased.end() :]
            self.write_if_changed(path, text, f"promote Unreleased notes to {self.version}")
            return

        insertion = re.search(r"(?m)^---\n\n(?=## \d+\.\d+\.\d+ - )", text)
        if insertion is None:
            raise ValueError(f"Cannot find changelog insertion point in {self.rel(path)}")
        text = text[: insertion.end()] + stub_entry + text[insertion.end() :]
        self.write_if_changed(path, text, f"insert changelog section for {self.version}")

    def create_release_notes(self) -> None:
        """Create a release-note stub for the target version when missing."""
        path = self.root / "docs/releases" / f"RELEASE_NOTES_v{self.version}.md"
        if path.exists():
            return

        content = (
            f"# Unity2Foxglove v{self.version} Release Notes\n\n"
            f"Release date: {self.release_date}\n\n"
            f"Unity2Foxglove v{self.version} prepares the next package release. Replace this summary "
            "with the final user-facing release description before publishing.\n\n"
            "## Highlights\n\n"
            "- Version metadata and release documents have been prepared.\n\n"
            "## Compatibility Notes\n\n"
            "- Existing Unity scenes keep serialized Inspector values unless changed manually.\n\n"
            "## Verification\n\n"
            "Run before publishing the release:\n\n"
            "```bash\n"
            "dotnet run --no-restore --project Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj\n"
            "python Scripts/package/validate_unity_package.py\n"
            "python Scripts/performance/run_baseline.py --quick --output build/performance/release\n"
            "```\n"
        )
        self.write_if_changed(path, content, f"create release notes for {self.version}")

    @contextmanager
    def _transaction_lock(self):
        """Serialize version bumps targeting one repository."""
        lock = self.root / "build" / ".bump_version.lock"
        lock.parent.mkdir(parents=True, exist_ok=True)
        deadline = time.monotonic() + LOCK_WAIT_SECONDS
        acquired = False
        try:
            while not acquired:
                try:
                    with lock.open("x", encoding="utf-8") as handle:
                        handle.write(f"pid={os.getpid()}\n")
                    acquired = True
                except FileExistsError:
                    if time.monotonic() >= deadline:
                        raise RuntimeError(f"Timed out waiting for version bump lock: {self.rel(lock)}")
                    time.sleep(LOCK_POLL_SECONDS)
            yield
        finally:
            if acquired:
                try:
                    lock.unlink()
                except FileNotFoundError:
                    pass

    def run(self) -> int:
        """Apply or report every version-bump edit under one repository lock."""
        with self._transaction_lock():
            return self._run_unlocked()

    def _run_unlocked(self) -> int:
        """Apply or report every version-bump edit without acquiring a lock."""
        try:
            package_json = self.package_json_path()
            package_json_text = self.read(package_json)
            old_version = self.package_version(package_json_text, package_json)
            self.replace_version_property(old_version, package_json_text, package_json)
            self.update_adapter_dependency()
            self.update_phase16_assertions()
            self.update_core_sdk_dependency_assertions()
            self.update_package_matrix_assertions(old_version)
            self.update_packages_lock()
            self.update_imported_sample_paths(old_version)
            self.update_readme(old_version)
            self.update_package_readme(old_version)
            self.update_optional_package_readmes()
            self.update_citation()
            self.update_changelog()
            if old_version != self.version:
                unplanned = self.find_unplanned_release_pins(old_version)
                if unplanned:
                    raise ValueError(
                        "Unplanned release pins found: " + ", ".join(unplanned)
                    )
            self.create_release_notes()
        except Exception:
            self._restore_on_failure()
            raise

        prefix = "[DRY-RUN]" if self.dry_run else "[bump_version]"
        if not self.changes:
            print(f"{prefix} version references are already synchronized for {self.version}.")
            return EXIT_SUCCESS

        print(f"{prefix} planned changes:" if self.dry_run else f"{prefix} updated files:")
        for change in self.changes:
            print(f"  - {self.rel(change.path)}: {change.action}")
        return EXIT_SUCCESS


__all__ = [name for name in globals() if not name.startswith("__")]

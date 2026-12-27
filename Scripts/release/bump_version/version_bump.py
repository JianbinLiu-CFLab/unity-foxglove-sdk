from __future__ import annotations

from .release_documents import *

_PHASE192_FACADE_FILE = __import__("pathlib").Path(__file__).resolve().parents[1] / "bump_version.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _PHASE192_FACADE_FILE


class VersionBump(ReleaseDocumentUpdatesMixin):
    """Coordinates all package-version edits for one target release."""

    RELEASE_PIN_EXCLUSIONS = {
        "docs/releases",
        "Scripts/release/regression_checks/test_release_tooling/version_bump_tests.py",
        "Scripts/release/regression_checks/test_release_tooling/version_bump_contract_tests.py",
        "Scripts/release/regression_checks/test_release_tooling/version_bump_publish_tests.py",
    }

    def __init__(self, root: Path, version: str, release_date: str, dry_run: bool) -> None:
        """Store the release context and initialize the transactional change log."""
        self.root = root
        self.version = version
        self.release_date = release_date
        self.dry_run = dry_run
        self.changes: list[PlannedChange] = []
        self._original_files: dict[Path, bytes | None] = {}
        self._pending_texts: dict[Path, str] = {}
        self._moved_paths: list[tuple[Path, Path]] = []
        self._promoted_changelog_body = ""

    def rel(self, path: Path) -> str:
        """Format a path relative to the repository root for console output."""
        return path.relative_to(self.root).as_posix()

    def read(self, path: Path) -> str:
        """Read a UTF-8 text file, honoring staged in-memory edits during dry runs."""
        if path in self._pending_texts:
            return self._pending_texts[path]
        return path.read_text(encoding="utf-8")

    def write_if_changed(self, path: Path, content: str, action: str) -> None:
        """Record and optionally write a file when the generated content differs."""
        if path in self._pending_texts:
            original: str | None = self._pending_texts[path]
        else:
            original = path.read_text(encoding="utf-8") if path.exists() else None
        if original == content:
            return

        self._pending_texts[path] = content
        existing = next((change for change in self.changes if change.path == path), None)
        if existing is None:
            self.changes.append(PlannedChange(path, action))
        else:
            existing.action = f"{existing.action}; {action}"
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
        """Restore every file and moved path touched by a failed non-dry bump."""
        if self.dry_run:
            return
        failed = []
        for source, destination in reversed(self._moved_paths):
            try:
                if destination.exists() and not source.exists():
                    destination.rename(source)
            except OSError as error:
                failed.append(f"{self.rel(destination)} -> {self.rel(source)} ({error})")
        for path, original in reversed(tuple(self._original_files.items())):
            try:
                if original is None:
                    path.unlink(missing_ok=True)
                else:
                    path.write_bytes(original)
            except OSError as error:
                failed.append(f"{self.rel(path)} ({error})")
        if failed:
            raise RuntimeError("Cannot restore these files, use git to restore them: " + ", ".join(failed))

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
            self.root / "Scripts/package/regression_checks/test_validate_unity_package/package_structure_tests.py",
            self.root / "Scripts/package/regression_checks/test_validate_phase186_package_matrix/package_manifest_tests.py",
            self.root / "Scripts/package/regression_checks/test_validate_phase186_package_matrix/cross_package_boundary_tests.py",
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

        for package_name in ("dev.unity2foxglove.ros2bridge", "dev.unity2foxglove.ros2forunity"):
            package_data = dependencies.get(package_name)
            package_dependencies = package_data.get("dependencies") if isinstance(package_data, dict) else None
            if not isinstance(package_dependencies, dict) or "dev.unity2foxglove.sdk" not in package_dependencies:
                raise ValueError(f"Expected {package_name} SDK dependency in {self.rel(path)}")
            package_dependencies["dev.unity2foxglove.sdk"] = self.version

        updated = json.dumps(data, indent=2, ensure_ascii=False) + "\n"
        self.write_if_changed(path, updated, f"update Unity consumer lockfile SDK dependencies to {self.version}")

    def update_imported_sample_paths(self, old_version: str) -> None:
        """Update maintained Unity sample references to the released version path."""
        paths = (
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138Validation.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138HValidation.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138IValidation.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxRunMessagePackArtifactAcceptanceValidation.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Unit/Architecture/UnityDemoSamplesAssetsTests.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/EditorSchemaAndSampleReviewTests.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/WorkstreamFClosureTests.cs",
            self.root / "Packages/dev.unity2foxglove.sdk/Tests/Unit/SdkRosBoundaryValidation/RosFreeCoreProductionBoundaryTests.cs",
            self.root / "Scripts/samples/regression_checks/test_sample_sync_tooling/bridge_sample_tests.py",
        )
        del old_version
        maze_path_pattern = re.compile(
            r"(Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/)\d+\.\d+\.\d+(/Virtual LiDAR Maze Demo)"
        )
        maze_segments_pattern = re.compile(
            r'("Unity2Foxglove SDK",\s*")\d+\.\d+\.\d+("\s*,\s*"Virtual LiDAR Maze Demo")'
        )
        full_demo_path_pattern = re.compile(
            r"(build/phase185/imported-full-demo/Assets/Samples/Unity2Foxglove SDK/)"
            r"\d+\.\d+\.\d+(/Full Demo Visualization/Scripts)"
        )
        for path in paths:
            if not path.is_file():
                continue
            text = self.read(path)
            updated = maze_path_pattern.sub(rf"\g<1>{self.version}\g<2>", text)
            updated = maze_segments_pattern.sub(rf"\g<1>{self.version}\g<2>", updated)
            updated = full_demo_path_pattern.sub(rf"\g<1>{self.version}\g<2>", updated)
            self.write_if_changed(path, updated, f"update imported sample path to {self.version}")

    def move_imported_sample_directory(self, old_version: str) -> None:
        """Rename the Unity demo imported SDK sample directory and its .meta while keeping its GUID."""
        samples_root = self.root / IMPORTED_SDK_SAMPLE_ROOT
        if old_version == self.version or not samples_root.is_dir():
            return
        old_dir = samples_root / old_version
        new_dir = samples_root / self.version
        old_meta = samples_root / f"{old_version}.meta"
        new_meta = samples_root / f"{self.version}.meta"

        old_present = old_dir.exists() or old_meta.exists()
        new_present = new_dir.exists() or new_meta.exists()
        if old_present and new_present:
            raise ValueError(
                f"Both old and target sample directories exist under {self.rel(samples_root)}: "
                f"{old_version} and {self.version}."
            )
        if not old_present:
            if new_present and (new_dir.is_dir() != new_meta.is_file()):
                raise ValueError(f"Incomplete target sample directory/meta pair for {self.version}.")
            return
        if not old_dir.is_dir() or not old_meta.is_file():
            raise ValueError(
                f"Expected both sample directory and .meta for {old_version} under {self.rel(samples_root)}."
            )

        self.changes.append(PlannedChange(new_dir, f"move imported sample directory {old_version} -> {self.version}"))
        self.changes.append(
            PlannedChange(new_meta, f"move imported sample folder meta {old_version}.meta -> {self.version}.meta")
        )
        if not self.dry_run:
            old_dir.rename(new_dir)
            self._moved_paths.append((old_dir, new_dir))
            old_meta.rename(new_meta)
            self._moved_paths.append((old_meta, new_meta))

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

    def update_files(self) -> None:
        """Make or plan all edits of the release."""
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
        self.move_imported_sample_directory(old_version)
        self.update_readme(old_version)
        self.update_install_doc_urls()
        self.update_package_readme(old_version)
        self.update_citation()
        self.update_changelog()
        if old_version != self.version:
            unplanned = self.find_unplanned_release_pins(old_version)
            if unplanned:
                raise ValueError("Unplanned release pins found: " + ", ".join(unplanned))
        self.create_release_notes()

    def run(self) -> int:
        """Apply or report every version-bump edit under one repository lock."""
        with self._transaction_lock():
            return self._run_unlocked()

    def _run_unlocked(self) -> int:
        """Apply or report every version-bump edit without acquiring a lock."""
        try:
            self.update_files()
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

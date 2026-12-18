from .foundation import *

class VersionBumpTests(unittest.TestCase):
    """Regression coverage for release version synchronization."""

    def setUp(self) -> None:
        """Load a fresh bump_version module for each test."""
        self.bump_module = load_module("bump_version_under_test", BUMP_VERSION_PATH)

    def test_load_module_cleans_partial_module_after_exec_failure(self) -> None:
        """Syntax/import failures should not leave a partial module registered."""
        with tempfile.TemporaryDirectory() as temp:
            broken = Path(temp) / "broken.py"
            broken.write_text("raise RuntimeError('boom')\n", encoding="utf-8")

            with self.assertRaises(RuntimeError):
                load_module("broken_release_tool_under_test", broken)

        self.assertNotIn("broken_release_tool_under_test", module_registry())

    def test_update_readme_keeps_only_current_release_note_without_corruption(self) -> None:
        """Keep one current release note and remove archive navigation from README."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            readme = root / "README.md"
            readme.write_text(
                "\n".join(
                    [
                        "header",
                        "[![Release](https://img.shields.io/badge/release-v1.9.4-green)](https://example.test/releases)",
                        "- A pure C# WebSocket server for Unity Editor and Standalone Player. Windows is verified for v1.9.4; macOS/Linux are intended targets but not yet verified.",
                        "Historical note: upgraded from release-v1.9.4 after verified for v1.9.4 acceptance.",
                        "- [v1.9.4 release notes](docs/releases/RELEASE_NOTES_v1.9.4.md)",
                        "- [v1.9.3 release notes](docs/releases/RELEASE_NOTES_v1.9.3.md)",
                        "- [v1.9.2 release notes](docs/releases/RELEASE_NOTES_v1.9.2.md)",
                        "- [v1.9.1 release notes](docs/releases/RELEASE_NOTES_v1.9.1.md)",
                        "- [Release notes archive](docs/releases/)",
                        "footer",
                    ]
                )
                + "\n",
                encoding="utf-8",
            )

            bump = self.bump_module.VersionBump(root, "2.0.0", "2026-06-08", False)
            bump.update_readme("1.9.4")

            text = readme.read_text(encoding="utf-8")
            self.assertIn("release-v2.0.0-green", text)
            self.assertIn("Windows is verified for v2.0.0;", text)
            self.assertIn("Historical note: upgraded from release-v1.9.4 after verified for v1.9.4 acceptance.", text)
            self.assertIn("- [v2.0.0 release notes](docs/releases/RELEASE_NOTES_v2.0.0.md)", text)
            self.assertNotIn("RELEASE_NOTES_v1.9.4", text)
            self.assertNotIn("RELEASE_NOTES_v1.9.3", text)
            self.assertNotIn("RELEASE_NOTES_v1.9.2", text)
            self.assertNotIn("RELEASE_NOTES_v1.9.1", text)
            self.assertNotIn("- [Release notes archive](docs/releases/)", text)
            self.assertEqual(text.count("release notes](docs/releases/RELEASE_NOTES_v"), 1)
            self.assertIn("footer", text)

    def test_root_readme_links_only_the_package_release(self) -> None:
        """The public README should expose exactly the current package release note."""
        package_path = ROOT / "Packages/dev.unity2foxglove.sdk/package.json"
        package_bytes = package_path.read_bytes()
        package = json.loads(package_bytes.decode("utf-8"))
        version = package["version"]
        text = (ROOT / "README.md").read_text(encoding="utf-8")
        links = re.findall(
            r"docs/releases/RELEASE_NOTES_v\d+\.\d+\.\d+\.md",
            text,
        )

        self.assertEqual(links, [f"docs/releases/RELEASE_NOTES_v{version}.md"])
        self.assertNotIn("[Release notes archive]", text)

        for dry_run in (True, False):
            bump = self.bump_module.VersionBump(ROOT, version, "2026-11-02", dry_run)
            with contextlib.redirect_stdout(io.StringIO()):
                self.assertEqual(0, bump.run())
            self.assertEqual([], bump.changes)
            self.assertEqual(package_bytes, package_path.read_bytes())

    def test_update_readme_preserves_concise_release_navigation(self) -> None:
        """Update the single inline release link without appending a legacy list."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            readme = root / "README.md"
            readme.write_text(
                "\n".join(
                    [
                        "[![Release](https://img.shields.io/badge/release-v1.9.6-green)](https://example.test/releases)",
                        "Core WebSocket/MCAP: Windows is verified for v1.9.6; other platforms remain pending.",
                        "Release and compliance: [v1.9.6 release notes](docs/releases/RELEASE_NOTES_v1.9.6.md) "
                        "· [Changelog](CHANGELOG.md) · [Third-party notices](THIRD_PARTY_NOTICES.md)",
                    ]
                )
                + "\n",
                encoding="utf-8",
            )

            bump = self.bump_module.VersionBump(root, "1.9.7", "2026-07-20", False)
            bump.update_readme("1.9.6")

            text = readme.read_text(encoding="utf-8")
            self.assertIn("release-v1.9.7-green", text)
            self.assertIn("Windows is verified for v1.9.7;", text)
            self.assertIn(
                "Release and compliance: [v1.9.7 release notes]"
                "(docs/releases/RELEASE_NOTES_v1.9.7.md) · [Changelog]",
                text,
            )
            self.assertNotIn("RELEASE_NOTES_v1.9.6", text)
            self.assertEqual(text.count("release notes](docs/releases/RELEASE_NOTES_v"), 1)
            self.assertFalse(text.rstrip().endswith("release notes](docs/releases/RELEASE_NOTES_v1.9.7.md)"))

    def test_replace_version_property_updates_package_json(self) -> None:
        """The package.json version property should be synchronized."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            path = root / "Packages/dev.unity2foxglove.sdk/package.json"
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(
                '{\n'
                '  "name": "dev.unity2foxglove.sdk",\n'
                '  "version": "1.2.3"\n'
                '}\n',
                encoding="utf-8",
            )

            bump = self.bump_module.VersionBump(root, "9.9.9", "2026-06-08", False)
            bump.replace_version_property("1.2.3", path.read_text(encoding="utf-8"), path)

            text = path.read_text(encoding="utf-8")
            self.assertIn('"version": "9.9.9"', text)
            self.assertNotIn('"version": "1.2.3"', text)

    def test_update_adapter_dependency_syncs_all_optional_packages(self) -> None:
        """Every optional package should depend on the released SDK version."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            paths = [
                root / relative
                for relative in (
                    "Packages/dev.unity2foxglove.ros2forunity/package.json",
                    "Packages/dev.unity2foxglove.ros2bridge/package.json",
                    "Packages/dev.unity2foxglove.remotegateway.win64/package.json",
                    "Packages/dev.unity2foxglove.rerun/package.json",
                )
            ]
            for path in paths:
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(
                    '{\n'
                    '  "dependencies": {\n'
                    '    "dev.unity2foxglove.sdk": "1.2.3"\n'
                    '  }\n'
                    '}\n',
                    encoding="utf-8",
                )

            bump = self.bump_module.VersionBump(root, "9.9.9", "2026-06-08", False)
            bump.update_adapter_dependency()

            for path in paths:
                text = path.read_text(encoding="utf-8")
                self.assertIn('"dev.unity2foxglove.sdk": "9.9.9"', text)
                self.assertNotIn('"dev.unity2foxglove.sdk": "1.2.3"', text)

    def test_update_optional_package_readmes_syncs_rerun_sdk_pin(self) -> None:
        """Optional package README installation snippets should follow core SDK releases."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            readme = root / "Packages/dev.unity2foxglove.rerun/README.md"
            readme.parent.mkdir(parents=True, exist_ok=True)
            readme.write_text(
                '```json\n'
                '{\n'
                '  "dependencies": {\n'
                '    "dev.unity2foxglove.sdk": "1.2.3",\n'
                '    "dev.unity2rerun.sdk": "https://github.com/JianbinLiu-CFLab/unity-rerun-sdk.git?path=/Packages/dev.unity2rerun.sdk#15b45af02d4a437dd620584dfa583db2fc5c0d17"\n'
                '  }\n'
                '}\n'
                '```\n',
                encoding="utf-8",
            )

            bump = self.bump_module.VersionBump(root, "9.9.9", "2026-06-08", False)
            bump.update_optional_package_readmes()

            text = readme.read_text(encoding="utf-8")
            self.assertIn('"dev.unity2foxglove.sdk": "9.9.9"', text)
            self.assertNotIn('"dev.unity2foxglove.sdk": "1.2.3"', text)
            self.assertIn("?path=/Packages/dev.unity2rerun.sdk#15b45af02d4a437dd620584dfa583db2fc5c0d17", text)

    def test_invalid_release_date_is_rejected_before_repository_writes(self) -> None:
        """Release dates must be canonical, real ISO calendar dates."""
        with mock.patch.object(
            sys,
            "argv",
            ["bump_version.py", "2.0.0", "--date", "2026-02-31"],
        ), mock.patch("sys.stderr", new_callable=io.StringIO) as stderr:
            with self.assertRaises(SystemExit) as context:
                self.bump_module.main()

        self.assertEqual(2, context.exception.code)
        self.assertIn("valid YYYY-MM-DD", stderr.getvalue())

    def test_update_phase16_assertions_syncs_release_metadata(self) -> None:
        """Runtime release metadata assertions should move with each release."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            path = root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase16Validation.cs"
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(
                'Assert(adapterPackageJson.Contains("\\"dev.unity2foxglove.sdk\\": \\"1.2.3\\""));\n'
                'Assert(citation.Contains("version: \\"1.2.3\\"")\n'
                '       && citation.Contains("date-released: \\"2026-01-02\\""));\n',
                encoding="utf-8",
            )

            bump = self.bump_module.VersionBump(root, "9.9.9", "2026-06-08", False)
            bump.update_phase16_assertions()

            text = path.read_text(encoding="utf-8")
            self.assertIn('\\"dev.unity2foxglove.sdk\\": \\"9.9.9\\"', text)
            self.assertIn('version: \\"9.9.9\\"', text)
            self.assertIn('date-released: \\"2026-06-08\\"', text)
            self.assertNotIn("1.2.3", text)
            self.assertNotIn("2026-01-02", text)

    def test_update_phase16_assertions_uses_decomposed_contract(self) -> None:
        """Runtime release metadata may live in the decomposed Phase16 section."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            path = root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Phase16Validation/IsPythonDocstringLine.cs"
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(
                r'Assert(adapterPackageJson.Contains("\"dev.unity2foxglove.sdk\": \"1.2.3\""));' + "\n"
                r'Assert(citation.Contains("version: \"1.2.3\"")' + "\n"
                r'       && citation.Contains("date-released: \"2026-01-02\""));' + "\n",
                encoding="utf-8",
            )

            bump = self.bump_module.VersionBump(root, "9.9.9", "2026-06-08", False)
            bump.update_phase16_assertions()

            text = path.read_text(encoding="utf-8")
            self.assertIn(r'\"dev.unity2foxglove.sdk\": \"9.9.9\"', text)
            self.assertIn(r'version: \"9.9.9\"', text)
            self.assertIn(r'date-released: \"2026-06-08\"', text)

    def test_update_core_sdk_dependency_assertions_syncs_validators(self) -> None:
        """Runtime and script validators should assert the released SDK version."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            bracket_paths = [
                root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase107Validation.cs",
                root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase108Validation.cs",
            ]
            literal_paths = [
                root / "Scripts/ros2forunity/windows/humble/validate_ros2forunity_package.py",
                root / "Scripts/ros2forunity/windows/jazzy/validate_ros2forunity_package.py",
                root / "Scripts/ros2forunity/windows/lyrical/validate_ros2forunity_package.py",
            ]
            for path in bracket_paths:
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(
                    'dependencies["dev.unity2foxglove.sdk"] == "1.2.3"\n',
                    encoding="utf-8",
                )
            for path in literal_paths:
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(
                    'dependencies == {"dev.unity2foxglove.sdk": "1.2.3"}\n',
                    encoding="utf-8",
                )

            bump = self.bump_module.VersionBump(root, "9.9.9", "2026-06-08", False)
            bump.update_core_sdk_dependency_assertions()

            for path in [*bracket_paths, *literal_paths]:
                text = path.read_text(encoding="utf-8")
                self.assertIn("9.9.9", text)
                self.assertNotIn("1.2.3", text)

    def test_update_core_sdk_dependency_assertions_uses_decomposed_validators(self) -> None:
        """Release metadata may live in decomposed validator sections."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            bracket_paths = [
                root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase107Validation.cs",
                root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase108Validation.cs",
            ]
            literal_paths = [
                root / "Scripts/ros2forunity/windows/humble/validate_ros2forunity_package/package_metadata.py",
                root / "Scripts/ros2forunity/windows/jazzy/validate_ros2forunity_package/package_metadata.py",
                root / "Scripts/ros2forunity/windows/lyrical/validate_ros2forunity_package/package_metadata.py",
            ]
            for path in bracket_paths:
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(
                    'dependencies["dev.unity2foxglove.sdk"] == "1.2.3"\n',
                    encoding="utf-8",
                )
            for path in literal_paths:
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(
                    'dependencies == {"dev.unity2foxglove.sdk": "1.2.3"}\n',
                    encoding="utf-8",
                )

            bump = self.bump_module.VersionBump(root, "9.9.9", "2026-06-08", False)
            bump.update_core_sdk_dependency_assertions()

            for path in [*bracket_paths, *literal_paths]:
                text = path.read_text(encoding="utf-8")
                self.assertIn("9.9.9", text)
                self.assertNotIn("1.2.3", text)

    def test_update_package_matrix_assertions_syncs_current_release_paths(self) -> None:
        """Package matrix validators should follow the released SDK version."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            paths = [
                root / "Scripts/package/validate_unity_package/package_contracts.py",
                root / "Scripts/package/validate_phase186_package_matrix.py",
            ]
            for path in paths:
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(
                    'expected = "1.2.3"\n'
                    'dependencies = {"dev.unity2foxglove.sdk": "1.2.3"}\n',
                    encoding="utf-8",
                )
            sample_path = root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138HValidation.cs"
            sample_path.parent.mkdir(parents=True, exist_ok=True)
            sample_path.write_text(
                '"Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/1.2.3/Virtual LiDAR Maze Demo/Phase138MazeDemoBootstrap.cs"\n',
                encoding="utf-8",
            )
            phase138_fallback = root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138Validation.cs"
            phase138_fallback.write_text(
                'Path.Combine("Unity2Foxglove SDK", "1.2.3", "Virtual LiDAR Maze Demo");\n',
                encoding="utf-8",
            )
            phase185_evidence = root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxRunMessagePackArtifactAcceptanceValidation.cs"
            phase185_evidence.write_text(
                '"build/phase185/imported-full-demo/Assets/Samples/Unity2Foxglove SDK/1.2.3/Full Demo Visualization/Scripts"\n',
                encoding="utf-8",
            )

            bump = self.bump_module.VersionBump(root, "9.9.9", "2026-06-08", False)
            bump.update_package_matrix_assertions("1.2.3")
            bump.update_imported_sample_paths("1.2.3")

            for path in paths:
                text = path.read_text(encoding="utf-8")
                self.assertNotIn("1.2.3", text)
                self.assertEqual(2, text.count("9.9.9"))
            self.assertIn("Unity2Foxglove SDK/9.9.9/Virtual LiDAR Maze Demo", sample_path.read_text(encoding="utf-8"))
            self.assertIn('"9.9.9"', phase138_fallback.read_text(encoding="utf-8"))
            self.assertIn(
                "Unity2Foxglove SDK/9.9.9/Full Demo Visualization/Scripts",
                phase185_evidence.read_text(encoding="utf-8"),
            )

    def test_update_packages_lock_syncs_only_ros2_sdk_dependency_pins(self) -> None:
        """The release helper should update only the two local SDK lockfile pins."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            lock_path = root / "Unity2Foxglove/Packages/packages-lock.json"
            lock_path.parent.mkdir(parents=True, exist_ok=True)
            lock_path.write_text(
                json.dumps(
                    {
                        "dependencies": {
                            "dev.unity2foxglove.ros2bridge": {
                                "version": "file:../../Packages/dev.unity2foxglove.ros2bridge",
                                "dependencies": {"dev.unity2foxglove.sdk": "1.9.6"},
                            },
                            "dev.unity2foxglove.ros2forunity": {
                                "version": "file:../../Packages/dev.unity2foxglove.ros2forunity",
                                "dependencies": {"dev.unity2foxglove.sdk": "1.9.6"},
                            },
                            "com.unity.collections": {
                                "version": "2.6.5",
                                "dependencies": {"com.unity.mathematics": "1.3.2"},
                            },
                        }
                    },
                    indent=2,
                )
                + "\n",
                encoding="utf-8",
            )

            bump = self.bump_module.VersionBump(root, "1.9.7", "2026-06-08", False)
            bump.update_packages_lock()

            data = json.loads(lock_path.read_text(encoding="utf-8"))
            dependencies = data["dependencies"]
            self.assertEqual(
                "1.9.7",
                dependencies["dev.unity2foxglove.ros2bridge"]["dependencies"]["dev.unity2foxglove.sdk"],
            )
            self.assertEqual(
                "1.9.7",
                dependencies["dev.unity2foxglove.ros2forunity"]["dependencies"]["dev.unity2foxglove.sdk"],
            )
            self.assertEqual("2.6.5", dependencies["com.unity.collections"]["version"])
            self.assertEqual(
                {"com.unity.mathematics": "1.3.2"},
                dependencies["com.unity.collections"]["dependencies"],
            )

    def test_update_changelog_inserts_at_version_heading_not_first_rule(self) -> None:
        """Horizontal rules before version history must not receive new entries."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            changelog = root / "CHANGELOG.md"
            changelog.write_text(
                "# Changelog\n\n"
                "Intro text.\n\n"
                "---\n"
                "Non-version separator.\n\n"
                "---\n\n"
                "## 1.2.3 - 2026-01-02\n\n"
                "- Existing entry.\n",
                encoding="utf-8",
            )

            bump = self.bump_module.VersionBump(root, "2.0.0", "2026-06-08", False)
            bump.update_changelog()

            text = changelog.read_text(encoding="utf-8")
            self.assertIn("---\nNon-version separator.\n\n---\n\n## 2.0.0 - 2026-06-08", text)
            self.assertIn("## 1.2.3 - 2026-01-02", text)

    def test_update_changelog_promotes_nonempty_unreleased_section(self) -> None:
        """Move curated Unreleased notes into the new version without stub text."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            changelog = root / "CHANGELOG.md"
            changelog.write_text(
                "# Changelog\n\n"
                "---\n\n"
                "## Unreleased\n\n"
                "### Added\n\n"
                "- Bidirectional FoxRun bindings.\n\n"
                "### Verified\n\n"
                "- Focused gates passed.\n\n"
                "## 1.9.6 - 2026-07-06\n\n"
                "- Existing release.\n",
                encoding="utf-8",
            )

            bump = self.bump_module.VersionBump(root, "1.9.7", "2026-07-20", False)
            bump.update_changelog()

            text = changelog.read_text(encoding="utf-8")
            self.assertIn(
                "## Unreleased\n\n## 1.9.7 - 2026-07-20\n\n"
                "### Added\n\n- Bidirectional FoxRun bindings.",
                text,
            )
            self.assertIn("### Verified\n\n- Focused gates passed.", text)
            self.assertIn("## 1.9.6 - 2026-07-06", text)
            self.assertNotIn("should be run before tagging", text)

    def test_update_citation_updates_version_and_release_date(self) -> None:
        """CITATION.cff should carry exact release metadata."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            citation = root / "CITATION.cff"
            citation.write_text(
                "\n".join(
                    [
                        "cff-version: 1.2.0",
                        'title: "Unity2Foxglove"',
                        "type: software",
                        'version: "1.2.3"',
                        'date-released: "2026-01-02"',
                    ]
                )
                + "\n",
                encoding="utf-8",
            )

            bump = self.bump_module.VersionBump(root, "2.0.0", "2026-06-08", False)
            bump.update_citation()

            text = citation.read_text(encoding="utf-8")
            self.assertIn('version: "2.0.0"', text)
            self.assertIn('date-released: "2026-06-08"', text)

    def test_dry_run_bump_plans_every_release_pin_in_the_repository(self) -> None:
        """A full dry-run bump of this repository plans every release-pinned file and writes nothing."""
        def snapshot(root: Path) -> dict[str, tuple[int, int]]:
            """Capture tracked-like file metadata outside build output."""
            result = {}
            try:
                tracked = subprocess.run(
                    ["git", "-C", str(root), "ls-files", "-z"],
                    check=True,
                    capture_output=True,
                ).stdout.split(b"\0")
                paths = [root / Path(item.decode("utf-8")) for item in tracked if item]
            except (OSError, subprocess.CalledProcessError, UnicodeDecodeError):
                paths = [path for path in root.rglob("*") if path.is_file()]
            for path in paths:
                relative = path.relative_to(root).as_posix()
                if relative.startswith(".git/") or relative.startswith("build/"):
                    continue
                try:
                    stat = path.stat()
                    result[relative] = (stat.st_mtime_ns, stat.st_size)
                except OSError:
                    continue
            return result

        expected = {
            "CHANGELOG.md",
            "CITATION.cff",
            "README.md",
            "Packages/dev.unity2foxglove.sdk/package.json",
            "Packages/dev.unity2foxglove.sdk/README.md",
            "Packages/dev.unity2foxglove.remotegateway.win64/package.json",
            "Packages/dev.unity2foxglove.ros2bridge/package.json",
            "Packages/dev.unity2foxglove.ros2forunity/package.json",
            "Packages/dev.unity2foxglove.rerun/package.json",
            "Packages/dev.unity2foxglove.rerun/README.md",
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Phase16Validation/IsPythonDocstringLine.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxRunMessagePackArtifactAcceptanceValidation.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase107Validation.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase108Validation.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138HValidation.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138IValidation.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138MValidation.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138Validation.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Unit/Architecture/UnityDemoSamplesAssetsTests.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/EditorSchemaAndSampleReviewTests.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/WorkstreamFClosureTests.cs",
            "Packages/dev.unity2foxglove.sdk/Tests/Unit/SdkRosBoundaryValidation/RosFreeCoreProductionBoundaryTests.cs",
            "Scripts/package/regression_checks/test_validate_phase186_package_matrix/cross_package_boundary_tests.py",
            "Scripts/package/regression_checks/test_validate_phase186_package_matrix/package_manifest_tests.py",
            "Scripts/package/regression_checks/test_validate_rerun_package.py",
            "Scripts/package/regression_checks/test_validate_unity_package/package_structure_tests.py",
            "Scripts/package/validate_rerun_package.py",
            "Scripts/package/validate_phase186_package_matrix.py",
            "Scripts/package/validate_unity_package/package_contracts.py",
            "Scripts/ros2forunity/windows/humble/validate_ros2forunity_package/package_metadata.py",
            "Scripts/ros2forunity/windows/jazzy/validate_ros2forunity_package/package_metadata.py",
            "Scripts/ros2forunity/windows/lyrical/validate_ros2forunity_package/package_metadata.py",
            "Scripts/samples/regression_checks/test_sample_sync_tooling/bridge_sample_tests.py",
            "Unity2Foxglove/Packages/packages-lock.json",
            "docs/releases/RELEASE_NOTES_v99.0.0.md",
        }

        before = snapshot(ROOT)
        bump = self.bump_module.VersionBump(ROOT, "99.0.0", "2099-01-01", True)
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(0, bump.run())

        planned = {bump.rel(change.path) for change in bump.changes}
        self.assertEqual([], sorted(expected - planned), "release pins missing from the bump plan")
        self.assertEqual([], sorted(planned - expected), "new release pins: add them to this contract")
        self.assertEqual(before, snapshot(ROOT))
        self.assertFalse((ROOT / "docs/releases/RELEASE_NOTES_v99.0.0.md").exists())

    def test_release_pin_scan_rejects_unplanned_current_version_reference(self) -> None:
        """Reject a new release pin that is absent from the bump plan."""
        temporary_root = ROOT / "build" / "tmp"
        temporary_root.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=temporary_root) as directory:
            root = Path(directory)
            planned = root / "README.md"
            unexpected = root / "new-release-pin.txt"
            planned.write_text("1.9.7\n", encoding="utf-8")
            unexpected.write_text("1.9.7\n", encoding="utf-8")
            bump = self.bump_module.VersionBump(root, "2.0.0", "2026-06-08", True)
            bump.changes.append(self.bump_module.PlannedChange(planned, "test"))
            self.assertEqual(["new-release-pin.txt"], bump.find_unplanned_release_pins("1.9.7"))

VersionBumpTests.__module__ = 'Scripts.release.regression_checks.test_release_tooling'

__all__ = ["VersionBumpTests"]

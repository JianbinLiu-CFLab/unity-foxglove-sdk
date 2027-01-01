from __future__ import annotations

from .foundation import *


class PackageContentPolicyTests:
    """Exercise forbidden content and validation naming policies."""

    def test_forbidden_sample_artifacts_reports_root_directory_once(self) -> None:
        """A forbidden directory should not flood diagnostics with descendants."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            library = root / "Samples~" / "BasicVisualization" / "Library"
            nested = library / "Sub"
            nested.mkdir(parents=True)
            (nested / "cache.bin").write_bytes(b"cache")

            self.validator.SAMPLES = root / "Samples~"
            results = []
            self.validator.check_forbidden_sample_artifacts(results)

        self.assertFalse(results[-1].ok)
        offenders = [item.strip() for item in results[-1].detail.split(";")]
        self.assertEqual(1, len(offenders))
        self.assertTrue(offenders[0].endswith("Samples~/BasicVisualization/Library"))

    def test_forbidden_public_content_reports_all_labels_per_file(self) -> None:
        """One public file can violate multiple public-boundary patterns."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            samples = root / "Samples~"
            docs = root / "Documentation~"
            samples.mkdir()
            docs.mkdir()
            offender = samples / "README.md"
            offender.write_text("C:/Users/Alice/private\nTODO\n", encoding="utf-8")

            self.validator.SAMPLES = samples
            self.validator.DOCS = docs
            self.validator.PACKAGE = root
            results = []
            self.validator.check_forbidden_public_content(results)

        self.assertFalse(results[-1].ok)
        self.assertIn("local Windows path", results[-1].detail)
        self.assertIn("to-do marker", results[-1].detail)

    def test_forbidden_public_content_rejects_milestone_numbers_in_package_manifests(self) -> None:
        """Package descriptions and sample descriptions must omit Phase/Plan milestone numbers."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            pkg = root / "Packages" / "backends" / "dev.example.pkg"
            nested = root / "Packages" / "ros2" / "runtimes" / "dev.example.other"
            (pkg / "Samples~").mkdir(parents=True)
            (pkg / "Documentation~").mkdir(parents=True)
            nested.mkdir(parents=True)
            (pkg / "package.json").write_text(
                json.dumps(
                    {
                        "name": "dev.example.pkg",
                        "description": "Integration shipped in Phase 181.",
                        "samples": [
                            {"displayName": "Demo", "description": "Valid ROS 2 v2 sample."},
                        ],
                    }
                ),
                encoding="utf-8",
            )
            (nested / "package.json").write_text(
                json.dumps(
                    {
                        "name": "dev.example.other",
                        "description": "Clean ROS 2 runtime package v2.",
                        "samples": [
                            {"displayName": "Sample", "description": "Built for plan 242."},
                        ],
                    }
                ),
                encoding="utf-8",
            )

            self.validator.ROOT = root
            self.validator.PACKAGE = pkg
            self.validator.SAMPLES = pkg / "Samples~"
            self.validator.DOCS = pkg / "Documentation~"
            results = []
            self.validator.check_forbidden_public_content(results)

        self.assertFalse(results[-1].ok)
        self.assertIn(
            "Packages/backends/dev.example.pkg/package.json (internal milestone number in description)",
            results[-1].detail,
        )
        self.assertIn(
            "Packages/ros2/runtimes/dev.example.other/package.json (internal milestone number in sample description)",
            results[-1].detail,
        )

    def test_forbidden_public_content_allows_clean_package_manifests(self) -> None:
        """Package manifests using product names like ROS 2 and v2 remain allowed."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            pkg = root / "Packages" / "backends" / "dev.example.pkg"
            (pkg / "Samples~").mkdir(parents=True)
            (pkg / "Documentation~").mkdir(parents=True)
            (pkg / "package.json").write_text(
                json.dumps(
                    {
                        "name": "dev.example.pkg",
                        "description": "ROS 2 bridge and v2 transport.",
                        "samples": [
                            {"displayName": "Demo", "description": "PointCloud2 visualization sample."},
                        ],
                    }
                ),
                encoding="utf-8",
            )

            self.validator.ROOT = root
            self.validator.PACKAGE = pkg
            self.validator.SAMPLES = pkg / "Samples~"
            self.validator.DOCS = pkg / "Documentation~"
            results = []
            self.validator.check_forbidden_public_content(results)

        self.assertTrue(results[-1].ok, results[-1].detail)

    def test_manual_phase_service_guard_ignores_commented_demo(self) -> None:
        """Commented manual smoke services remain inert and allowed."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            demo = root / "Terun"
            demo.mkdir()
            source = demo / "TerunService141DManualSmoke.cs"
            source.write_text('//[TerunService("/phase141d/manual_dto")]\n', encoding="utf-8")

            results = []
            self.validator.check_manual_phase_service_guards(results, list(demo.rglob("*.cs")))

        self.assertTrue(results[-1].ok)

    def test_manual_phase_service_guard_rejects_active_demo(self) -> None:
        """Phase-only manual services should not be accidentally committed active."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            demo = root / "Terun"
            demo.mkdir()
            source = demo / "TerunService141DManualSmoke.cs"
            source.write_text('[TerunService("/phase141d/manual_dto")]\n', encoding="utf-8")

            results = []
            self.validator.check_manual_phase_service_guards(results, list(demo.rglob("*.cs")))

        self.assertFalse(results[-1].ok)
        self.assertIn("TerunService141DManualSmoke.cs:1", results[-1].detail)

    def test_validation_naming_allows_legacy_phase_files(self) -> None:
        """Existing Phase-prefixed validation files remain grandfathered."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            runtime = root / "Tests" / "Runtime"
            runtime.mkdir(parents=True)
            legacy = runtime / "Phase164_57Validation.cs"
            legacy.write_text("// legacy validation\n", encoding="utf-8")
            legacy_variant = runtime / "Phase164_57FooValidation.cs"
            legacy_variant.write_text("// legacy validation variant\n", encoding="utf-8")

            self.validator.PACKAGE = root
            results = []
            self.validator.check_validation_naming(results)

        self.assertTrue(results[-1].ok)

    def test_validation_naming_rejects_exact_cutoff_phase_files(self) -> None:
        """The exact cutoff phase/index should not slip through an off-by-one gap."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            runtime = root / "Tests" / "Runtime"
            runtime.mkdir(parents=True)
            cutoff = runtime / "Phase164_58Validation.cs"
            cutoff.write_text("// cutoff validation\n", encoding="utf-8")
            cutoff_variant = runtime / "Phase164_58FooValidation.cs"
            cutoff_variant.write_text("// cutoff validation variant\n", encoding="utf-8")

            self.validator.PACKAGE = root
            results = []
            self.validator.check_validation_naming(results)

        self.assertFalse(results[-1].ok)
        self.assertIn("Phase164_58Validation.cs", results[-1].detail)
        self.assertIn("Phase164_58FooValidation.cs", results[-1].detail)

    def test_validation_naming_rejects_new_phase_files(self) -> None:
        """New validations should use descriptive filenames instead of Phase numbers."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            runtime = root / "Tests" / "Runtime"
            runtime.mkdir(parents=True)
            offender = runtime / "Phase164_59Validation.cs"
            offender.write_text("// new validation\n", encoding="utf-8")
            variant = runtime / "Phase164_59FooValidation.cs"
            variant.write_text("// new validation variant\n", encoding="utf-8")

            self.validator.PACKAGE = root
            results = []
            self.validator.check_validation_naming(results)

        self.assertFalse(results[-1].ok)
        self.assertIn("Phase164_59Validation.cs", results[-1].detail)
        self.assertIn("Phase164_59FooValidation.cs", results[-1].detail)

    def test_sample_absolute_path_check_detects_utf16_bom_file(self) -> None:
        """Absolute-path hygiene must inspect UTF-16 BOM files like File.ReadAllText."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            basic = root / "Samples~" / "BasicVisualization"
            basic.mkdir(parents=True)
            utf16_le = basic / "le_notes.txt"
            utf16_le.write_bytes(f"path={root}".encode("utf-16"))
            utf16_be = basic / "be_notes.txt"
            utf16_be.write_bytes(b"\xfe\xff" + f"path={root}".encode("utf-16-be"))

            self.validator.ROOT = root
            self.validator.SAMPLES = root / "Samples~"
            self.validator.ROS2_BRIDGE_PACKAGE = root / "Bridge"
            results = []
            self.validator.check_sample_hygiene_and_layout(results)

        abs_check = results[-1]
        self.assertEqual("samples and demo project omit repo-root absolute paths", abs_check.name)
        self.assertFalse(abs_check.ok)
        self.assertIn("le_notes.txt", abs_check.detail)
        self.assertIn("be_notes.txt", abs_check.detail)

    def test_committed_manager_secrets_check_flags_plaintext_values(self) -> None:
        """Serialized Unity assets must reject non-empty committed manager secret fields."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            assets = root / "Packages" / "Demo"
            assets.mkdir(parents=True)
            clean_scene = assets / "Clean.unity"
            clean_scene.write_text("  _sharedToken:\n  _certificatePassword: \"\"\n", encoding="utf-8")
            secret_prefab = assets / "Secret.prefab"
            secret_prefab.write_text("  _replayCursorBridgeToken: leaked-token\n", encoding="utf-8")

            self.validator.ROOT = root
            results = []
            self.validator.check_committed_manager_secrets(results)

        check = results[-1]
        self.assertEqual("serialized Unity assets omit committed manager secrets", check.name)
        self.assertFalse(check.ok)
        self.assertIn("Secret.prefab", check.detail)
        self.assertIn("_replayCursorBridgeToken", check.detail)
        self.assertNotIn("Clean.unity", check.detail)

    def test_source_utf8_hygiene_flags_bom_and_mojibake(self) -> None:
        """Source UTF-8 hygiene check must reject UTF-8 BOM and mojibake tokens."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            pkg = root / "Packages" / "Demo"
            pkg.mkdir(parents=True)
            (pkg / "Clean.cs").write_bytes(b"class Clean {}\n")
            (pkg / "Bom.cs").write_bytes(b"\xef\xbb\xbfclass Bom {}\n")
            (pkg / "Bad.md").write_text("bad \ufffd token\n", encoding="utf-8")

            self.validator.ROOT = root
            results = []
            self.validator.check_source_utf8_hygiene(results)

        check = results[-1]
        self.assertEqual("tracked source files omit UTF-8 BOM and mojibake tokens", check.name)
        self.assertFalse(check.ok)
        self.assertIn("BOM:", check.detail)
        self.assertIn("TOKEN:", check.detail)
        self.assertNotIn("Clean.cs", check.detail)

    def test_source_utf8_hygiene_flags_invalid_utf8_bytes_and_os_error(self) -> None:
        """Invalid UTF-8 byte sequences and unreadable source files must fail closed."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            pkg = root / "Packages" / "Demo"
            pkg.mkdir(parents=True)
            (pkg / "BadUtf8.cs").write_bytes(b"// invalid: \xff\n")
            self.validator.ROOT = root
            results = []
            self.validator.check_source_utf8_hygiene(results)

            locked = pkg / "Locked.cs"
            locked.write_text("class Locked {}\n", encoding="utf-8")
            os_results = []
            with mock.patch.object(Path, "read_bytes", side_effect=PermissionError("denied")):
                self.validator.check_source_utf8_hygiene(os_results)

        utf8_check = results[-1]
        self.assertEqual("tracked source files omit UTF-8 BOM and mojibake tokens", utf8_check.name)
        self.assertFalse(utf8_check.ok)
        self.assertIn("TOKEN:", utf8_check.detail)
        self.assertIn("BadUtf8.cs", utf8_check.detail)

        os_check = os_results[-1]
        self.assertEqual("tracked source files omit UTF-8 BOM and mojibake tokens", os_check.name)
        self.assertFalse(os_check.ok)
        self.assertIn("READ_ERROR:", os_check.detail)
        self.assertIn("Locked.cs", os_check.detail)
        self.assertIn("PermissionError", os_check.detail)

    def test_committed_manager_secrets_check_fails_closed_on_decode_error(self) -> None:
        """Unreadable or non-UTF8 serialized assets must fail closed rather than silently pass."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            assets = root / "Packages" / "Demo"
            assets.mkdir(parents=True)
            corrupt_utf8 = assets / "CorruptUtf8.prefab"
            corrupt_utf8.write_bytes(b"\x80\xff  _sharedToken: leaked-token\n")
            corrupt_utf16 = assets / "CorruptUtf16.prefab"
            corrupt_utf16.write_bytes(b"\xff\xfe\x00\xd8  _sharedToken: leaked-token\n")

            self.validator.ROOT = root
            results = []
            self.validator.check_committed_manager_secrets(results)

        check = results[-1]
        self.assertEqual("serialized Unity assets omit committed manager secrets", check.name)
        self.assertFalse(check.ok)
        self.assertIn("CorruptUtf8.prefab", check.detail)
        self.assertIn("CorruptUtf16.prefab", check.detail)
        self.assertIn("UnicodeDecodeError", check.detail)

    def test_committed_manager_secrets_check_fails_closed_on_os_error(self) -> None:
        """Permission or OS read errors on serialized assets must fail closed."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            assets = root / "Packages" / "Demo"
            assets.mkdir(parents=True)
            locked_prefab = assets / "Locked.prefab"
            locked_prefab.write_text("  _sharedToken:\n", encoding="utf-8")

            self.validator.ROOT = root
            results = []
            with mock.patch.object(
                Path,
                "read_bytes",
                side_effect=PermissionError("denied"),
            ):
                self.validator.check_committed_manager_secrets(results)

        check = results[-1]
        self.assertEqual("serialized Unity assets omit committed manager secrets", check.name)
        self.assertFalse(check.ok)
        self.assertIn("Locked.prefab", check.detail)
        self.assertIn("PermissionError", check.detail)


__all__ = ["PackageContentPolicyTests"]

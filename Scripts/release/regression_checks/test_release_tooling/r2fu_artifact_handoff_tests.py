from .foundation import *

class R2fuArtifactHandoffTests(unittest.TestCase):
    """Keep source gates aligned with the current verified R2FU artifact handoff."""

    def test_rc_artifact_and_source_pins_reach_the_installed_packages(self) -> None:
        """The compliance record and shipped runtime identify the same verified release."""
        from xml.etree import ElementTree
        compliance = ROOT / "Packages/dev.unity2foxglove.ros2forunity/Compliance"
        adoption = json.loads((compliance / "ros2-for-unity-adoption-manifest.json").read_bytes())
        source = {
            "releaseTag": "v1.0.0-rc.2",
            "ros2ForUnitySha": "f0d388b9d03390aa9a220db5726d26fe7f83917a",
            "ros2csSha": "e7dc45b195b9c11eb8dbeea196945eb77a9b41c0",
        }
        expected_archives = {
            "humble": "c43282e591d503ad0526f14c4cade00d4e2123c488b640d614e74a54057a3c7b",
            "jazzy": "d2ad8070ee062a5ad6b81b330d27f9b4090582c6ac4480e659e142397747f503",
            "lyrical": "c0018992a92b2c1582762cd4a90a2b065c201c6701021823493607fe737de4a0",
        }
        for distro, digest in expected_archives.items():
            with self.subTest(distro=distro):
                entry, = [r for r in adoption["supportedRuntimePackages"] if r["rosDistro"] == distro]
                package = ROOT / "Packages" / entry["packageName"]
                manifest = json.loads((package / "RuntimeSupport/runtime-manifest.json").read_bytes())
                inventory = json.loads((compliance / f"r2fu-{distro}-win64-runtime-inventory.json").read_bytes())
                self.assertEqual(digest, inventory["sha256"])
                for record in (entry, manifest):
                    self.assertEqual(digest, record["artifactSha256"])
                    self.assertEqual(source, record["release"])
                for name, key in (("ros2_for_unity", "ros2ForUnitySha"), ("ros2cs", "ros2csSha")):
                    xml = ElementTree.parse(package / "Runtime/Ros2ForUnity" / f"metadata_{name}.xml")
                    self.assertEqual(source[key], xml.findtext("version/sha"))
                    self.assertEqual(source["releaseTag"], xml.findtext("version/desc"))
                directory = ROOT / "Scripts/ros2forunity/windows" / distro
                with tempfile.TemporaryDirectory() as temp, mock.patch.object(sys, "path", sys.path[:]):
                    builder = load_module(f"{distro}_handoff_builder", directory / "build_r2fu_runtime_package.py")
                    sync = load_module(f"{distro}_handoff_sync", directory / "sync_r2fu_artifact_to_unity2foxglove.py")
                    archive = Path(temp) / manifest["artifactName"]
                    archive.write_bytes(b"unverified archive")
                    paths = builder.parse_args(["--zip", str(archive)])
                    with self.assertRaisesRegex(ValueError, digest):
                        builder.require_inputs(paths)
                    with self.assertRaisesRegex(ValueError, digest):
                        sync.assert_artifact_matches_manifest(archive, None)
        self.assertEqual(source, adoption["currentRecommendedRuntime"]["release"])

    def test_packaged_release_rejects_mixed_tags_and_invalid_source_revisions(self) -> None:
        """Reject mismatched release tags and malformed repository revisions."""
        from Scripts.ros2forunity.windows.runtime_adoption_manifest import packaged_release

        template = "<metadata><version><sha>{}</sha><desc>{}</desc></version></metadata>"
        with tempfile.TemporaryDirectory() as temp:
            runtime = Path(temp)
            (runtime / "metadata_ros2_for_unity.xml").write_text(template.format("a" * 40, "rc"), encoding="utf-8")
            for revision, tag in (("b" * 40, "old"), ("invalid", "rc"), ("b" * 40, "")):
                with self.subTest(revision=revision, tag=tag):
                    (runtime / "metadata_ros2cs.xml").write_text(template.format(revision, tag), encoding="utf-8")
                    with self.assertRaisesRegex(ValueError, "metadata_ros2cs.xml"):
                        packaged_release(runtime)

    def test_runtime_adoption_sync_updates_only_the_selected_distro(self) -> None:
        """Serial runtime refreshes must preserve every other distro's verified metadata."""
        from Scripts.ros2forunity.windows.runtime_adoption_manifest import (
            sync_runtime_adoption_manifest,
        )

        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            package_name = "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64"
            compliance = root / "Packages/dev.unity2foxglove.ros2forunity/Compliance"
            package = root / "Packages" / package_name
            (package / "RuntimeSupport").mkdir(parents=True)
            compliance.mkdir(parents=True)
            adoption = {
                "currentRecommendedRuntime": {
                    "packageName": package_name,
                    "artifactSha256": "old-jazzy",
                    "release": {"releaseTag": "previous"},
                    "artifactSize": 1,
                    "inventoryFileCount": 2,
                    "criticalRuntimeFiles": ["keep-current.dll"],
                },
                "supportedRuntimePackages": [
                    {
                        "packageName": "dev.unity2foxglove.ros2forunity.runtime.humble.win64",
                        "artifactSha256": "keep-humble",
                        "artifactSize": 10,
                    },
                    {
                        "packageName": package_name,
                        "artifactSha256": "old-jazzy",
                        "release": {"releaseTag": "previous"},
                        "artifactSize": 1,
                        "inventoryFileCount": 2,
                        "criticalRuntimeFiles": ["keep-supported.dll"],
                    },
                ],
            }
            (compliance / "ros2-for-unity-adoption-manifest.json").write_text(
                json.dumps(adoption), encoding="utf-8"
            )
            (package / "RuntimeSupport/runtime-manifest.json").write_text(
                json.dumps(
                    {
                        "artifactSha256": "new-jazzy",
                        "artifactSize": 123,
                        "inventoryFileCount": 456,
                        "criticalRuntimeFiles": ["runtime-only.dll"],
                    }
                ),
                encoding="utf-8",
            )

            sync_runtime_adoption_manifest(
                root,
                package,
                package_name,
                update_current_recommended=True,
            )

            updated = json.loads(
                (compliance / "ros2-for-unity-adoption-manifest.json").read_text(encoding="utf-8")
            )
            humble, jazzy = updated["supportedRuntimePackages"]
            self.assertNotIn("release", jazzy)
            self.assertNotIn("release", updated["currentRecommendedRuntime"])
            self.assertEqual("keep-humble", humble["artifactSha256"])
            self.assertEqual("new-jazzy", jazzy["artifactSha256"])
            self.assertEqual(123, jazzy["artifactSize"])
            self.assertEqual(456, jazzy["inventoryFileCount"])
            self.assertEqual(["keep-supported.dll"], jazzy["criticalRuntimeFiles"])
            self.assertEqual("new-jazzy", updated["currentRecommendedRuntime"]["artifactSha256"])
            self.assertEqual(["keep-current.dll"], updated["currentRecommendedRuntime"]["criticalRuntimeFiles"])

    def test_runtime_adoption_sync_rejects_missing_core_artifact_metadata_before_write(self) -> None:
        """A partial runtime manifest must not leave stale adoption fields behind."""
        from Scripts.ros2forunity.windows.runtime_adoption_manifest import (
            sync_runtime_adoption_manifest,
        )

        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            package_name = "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64"
            compliance = root / "Packages/dev.unity2foxglove.ros2forunity/Compliance"
            package = root / "Packages" / package_name
            (package / "RuntimeSupport").mkdir(parents=True)
            compliance.mkdir(parents=True)
            adoption_path = compliance / "ros2-for-unity-adoption-manifest.json"
            original = {
                "currentRecommendedRuntime": {
                    "packageName": package_name,
                    "artifactSha256": "verified-old",
                    "artifactSize": 123,
                    "inventoryFileCount": 456,
                },
                "supportedRuntimePackages": [
                    {
                        "packageName": package_name,
                        "artifactSha256": "verified-old",
                        "artifactSize": 123,
                        "inventoryFileCount": 456,
                    }
                ],
            }
            adoption_path.write_text(json.dumps(original), encoding="utf-8")
            (package / "RuntimeSupport/runtime-manifest.json").write_text(
                json.dumps(
                    {
                        "artifactSize": 999,
                        "inventoryFileCount": 1000,
                    }
                ),
                encoding="utf-8",
            )

            with self.assertRaisesRegex(RuntimeError, "artifactSha256"):
                sync_runtime_adoption_manifest(
                    root,
                    package,
                    package_name,
                    update_current_recommended=True,
                )

            self.assertEqual(
                original,
                json.loads(adoption_path.read_text(encoding="utf-8")),
            )

    def test_runtime_adoption_json_replace_failure_preserves_previous_file(self) -> None:
        """A failed final replace must not truncate verified adoption evidence."""
        from Scripts.ros2forunity.windows import runtime_adoption_manifest

        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "adoption.json"
            path.write_text('{"verified":true}\n', encoding="utf-8")
            with mock.patch.object(
                runtime_adoption_manifest.os,
                "replace",
                side_effect=OSError("replace failed"),
            ):
                with self.assertRaisesRegex(OSError, "replace failed"):
                    runtime_adoption_manifest.write_json(
                        path,
                        {"verified": False},
                    )

            self.assertEqual(
                '{"verified":true}\n',
                path.read_text(encoding="utf-8"),
            )

    def test_inactive_runtime_syncs_can_preserve_the_selected_runtime(self) -> None:
        """Refreshing a non-selected payload must not rewrite the Unity runtime selection."""
        scripts = {
            "humble": ROOT / "Scripts/ros2forunity/windows/humble/sync_r2fu_artifact_to_unity2foxglove.py",
            "jazzy": ROOT / "Scripts/ros2forunity/windows/jazzy/sync_r2fu_artifact_to_unity2foxglove.py",
        }

        for distro, path in scripts.items():
            with self.subTest(distro=distro), tempfile.TemporaryDirectory() as temp:
                project_root = Path(temp)
                manifest_path = project_root / "Unity2Foxglove/Packages/manifest.json"
                manifest_path.parent.mkdir(parents=True)
                manifest = {
                    "dependencies": {
                        "dev.unity2foxglove.ros2forunity.runtime.lyrical.win64": (
                            "file:../../Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64"
                        )
                    }
                }
                manifest_path.write_text(json.dumps(manifest), encoding="utf-8")
                sync = load_module(f"{distro}_r2fu_sync_under_test", path)

                result = sync.ensure_project_uses_runtime_package(
                    project_root,
                    update=False,
                    require_runtime_dependency=False,
                )

                self.assertFalse(result["manifestUpdated"])
                self.assertFalse(result["runtimeDependencyRequired"])
                self.assertEqual(json.loads(manifest_path.read_text(encoding="utf-8")), manifest)
                source = path.read_text(encoding="utf-8")
                self.assertIn("--skip-project-manifest-check", source)
                self.assertIn("require_runtime_dependency=not args.skip_project_manifest_check", source)

    def test_jazzy_v083_excludes_only_test_typesupport_payload(self) -> None:
        """The current Jazzy gate must not reject real geometry message support as stale debris."""
        paths = (
            ROOT / "Scripts/ros2forunity/windows/jazzy/build_r2fu_runtime_package.py",
            ROOT / "Scripts/ros2forunity/windows/jazzy/validate_r2fu_runtime_package.py",
        )
        expected_test_only = (
            "test_msgs_complex_nested_key__rosidl_typesupport_c_native.dll",
            "test_msgs_keyed_long__rosidl_typesupport_c_native.dll",
            "test_msgs_keyed_string__rosidl_typesupport_c_native.dll",
            "test_msgs_non_keyed_with_nested_key__rosidl_typesupport_c_native.dll",
        )

        for path in paths:
            with self.subTest(path=path):
                source = read_python_validation_source(path)
                self.assertIn("V083_EXCLUDED_TEST_TYPESUPPORT_DLLS", source)
                self.assertNotIn("geometry_msgs_velocity_with_covariance_stamped", source)
                for filename in expected_test_only:
                    self.assertIn(filename, source)

R2fuArtifactHandoffTests.__module__ = 'Scripts.release.regression_checks.test_release_tooling'

__all__ = ["R2fuArtifactHandoffTests"]

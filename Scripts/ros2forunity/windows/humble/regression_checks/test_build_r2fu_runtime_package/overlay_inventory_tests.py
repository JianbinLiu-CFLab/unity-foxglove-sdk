from __future__ import annotations

from .foundation import *


class RuntimeOverlayInventoryTests:
    """Exercise local overlays and inventory safety checks."""

    def test_require_inputs_rejects_mismatched_artifact_size(self) -> None:
        """Reject inventory files whose optional artifact size disagrees."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            artifact = root / self.builder.ARTIFACT_NAME
            artifact.write_bytes(b"abc")
            inventory = root / "inventory.json"
            inventory.write_text(
                '{"runtimeId": "r2fu-humble-win64", "sha256": "'
                + self.builder.sha256_file(artifact)
                + '", "artifactSize": 99, "fileCount": 1}',
                encoding="utf-8",
            )
            paths = self.builder.BuildPaths(artifact, inventory, root / "package")

            with mock.patch.object(self.builder, "UPSTREAM_LICENSE", root / "LICENSE.AL2"):
                self.builder.UPSTREAM_LICENSE.write_text("license", encoding="utf-8")
                with self.assertRaises(ValueError):
                    self.builder.require_inputs(paths)

    def test_collect_local_patch_overlays_ignores_package_sources(self) -> None:
        """RC regeneration must not capture whole-file source overlays."""
        with tempfile.TemporaryDirectory() as temp:
            package = Path(temp) / "package"
            script = package / "Runtime" / "Ros2ForUnity" / "Scripts" / "ROS2UnityComponent.cs"
            script.parent.mkdir(parents=True)
            script.write_bytes(b"\xff")

            self.assertEqual({}, self.builder.collect_local_patch_overlays(package))

    def test_default_inventory_is_kept_outside_resettable_package(self) -> None:
        """The default inventory must live in the adapter compliance directory."""
        expected = (
            self.builder.ROOT
            / "Packages"
            / "ros2"
            / "dev.terun.ros2.native"
            / "Compliance"
            / (self.builder.RUNTIME_ID + "-runtime-inventory.json")
        )
        self.assertEqual(expected.resolve(), self.builder.DEFAULT_INVENTORY.resolve())

    def test_supplemental_ament_index_files_restore_only_missing_entries(self) -> None:
        """Legacy ament-index files survive archive extraction without overwriting new entries."""
        with tempfile.TemporaryDirectory() as temp:
            package = Path(temp) / "package"
            root = package.joinpath(*self.builder.SUPPLEMENTAL_RUNTIME_RELATIVE.split("/"))
            present = root / "resource_index" / "packages" / "present"
            missing = root / "resource_index" / "packages" / "missing"
            present.parent.mkdir(parents=True)
            present.write_bytes(b"legacy-present")
            missing.write_bytes(b"legacy-missing")

            overlays = self.builder.collect_supplemental_runtime_files(package)
            present.write_bytes(b"artifact-present")
            missing.unlink()
            self.builder.apply_supplemental_runtime_files(package, overlays)

            self.assertEqual(b"artifact-present", present.read_bytes())
            self.assertEqual(b"legacy-missing", missing.read_bytes())

    def test_sensor_source_is_not_replayed_as_an_overlay(self) -> None:
        """Sensor.cs comes from the pinned RC source."""
        with tempfile.TemporaryDirectory() as temp:
            package = Path(temp) / "package"
            sensor = package / "Runtime" / "Ros2ForUnity" / "Scripts" / "Sensor.cs"
            sensor.parent.mkdir(parents=True)
            sensor.write_text("patched sensor\n", encoding="utf-8")

            self.assertEqual({}, self.builder.collect_local_patch_overlays(package))

    def test_ros2_for_unity_source_is_not_replayed_as_an_overlay(self) -> None:
        """ROS2ForUnity.cs comes from the pinned RC source."""
        with tempfile.TemporaryDirectory() as temp:
            package = Path(temp) / "package"
            source = package / "Runtime" / "Ros2ForUnity" / "Scripts" / "ROS2ForUnity.cs"
            source.parent.mkdir(parents=True)
            source.write_text("process environment lease marker\n", encoding="utf-8")

            self.assertEqual({}, self.builder.collect_local_patch_overlays(package))

    def test_rc_source_retain_native_environment_helper(self) -> None:
        """The RC ROS2ForUnity source retains the UCRT environment helper."""
        self.assertEqual(set(), self.builder.LOCAL_PATCH_OVERLAY_FILES)
        self.assertEqual({}, self.builder.collect_local_patch_overlays(self.builder.DEFAULT_PACKAGE))

    def test_existing_package_path_patch_preserves_rc_lifecycle(self) -> None:
        """The package-path patch must not reintroduce removed lifecycle overlays."""
        with tempfile.TemporaryDirectory() as temp:
            package = Path(temp) / "package"
            source = package / "Runtime" / "Ros2ForUnity" / "Scripts" / "ROS2ForUnity.cs"
            source.parent.mkdir(parents=True)
            source.write_text(
                "// Modifications Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.\n"
                '    private static string ros2ForUnityAssetFolderName = "Ros2ForUnity";\n'
                'string ros2csMetadataPath = GetPluginPath() + separator + "metadata_ros2cs.xml";\n'
                + self.builder.UPSTREAM_PATH_BLOCK,
                encoding="utf-8",
            )

            with mock.patch.object(self.builder, "patch_ros2cs_logger_callback_api", side_effect=lambda text: text):
                self.builder.patch_ros2_for_unity(package)

            patched = source.read_text(encoding="utf-8")
            self.assertIn("Unity2Foxglove package path support", patched)
            self.assertIn("GetRos2ForUnityPath() + separator + \"metadata_ros2cs.xml\"", patched)
            self.assertNotIn("ProcessEnvironmentLease", patched)


__all__ = ["RuntimeOverlayInventoryTests"]

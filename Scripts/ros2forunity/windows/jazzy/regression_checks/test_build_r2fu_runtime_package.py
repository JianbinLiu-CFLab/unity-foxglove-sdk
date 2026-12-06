#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Regression tests for runtime package builder path safety.

from __future__ import annotations

import importlib.util
import hashlib
import json
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path
from unittest import mock


ROOT = Path(__file__).resolve().parents[5]
assert (ROOT / "Packages" / "dev.unity2foxglove.sdk" / "package.json").exists(), (
    f"Repo root resolution failed: {ROOT}"
)
BUILDER_PATH = ROOT / "Scripts" / "ros2forunity" / "windows" / "jazzy" / "build_r2fu_runtime_package.py"


def load_builder_module():
    """Load the runtime package builder module under test."""
    spec = importlib.util.spec_from_file_location("build_r2fu_runtime_package", BUILDER_PATH)
    module = importlib.util.module_from_spec(spec)
    assert spec.loader is not None
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


class RuntimePackageExtractionTests(unittest.TestCase):
    """Regression coverage for runtime package archive extraction."""

    def setUp(self) -> None:
        """Load a fresh reference to the builder module for each test."""
        self.builder = load_builder_module()

    def test_lifecycle_split_keeps_initializers_together_and_verifies_the_written_bytes(self) -> None:
        """Check field ordering, source bytes and detection of a damaged lifecycle file."""
        from runtime_source_layout import split_rc_context_source

        source = (b"// Modifications Copyright\n#if UNITY_EDITOR\nusing UnityEditor;\n#endif\nnamespace ROS2\n{\n"
                  b"\ninternal class ROS2ForUnity : IDisposable\n{\n"
                  b"    private static int first = 1;\n    private static int second = first + 1;\n\n"
                  b"    /// <summary>Acquire.</summary>\n"
                  b"    internal static ROS2ForUnity AcquireContextOwner() => null;\n"
                  b"}\n\n}  // namespace ROS2\n")
        for newline in (b"\n", b"\r\n"):
            for damage in (False, True):
                with self.subTest(newline=newline, damage=damage), tempfile.TemporaryDirectory() as temp:
                    main = Path(temp) / "ROS2ForUnity.cs"
                    main.write_bytes(source.replace(b"\n", newline))
                    section = main.parent / "Decomposed/ROS2ForUnity/ROS2ForUnity.Lifecycle.cs"
                    original_write = Path.write_bytes

                    def write_file(path, data):
                        """Inject optional corruption into the emitted lifecycle section."""
                        if damage and path == section:
                            data = data.replace(b"=> null", b"=> this")
                        return original_write(path, data)

                    with mock.patch.object(Path, "write_bytes", write_file):
                        if damage:
                            with self.assertRaisesRegex(ValueError, "round trip"):
                                split_rc_context_source(main)
                        else:
                            split_rc_context_source(main)
                            prefix = source[:source.index(b"    ///")].replace(b"internal class", b"internal partial class")
                            self.assertEqual((prefix + b"}\n\n}  // namespace ROS2\n").replace(b"\n", newline), main.read_bytes())
                            self.assertIn(b"int first = 1;" + newline + b"    private static int second", main.read_bytes())
                            self.assertNotIn(b"AcquireContextOwner", main.read_bytes())
                            self.assertNotIn(b"private static int", section.read_bytes())
                            self.assertIn(b"/// <summary>Acquire.</summary>" + newline, section.read_bytes())
                            self.assertTrue(section.read_bytes().startswith(source[:source.index(b"namespace")].replace(b"\n", newline)))

    def test_lifecycle_split_rejects_a_missing_or_ambiguous_cut_point(self) -> None:
        """Require one lifecycle declaration before either file is written."""
        from runtime_source_layout import split_rc_context_source

        with tempfile.TemporaryDirectory() as temp:
            main = Path(temp) / "ROS2ForUnity.cs"
            for count in (0, 2):
                with self.subTest(count=count):
                    text = ("namespace ROS2\n{\ninternal class ROS2ForUnity : IDisposable\n{\n"
                            + "    internal static ROS2ForUnity AcquireContextOwner() => null;\n" * count
                            + "}\n\n}  // namespace ROS2\n")
                    main.write_bytes(text.encode())
                    with self.assertRaisesRegex(ValueError, "AcquireContextOwner"):
                        split_rc_context_source(main)
                    self.assertEqual(text.encode(), main.read_bytes())

    def test_package_manifest_declares_other_runtime_packages_as_conflicts(self) -> None:
        """Jazzy must prevent Unity from installing a second distro runtime."""
        manifest = self.builder.package_json()

        self.assertEqual(
            [
                "dev.unity2foxglove.ros2forunity.runtime.humble.win64",
                "dev.unity2foxglove.ros2forunity.runtime.lyrical.win64",
            ],
            manifest["unity2foxgloveConflicts"],
        )
        artifact = self.builder.RuntimeArtifact("artifact.zip", "0" * 64, 1, 1)
        self.assertIn(
            "The script assembly is intentionally named `Unity2Foxglove.Ros2ForUnity.Runtime`",
            self.builder.readme_text(artifact),
        )
        self.assertIn("process-wide ROS environment", self.builder.readme_text(artifact))
        self.assertIn("restart Unity after changing the runtime package", self.builder.readme_text(artifact))
        self.assertIn("RMW_IMPLEMENTATION", self.builder.readme_text(artifact))
        self.assertIn("ROS_DISTRO", self.builder.readme_text(artifact))

    def test_extract_runtime_rejects_zip_slip_entries(self) -> None:
        """Reject archive entries that would escape the package root."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            archive = root / "runtime.zip"
            package = root / "package"
            with zipfile.ZipFile(archive, "w") as zip_file:
                zip_file.writestr("Ros2ForUnity/../escape.txt", "nope")

            paths = self.builder.BuildPaths(archive, root / "inventory.json", package)

            with self.assertRaises(ValueError):
                self.builder.extract_runtime(paths)

            self.assertFalse((root / "escape.txt").exists())

    def test_extract_runtime_keeps_valid_entries_under_runtime_root(self) -> None:
        """Extract normal runtime archive entries beneath the package runtime root."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            archive = root / "runtime.zip"
            package = root / "package"
            with zipfile.ZipFile(archive, "w") as zip_file:
                zip_file.writestr("Ros2ForUnity/Scripts/ROS2ForUnity.cs", "ok")

            paths = self.builder.BuildPaths(archive, root / "inventory.json", package)

            self.builder.extract_runtime(paths)

            target = package / "Runtime" / "Ros2ForUnity" / "Scripts" / "ROS2ForUnity.cs"
            self.assertEqual("ok", target.read_text(encoding="utf-8"))

    def test_normalize_ros2cs_plugin_roots_rewrites_both_package_copies(self) -> None:
        """Generated metadata must not retain the artifact producer's absolute plugin path."""
        with tempfile.TemporaryDirectory() as temp:
            package = Path(temp) / "package"
            metadata_files = (
                package / "Runtime" / "Ros2ForUnity" / "Plugins" / "metadata_ros2cs.xml",
                package / "Runtime" / "Ros2ForUnity" / "Plugins" / "Windows" / "x86_64" / "metadata_ros2cs.xml",
            )
            for path in metadata_files:
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(
                    '<ros2cs><plugins root="D:\\producer\\plugins" runtime_file_count="1"><file>a.dll</file></plugins></ros2cs>',
                    encoding="utf-8",
                )

            self.builder.normalize_ros2cs_plugin_roots(package)

            for path in metadata_files:
                text = path.read_text(encoding="utf-8")
                self.assertIn('<plugins root="." runtime_file_count="1">', text)
                self.assertIn("<file>a.dll</file>", text)
                self.assertNotIn("D:\\producer", text)

    def test_patch_deps_json_sha512_updates_inventory_hash(self) -> None:
        """Generated deps.json files should carry integrity hints and matching inventory hashes."""
        with tempfile.TemporaryDirectory() as temp:
            package = Path(temp) / "package"
            plugin_root = package / "Runtime" / "Ros2ForUnity" / "Plugins"
            support = package / "RuntimeSupport"
            plugin_root.mkdir(parents=True)
            support.mkdir(parents=True)
            (plugin_root / "example.dll").write_bytes(b"example")
            (plugin_root / "dependency.dll").write_bytes(b"dependency")
            deps = plugin_root / "example.deps.json"
            deps.write_text(
                json.dumps({"libraries": {"example/1.0.0": {"sha512": ""}, "dependency/0.0.0": {"sha512": ""}}}),
                encoding="utf-8",
            )
            inventory = support / "r2fu-jazzy-win64-runtime-inventory.json"
            inventory.write_text(
                json.dumps({"files": [{"path": "Ros2ForUnity/Plugins/example.deps.json", "sha256": "", "size": 0}]}),
                encoding="utf-8",
            )

            self.builder.patch_deps_json_sha512(package)

            patched = json.loads(deps.read_text(encoding="utf-8"))
            self.assertEqual(128, len(patched["libraries"]["example/1.0.0"]["sha512"]))
            self.assertEqual(128, len(patched["libraries"]["dependency/0.0.0"]["sha512"]))
            patched_inventory = json.loads(inventory.read_text(encoding="utf-8"))
            self.assertEqual(self.builder.sha256_file(deps), patched_inventory["files"][0]["sha256"])
            self.assertEqual(deps.stat().st_size, patched_inventory["files"][0]["size"])

    def test_patch_ros2_for_unity_requires_copyright_replacement(self) -> None:
        """Patch generation fails when the expected copyright line is absent."""
        with tempfile.TemporaryDirectory() as temp:
            package = Path(temp) / "package"
            source = package / "Runtime" / "Ros2ForUnity" / "Scripts" / "ROS2ForUnity.cs"
            source.parent.mkdir(parents=True)
            source.write_text(
                '    private static string ros2ForUnityAssetFolderName = "Ros2ForUnity";\n'
                + self.builder.UPSTREAM_PATH_BLOCK,
                encoding="utf-8",
            )

            with self.assertRaises(ValueError):
                self.builder.patch_ros2_for_unity(package)

    def test_player_metadata_patch_uses_streaming_assets_root(self) -> None:
        """Player metadata must follow the staged StreamingAssets layout."""
        source = 'string ros2csMetadataPath = GetPluginPath() + separator + "metadata_ros2cs.xml";'
        patched = self.builder.patch_runtime_metadata_path(source)
        self.assertIn('GetRos2ForUnityPath() + separator + "metadata_ros2cs.xml"', patched)
        self.assertNotIn("GetPluginPath()", patched)

    def test_runtime_safety_patches_survive_the_new_upstream_layout(self) -> None:
        """Lifecycle and Unity-time safety patches must survive an upstream runtime refresh."""
        runtime = (
            "        EditorApplication.playModeStateChanged += EditorPlayStateChanged;\n"
            "        EditorApplication.quitting += ShutdownShared;\n"
            "        editorHandlersRegistered = true;\n"
            "        EditorApplication.playModeStateChanged -= EditorPlayStateChanged;\n"
            "        EditorApplication.quitting -= ShutdownShared;\n"
            "        editorHandlersRegistered = false;\n"
            "    }\n\n"
            "    private static void ThrowIfUninitialized(string callContext)\n"
            "    {\n"
            "        if (!isInitialized)\n"
            "        {\n"
            "            throw new InvalidOperationException(\"not initialized\");\n"
            "        }\n"
            "    }\n\n"
            "            throw new InvalidOperationException(\"Metadata document is empty while reading \" + valuePath);\n"
        )
        unity_time = (
            "  public UnityTimeSource()\n"
            "  {\n"
            "    mainThreadId = Thread.CurrentThread.ManagedThreadId;\n"
            "    lastReadingSecs = Time.timeAsDouble;\n"
            "  }\n"
        )

        patched_runtime = self.builder.patch_runtime_lifecycle_safety(runtime)
        patched_time = self.builder.patch_unity_time_source_main_thread_guard(unity_time)

        self.assertIn("AssemblyReloadEvents.beforeAssemblyReload += ShutdownShared", patched_runtime)
        self.assertIn("AssemblyReloadEvents.beforeAssemblyReload -= ShutdownShared", patched_runtime)
        self.assertNotIn("ThrowIfUninitialized", patched_runtime)
        self.assertIn("LoadMetadata() must complete before metadata-backed properties are read.", patched_runtime)
        self.assertIn("must be constructed on the Unity main thread", patched_time)

    def test_build_package_restores_existing_package_when_generation_fails(self) -> None:
        """A failed regeneration should not leave the package directory destroyed."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            package = root / "Packages" / self.builder.PACKAGE_NAME
            package.mkdir(parents=True)
            sentinel = package / "sentinel.txt"
            sentinel.write_text("keep", encoding="utf-8")
            paths = self.builder.BuildPaths(root / "runtime.zip", root / "inventory.json", package)
            artifact = self.builder.RuntimeArtifact(
                name=self.builder.ARTIFACT_NAME,
                sha256="0" * 64,
                size=1,
                inventory_file_count=1,
            )

            with mock.patch.object(self.builder, "ROOT", root):
                with mock.patch.object(self.builder, "require_inputs", return_value=({}, artifact)):
                    with mock.patch.object(self.builder, "extract_runtime", side_effect=RuntimeError("boom")):
                        with self.assertRaises(RuntimeError):
                            self.builder.build_package(paths)

            self.assertTrue(sentinel.exists())
            self.assertEqual("keep", sentinel.read_text(encoding="utf-8"))
            rollback_root = root / "build" / "r2fu-runtime-package-rollback"
            self.assertEqual([], list(rollback_root.iterdir()))

    def test_build_package_preserves_snapshot_when_rollback_fails(self) -> None:
        """A failed rollback must retain the only recoverable copy of the old package."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            package = root / "Packages" / self.builder.PACKAGE_NAME
            package.mkdir(parents=True)
            (package / "sentinel.txt").write_text("keep", encoding="utf-8")
            paths = self.builder.BuildPaths(
                root / "runtime.zip",
                root / "inventory.json",
                package,
            )
            artifact = self.builder.RuntimeArtifact(
                name=self.builder.ARTIFACT_NAME,
                sha256="0" * 64,
                size=1,
                inventory_file_count=1,
            )
            real_copytree = self.builder.shutil.copytree
            copy_count = 0

            def fail_restore_copy(source, destination, *args, **kwargs):
                """Fail the restore copy after allowing the backup copy."""
                nonlocal copy_count
                copy_count += 1
                if copy_count == 2:
                    raise OSError("restore copy failed")
                return real_copytree(source, destination, *args, **kwargs)

            with mock.patch.object(self.builder, "ROOT", root):
                with mock.patch.object(self.builder, "require_inputs", return_value=({}, artifact)):
                    with mock.patch.object(self.builder, "extract_runtime", side_effect=RuntimeError("generation failed")):
                        with mock.patch.object(self.builder.shutil, "copytree", side_effect=fail_restore_copy):
                            with self.assertRaises(RuntimeError) as raised:
                                _ = self.builder.build_package(paths)

            rollback_root = root / "build" / "r2fu-runtime-package-rollback"
            snapshots = list(rollback_root.iterdir())
            self.assertEqual(1, len(snapshots), f"expected one preserved snapshot, got {snapshots}")
            snapshot = snapshots[0]
            self.assertEqual("keep", (snapshot / "sentinel.txt").read_text(encoding="utf-8"))
            self.assertIn("generation failed", str(raised.exception))
            self.assertIn("restore copy failed", str(raised.exception))
            self.assertIn(str(snapshot), str(raised.exception))

    def test_build_package_keeps_existing_package_if_reset_fails(self) -> None:
        """Rollback should not mask reset_package_dir path-safety failures."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            package = root / "not-the-package"
            package.mkdir()
            sentinel = package / "sentinel.txt"
            sentinel.write_text("keep", encoding="utf-8")
            paths = self.builder.BuildPaths(root / "runtime.zip", root / "inventory.json", package)
            artifact = self.builder.RuntimeArtifact(
                name=self.builder.ARTIFACT_NAME,
                sha256="0" * 64,
                size=1,
                inventory_file_count=1,
            )

            with mock.patch.object(self.builder, "ROOT", root):
                with mock.patch.object(self.builder, "require_inputs", return_value=({}, artifact)):
                    with self.assertRaises(ValueError):
                        self.builder.build_package(paths)

            self.assertTrue(sentinel.exists())
            self.assertEqual("keep", sentinel.read_text(encoding="utf-8"))

    def test_generated_dll_meta_uses_plugin_importer(self) -> None:
        """Generated Unity DLL metadata should import native plugins, not text."""
        relative = "Runtime/Ros2ForUnity/Plugins/Windows/x86_64/rcl.dll"

        text = self.builder.generated_meta_text(Path(relative), relative, is_dir=False, guid="1" * 32)

        self.assertIn("PluginImporter:", text)
        self.assertIn("Standalone: Win64", text)
        self.assertIn("CPU: x86_64", text)
        self.assertNotIn("TextScriptImporter:", text)

    def test_default_inventory_is_kept_outside_resettable_package(self) -> None:
        """The default inventory must live in the adapter compliance directory."""
        expected = (
            self.builder.ROOT
            / "Packages"
            / "dev.unity2foxglove.ros2forunity"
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

    def test_standalone_patch_normalizes_legacy_artifact_methods(self) -> None:
        """Legacy standalone method bodies must be replaced before isolation checks run."""
        source = (
            "    private static void SetStandalonePrefixPath()\n"
            "    {\n"
            "        string prefixSource = \"asset root\";\n"
            "        SetProcessEnvironmentVariable(\"AMENT_PREFIX_PATH\", prefixPath);\n"
            "    }\n\n"
            "    private static void SetStandaloneRmwImplementation()\n"
            "    {\n"
            "        if (String.IsNullOrEmpty(Environment.GetEnvironmentVariable(\"RMW_IMPLEMENTATION\")))\n"
            "        {\n"
            "            // Fast-RTPS is the bundled standalone RMW.\n"
            "            SetProcessEnvironmentVariable(\"RMW_IMPLEMENTATION\", \"rmw_fastrtps_cpp\");\n"
            "        }\n"
            "    }\n\n"
            "    private static void SetStandaloneRosDistro(string ros2Codename)\n"
            "    {\n"
            "        if (String.IsNullOrEmpty(Environment.GetEnvironmentVariable(\"ROS_DISTRO\")))\n"
            "        {\n"
            "            SetProcessEnvironmentVariable(\"ROS_DISTRO\", ros2Codename);\n"
            "        }\n"
            "    }\n\n"
            "    private static void SetStandaloneRos2csSpinFallback(string ros2Codename)\n"
            "    {\n"
            "    }\n"
        )

        patched = self.builder.replace_existing_standalone_prefix_method(source)
        patched = self.builder.replace_existing_standalone_rmw_method(patched)
        patched = self.builder.replace_existing_standalone_distro_method(patched)
        self.assertIn("standalone runtime must not inherit or require a sourced ROS 2 workspace", patched)
        self.assertIn("standalone Jazzy runtime owns its RMW selection", patched)
        self.assertIn("standalone runtime owns ROS_DISTRO", patched)
        self.assertNotIn("prefixSource", patched)
        self.assertNotIn("Fast-RTPS is the bundled standalone RMW", patched)
        self.assertEqual(
            patched,
            self.builder.replace_existing_standalone_distro_method(
                self.builder.replace_existing_standalone_rmw_method(
                    self.builder.replace_existing_standalone_prefix_method(patched)
                )
            ),
        )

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

    def test_legacy_dll_meta_overlay_preserves_guid_while_upgrading_importer(self) -> None:
        """Legacy two-line DLL metas should keep GUIDs while gaining PluginImporter."""
        legacy = b"fileFormatVersion: 2\nguid: abcdefabcdefabcdefabcdefabcdefab\n"

        data = self.builder.normalize_meta_overlay(
            "Runtime/Ros2ForUnity/Plugins/ros2cs_core.dll.meta",
            legacy,
        ).decode("utf-8")

        self.assertIn("guid: abcdefabcdefabcdefabcdefabcdefab", data)
        self.assertIn("PluginImporter:", data)
        self.assertIn("Standalone: Win64", data)

    def test_win64_upgrade_preserves_custom_plugin_importers(self) -> None:
        """Upgrade the generated Win64 importer while preserving user settings and GUIDs."""
        for asset in ("Plugins/ros2cs_core.dll", "Plugins/Windows/x86_64/rcl.dll"):
            relative = "Runtime/Ros2ForUnity/" + asset
            meta = relative + ".meta"
            guid = "abcdefabcdefabcdefabcdefabcdefab"
            current = self.builder.generated_meta_text(Path(relative), relative, False, guid=guid).encode()
            previous = current.replace(b"Standalone: Win64", b"Standalone: Windows")
            custom = previous.replace(b"isPreloaded: 0", b"isPreloaded: 1")
            self.assertNotEqual(previous, current)
            self.assertNotEqual(custom, previous)
            for template in (previous, previous.replace(b"\n", b"\r\n"), current):
                self.assertEqual(current, self.builder.normalize_meta_overlay(meta, template))
            self.assertEqual(custom, self.builder.normalize_meta_overlay(meta, custom))

    def test_archive_alone_supplies_the_fastdds_dynamic_typesupport_library(self) -> None:
        """Extract the packaged DLL without reading a local ROS installation."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            archive = root / "runtime.zip"
            package = root / "package"
            absent = root / "missing-ros2-bin"
            dll = "Ros2ForUnity/Plugins/Windows/x86_64/rosidl_dynamic_typesupport_fastrtps.dll"
            with zipfile.ZipFile(archive, "w") as artifact:
                artifact.writestr(dll, b"from the pinned runtime archive")
            paths = self.builder.parse_args(["--zip", str(archive), "--package", str(package), "--ros2-bin", str(absent)])
            self.builder.extract_runtime(paths)
            self.assertEqual(b"from the pinned runtime archive", (package / "Runtime" / dll).read_bytes())
            self.assertFalse(absent.exists())

    def test_patch_standalone_environment_rejects_unpatched_path_call_site(self) -> None:
        """Bootstrap patching should fail if the managed PATH write call remains."""
        text = (
            "using System.Reflection;\n"
            "public class ROS2ForUnity\n"
            "{\n"
            "    private bool ownsLifecycle;\n"
            "    private string GetEnvPathVariableValue()\n"
            "    {\n"
            "        return Environment.GetEnvironmentVariable(GetEnvPathVariableName());\n"
            "    }\n"
            "        Environment.SetEnvironmentVariable(GetEnvPathVariableName(), string.Join(envPathSep.ToString(), entries));\n"
            "        Environment.SetEnvironmentVariable(GetEnvPathVariableName(), string.Join(envPathSep.ToString(), entries));\n"
            "}\n"
        )

        with self.assertRaises(ValueError):
            self.builder.patch_standalone_environment_bootstrap(text)

    def test_require_inputs_rejects_mismatched_artifact_size(self) -> None:
        """Inventory artifactSize must match the artifact when it is present."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            artifact = root / self.builder.ARTIFACT_NAME
            artifact.write_bytes(b"artifact")
            digest = hashlib.sha256(b"artifact").hexdigest()
            inventory = root / "inventory.json"
            inventory.write_text(
                json.dumps(
                    {
                        "runtimeId": self.builder.RUNTIME_ID,
                        "sha256": digest,
                        "artifactSize": 999,
                        "fileCount": 1,
                    }
                ),
                encoding="utf-8",
            )
            paths = self.builder.BuildPaths(artifact, inventory, root / "package")

            with mock.patch.object(self.builder, "EXPECTED_ARTIFACT_SHA256", digest):
                with self.assertRaises(ValueError):
                    self.builder.require_inputs(paths)


if __name__ == "__main__":
    unittest.main()

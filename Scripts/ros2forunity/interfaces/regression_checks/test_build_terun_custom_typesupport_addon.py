"""Regression checks for Phase181 custom typesupport candidate packaging."""

from __future__ import annotations

import json
import runpy
import subprocess
import sys
import unittest
from unittest import mock
from dataclasses import replace
from pathlib import Path

from Scripts.package.package_catalog import PACKAGES
from Scripts.test_support.phase181_scratch import temporary_directory
from Scripts.ros2forunity.interfaces import (
    build_terun_custom_typesupport_addon as builder,
    interface_digest,
    sync_terun_custom_typesupport_addon,
    validate_terun_custom_typesupport_addon,
)

from Scripts.ros2forunity.interfaces.build_terun_custom_typesupport_addon import (
    CandidateBuildError,
    CandidateBuildRequest,
    MANAGED_ASSEMBLY_FILE,
    _catalog_source,
    _managed_package_assembly_path,
    _repair_tracked_addon_catalog,
    _repair_tracked_addon_interface_identity,
    _repair_tracked_addon_license_eol,
    _runtime_rmws,
    _unity_plugin_importer_arguments,
    _write_candidate_texts,
    _write_inventory,
    _load_toolchain_provenance,
    _package_metadata,
    build_candidate,
    candidate_package_root,
    parse_args,
    select_candidate_native_libraries,
    verify_candidate_source_lock,
)
from Scripts.ros2forunity.interfaces.terun_custom_typesupport_common import (
    ROS_PACKAGE_NAME,
    STATIC_INTERFACE_PACKAGE_ID,
    addon_package_id,
    base_runtime_package_id,
    compute_static_interface_digest,
    file_sha256,
    normalized_json_sha256,
)

ROOT = Path(__file__).resolve().parents[4]


class CustomTypesupportCandidateBuildTests(unittest.TestCase):
    """Represent CustomTypesupportCandidateBuildTests."""
    def test_source_uses_named_split_package(self) -> None:
        """Require the candidate builder facade to use its named source package."""
        package = Path(__import__(
            "Scripts.ros2forunity.interfaces.build_terun_custom_typesupport_addon",
            fromlist=["__file__"],
        ).__file__).with_suffix("")
        self.assertTrue(package.is_dir())
        self.assertTrue((package / "__main__.py").is_file())

    def test_entrypoints_propagate_unexpected_failures(self) -> None:
        """Entrypoints preserve unexpected failures from the main routine."""
        for entrypoint in ("module", "facade"):
            with self.subTest(entrypoint=entrypoint):
                with mock.patch.object(builder, "main", side_effect=RuntimeError("boom")):
                    with mock.patch.dict(sys.modules, {"build_terun_custom_typesupport_addon": builder}):
                        with mock.patch.object(sys, "path", sys.path.copy()):
                            with self.assertRaisesRegex(RuntimeError, "boom"):
                                if entrypoint == "module":
                                    runpy.run_module(builder.__name__ + ".__main__", run_name="__main__")
                                else:
                                    runpy.run_path(builder.__file__, run_name="__main__")

    def test_entrypoints_propagate_keyboard_interrupt(self) -> None:
        """Entrypoints preserve keyboard interrupts from the main routine."""
        for entrypoint in ("module", "facade"):
            with self.subTest(entrypoint=entrypoint):
                with mock.patch.object(builder, "main", side_effect=KeyboardInterrupt()):
                    with mock.patch.dict(sys.modules, {"build_terun_custom_typesupport_addon": builder}):
                        with mock.patch.object(sys, "path", sys.path.copy()):
                            with self.assertRaises(KeyboardInterrupt):
                                if entrypoint == "module":
                                    runpy.run_module(builder.__name__ + ".__main__", run_name="__main__")
                                else:
                                    runpy.run_path(builder.__file__, run_name="__main__")

    def test_common_validator_preserves_noop_module_entrypoint(self) -> None:
        """The common validator module remains a successful no-op entrypoint."""
        completed = subprocess.run(
            [sys.executable, "-B", "-m", "Scripts.ros2forunity.interfaces.terun_custom_typesupport_common"],
            cwd=Path(builder.__file__).resolve().parents[3],
            capture_output=True,
            text=True,
            check=False,
        )
        self.assertEqual(0, completed.returncode, completed.stderr)
        self.assertEqual("", completed.stdout)
        self.assertEqual("", completed.stderr)

    def test_check_source_cli_does_not_invent_machine_specific_toolchain_sources(self) -> None:
        """Verify check source cli does not invent machine specific toolchain sources."""
        request, check_source, repair_catalog, repair_license_eol, repair_package_metadata, repair_interface_identity = parse_args(("--distro", "humble", "--check-source"))

        self.assertTrue(check_source)
        self.assertFalse(repair_catalog)
        self.assertFalse(repair_license_eol)
        self.assertFalse(repair_package_metadata)
        self.assertFalse(repair_interface_identity)
        self.assertIsNone(request.ros2cs_source)
        self.assertIsNone(request.ros2cs_install)
        self.assertIsNone(request.r2fu_source)

    def test_full_candidate_build_requires_explicit_toolchain_sources(self) -> None:
        """Verify full candidate build requires explicit toolchain sources."""
        with self._fixture() as fixture:
            request = replace(
                fixture.request,
                ros2cs_source=None,
                ros2cs_install=None,
                r2fu_source=None,
            )

            with self.assertRaisesRegex(CandidateBuildError, "provide-ros2cs-source"):
                build_candidate(request)

    def test_full_candidate_build_rejects_isolated_build_root_before_characterization(self) -> None:
        """Reject a build directory that Unity cannot import from before native compilation."""
        with self._fixture() as fixture:
            request = replace(
                fixture.request,
                repo_root=fixture.root,
                build_root=fixture.request.build_root / "isolated" / "build",
            )
            with mock.patch.object(builder, "characterize", side_effect=AssertionError("native build started")):
                with self.assertRaisesRegex(CandidateBuildError, "use-repository-build-root"):
                    build_candidate(request)

    def test_candidate_build_requires_input_bound_toolchain_provenance(self) -> None:
        """A controlled candidate must consume the matching preflight attestation."""
        with self._fixture() as fixture:
            provenance = fixture.root / "build" / "phase181" / "humble" / "provenance" / "toolchain.json"
            provenance.parent.mkdir(parents=True, exist_ok=True)
            provenance.write_text(
                json.dumps({"schemaVersion": 1, "distro": "humble"}),
                encoding="utf-8",
            )
            with self.assertRaisesRegex(CandidateBuildError, "repair-toolchain-provenance"):
                _load_toolchain_provenance(fixture.request)

    def test_candidate_package_is_constrained_to_its_distro_build_root(self) -> None:
        """Verify candidate package is constrained to its distro build root."""
        request = self._request()
        self.assertEqual(
            request.build_root / "phase181" / "humble" / "candidate" / "package",
            candidate_package_root(request),
        )

        unsafe = CandidateBuildRequest(
            distro="humble",
            static_interface_package=request.static_interface_package,
            base_runtime_package=request.base_runtime_package,
            ros2_root=request.ros2_root,
            ros2cs_source=request.ros2cs_source,
            ros2cs_install=request.ros2cs_install,
            r2fu_source=request.r2fu_source,
            build_root=request.build_root.parent,
        )
        with self.assertRaises(CandidateBuildError):
            candidate_package_root(unsafe)

    def test_managed_ros2cs_assembly_stays_at_the_plugins_root(self) -> None:
        """Match the R2FU package layout: managed assembly above Win64 native DLLs."""
        package_root = Path("candidate") / "package"

        self.assertEqual(
            package_root / "Runtime" / "Ros2ForUnity" / "Plugins" / MANAGED_ASSEMBLY_FILE,
            _managed_package_assembly_path(package_root),
        )

    def test_inventory_records_native_plugin_importer_metadata(self) -> None:
        """Native PluginImporter metadata is verified payload, never untracked candidate debris."""
        with temporary_directory("typesupport-native-meta-") as temporary:
            package = Path(temporary) / "package"
            native = package / "Runtime" / "Ros2ForUnity" / "Plugins" / "Windows" / "x86_64" / "custom.dll"
            native.parent.mkdir(parents=True)
            native.write_bytes(b"native")
            native.with_name(native.name + ".meta").write_text("PluginImporter:\n", encoding="utf-8")

            _write_inventory(package)

            inventory = json.loads((package / "RuntimeSupport" / "typesupport-inventory.json").read_text(encoding="utf-8"))
            paths = {entry["path"] for entry in inventory["entries"]}
            self.assertIn("Runtime/Ros2ForUnity/Plugins/Windows/x86_64/custom.dll.meta", paths)

    def test_candidate_texts_canonicalize_license_before_inventory_hashing(self) -> None:
        """Candidate legal text must use canonical LF bytes before inventory hashing."""
        with self._fixture() as fixture:
            package = fixture.root / "candidate" / "package"

            _write_candidate_texts(package, fixture.root, "humble")
            _write_inventory(package)

            license_path = package / "LICENSE"
            self.assertEqual(b"fixture license\nsecond line\n", license_path.read_bytes())
            inventory = json.loads(
                (package / "RuntimeSupport" / "typesupport-inventory.json").read_text(encoding="utf-8")
            )
            license_entry = next(entry for entry in inventory["entries"] if entry["path"] == "LICENSE")
            self.assertEqual(license_path.stat().st_size, license_entry["byteLength"])
            self.assertEqual(file_sha256(license_path), license_entry["sha256"])

    def test_tracked_license_repair_restores_only_the_inventory_locked_lf_text(self) -> None:
        """A preflight repair may restore only the source-locked legal text."""
        with self._fixture() as fixture:
            target = fixture.root / "Packages" / "ros2" / "runtimes" / addon_package_id("humble")
            license_path = target / "LICENSE"
            payload_path = target / "Runtime" / "payload.bin"
            payload_path.parent.mkdir(parents=True)
            payload_path.write_bytes(b"payload must remain unchanged")
            license_path.write_bytes(b"fixture license\nsecond line\n")
            _write_inventory(target)
            inventory_before = (target / "RuntimeSupport" / "typesupport-inventory.json").read_bytes()
            license_path.write_bytes(b"fixture license\r\nsecond line\r\n")

            changed = _repair_tracked_addon_license_eol(replace(fixture.request, repo_root=fixture.root))

            self.assertTrue(changed)
            self.assertEqual(b"fixture license\nsecond line\n", license_path.read_bytes())
            self.assertEqual(b"payload must remain unchanged", payload_path.read_bytes())
            self.assertEqual(inventory_before, (target / "RuntimeSupport" / "typesupport-inventory.json").read_bytes())

    def test_tracked_license_repair_rejects_an_inventory_with_noncanonical_license_bytes(self) -> None:
        """A repair must not rewrite an inventory whose legal-text hash is not canonical."""
        with self._fixture() as fixture:
            target = fixture.root / "Packages" / "ros2" / "runtimes" / addon_package_id("humble")
            target.mkdir(parents=True)
            (target / "LICENSE").write_bytes(b"fixture license\r\nsecond line\r\n")
            _write_inventory(target)

            with self.assertRaisesRegex(CandidateBuildError, "repair-typesupport-license-inventory"):
                _repair_tracked_addon_license_eol(replace(fixture.request, repo_root=fixture.root))

    def test_source_lock_drift_fails_before_build(self) -> None:
        """Verify source lock drift fails before build."""
        with self._fixture() as fixture:
            request = fixture.request
            self.assertEqual(fixture.digest, verify_candidate_source_lock(request))
            (fixture.static / "Ros2Package~" / "msg" / "State.msg").write_text("string changed\n", encoding="utf-8")
            with self.assertRaises(CandidateBuildError):
                verify_candidate_source_lock(request)

    def test_native_allowlist_excludes_python_generator_and_preserves_required_closure(self) -> None:
        """Verify native allowlist excludes python generator and preserves required closure."""
        root = Path("candidate") / "i" / "bin"
        paths = (
            root / (ROS_PACKAGE_NAME + "__rosidl_generator_c.dll"),
            root / (ROS_PACKAGE_NAME + "__rosidl_generator_py.dll"),
            root / (ROS_PACKAGE_NAME + "__rosidl_typesupport_c.dll"),
            root / (ROS_PACKAGE_NAME + "_state__rosidl_typesupport_c_native.dll"),
            root / "unrelated.dll",
        )
        selected = select_candidate_native_libraries(paths)
        self.assertEqual(
            (
                paths[0],
                paths[2],
                paths[3],
            ),
            selected,
        )

    def test_runtime_rmw_capability_uses_explicit_modes_then_legacy_manifest_fields(self) -> None:
        """Verify runtime rmw capability uses explicit modes then legacy manifest fields."""
        self.assertEqual(
            ("rmw_fastrtps_cpp",),
            _runtime_rmws({"rmwImplementation": "rmw_fastrtps_cpp"}, "humble"),
        )
        self.assertEqual(
            ("rmw_fastrtps_cpp", "rmw_zenoh_cpp"),
            _runtime_rmws(
                {
                    "communicationModes": [
                        {"rmwImplementation": "rmw_zenoh_cpp"},
                        {"rmwImplementation": "rmw_fastrtps_cpp"},
                    ]
                },
                "lyrical",
            ),
        )
        with self.assertRaises(CandidateBuildError):
            _runtime_rmws({"supportedRmwImplementations": []}, "jazzy")

    def test_generated_catalog_embeds_resolved_static_interface_metadata(self) -> None:
        """Verify generated catalog embeds resolved static interface metadata."""
        interface_digest = "a" * 64
        catalog = _catalog_source(
            distro="lyrical",
            interface_digest=interface_digest,
            type_map=(
                {
                    "canonicalRosType": ROS_PACKAGE_NAME + "/msg/State",
                    "managedType": ROS_PACKAGE_NAME + ".msg.State",
                },
            ),
            supported_rmws=("rmw_fastrtps_cpp", "rmw_zenoh_cpp"),
        )

        self.assertIn('return "' + STATIC_INTERFACE_PACKAGE_ID + '";', catalog)
        self.assertIn('return "' + ROS_PACKAGE_NAME + '";', catalog)
        self.assertIn('return "' + interface_digest + '";', catalog)
        self.assertIn('return "dev.terun.ros2.runtime.lyrical.win64";', catalog)
        self.assertIn("public static class TerunRos2CustomTypesupportMetadata", catalog)
        self.assertIn("public const int InterfaceRevision = 1;", catalog)
        self.assertIn('public const string InterfaceDigest = "' + interface_digest + '";', catalog)
        self.assertNotIn("STATIC_INTERFACE_PACKAGE_ID", catalog)
        self.assertNotIn("interface_digest", catalog)
        self.assertNotIn("base_runtime", catalog)
        self.assertEqual(1, catalog.count("public string Platform"))
        self.assertIn("TerunRos2CustomTypesupportNativePluginBootstrap.Register(", catalog)
        self.assertLess(
            catalog.index("TerunRos2CustomTypesupportNativePluginBootstrap.Register("),
            catalog.index("TerunRos2CustomTypesupportCatalogRegistry.Register("),
        )
        self.assertNotIn("ROS2.GlobalVariables", catalog)

    def test_generated_package_metadata_declares_static_interface_dependency(self) -> None:
        """Generated add-on metadata must declare the static interface package."""
        with self._fixture() as fixture:
            (fixture.static / "package.json").write_text(
                json.dumps(
                    {
                        "name": STATIC_INTERFACE_PACKAGE_ID,
                        "version": "0.1.0-preview.1",
                    }
                ),
                encoding="utf-8",
            )
            source = fixture.root / "Packages" / "ros2" / "runtimes" / addon_package_id("humble") / "package.json"
            source.parent.mkdir(parents=True)
            source.write_text(
                json.dumps(
                    {
                        "name": addon_package_id("humble"),
                        "version": "0.1.0-preview.1",
                        "dependencies": {
                            "dev.unity2foxglove.ros2forunity": "0.1.0-preview.1",
                            "dev.terun.ros2.runtime.humble.win64": "0.1.0-preview.1",
                        },
                    }
                ),
                encoding="utf-8",
            )
            target = fixture.root / "build" / "candidate" / "package"
            _package_metadata(fixture.request, target)
            package = json.loads((target / "package.json").read_text(encoding="utf-8"))
            self.assertEqual(
                "0.1.0-preview.1",
                package["dependencies"][STATIC_INTERFACE_PACKAGE_ID],
            )
            self.assertIn("Generated sample", package["description"])

    def test_generated_catalog_uses_resolved_runtime_rmw_capability(self) -> None:
        """Catalog capability must follow the validated runtime manifest, not distro defaults."""
        catalog = _catalog_source(
            distro="jazzy",
            interface_digest="b" * 64,
            type_map=({"canonicalRosType": ROS_PACKAGE_NAME + "/msg/State", "managedType": ROS_PACKAGE_NAME + ".msg.State"},),
            supported_rmws=("rmw_zenoh_cpp",),
        )

        self.assertIn('private static readonly string[] s_rmws = { "rmw_zenoh_cpp" };', catalog)
        self.assertNotIn('"rmw_fastrtps_cpp"', catalog)

    def test_rebuilding_plugins_preserves_installed_guids_and_imports_new_settings(self) -> None:
        """Preserve existing plugin identities by relative path across Unity imports."""
        with self._fixture() as fixture:
            editor = fixture.root / "Unity.exe"
            editor.touch()
            (fixture.root / "Unity2Foxglove").mkdir()
            request = replace(fixture.request, repo_root=fixture.root, unity_executable=editor)
            candidate = candidate_package_root(request)
            installed = fixture.root / "Packages" / "ros2" / "runtimes" / addon_package_id(request.distro)
            plugins = Path("Runtime/Ros2ForUnity/Plugins")
            native = plugins / "Windows/x86_64"
            generated_guid = b"e" * 32
            generated = b"guid: " + generated_guid + b"\r\nPluginImporter:\r\n  userData: " + generated_guid + b"\r\n"
            expected = {}
            for relative, previous in ((plugins / "shared.dll", b"a" * 32),
                                       (native / "shared.dll", b"b" * 32), (native / "new.dll", None)):
                dll = candidate / relative
                dll.parent.mkdir(parents=True, exist_ok=True)
                dll.touch()
                meta = dll.with_suffix(".dll.meta")
                meta.write_bytes(generated)
                if previous is not None:
                    old_meta = (installed / relative).with_suffix(".dll.meta")
                    old_meta.parent.mkdir(parents=True, exist_ok=True)
                    old_meta.write_bytes(b"guid: " + previous + b"\nPluginImporter:\n  userData: previous\n")
                expected[meta] = generated if previous is None else generated.replace(generated_guid, previous, 1)

            with mock.patch.object(subprocess, "run", return_value=subprocess.CompletedProcess([], 0)):
                builder._run_unity_plugin_importer(request, candidate / plugins / "shared.dll", input_is_directory=False)
                builder._run_unity_plugin_importer(request, candidate / native, input_is_directory=True)
            self.assertEqual(expected, {meta: meta.read_bytes() for meta in expected})

    def test_unity_plugin_importer_uses_one_native_directory_pass(self) -> None:
        """Keep the managed and native importer boundaries explicit and bounded."""
        managed = _unity_plugin_importer_arguments(
            Path("candidate/i/bin/interfaces_assembly.dll"),
            Path("candidate/package/interfaces_assembly.dll.meta"),
            input_is_directory=False,
        )
        native = _unity_plugin_importer_arguments(
            Path("candidate/package/Runtime/Ros2ForUnity/Plugins/Windows/x86_64"),
            Path("candidate/package/Runtime/Ros2ForUnity/Plugins/Windows/x86_64"),
            input_is_directory=True,
        )

        self.assertEqual(
            (
                "-phase181TypesupportManagedInput",
                "candidate/i/bin/interfaces_assembly.dll",
                "-phase181TypesupportManagedMetaOutput",
                "candidate/package/interfaces_assembly.dll.meta",
            ),
            managed,
        )
        self.assertEqual(
            (
                "-phase181TypesupportPluginInputDirectory",
                "candidate/package/Runtime/Ros2ForUnity/Plugins/Windows/x86_64",
                "-phase181TypesupportPluginMetaOutputDirectory",
                "candidate/package/Runtime/Ros2ForUnity/Plugins/Windows/x86_64",
            ),
            native,
        )

    def test_catalog_repair_regenerates_only_the_tracked_catalog_and_inventory(self) -> None:
        """Verify catalog repair regenerates only the tracked catalog and inventory."""
        with self._fixture() as fixture:
            target = fixture.root / "Packages" / "ros2" / "runtimes" / addon_package_id("humble")
            generated = target / "Runtime" / "Terun" / "Generated"
            generated.mkdir(parents=True)
            (target / "RuntimeSupport").mkdir()
            (target / "RuntimeSupport" / "typesupport-manifest.json").write_text(
                json.dumps(
                    {
                        "source": {
                            "upmPackageId": STATIC_INTERFACE_PACKAGE_ID,
                            "rosPackageName": ROS_PACKAGE_NAME,
                            "interfaceRevision": 1,
                            "interfaceDigest": fixture.digest,
                        },
                        "baseRuntime": {
                            "packageId": "dev.terun.ros2.runtime.humble.win64",
                        },
                        "supportedRmwImplementations": ["rmw_fastrtps_cpp"],
                        "managed": {
                            "typeMap": [
                                {
                                    "canonicalRosType": ROS_PACKAGE_NAME + "/msg/State",
                                    "managedType": ROS_PACKAGE_NAME + ".msg.State",
                                },
                            ],
                        },
                    }
                ),
                encoding="utf-8",
            )
            stale_catalog = generated / "TerunCustomTypesupportCatalog.g.cs"
            stale_catalog.write_text("stale catalog", encoding="utf-8")
            (target / "LICENSE").write_bytes(b"fixture license\r\nsecond line\r\n")
            # Unity can create this local importer beside a tracked package
            # asset; it is not package payload and must not become inventory.
            (target / "LICENSE.meta").write_text("unity-generated\n", encoding="utf-8")
            request = CandidateBuildRequest(
                distro="humble",
                static_interface_package=fixture.static,
                base_runtime_package=fixture.root / "Packages" / "ros2" / "runtimes" / "dev.terun.ros2.runtime.humble.win64",
                ros2_root=fixture.root / "ros2-windows" / "ros2_humble",
                ros2cs_source=fixture.root / "ros2cs",
                ros2cs_install=fixture.root / "ros2cs" / "install-humble",
                r2fu_source=fixture.root / "ros2-for-unity",
                build_root=fixture.root / "build",
                repo_root=fixture.root,
            )

            repaired = _repair_tracked_addon_catalog(request)

            self.assertEqual(stale_catalog, repaired)
            catalog = repaired.read_text(encoding="utf-8")
            self.assertIn('return "' + STATIC_INTERFACE_PACKAGE_ID + '";', catalog)
            self.assertIn('return "dev.terun.ros2.runtime.humble.win64";', catalog)
            inventory = json.loads(
                (target / "RuntimeSupport" / "typesupport-inventory.json").read_text(encoding="utf-8")
            )
            catalog_entry = next(
                entry
                for entry in inventory["entries"]
                if entry["path"] == "Runtime/Terun/Generated/TerunCustomTypesupportCatalog.g.cs"
            )
            self.assertEqual(repaired.stat().st_size, catalog_entry["byteLength"])
            self.assertEqual(file_sha256(repaired), catalog_entry["sha256"])
            self.assertNotIn("LICENSE.meta", {entry["path"] for entry in inventory["entries"]})
            self.assertNotIn(b"\r", repaired.read_bytes())
            license_path = target / "LICENSE"
            self.assertEqual(b"fixture license\nsecond line\n", license_path.read_bytes())
            license_entry = next(entry for entry in inventory["entries"] if entry["path"] == "LICENSE")
            self.assertEqual(license_path.stat().st_size, license_entry["byteLength"])
            self.assertEqual(file_sha256(license_path), license_entry["sha256"])

    def test_interface_identity_repair_refreshes_the_base_runtime_identity(self) -> None:
        """A renamed base runtime updates its package ID and manifest hash without a payload rebuild."""
        recorded = {"packageName": "dev.example.old.runtime", "artifactSha256": "a" * 64}
        current = {**recorded, "packageName": base_runtime_package_id("humble")}
        self._assert_base_runtime_identity_repair(recorded, current, accepted=True)

    def test_interface_identity_repair_rejects_a_changed_base_runtime(self) -> None:
        """A base runtime that differs in more than its name needs a rebuild, renamed or not."""
        package_id = base_runtime_package_id("humble")
        for recorded_id in ("dev.example.old.runtime", package_id):
            with self.subTest(recorded_id=recorded_id):
                recorded = {"packageName": recorded_id, "artifactSha256": "a" * 64}
                current = {"packageName": package_id, "artifactSha256": "b" * 64}
                self._assert_base_runtime_identity_repair(recorded, current, accepted=False)

    def test_interface_identity_repair_rejects_another_runtime_package(self) -> None:
        """A runtime manifest that names a different package is not the renamed base runtime."""
        recorded = {"packageName": base_runtime_package_id("humble"), "artifactSha256": "a" * 64}
        current = {**recorded, "packageName": base_runtime_package_id("jazzy")}
        self._assert_base_runtime_identity_repair(recorded, current, accepted=False)

    def _assert_base_runtime_identity_repair(
        self, recorded_runtime: dict[str, str], runtime_manifest: dict[str, str], *, accepted: bool
    ) -> None:
        """Repair a tracked add-on built against one runtime manifest while another one is present."""
        with self._fixture() as fixture:
            request = replace(fixture.request, repo_root=fixture.root)
            runtime_support = request.base_runtime_package / "RuntimeSupport"
            runtime_support.mkdir(parents=True)
            (runtime_support / "runtime-manifest.json").write_text(json.dumps(runtime_manifest), encoding="utf-8")
            target = fixture.root / "Packages" / "ros2" / "runtimes" / addon_package_id("humble")
            generated = target / "Runtime" / "Terun" / "Generated"
            generated.mkdir(parents=True)
            (generated / "TerunCustomTypesupportCatalog.g.cs").write_text("stale catalog", encoding="utf-8")
            payload = target / "Runtime" / "payload.bin"
            payload.write_bytes(b"payload must remain unchanged")
            manifest_path = target / "RuntimeSupport" / "typesupport-manifest.json"
            manifest_path.parent.mkdir()
            manifest_path.write_text(
                json.dumps(
                    {
                        "source": {
                            "upmPackageId": STATIC_INTERFACE_PACKAGE_ID,
                            "rosPackageName": ROS_PACKAGE_NAME,
                            "interfaceRevision": 1,
                            "interfaceDigest": "0" * 64,
                        },
                        "baseRuntime": {
                            "packageId": recorded_runtime["packageName"],
                            "runtimeManifestSha256": normalized_json_sha256(recorded_runtime),
                            "rosDistro": "humble",
                        },
                        "supportedRmwImplementations": ["rmw_fastrtps_cpp"],
                        "managed": {
                            "typeMap": [
                                {
                                    "canonicalRosType": ROS_PACKAGE_NAME + "/msg/State",
                                    "managedType": ROS_PACKAGE_NAME + ".msg.State",
                                },
                            ],
                        },
                    }
                ),
                encoding="utf-8",
            )

            files = {path: path.read_bytes() for path in target.rglob("*") if path.is_file()}

            if not accepted:
                with self.assertRaisesRegex(CandidateBuildError, "repair-base-runtime-requires-rebuild"):
                    _repair_tracked_addon_interface_identity(request)
                self.assertEqual(files, {path: path.read_bytes() for path in target.rglob("*") if path.is_file()})
                return

            _repair_tracked_addon_interface_identity(request)

            repaired = json.loads(manifest_path.read_text(encoding="utf-8"))
            self.assertEqual(fixture.digest, repaired["source"]["interfaceDigest"])
            self.assertEqual(
                {
                    "packageId": base_runtime_package_id("humble"),
                    "runtimeManifestSha256": normalized_json_sha256(runtime_manifest),
                    "rosDistro": "humble",
                },
                repaired["baseRuntime"],
            )
            self.assertEqual(b"payload must remain unchanged", payload.read_bytes())

    def test_tool_defaults_match_the_package_catalog(self) -> None:
        """Every interface tool finds the packages where the repository keeps them."""
        folder = {package_id: ROOT / entry.directory for package_id, entry in PACKAGES.items()}
        static = folder[STATIC_INTERFACE_PACKAGE_ID]
        self.assertEqual(static, interface_digest._default_package_root())
        for distro in ("humble", "jazzy", "lyrical"):
            with self.subTest(distro=distro):
                addon = folder[addon_package_id(distro)]
                runtime = folder[base_runtime_package_id(distro)]
                build = parse_args(("--distro", distro))[0]
                self.assertEqual((static, runtime), (build.static_interface_package, build.base_runtime_package))
                check = validate_terun_custom_typesupport_addon.parse_args(("--distro", distro))
                self.assertEqual(
                    (addon, static, runtime),
                    (check.addon_package, check.static_interface_package, check.base_runtime_package),
                )
                sync = sync_terun_custom_typesupport_addon.parse_args(("--distro", distro))
                self.assertEqual(
                    (addon, static, runtime),
                    (
                        sync.target_package,
                        sync.validation_request.static_interface_package,
                        sync.validation_request.base_runtime_package,
                    ),
                )

    def _request(self) -> CandidateBuildRequest:
        """Implement the internal request step."""
        root = Path(__file__).resolve().parents[4] / "build" / "Tests" / "Phase181" / "request"
        return CandidateBuildRequest(
            distro="humble",
            static_interface_package=root / "Packages" / "ros2" / "dev.terun.ros2.interfaces",
            base_runtime_package=root / "Packages" / "ros2" / "runtimes" / "dev.terun.ros2.runtime.humble.win64",
            ros2_root=root / "ros2-windows" / "ros2_humble",
            ros2cs_source=root / "ros2cs",
            ros2cs_install=root / "ros2cs" / "install-humble",
            r2fu_source=root / "ros2-for-unity",
            build_root=root / "build",
        )

    def _fixture(self) -> "_Fixture":
        """Implement the internal fixture step."""
        return _Fixture()


class _Fixture:
    """Represent Fixture."""
    def __init__(self) -> None:
        """Initialize this object."""
        self._temporary = temporary_directory("typesupport-build-")
        self.root = Path(self._temporary.name)
        (self.root / "LICENSE").write_bytes(b"fixture license\r\nsecond line\r\n")
        (self.root / "THIRD_PARTY_NOTICES.md").write_text("fixture notice\n", encoding="utf-8")
        self.static = self.root / "Packages" / "ros2" / "dev.terun.ros2.interfaces"
        (self.static / "Ros2Package~" / "msg").mkdir(parents=True)
        (self.static / "Ros2Package~" / "msg" / "State.msg").write_text("string value\n", encoding="utf-8")
        self.digest = compute_static_interface_digest(self.static)
        (self.static / "RuntimeSupport").mkdir()
        (self.static / "RuntimeSupport" / "terun-ros2-interface-lock.json").write_text(
            json.dumps(
                {
                    "unityPackageId": "dev.terun.ros2.interfaces",
                    "rosPackageName": ROS_PACKAGE_NAME,
                    "interfaceRevision": 1,
                    "interfaceDigest": self.digest,
                }
            ),
            encoding="utf-8",
        )
        self.request = CandidateBuildRequest(
            distro="humble",
            static_interface_package=self.static,
            base_runtime_package=self.root / "Packages" / "ros2" / "runtimes" / "dev.terun.ros2.runtime.humble.win64",
            ros2_root=self.root / "ros2-windows" / "ros2_humble",
            ros2cs_source=self.root / "ros2cs",
            ros2cs_install=self.root / "ros2cs" / "install-humble",
            r2fu_source=self.root / "ros2-for-unity",
            build_root=self.root / "build",
        )

    def __enter__(self) -> "_Fixture":
        """Enter this fixture scope."""
        return self

    def __exit__(self, exc_type, exc_value, traceback) -> None:
        """Release this fixture scope."""
        self._temporary.cleanup()


if __name__ == "__main__":
    unittest.main()

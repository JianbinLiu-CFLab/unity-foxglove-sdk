from __future__ import annotations

from Scripts.package.package_catalog import iter_package_roots
from .foundation import *


class PackagePlatformBoundaryTests:
    """Exercise platform guards and release-gate wiring."""

    @staticmethod
    def _find_runtime_package_files(packages_root: Path, relative_glob: str) -> list[Path]:
        """Return matching files inside ROS2 For Unity runtime packages beneath packages_root."""
        return sorted(
            match
            for root in iter_package_roots(packages_root)
            if root.name.startswith("dev.unity2foxglove.ros2forunity.runtime.") and root.name.endswith(".win64")
            for match in root.glob(relative_glob)
        )

    def test_nested_runtime_packages_are_discovered_for_staging_and_asmdef_checks(self) -> None:
        """Runtime package checks must find nested runtime packages without entering other packages."""
        with tempfile.TemporaryDirectory() as temp:
            packages_root = Path(temp) / "Packages"
            nested_runtime = packages_root / "ros2" / "runtimes" / "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64"
            scripts_dir = nested_runtime / "Runtime" / "Ros2ForUnity" / "Scripts"
            scripts_dir.mkdir(parents=True)
            (nested_runtime / "package.json").write_text("{}", encoding="utf-8")
            ros2_cs = scripts_dir / "ROS2ForUnity.cs"
            ros2_asmdef = scripts_dir / "ROS2ForUnity.asmdef"
            ros2_cs.write_text("class ROS2ForUnity {}", encoding="utf-8")
            ros2_asmdef.write_text("{}", encoding="utf-8")

            other_pkg = packages_root / "backends" / "dev.example.pkg"
            other_pkg.mkdir(parents=True)
            (other_pkg / "package.json").write_text("{}", encoding="utf-8")
            inner_fake = other_pkg / "Tests" / "dev.unity2foxglove.ros2forunity.runtime.fake.win64" / "Runtime" / "Ros2ForUnity" / "Scripts"
            inner_fake.mkdir(parents=True)
            (inner_fake.parents[2] / "package.json").write_text("{}", encoding="utf-8")
            (inner_fake / "ROS2ForUnity.cs").write_text("class Fake {}", encoding="utf-8")
            (inner_fake / "ROS2ForUnity.asmdef").write_text("{}", encoding="utf-8")

            self.assertEqual([ros2_cs], self._find_runtime_package_files(packages_root, "Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs"))
            self.assertEqual([ros2_asmdef], self._find_runtime_package_files(packages_root, "Runtime/Ros2ForUnity/Scripts/*.asmdef"))

    def test_ros2_player_staging_is_atomic_and_matches_player_layout(self) -> None:
        """Build staging must fail for missing metadata and target StreamingAssets."""
        staging = (ROOT / "Packages" / "dev.unity2foxglove.ros2forunity" / "Editor" / "Ros2ForUnityRuntimePlayerStaging.cs").read_text(encoding="utf-8")
        self.assertIn("CopyRequired", staging)
        self.assertNotIn("CopyIfPresent(Path.Combine(source, \"metadata_ros2_for_unity.xml\")", staging)
        self.assertIn('PackageInfo.FindForAssetPath("Packages/" + selected.PackageName + "/package.json")', staging)
        self.assertIn("return package.resolvedPath;", staging)
        self.assertNotIn('Path.Combine(project, "Packages", packageName)', staging)
        self.assertIn("StreamingAssets", staging)

        runtime_files = self._find_runtime_package_files(ROOT / "Packages", "Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs")
        self.assertEqual(3, len(runtime_files))
        for path in runtime_files:
            source = path.read_text(encoding="utf-8")
            self.assertIn("Application.streamingAssetsPath", source)
            self.assertIn(
                'string ros2csMetadataPath = GetRos2ForUnityPath() + separator + "metadata_ros2cs.xml"',
                source,
            )
            self.assertNotIn(
                'string ros2csMetadataPath = GetPluginPath() + separator + "metadata_ros2cs.xml"',
                source,
            )

    def test_project_ros_guards_bootstrap_and_reconcile_windows_only(self) -> None:
        """The first import exposes the bootstrap symbol and the installer removes it off Windows."""
        project = (ROOT / "Unity2Foxglove" / "ProjectSettings" / "ProjectSettings.asset").read_text(encoding="utf-8")
        self.assertIn("Standalone: UNITY2FOXGLOVE_ROS2_FOR_UNITY", project)
        offenders = []
        tracked_assets = [
            ROOT / relative
            for relative in subprocess.run(
                ["git", "ls-files", "-z", "--", "Unity2Foxglove/Assets"],
                cwd=ROOT,
                check=True,
                stdout=subprocess.PIPE,
            ).stdout.decode("utf-8").split("\0")
            if relative.endswith(".cs")
        ]
        for path in tracked_assets:
            lines = path.read_text(encoding="utf-8", errors="replace").splitlines()
            for line_number, line in enumerate(lines, 1):
                if (line.lstrip().startswith("#if") or line.lstrip().startswith("#elif")) and "UNITY2FOXGLOVE_ROS2_FOR_UNITY" in line:
                    if "UNITY_EDITOR_WIN" not in line and "UNITY_STANDALONE_WIN" not in line:
                        offenders.append(f"{path}:{line_number}")
        self.assertEqual([], offenders)

        negative_guards = {
            "Phase179TerunRos2NativeSubscribeAcceptance.cs": "#if !(UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN))",
            "Phase181TerunCustomRos2InterfaceAcceptance.cs": "#if !(UNITY2FOXGLOVE_ROS2_FOR_UNITY && TERUN_CUSTOM_ROS2_INTERFACES && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN))",
        }
        for name, guard in negative_guards.items():
            matches = [path for path in tracked_assets if path.name == name]
            self.assertEqual(1, len(matches), name)
            self.assertIn(guard, matches[0].read_text(encoding="utf-8"))

        installer = (ROOT / "Packages" / "dev.unity2foxglove.ros2forunity" / "Editor" / "Ros2ForUnityRuntimeDefineInstaller.cs").read_text(encoding="utf-8")
        self.assertIn("activeBuildTarget == BuildTarget.StandaloneWindows64", installer)
        self.assertIn("var enableRuntime = status.HasSelection && isWindowsStandalone;", installer)
        self.assertIn("RemoveSymbol(parts, Ros2ForUnityRuntimeSelection.BaseCompileSymbol)", installer)
        self.assertNotIn("activeBuildTarget == BuildTarget.StandaloneWindows;", installer)

    def test_native_acceptance_sources_have_non_windows_safe_transport_contracts(self) -> None:
        """Native acceptance helpers must keep IDs available without native type references."""
        assets = ROOT / "Unity2Foxglove" / "Assets"
        phase162 = (assets / "Editor" / "Phase162LocalZenohPlaySetup.cs").read_text(encoding="utf-8")
        self.assertTrue(phase162.startswith("#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && UNITY_EDITOR_WIN"))
        self.assertTrue(phase162.rstrip().endswith("#endif"))

        phase181 = (assets / "Scripts" / "ManualAcceptance" / "Phase181TerunCustomRos2InterfaceAcceptance.cs").read_text(encoding="utf-8")
        phase181_sample = next((assets / "Samples").rglob("TerunCustomRos2InterfaceSample.cs")).read_text(encoding="utf-8")
        phase184 = (assets / "Scripts" / "ManualAcceptance" / "Phase184TerunProfileAcceptance.cs").read_text(encoding="utf-8")
        phase184_builder = (assets / "Editor" / "ManualAcceptance" / "Phase184TerunProfileAcceptanceBuilder.cs").read_text(encoding="utf-8")

        self.assertIn(
            "#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)\n"
            "using Unity2Foxglove.Ros2ForUnity.Native;\n"
            "#endif",
            phase181,
        )
        self.assertIn(
            "#if UNITY2FOXGLOVE_ROS2_FOR_UNITY && (UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)\n"
            "using Unity2Foxglove.Ros2ForUnity.Native;\n"
            "#endif",
            phase184,
        )
        for source in (phase181, phase181_sample, phase184, phase184_builder):
            self.assertNotIn("TerunRos2TransportProvider.IdValue", source)
        self.assertIn("NativeTransportId", phase181)
        self.assertIn("NativeTransportId", phase181_sample)
        self.assertIn("public const string NativeTransportId", phase184)
        self.assertIn("Phase184TerunProfileAcceptance.NativeTransportId", phase184_builder)

    def test_ros2_runtime_assemblies_require_a_windows_symbol(self) -> None:
        """Win64 ROS2 assemblies must not compile in a non-Windows Editor."""
        import json

        runtime_asmdefs = self._find_runtime_package_files(ROOT / "Packages", "Runtime/Ros2ForUnity/Scripts/*.asmdef")
        self.assertEqual(3, len(runtime_asmdefs))
        for path in runtime_asmdefs:
            data = json.loads(path.read_text(encoding="utf-8"))
            self.assertIn("UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN", data["defineConstraints"])

        native = json.loads(
            (
                ROOT / "Packages" / "dev.unity2foxglove.ros2forunity" / "Runtime" / "Native"
                / "Unity2Foxglove.Ros2ForUnity.Native.asmdef"
            ).read_text(encoding="utf-8")
        )
        self.assertIn("UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN", native["defineConstraints"])

        native_editor = json.loads(
            (
                ROOT / "Packages" / "dev.unity2foxglove.ros2forunity" / "Editor" / "Native"
                / "Unity2Foxglove.Ros2ForUnity.Native.Editor.asmdef"
            ).read_text(encoding="utf-8")
        )
        self.assertIn("UNITY_EDITOR_WIN", native_editor["defineConstraints"])

    def test_ros2_native_sources_and_typesupport_are_windows_guarded(self) -> None:
        """Asmdef platform constraints own package availability while source guards own feature selection."""
        native_root = ROOT / "Packages" / "dev.unity2foxglove.ros2forunity"
        runtime_sources = list((native_root / "Runtime" / "Native").rglob("*.cs"))
        for path in runtime_sources:
            first_guard = next(
                (line.strip() for line in path.read_text(encoding="utf-8", errors="replace").splitlines()
                 if line.strip().startswith("#if") and "UNITY2FOXGLOVE_ROS2_FOR_UNITY" in line),
                "",
            )
            if first_guard:
                self.assertEqual("#if UNITY2FOXGLOVE_ROS2_FOR_UNITY", first_guard, str(path))

        inspector = native_root / "Editor" / "Native" / "TerunRos2SubscriptionDiagnosticsInspector.cs"
        self.assertIn(
            "#if UNITY_EDITOR && UNITY2FOXGLOVE_ROS2_FOR_UNITY",
            inspector.read_text(encoding="utf-8"),
        )

        addon_asmdefs = list(
            ROOT.glob("Packages/dev.terun.ros2.interfaces.typesupport.*.win64/Runtime/Terun/Generated/*.asmdef")
        )
        self.assertEqual(3, len(addon_asmdefs))
        for path in addon_asmdefs:
            data = json.loads(path.read_text(encoding="utf-8"))
            self.assertIn("UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN", data["defineConstraints"])

    def test_release_gate_workflow_invokes_all_runtime_validators(self) -> None:
        """The explicit publication lane must run every distro release gate."""
        workflow = ROOT / ".github" / "workflows" / "r2fu-release-gate.yml"
        text = workflow.read_text(encoding="utf-8")
        self.assertIn("R2FU_EXPECTED_COMMIT_SHA: ${{ github.sha }}", text)
        for distro in ("humble", "jazzy", "lyrical"):
            self.assertIn(f"{distro}/validate_r2fu_runtime_package.py --release-gate", text)

    def test_package_check_enforces_release_gate_for_published_candidates(self) -> None:
        """The required package check must not let a published candidate bypass release validation."""
        workflow = (ROOT / ".github" / "workflows" / "package-check.yml").read_text(encoding="utf-8")
        self.assertIn("R2FU_EXPECTED_COMMIT_SHA: ${{ github.event.pull_request.head.sha || github.sha }}", workflow)
        self.assertIn("--release-gate", workflow)
        self.assertIn("redistributionStatus", workflow)
        self.assertIn("distributionLevel", workflow)
        self.assertIn('event["pull_request"]["base"]["sha"]', workflow)
        self.assertIn('event.get("before")', workflow)
        self.assertIn('os.environ["GITHUB_SHA"]', workflow)
        self.assertIn('"git", "diff", "--name-only", "--no-renames", before, after', workflow)
        self.assertIn('"git", "diff-tree", "--root", "--no-commit-id", "--name-only", "-r", "--no-renames", after', workflow)
        self.assertNotIn('"HEAD^1", "HEAD"', workflow)
        self.assertIn("No runtime candidate package changed; release gate not required.", workflow)
        self.assertIn("for distro in candidates:", workflow)
        self.assertNotIn("for distro in distros:\n              subprocess.check_call", workflow)

    def test_remote_gateway_native_dll_is_not_tracked(self) -> None:
        """The generated Remote Gateway native DLL must never be committed to git."""
        tracked = [
            path
            for path in subprocess.run(
                ["git", "ls-files", "-z", "--", "Packages/dev.unity2foxglove.remotegateway.win64"],
                cwd=ROOT,
                check=True,
                stdout=subprocess.PIPE,
            ).stdout.decode("utf-8").split("\0")
            if path
        ]
        offenders = [path for path in tracked if path.lower().endswith("/foxglove.dll")]
        self.assertEqual([], offenders)

    def test_tracked_files_exclude_r2fu_assets_and_unapproved_binaries(self) -> None:
        """Tracked files omit R2FU imports, packages, metadata XML, and unapproved ROS2 binaries."""
        approved_binaries = frozenset({
            "Packages/dev.terun.ros2.interfaces.typesupport.humble.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/terun_interfaces_v1__rosidl_typesupport_fastrtps_c.dll",
            "Packages/dev.terun.ros2.interfaces.typesupport.humble.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/terun_interfaces_v1__rosidl_typesupport_fastrtps_cpp.dll",
            "Packages/dev.terun.ros2.interfaces.typesupport.humble.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/terun_interfaces_v1_sample_custom_state_e57_fae86_f8_fe__rosidl_typesupport_fastrtps_c_native.dll",
            "Packages/dev.terun.ros2.interfaces.typesupport.humble.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/terun_interfaces_v1_sample_custom_state_e57_fae86_f8_fe_envelope__rosidl_typesupport_fastrtps_c_native.dll",
            "Packages/dev.terun.ros2.interfaces.typesupport.humble.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/terun_interfaces_v1_sample_nested_state2_d648_bba9_f42__rosidl_typesupport_fastrtps_c_native.dll",
            "Packages/dev.terun.ros2.interfaces.typesupport.jazzy.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/terun_interfaces_v1__rosidl_typesupport_fastrtps_c.dll",
            "Packages/dev.terun.ros2.interfaces.typesupport.jazzy.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/terun_interfaces_v1__rosidl_typesupport_fastrtps_cpp.dll",
            "Packages/dev.terun.ros2.interfaces.typesupport.jazzy.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/terun_interfaces_v1_sample_custom_state_e57_fae86_f8_fe__rosidl_typesupport_fastrtps_c_native.dll",
            "Packages/dev.terun.ros2.interfaces.typesupport.jazzy.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/terun_interfaces_v1_sample_custom_state_e57_fae86_f8_fe_envelope__rosidl_typesupport_fastrtps_c_native.dll",
            "Packages/dev.terun.ros2.interfaces.typesupport.jazzy.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/terun_interfaces_v1_sample_nested_state2_d648_bba9_f42__rosidl_typesupport_fastrtps_c_native.dll",
            "Packages/dev.terun.ros2.interfaces.typesupport.lyrical.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/terun_interfaces_v1__rosidl_typesupport_fastrtps_c.dll",
            "Packages/dev.terun.ros2.interfaces.typesupport.lyrical.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/terun_interfaces_v1__rosidl_typesupport_fastrtps_cpp.dll",
            "Packages/dev.terun.ros2.interfaces.typesupport.lyrical.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/terun_interfaces_v1_sample_custom_state_e57_fae86_f8_fe__rosidl_typesupport_fastrtps_c_native.dll",
            "Packages/dev.terun.ros2.interfaces.typesupport.lyrical.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/terun_interfaces_v1_sample_custom_state_e57_fae86_f8_fe_envelope__rosidl_typesupport_fastrtps_c_native.dll",
            "Packages/dev.terun.ros2.interfaces.typesupport.lyrical.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/terun_interfaces_v1_sample_nested_state2_d648_bba9_f42__rosidl_typesupport_fastrtps_c_native.dll",
            "Packages/dev.unity2foxglove.ros2bridge/Editor/SourceGenerators/analyzers/dotnet/cs/Unity2Foxglove.Ros2Bridge.TerunSourceGenerator.dll",
            "Packages/dev.unity2foxglove.ros2forunity/Editor/SourceGenerators/analyzers/dotnet/cs/Unity2Foxglove.Ros2ForUnity.TerunSourceGenerator.dll",
        })
        runtime_tokens = ("ros2", "ros2cs", "rcl", "rmw_", "fastdds", "fastrtps", "cyclonedds", "foonathan", "rcutils")
        owned_adapter_analyzer = "Packages/dev.unity2foxglove.ros2forunity/Editor/SourceGenerators/analyzers/dotnet/cs/Unity2Foxglove.Ros2ForUnity.TerunSourceGenerator.dll"
        tracked = [
            path
            for path in subprocess.run(
                ["git", "ls-files", "-z"],
                cwd=ROOT,
                check=True,
                stdout=subprocess.PIPE,
            ).stdout.decode("utf-8").split("\0")
            if path
        ]
        offenders = []
        for path in tracked:
            normalized = path.replace("\\", "/")
            file_name = Path(normalized).name
            lower_name = file_name.lower()
            suffix = Path(normalized).suffix.lower()
            if normalized.startswith("Unity2Foxglove/Assets/Ros2ForUnity") or "/Assets/Ros2ForUnity/" in normalized:
                offenders.append(normalized)
            elif normalized.startswith(("third-party/ros2-for-unity/install/", "third-party/ros2-for-unity/build/", "third-party/ros2-for-unity/log/")):
                offenders.append(normalized)
            elif suffix == ".unitypackage" or (lower_name.startswith("ros2forunity") and lower_name.endswith(".zip")):
                offenders.append(normalized)
            elif normalized.startswith("Packages/dev.unity2foxglove.ros2forunity.runtime."):
                continue
            elif normalized in approved_binaries:
                continue
            elif lower_name in ("metadata_ros2cs.xml", "metadata_ros2_for_unity.xml"):
                offenders.append(normalized)
            elif suffix in (".dll", ".so", ".dylib") and any(token in lower_name for token in runtime_tokens):
                offenders.append(normalized)
            elif (
                normalized.startswith("Packages/dev.unity2foxglove.ros2forunity/")
                and normalized != owned_adapter_analyzer
                and suffix in (".dll", ".so", ".dylib", ".zip", ".unitypackage")
            ):
                offenders.append(normalized)
        self.assertEqual([], offenders)

    def test_core_topology_matrix_imports_sdk_samples_without_r2fu(self) -> None:
        """The core topology Unity probe compiles SDK sample scripts without R2FU installed."""
        from Scripts.package import run_package_topology_unity_matrix as matrix

        with tempfile.TemporaryDirectory() as temp:
            cases = {name: project for name, project, _ in matrix._matrix_cases(Path(temp))}
            core_project = cases["core"]
            manifest = json.loads((core_project / "Packages" / "manifest.json").read_text(encoding="utf-8"))
            self.assertNotIn("dev.unity2foxglove.ros2forunity", manifest["dependencies"])
            copied = sorted(
                path.name
                for path in (core_project / "Assets" / "Samples" / "Unity2Foxglove SDK").rglob("*.cs")
            )
            expected = sorted(
                path.name
                for path in (ROOT / "Packages" / "dev.unity2foxglove.sdk" / "Samples~").rglob("*.cs")
            )
            self.assertEqual(expected, copied)

    def test_tracked_files_exclude_openh264_draco_and_ffmpeg_installers(self) -> None:
        """Tracked package and demo assets exclude OpenH264 binaries, Draco sources/bins, and FFmpeg installers."""
        tracked = [
            path.replace("\\", "/")
            for path in subprocess.run(
                ["git", "ls-files", "-z", "--", "Packages", "Unity2Foxglove/Assets"],
                cwd=ROOT,
                check=True,
                stdout=subprocess.PIPE,
            ).stdout.decode("utf-8").split("\0")
            if path
        ]
        openh264_bin_exts = {".dll", ".exe", ".lib", ".so", ".dylib"}
        draco_exts = {".exe", ".lib", ".a", ".so", ".dylib", ".h", ".hpp", ".cc", ".cpp", ".c"}
        approved_draco = "Runtime/Plugins/Windows/x86_64/Unity2FoxgloveDracoNative.dll"
        forbidden_ffmpeg = {
            "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FfmpegInstallManifest.cs",
            "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FfmpegInstallLocation.cs",
            "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FfmpegInstaller.cs",
        }
        offenders = []
        for path in tracked:
            name = Path(path).name.lower()
            suffix = Path(path).suffix.lower()
            if path in forbidden_ffmpeg:
                offenders.append(path)
            elif "openh264" in name and suffix in openh264_bin_exts:
                offenders.append(path)
            elif "draco" in name and suffix in draco_exts and not path.endswith(approved_draco):
                offenders.append(path)
        self.assertEqual([], offenders)


__all__ = ["PackagePlatformBoundaryTests"]

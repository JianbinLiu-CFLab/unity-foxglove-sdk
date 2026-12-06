from __future__ import annotations

from .foundation import *


class LyricalLifecycleZenohTests:
    """Exercise lifecycle, standalone isolation, and Zenoh configuration patches"""

    def test_standalone_isolation_keeps_windows_env_setup_single_pass(self) -> None:
        """Standalone env ownership should not be repeated in the Windows PATH block."""
        scripts = ROOT / "Packages" / self.builder.PACKAGE_NAME / "Runtime" / "Ros2ForUnity" / "Scripts"
        context = (scripts / "ROS2ForUnity.cs").read_text(encoding="utf-8")
        lifecycle = (scripts / "Decomposed/ROS2ForUnity/ROS2ForUnity.Lifecycle.cs").read_text(encoding="utf-8")
        before_windows, windows = lifecycle.split("if (GetOS() == Platform.Windows)", 1)

        self.assertIn('[DllImport("ucrtbase.dll"', context)
        self.assertIn("_wputenv_s(name, value)", context)
        self.assertIn("PrewarmUnityMainThreadPaths()", context)
        for call in ("SetStandaloneRosDistro(currentRos2Version);", "SetStandalonePrefixPath();",
                     "SetStandaloneRmwImplementation();", "SetStandaloneRcutilsConsoleMode();"):
            with self.subTest(call=call):
                self.assertEqual(1, before_windows.count(call))
                self.assertNotIn(call, windows)

    def test_component_patch_prewarms_paths_and_removes_dead_shutdown_reset(self) -> None:
        """ROS2UnityComponent patch should prewarm Unity API paths and remove the dead reset."""
        with tempfile.TemporaryDirectory() as temp:
            package = Path(temp) / "package"
            component = package / "Runtime" / "Ros2ForUnity" / "Scripts" / "ROS2UnityComponent.cs"
            component.parent.mkdir(parents=True)
            component.write_text(
                "class ROS2UnityComponent\n"
                "{\n"
                "    private readonly object mutex = new object();\n"
                "    private double spinTimeout = 0.0001;\n\n"
                "    void LazyConstruct()\n"
                "    {\n"
                "            runtimeShutdownRequested = false;\n"
                "    }\n"
                "}\n",
                encoding="utf-8",
            )

            self.builder.patch_component_main_thread_prewarm(package)

            patched = component.read_text(encoding="utf-8")
            self.assertIn("private void Awake()", patched)
            self.assertIn("ROS2ForUnity.PrewarmUnityPaths();", patched)
            self.assertNotIn("runtimeShutdownRequested = false;", patched)

    def test_zenoh_router_patch_documents_development_profile(self) -> None:
        """Generated router configs should retain trusted-lab security notes."""
        with tempfile.TemporaryDirectory() as temp:
            package = Path(temp) / "package"
            config = (
                package
                / "Runtime"
                / "Ros2ForUnity"
                / "Plugins"
                / "Windows"
                / "x86_64"
                / "share"
                / "rmw_zenoh_cpp"
                / "config"
                / "DEFAULT_RMW_ZENOH_ROUTER_CONFIG.json5"
            )
            mirror = (
                package
                / "Runtime"
                / "Ros2ForUnity"
                / "StreamingAssets"
                / "Ros2ForUnity"
                / "share"
                / "rmw_zenoh_cpp"
                / "config"
                / "DEFAULT_RMW_ZENOH_ROUTER_CONFIG.json5"
            )
            config.parent.mkdir(parents=True)
            mirror.parent.mkdir(parents=True)
            text = (
                "/// This file attempts to list and document available configuration elements.\n"
                "/// For a more complete view of the configuration's structure, check out `zenoh/src/config.rs`'s `Config` structure.\n"
                "/// Note that the values here are correctly typed, but may not be sensible, so copying this file to change only the parts that matter to you is not good practice.\n"
                "{\n"
                "  listen: { endpoints: [\n"
                "      \"tcp/[::]:7447\"\n"
                "  ] },\n"
                "      /// ROS setting: increase the value to support a large number of Nodes starting all together\n"
                "      accept_pending: 10000,\n"
                "      /// ROS setting: increase the value to support a large number of Nodes starting all together\n"
                "      max_sessions: 10000,\n"
                "}\n"
            )
            config.write_text(text, encoding="utf-8")
            mirror.write_text(text, encoding="utf-8")

            self.builder.patch_zenoh_router_config_notes(package)

            patched = config.read_text(encoding="utf-8")
            self.assertIn('"tcp/127.0.0.1:7447"', patched)
            self.assertIn("without authentication or ACLs", patched)
            self.assertIn("External peers require an explicit ACL-protected deployment profile", patched)
            self.assertIn("high development default is unsuitable", patched)
            self.assertEqual(patched, mirror.read_text(encoding="utf-8"))

    def test_zenoh_session_patch_enforces_memory_and_adminspace_safety(self) -> None:
        """The packaged Zenoh session defaults must retain bounded, local-safe behavior."""
        with tempfile.TemporaryDirectory() as temp:
            package = Path(temp) / "package"
            config = (
                package
                / "Runtime"
                / "Ros2ForUnity"
                / "Plugins"
                / "Windows"
                / "x86_64"
                / "share"
                / "rmw_zenoh_cpp"
                / "config"
                / "DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5"
            )
            mirror = (
                package
                / "Runtime"
                / "Ros2ForUnity"
                / "StreamingAssets"
                / "Ros2ForUnity"
                / "share"
                / "rmw_zenoh_cpp"
                / "config"
                / "DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5"
            )
            config.parent.mkdir(parents=True)
            mirror.parent.mkdir(parents=True)
            text = (
                "{\n"
                "  listen: {\n"
                "    exit_on_failure: true,\n"
                "  },\n"
                "  transport: { link: { rx: {\n"
                "        /// Maximum size of the defragmentation buffer at receiver end.\n"
                "        /// Fragmented messages that are larger than the configured size will be dropped.\n"
                "        /// The default value is 1GiB. This would work in most scenarios.\n"
                "        /// NOTE: reduce the value if you are operating on a memory constrained device.\n"
                "        max_message_size: 1073741824,\n"
                "  } } },\n"
                "  adminspace: {\n"
                "    /// Enables the admin space\n"
                "    enabled: true,\n"
                "    /// read and/or write permissions on the admin space\n"
                "    permissions: {\n"
                "      read: true,\n"
                "      write: false,\n"
                "    },\n"
                "  },\n"
                "}\n"
            )
            config.write_text(text, encoding="utf-8")
            mirror.write_text(text, encoding="utf-8")

            self.builder.patch_zenoh_session_config_safety(package)

            patched = config.read_text(encoding="utf-8")
            self.assertIn("exit_on_failure: false", patched)
            self.assertIn("max_message_size: 134217728", patched)
            self.assertNotIn("max_message_size: 1073741824", patched)
            self.assertIn("enabled: false", patched)
            self.assertIn("read: false", patched)
            self.assertEqual(patched, mirror.read_text(encoding="utf-8"))

    def test_zenoh_config_inventory_hashes_are_refreshed_after_patches(self) -> None:
        """Generated inventory hashes should describe the package-patched config files."""
        with tempfile.TemporaryDirectory() as temp:
            package = Path(temp) / "package"
            config = (
                package
                / "Runtime"
                / "Ros2ForUnity"
                / "Plugins"
                / "Windows"
                / "x86_64"
                / "share"
                / "rmw_zenoh_cpp"
                / "config"
                / "DEFAULT_RMW_ZENOH_ROUTER_CONFIG.json5"
            )
            inventory = package / "RuntimeSupport" / "r2fu-lyrical-win64-runtime-inventory.json"
            config.parent.mkdir(parents=True)
            inventory.parent.mkdir(parents=True)
            config.write_text("patched router config\n", encoding="utf-8")
            inventory.write_text(
                json.dumps(
                    {
                        "files": [
                            {
                                "path": "Ros2ForUnity/Plugins/Windows/x86_64/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_ROUTER_CONFIG.json5",
                                "sha256": "0" * 64,
                                "size": 1,
                            }
                        ]
                    }
                ),
                encoding="utf-8",
            )

            self.builder.update_zenoh_config_inventory_hashes(package)

            data = json.loads(inventory.read_text(encoding="utf-8"))
            entry = data["files"][0]
            self.assertEqual(hashlib.sha256(config.read_bytes()).hexdigest(), entry["sha256"])
            self.assertEqual(config.stat().st_size, entry["size"])

    def test_standalone_isolation_rejects_partial_startup_patch(self) -> None:
        """Do not accept a source that declares metadata without standalone setup calls."""
        source = (
            "    public void CheckIntegrity()\n"
            "    {\n"
            "        string ros2SourcedCodename = GetROSVersionSourced();\n"
            "    }\n"
            "    private void Start()\n"
            "    {\n"
            "            // Load metadata\n"
            "            LoadMetadata();\n"
            "            string packagedRos2Version = GetMetadataValue(ros2csMetadata, \"/ros2cs/ros2\");\n"
            "            string standalone = IsStandalone() ? \"standalone\" : \"non-standalone\";\n"
            "            CheckIntegrity();\n"
            "                if (IsStandalone())\n"
            "    }\n"
        )

        with self.assertRaisesRegex(ValueError, "missing required setup calls"):
            self.builder.patch_standalone_environment_isolation(source)

    def test_lifecycle_patches_fail_closed_when_upstream_anchors_drift(self) -> None:
        """Lifecycle safety markers cannot be silently skipped after upstream reformatting."""
        runtime = "        EditorApplication.quitting /* drift */ += ShutdownShared;\n"
        unity_time = (
            "    mainThreadId = Thread.CurrentThread.ManagedThreadId;\n"
            "    // upstream inserted a statement\n"
            "    lastReadingSecs = Time.timeAsDouble;\n"
        )

        with self.assertRaisesRegex(ValueError, "AssemblyReloadEvents registration"):
            self.builder.patch_runtime_lifecycle_safety(runtime)
        with self.assertRaisesRegex(ValueError, "UnityTimeSource main-thread guard"):
            self.builder.patch_unity_time_source_main_thread_guard(unity_time)

    def test_rc_preparation_rejects_missing_or_duplicate_middleware_anchors(self) -> None:
        """Reject ambiguous changes to the RC middleware initialization before writing package files."""
        anchors = (
            "    private static void SetStandaloneRmwImplementation()",
            "                SetStandaloneRosDistro(currentRos2Version);",
            "                string rmwImpl = Ros2cs.GetRMWImplementation();",
        )
        with tempfile.TemporaryDirectory() as temp:
            scripts = Path(temp)
            main = scripts / "ROS2ForUnity.cs"
            template = "\n".join(anchors) + "\n"
            for anchor in anchors:
                for count in (0, 2):
                    with self.subTest(anchor=anchor, count=count):
                        source = template.replace(anchor + "\n", (anchor + "\n") * count)
                        main.write_text(source, encoding="utf-8")
                        with self.assertRaisesRegex(ValueError, "standalone initialization or native RMW lookup"):
                            self.builder.prepare_rc_runtime_sources(scripts, self.builder.SUPPORTED_RMW_IMPLEMENTATIONS)
                        self.assertEqual(source, main.read_text(encoding="utf-8"))

    def test_patch_ros_time_source_contract_updates_dotnet_copyright(self) -> None:
        """Patch DotnetTimeSource copyright alongside bool-returning time contracts."""
        with tempfile.TemporaryDirectory() as temp:
            package = Path(temp) / "package"
            time_dir = package / "Runtime" / "Ros2ForUnity" / "Scripts" / "Time"
            time_dir.mkdir(parents=True)
            (time_dir / "DotnetTimeSource.cs").write_text(
                "// Modifications Copyright (c) 2026 Jianbin Liu.\n",
                encoding="utf-8",
            )
            for name in ("ROS2TimeSource.cs", "ROS2ScalableTimeSource.cs"):
                (time_dir / name).write_text(
                    "  public bool GetTime(out int seconds, out uint nanoseconds)\n"
                    "  {\n"
                    "    // U2F-LOCAL-PATCH: match newer ros2cs bool-returning ITimeSource contract.\n"
                    "    seconds = 0;\n"
                    "    nanoseconds = 0;\n"
                    "    if (seconds == 0) return false;\n"
                    "    return true;\n"
                    "  }\n",
                    encoding="utf-8",
                )

            self.builder.patch_ros_time_source_contract(package)

            self.assertIn(
                "Unity2Foxglove contributors",
                (time_dir / "DotnetTimeSource.cs").read_text(encoding="utf-8"),
            )


__all__ = ["LyricalLifecycleZenohTests"]

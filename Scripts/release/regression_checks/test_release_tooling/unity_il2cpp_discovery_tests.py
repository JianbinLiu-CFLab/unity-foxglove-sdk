from .foundation import *

class _UnityIl2CppDiscoveryTests:
    """Unity IL2CPP editor discovery, command validation, and output verification checks."""

    def test_missing_project_pinned_unity_falls_back_to_hub_discovery(self) -> None:
        """Missing ProjectVersion editor should not block newer Hub editor discovery."""
        with tempfile.TemporaryDirectory() as temp:
            project = Path(temp) / "UnityProject"
            settings = project / "ProjectSettings"
            settings.mkdir(parents=True)
            (settings / "ProjectVersion.txt").write_text("m_EditorVersion: 6000.3.14f1\n", encoding="utf-8")

            with mock.patch.object(self.unity_il2cpp.platform, "system", return_value="Windows"):
                with mock.patch.dict(self.unity_il2cpp.os.environ, {"PROGRAMFILES": str(Path(temp) / "ProgramFiles")}, clear=False):
                    self.assertIsNone(self.unity_il2cpp.find_unity_from_project_version(project))

    def test_unity_version_key_ignores_patch_suffix_letters(self) -> None:
        """Unity Hub sorting should compare numeric version components only."""
        path = Path("C:/Program Files/Unity/Hub/Editor/6000.3.14f1/Editor/Unity.exe")

        self.assertEqual((6000, 3, 14, 1), self.unity_il2cpp.unity_version_key(path))

    def test_default_build_dir_uses_utc_stamp(self) -> None:
        """Generated build directories should be timezone-stable in CI logs."""
        build_dir = self.unity_il2cpp.default_build_dir(Path("repo"), "win64")

        self.assertRegex(str(build_dir), r"win64-il2cpp-\d{8}-\d{6}Z-[0-9a-f]{8}$")

    def test_default_build_dir_reserves_distinct_concurrent_paths(self) -> None:
        """Concurrent invocations must not share the same default output tree."""
        first = self.unity_il2cpp.default_build_dir(Path("repo"), "win64")
        second = self.unity_il2cpp.default_build_dir(Path("repo"), "win64")
        self.assertNotEqual(first, second)

    def test_build_command_rejects_project_and_artifact_paths_outside_workspace(self) -> None:
        """CLI paths must not escape the repository authority boundary."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp) / "repo"
            root.mkdir()
            (root / "Unity2Foxglove").mkdir()
            outside = Path(temp) / "outside"
            outside.mkdir()
            args = types.SimpleNamespace(
                project="../outside",
                build_dir="../outside/build",
                log="../outside/log.txt",
                output="../outside/player.exe",
                target="win64",
                unity=None,
                dry_run=False,
                allow_missing_unity=False,
            )
            with mock.patch.object(self.unity_il2cpp, "repo_root", return_value=root):
                with mock.patch.object(
                    self.unity_il2cpp, "resolve_unity_for_command", return_value=str(root / "Unity.exe")
                ):
                    with self.assertRaisesRegex(ValueError, "must remain inside"):
                        self.unity_il2cpp.build_command(args)

    def test_build_command_accepts_workspace_relative_paths(self) -> None:
        """Normal project and output paths remain accepted after boundary validation."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp) / "repo"
            root.mkdir()
            (root / "Unity2Foxglove").mkdir()
            args = types.SimpleNamespace(
                project="Unity2Foxglove",
                build_dir="build/run",
                log="build/run/build.log",
                output="build/run/player.exe",
                target="win64",
                unity=None,
                dry_run=False,
                allow_missing_unity=False,
            )
            with mock.patch.object(self.unity_il2cpp, "repo_root", return_value=root):
                with mock.patch.object(
                    self.unity_il2cpp, "resolve_unity_for_command", return_value=str(root / "Unity.exe")
                ):
                    _, project, log, output = self.unity_il2cpp.build_command(args)
            self.assertEqual(root / "Unity2Foxglove", project)
            self.assertEqual(root / "build/run/build.log", log)
            self.assertEqual(root / "build/run/player.exe", output)

    def _write_unity_stand_in(self, path: Path, executable: bool = True) -> Path:
        """Create a candidate that a host would accept as an executable Unity."""
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(b"MZ\x90\x00stand-in unity executable")
        if executable and os.name != "nt":
            path.chmod(0o755)
        return path

    def _hub_layout(self, temp: Path) -> tuple[Path, Path]:
        """Return a Windows Hub editor path and the project that pins its version."""
        project = temp / "UnityProject"
        (project / "ProjectSettings").mkdir(parents=True)
        (project / "ProjectSettings" / "ProjectVersion.txt").write_text(
            "m_EditorVersion: 2022.3.10f1\n", encoding="utf-8")
        unity = temp / "ProgramFiles" / "Unity" / "Hub" / "Editor" / "2022.3.10f1" / "Editor" / "Unity.exe"
        return project, unity

    def test_project_pinned_discovery_rejects_a_non_executable_candidate(self) -> None:
        """A file that merely occupies the Hub path is not a Unity editor."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            project, unity = self._hub_layout(root)
            unity.parent.mkdir(parents=True)
            unity.write_text("NOT_A_UNITY_EXECUTABLE\n", encoding="utf-8")

            # DrvFs may grant X_OK to every regular file. Express the negative
            # permission boundary explicitly instead of assuming ext4 defaults.
            with mock.patch.object(self.unity_il2cpp.os, "access", return_value=False), \
                    mock.patch.object(self.unity_il2cpp.platform, "system", return_value="Windows"):
                with mock.patch.dict(self.unity_il2cpp.os.environ,
                                     {"PROGRAMFILES": str(root / "ProgramFiles"),
                                      "PROGRAMFILES(X86)": str(root / "missing")}, clear=False):
                    resolved = self.unity_il2cpp.find_unity_from_project_version(project)

        self.assertIsNone(resolved)

    def test_project_pinned_discovery_accepts_a_real_executable(self) -> None:
        """A genuine executable at the pinned Hub path must still be selected."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            project, unity = self._hub_layout(root)
            self._write_unity_stand_in(unity)

            with mock.patch.object(self.unity_il2cpp.platform, "system", return_value="Windows"):
                with mock.patch.dict(self.unity_il2cpp.os.environ,
                                     {"PROGRAMFILES": str(root / "ProgramFiles"),
                                      "PROGRAMFILES(X86)": str(root / "missing")}, clear=False):
                    resolved = self.unity_il2cpp.find_unity_from_project_version(project)

        self.assertIsNotNone(resolved)
        self.assertEqual(unity.resolve(), Path(resolved))

    def _pinned_project(self, temp: Path, editor_version: str) -> Path:
        """Write a project whose ProjectVersion.txt pins the given editor version value."""
        project = temp / "UnityProject"
        (project / "ProjectSettings").mkdir(parents=True, exist_ok=True)
        (project / "ProjectSettings" / "ProjectVersion.txt").write_text(
            f"m_EditorVersion: {editor_version}\n", encoding="utf-8")
        return project

    def _resolve_pinned(self, temp: Path, project: Path):
        """Run project-pinned discovery with a controlled Windows Hub root."""
        with mock.patch.object(self.unity_il2cpp.platform, "system", return_value="Windows"):
            with mock.patch.dict(self.unity_il2cpp.os.environ,
                                 {"PROGRAMFILES": str(temp / "ProgramFiles"),
                                  "PROGRAMFILES(X86)": str(temp / "missing")}, clear=False):
                captured = io.StringIO()
                with contextlib.redirect_stdout(captured), contextlib.redirect_stderr(captured):
                    resolved = self.unity_il2cpp.find_unity_from_project_version(project)
        return resolved, captured.getvalue()

    def test_project_pinned_parent_traversal_is_rejected(self) -> None:
        """A pinned version with parent segments must not walk out of the Hub root."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp) / "base"
            root.mkdir()
            project = self._pinned_project(root, "../../../../escaped")
            hub = root / "ProgramFiles" / "Unity" / "Hub" / "Editor"
            hub.mkdir(parents=True)
            escaped = (hub / "../../../../escaped" / "Editor" / "Unity.exe").resolve()
            self._write_unity_stand_in(escaped)

            resolved, _text = self._resolve_pinned(root, project)

        self.assertIsNone(resolved)

    def test_project_pinned_absolute_value_is_rejected(self) -> None:
        """An absolute pinned version discards the Hub prefix and must be rejected."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            elsewhere = root / "elsewhere"
            self._write_unity_stand_in(elsewhere / "Editor" / "Unity.exe")
            project = self._pinned_project(root, str(elsewhere))
            (root / "ProgramFiles" / "Unity" / "Hub" / "Editor").mkdir(parents=True)

            resolved, _text = self._resolve_pinned(root, project)

        self.assertIsNone(resolved)

    def test_project_pinned_non_version_value_is_rejected(self) -> None:
        """A value that is not a Unity version component must not be joined at all."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            project = self._pinned_project(root, "not-a-version")
            planted = (root / "ProgramFiles" / "Unity" / "Hub" / "Editor"
                       / "not-a-version" / "Editor" / "Unity.exe")
            self._write_unity_stand_in(planted)

            resolved, _text = self._resolve_pinned(root, project)

        self.assertIsNone(resolved)

    def test_project_pinned_candidate_escaping_by_symlink_is_rejected(self) -> None:
        """Containment is checked after resolution, not on the unresolved join."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            project = self._pinned_project(root, "2022.3.10f1")
            version_root = (root / "ProgramFiles" / "Unity" / "Hub" / "Editor" / "2022.3.10f1")
            version_root.mkdir(parents=True)
            outside = self._write_unity_stand_in(root / "outside" / "Unity.exe")
            link = version_root / "Editor"
            try:
                link.symlink_to(outside.parent, target_is_directory=True)
            except (OSError, NotImplementedError) as exc:
                self.skipTest(f"directory symlinks unavailable on this host: {exc}")

            resolved, _text = self._resolve_pinned(root, project)

        self.assertIsNone(resolved)

    def test_project_pinned_valid_version_inside_hub_root_is_accepted(self) -> None:
        """A real editor under the pinned Hub version root must still be selected."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            project = self._pinned_project(root, "2022.3.10f1")
            unity = (root / "ProgramFiles" / "Unity" / "Hub" / "Editor"
                     / "2022.3.10f1" / "Editor" / "Unity.exe")
            self._write_unity_stand_in(unity)

            resolved, _text = self._resolve_pinned(root, project)

        self.assertIsNotNone(resolved)
        self.assertEqual(unity.resolve(), Path(resolved))

    def test_hub_discovery_ignores_malformed_version_directories(self) -> None:
        """Hub fallback must not select trailing-junk or unknown-channel versions."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            good = root / "ProgramFiles" / "Unity" / "Hub" / "Editor" / "6000.3.14f1" / "Editor" / "Unity.exe"
            malformed = root / "ProgramFiles" / "Unity" / "Hub" / "Editor" / "6000.3.99z999" / "Editor" / "Unity.exe"
            backup = root / "ProgramFiles" / "Unity" / "Hub" / "Editor" / "6000.3.14f1-backup" / "Editor" / "Unity.exe"
            self._write_unity_stand_in(good)
            self._write_unity_stand_in(malformed)
            self._write_unity_stand_in(backup)
            with mock.patch.object(self.unity_il2cpp.platform, "system", return_value="Windows"):
                with mock.patch.dict(self.unity_il2cpp.os.environ,
                                     {"PROGRAMFILES": str(root / "ProgramFiles"),
                                      "PROGRAMFILES(X86)": str(root / "missing")}, clear=False):
                    resolved = self.unity_il2cpp.find_unity_from_hub()
        self.assertEqual(good.resolve(), Path(resolved))

    def test_macos_hub_discovery_uses_the_version_above_unity_app(self) -> None:
        """macOS Hub candidates must derive their version from the Unity.app parent."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            candidate = (
                root
                / "Unity"
                / "Hub"
                / "Editor"
                / "2022.3.10f1"
                / "Unity.app"
                / "Contents"
                / "MacOS"
                / "Unity"
            )
            self._write_unity_stand_in(candidate)
            with mock.patch.object(self.unity_il2cpp.os, "name", "posix"):
                resolved = self.unity_il2cpp.newest_existing([candidate])

        self.assertEqual(candidate.resolve(), resolved)

    def test_hub_discovery_rejects_a_non_executable_candidate(self) -> None:
        """The generic Hub fallback must apply the same executable gate."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            _project, unity = self._hub_layout(root)
            unity.parent.mkdir(parents=True)
            unity.write_text("NOT_A_UNITY_EXECUTABLE\n", encoding="utf-8")

            with mock.patch.object(self.unity_il2cpp.os, "access", return_value=False), \
                    mock.patch.object(self.unity_il2cpp.platform, "system", return_value="Windows"):
                with mock.patch.dict(self.unity_il2cpp.os.environ,
                                     {"PROGRAMFILES": str(root / "ProgramFiles"),
                                      "PROGRAMFILES(X86)": str(root / "missing")}, clear=False):
                    resolved = self.unity_il2cpp.find_unity_from_hub()

        self.assertIsNone(resolved)

    def test_explicit_unity_path_rejects_a_directory(self) -> None:
        """--unity must not accept a directory that merely occupies the path."""
        with tempfile.TemporaryDirectory() as temp:
            occupied = Path(temp) / "Unity.exe"
            occupied.mkdir()

            with self.assertRaises(FileNotFoundError):
                self.unity_il2cpp.find_unity_explicit(str(occupied))

    def test_environment_unity_path_rejects_a_directory(self) -> None:
        """UNITY_EXE must not accept a directory that merely occupies the path."""
        with tempfile.TemporaryDirectory() as temp:
            occupied = Path(temp) / "Unity.exe"
            occupied.mkdir()

            with mock.patch.dict(self.unity_il2cpp.os.environ,
                                 {"UNITY_EXE": str(occupied)}, clear=False):
                with self.assertRaises(FileNotFoundError):
                    self.unity_il2cpp.find_unity_from_env()

    def test_explicit_relative_unity_path_is_resolved_at_discovery(self) -> None:
        """The identity checked at discovery must be the identity launched after the cwd change."""
        with tempfile.TemporaryDirectory() as temp:
            caller_cwd = Path(temp) / "caller"
            caller_cwd.mkdir()
            self._write_unity_stand_in(caller_cwd / "tools" / "Unity.exe")
            previous = os.getcwd()
            os.chdir(caller_cwd)
            try:
                resolved = self.unity_il2cpp.find_unity_explicit(os.path.join("tools", "Unity.exe"))
            finally:
                os.chdir(previous)

        self.assertTrue(Path(resolved).is_absolute())

    def _drive_main(self, temp: Path, on_run, pre_existing: bytes | None = None):
        """Run main() with a controlled build command and process result.

        Returns (returncode, combined output, requested Player path). The generated
        artifact preflight and the command construction are stubbed so the assertion
        is about the post-run outcome only, not about discovery or preflight.
        """
        output = temp / "requested" / "FoxgloveDemo.exe"
        output.parent.mkdir(parents=True, exist_ok=True)
        if pre_existing is not None:
            output.write_bytes(pre_existing)
        project = temp / "project"
        project.mkdir(exist_ok=True)
        log = temp / "build.log"

        def controlled_run(*_args, **_kwargs):
            """Stand in for the Unity invocation and its process result."""
            return on_run(output)

        with mock.patch.object(self.unity_il2cpp, "build_command",
                               return_value=(["unity", "-batchmode"], project, log, output)):
            with mock.patch.object(self.unity_il2cpp, "validate_generated_artifacts",
                                   return_value=[]):
                with mock.patch.object(self.unity_il2cpp, "run_with_progress",
                                       side_effect=controlled_run):
                    with mock.patch.object(sys, "argv", ["unity_il2cpp.py"]):
                        captured = io.StringIO()
                        with contextlib.redirect_stdout(captured), \
                                contextlib.redirect_stderr(captured):
                            returncode = self.unity_il2cpp.main()
        return returncode, captured.getvalue(), output

    def test_zero_exit_without_requested_player_is_rejected(self) -> None:
        """A zero process code must not be reported as success with no Player produced."""
        def produce_nothing(_output):
            """Exit zero without writing the requested Player."""
            return self.unity_il2cpp.EXIT_SUCCESS

        with tempfile.TemporaryDirectory() as temp:
            returncode, text, output = self._drive_main(Path(temp), produce_nothing)

            self.assertFalse(output.exists())

        self.assertNotEqual(self.unity_il2cpp.EXIT_SUCCESS, returncode)
        self.assertNotIn("Build command completed successfully.", text)

    def test_stale_pre_existing_player_is_rejected(self) -> None:
        """A pre-run output left untouched by the build is not this invocation's Player."""
        def leave_stale_output(_output):
            """Exit zero without touching the pre-existing output."""
            return self.unity_il2cpp.EXIT_SUCCESS

        with tempfile.TemporaryDirectory() as temp:
            returncode, text, output = self._drive_main(
                Path(temp), leave_stale_output, pre_existing=b"stale player bytes")

            # The controller must not delete or rewrite what it did not produce.
            self.assertTrue(output.exists())
            self.assertEqual(b"stale player bytes", output.read_bytes())

        self.assertNotEqual(self.unity_il2cpp.EXIT_SUCCESS, returncode)
        self.assertNotIn("Build command completed successfully.", text)

    def test_fresh_invocation_owned_player_is_accepted(self) -> None:
        """A Player produced by this invocation must still be reported as success."""
        def produce_player(output):
            """Write the requested Player, then exit zero."""
            output.write_bytes(b"freshly built player")
            return self.unity_il2cpp.EXIT_SUCCESS

        with tempfile.TemporaryDirectory() as temp:
            returncode, text, output = self._drive_main(Path(temp), produce_player)

            self.assertTrue(output.exists())

        self.assertEqual(self.unity_il2cpp.EXIT_SUCCESS, returncode)
        self.assertIn("Build command completed successfully.", text)

    def test_rebuilt_player_over_a_previous_output_is_accepted(self) -> None:
        """Replacing an older Player in place is ownership by this invocation."""
        def rebuild_player(output):
            """Overwrite the previous output with new bytes, then exit zero."""
            output.write_bytes(b"rebuilt player bytes, different length")
            return self.unity_il2cpp.EXIT_SUCCESS

        with tempfile.TemporaryDirectory() as temp:
            returncode, text, _output = self._drive_main(
                Path(temp), rebuild_player, pre_existing=b"older player")

        self.assertEqual(self.unity_il2cpp.EXIT_SUCCESS, returncode)
        self.assertIn("Build command completed successfully.", text)

    def test_nonzero_process_exit_reports_failure(self) -> None:
        """A nonzero Unity exit code must propagate unchanged and report failure."""
        def fail_the_build(_output):
            """Exit nonzero without producing anything."""
            return 3

        with tempfile.TemporaryDirectory() as temp:
            returncode, text, _output = self._drive_main(Path(temp), fail_the_build)

        self.assertEqual(3, returncode)
        self.assertIn("Build failed with exit code 3", text)
        self.assertNotIn("Build command completed successfully.", text)

    def test_output_verification_is_deterministic_and_leaves_no_residue(self) -> None:
        """The stale verdict must repeat exactly and must not add or remove files."""
        def leave_stale_output(_output):
            """Exit zero without touching the pre-existing output."""
            return self.unity_il2cpp.EXIT_SUCCESS

        verdicts = []
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            first, _text, output = self._drive_main(
                root, leave_stale_output, pre_existing=b"stale player bytes")
            verdicts.append(first)
            after_first = sorted(p.relative_to(root).as_posix()
                                 for p in root.rglob("*") if p.is_file())

            second, _text2, _output2 = self._drive_main(
                root, leave_stale_output, pre_existing=None)
            verdicts.append(second)
            after_second = sorted(p.relative_to(root).as_posix()
                                  for p in root.rglob("*") if p.is_file())

            self.assertEqual(after_first, after_second)
            self.assertEqual(b"stale player bytes", output.read_bytes())

        self.assertEqual(verdicts[0], verdicts[1])
        self.assertNotEqual(self.unity_il2cpp.EXIT_SUCCESS, verdicts[0])

    def test_unity_start_failure_uses_the_declared_exit_taxonomy(self) -> None:
        """A failed process start must not escape main as a raw traceback."""
        def exploding_run(*_args, **_kwargs):
            """Stand in for a process start that fails at the OS boundary."""
            raise FileNotFoundError("controlled process start failure")

        with mock.patch.object(self.unity_il2cpp, "run_with_progress", side_effect=exploding_run):
            with mock.patch.object(self.unity_il2cpp, "validate_generated_artifacts", return_value=[]):
                with mock.patch.object(self.unity_il2cpp, "build_command", return_value=(
                        ["unity", "-batchmode"], Path(tempfile.gettempdir()) / "project",
                        Path(tempfile.gettempdir()) / "unity.log",
                        Path(tempfile.gettempdir()) / "player.exe")):
                    with mock.patch.object(sys, "argv", ["unity_il2cpp.py"]):
                        captured = io.StringIO()
                        with contextlib.redirect_stdout(captured), contextlib.redirect_stderr(captured):
                            returncode = self.unity_il2cpp.main()

        self.assertEqual(self.unity_il2cpp.EXIT_PREFLIGHT_FAILURE, returncode)
        self.assertIn("controlled process start failure", captured.getvalue())

    def test_negative_build_timeout_is_rejected(self) -> None:
        """Only zero, not an arbitrary negative value, may disable the build timeout."""
        with mock.patch.object(sys, "argv", ["unity_il2cpp.py", "--timeout-minutes", "-1"]):
            with self.assertRaises(SystemExit) as raised:
                self.unity_il2cpp.parse_args()

        self.assertEqual(self.unity_il2cpp.EXIT_USAGE_ERROR, raised.exception.code)

__all__ = ['_UnityIl2CppDiscoveryTests']

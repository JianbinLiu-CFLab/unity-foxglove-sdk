from __future__ import annotations

from .foundation import *


class Phase186AssemblyReferenceTests:
    """Exercise direct assembly references and compile-matrix evidence."""

    def test_matrix_markers_authenticate_expected_source_paths(self) -> None:
        """Marker gates must bind compile items to owning paths, not basenames."""
        props = (ROOT / "Packages/dev.unity2foxglove.sdk/Tests/PackageMatrix/PackageMatrix.Common.props").read_text(encoding="utf-8")
        self.assertIn("Runtime/Components/Terun/Transport/TerunTransportProviderRegistry.cs", props)
        self.assertIn("Runtime/Schemas/Ros2Msg/Cdr/Ros2CdrWriter.cs", props)
        self.assertNotIn("'%(Compile.Filename)' == 'Ros2CdrWriter'", props)

    def test_compile_failure_still_records_the_complete_matrix(self) -> None:
        """One failed composition must not suppress the remaining evidence."""
        outcomes = [
            subprocess.CompletedProcess([], 0, stdout="sdk ok"),
            subprocess.CompletedProcess([], 7, stdout="r2fu transient restore failure"),
            subprocess.CompletedProcess([], 7, stdout="r2fu retry failed"),
            subprocess.CompletedProcess([], 0, stdout="bridge ok"),
            subprocess.CompletedProcess([], 0, stdout="all ok"),
            subprocess.CompletedProcess([], 0, stdout="remote gateway ok"),
        ]
        with tempfile.TemporaryDirectory() as temp:
            report = Path(temp) / "report.json"
            with mock.patch.object(self.validator, "REPORT", report), mock.patch.object(
                self.validator.subprocess,
                "run",
                side_effect=outcomes,
            ), mock.patch.object(
                self.validator,
                "validate_boundaries",
                return_value=["boundary"],
            ):
                self.assertEqual(1, self.validator.main())
            payload = json.loads(report.read_text(encoding="utf-8"))

        self.assertEqual("FAIL", payload["verdict"])
        self.assertEqual(5, len(payload["compileGates"]))
        self.assertEqual([0, 7, 0, 0, 0], [row["exitCode"] for row in payload["compileGates"]])
        self.assertEqual([1, 2], [item["attempt"] for item in payload["compileGates"][1]["attempts"]])
        self.assertEqual([7, 7], [item["exitCode"] for item in payload["compileGates"][1]["attempts"]])
        self.assertFalse(payload["compileGates"][1]["recoveredAfterRetry"])

    def test_compile_retry_preserves_recovery_evidence(self) -> None:
        """A successful retry must retain the initial failure in the report."""
        outcomes = [
            subprocess.CompletedProcess([], 0, stdout="sdk ok"),
            subprocess.CompletedProcess([], 7, stdout="r2fu transient restore failure"),
            subprocess.CompletedProcess([], 0, stdout="r2fu recovered"),
            subprocess.CompletedProcess([], 0, stdout="bridge ok"),
            subprocess.CompletedProcess([], 0, stdout="all ok"),
            subprocess.CompletedProcess([], 0, stdout="remote gateway ok"),
        ]
        with tempfile.TemporaryDirectory(dir=self.validator.ROOT) as temp:
            report = Path(temp) / "report.json"
            with mock.patch.object(self.validator, "REPORT", report), mock.patch.object(
                self.validator.subprocess,
                "run",
                side_effect=outcomes,
            ), mock.patch.object(
                self.validator,
                "validate_boundaries",
                return_value=[],
            ):
                self.assertEqual(0, self.validator.main())
            payload = json.loads(report.read_text(encoding="utf-8"))

        recovered = payload["compileGates"][1]
        self.assertEqual(0, recovered["exitCode"])
        self.assertEqual([7, 0], [item["exitCode"] for item in recovered["attempts"]])
        self.assertEqual(["r2fu transient restore failure", "r2fu recovered"], [item["output"] for item in recovered["attempts"]])
        self.assertTrue(recovered["recoveredAfterRetry"])
        self.assertEqual("transient restore or file-lock failure", recovered["attempts"][1]["retryReason"])
        self.assertEqual(1, len(payload["compileGates"][0]["attempts"]))
        self.assertFalse(payload["compileGates"][0]["recoveredAfterRetry"])

    def test_compile_error_does_not_retry(self) -> None:
        """A deterministic compiler error must fail without a second build."""
        outcomes = [
            subprocess.CompletedProcess([], 1, stdout="CS1002: ; expected"),
            subprocess.CompletedProcess([], 0, stdout="must not run"),
            subprocess.CompletedProcess([], 0, stdout="bridge ok"),
            subprocess.CompletedProcess([], 0, stdout="all ok"),
            subprocess.CompletedProcess([], 0, stdout="remote gateway ok"),
        ]
        with tempfile.TemporaryDirectory(dir=self.validator.ROOT) as temp:
            report = Path(temp) / "report.json"
            with mock.patch.object(self.validator, "REPORT", report), mock.patch.object(
                self.validator.subprocess,
                "run",
                side_effect=outcomes,
            ), mock.patch.object(
                self.validator,
                "validate_boundaries",
                return_value=[],
            ):
                self.assertEqual(1, self.validator.main())
            payload = json.loads(report.read_text(encoding="utf-8"))

        failed = payload["compileGates"][0]
        self.assertEqual(1, failed["exitCode"])
        self.assertEqual(1, len(failed["attempts"]))
        self.assertFalse(failed["recoveredAfterRetry"])

    def test_compile_retry_requires_transient_marker(self) -> None:
        """Restore and file-lock diagnostics are the only retryable failures."""
        for output in ("error NU1301: package restore failed", "MSB3027: file locked"):
            with self.subTest(output=output):
                outcomes = [
                    subprocess.CompletedProcess([], 1, stdout=output),
                    subprocess.CompletedProcess([], 0, stdout="sdk recovered"),
                    subprocess.CompletedProcess([], 0, stdout="r2fu ok"),
                    subprocess.CompletedProcess([], 0, stdout="bridge ok"),
                    subprocess.CompletedProcess([], 0, stdout="all ok"),
                    subprocess.CompletedProcess([], 0, stdout="remote gateway ok"),
                ]
                with tempfile.TemporaryDirectory(dir=self.validator.ROOT) as temp:
                    report = Path(temp) / "report.json"
                    with mock.patch.object(self.validator, "REPORT", report), mock.patch.object(
                        self.validator.subprocess,
                        "run",
                        side_effect=outcomes,
                    ), mock.patch.object(
                        self.validator,
                        "validate_boundaries",
                        return_value=[],
                    ):
                        self.assertEqual(0, self.validator.main())

    def test_guid_asmdef_reference_resolves_to_forbidden_assembly(self) -> None:
        """GUID-form references must enforce the same package boundary as names."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            forbidden_root = root / "bridge"
            forbidden_root.mkdir()
            forbidden = forbidden_root / "Bridge.asmdef"
            forbidden.write_text(
                '{"name":"Unity2Foxglove.Ros2Bridge"}',
                encoding="utf-8",
            )
            Path(str(forbidden) + ".meta").write_text(
                "fileFormatVersion: 2\nguid: 0123456789abcdef0123456789abcdef\n",
                encoding="utf-8",
            )
            consumer = root / "Consumer.asmdef"
            consumer.write_text(
                '{"name":"Consumer","references":'
                '["GUID:0123456789abcdef0123456789abcdef"]}',
                encoding="utf-8",
            )

            self.assertTrue(
                self.validator._references_forbidden_assembly(
                    consumer,
                    "Unity2Foxglove.Ros2Bridge",
                    forbidden_root,
                )
            )

    def test_guid_reference_finds_a_runtime_package_in_another_layer_folder(self) -> None:
        """The runtime packages belong to the R2FU boundary wherever their folders are."""
        r2fu = "dev.unity2foxglove.ros2forunity"
        for r2fu_folder, runtime_folder in (("ros2", "."), (".", "ros2/runtimes"), ("ros2", "ros2/runtimes")):
            with self.subTest(r2fu=r2fu_folder, runtime=runtime_folder), tempfile.TemporaryDirectory() as temp:
                root = Path(temp)
                forbidden_root = root / "Packages" / r2fu_folder / r2fu
                runtime = root / "Packages" / runtime_folder / "dev.terun.ros2.runtime.humble.win64"
                for package, name, guid in (
                    (forbidden_root, "Unity2Foxglove.Ros2ForUnity", "1" * 32),
                    (runtime, "Unity2Foxglove.Ros2ForUnity.Runtime", "2" * 32),
                ):
                    package.mkdir(parents=True)
                    (package / "package.json").write_text("{}", encoding="utf-8")
                    (package / "Package.asmdef").write_text(json.dumps({"name": name}), encoding="utf-8")
                    (package / "Package.asmdef.meta").write_text(
                        f"fileFormatVersion: 2\nguid: {guid}\n", encoding="utf-8")
                consumer = root / "Consumer.asmdef"
                consumer.write_text(
                    json.dumps({"name": "Consumer", "references": ["GUID:" + "2" * 32]}), encoding="utf-8")
                with mock.patch.object(self.validator, "ROOT", root):
                    self.assertTrue(self.validator._references_forbidden_assembly(
                        consumer, "Unity2Foxglove.Ros2ForUnity", forbidden_root))

    def test_named_child_asmdef_reference_resolves_to_forbidden_package(self) -> None:
        """Named references to a forbidden package's child assembly must be rejected."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            forbidden_root = root / "bridge"
            forbidden_root.mkdir()
            child = forbidden_root / "Bridge.Editor.asmdef"
            child.write_text(
                '{"name":"Unity2Foxglove.Ros2Bridge.Editor"}',
                encoding="utf-8",
            )
            consumer = root / "Consumer.asmdef"
            consumer.write_text(
                '{"name":"Consumer","references":'
                '["Unity2Foxglove.Ros2Bridge.Editor"]}',
                encoding="utf-8",
            )

            self.assertTrue(
                self.validator._references_forbidden_assembly(
                    consumer,
                    "Unity2Foxglove.Ros2Bridge",
                    forbidden_root,
                )
            )

    def test_guid_child_asmdef_reference_resolves_to_forbidden_package(self) -> None:
        """GUID references to a forbidden package's child assembly must be rejected."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            forbidden_root = root / "bridge"
            forbidden_root.mkdir()
            for filename, name, guid in (
                (
                    "Bridge.asmdef",
                    "Unity2Foxglove.Ros2Bridge",
                    "0123456789abcdef0123456789abcdef",
                ),
                (
                    "Bridge.Editor.asmdef",
                    "Unity2Foxglove.Ros2Bridge.Editor",
                    "fedcba9876543210fedcba9876543210",
                ),
            ):
                asmdef = forbidden_root / filename
                asmdef.write_text(json.dumps({"name": name}), encoding="utf-8")
                Path(str(asmdef) + ".meta").write_text(
                    f"fileFormatVersion: 2\nguid: {guid}\n",
                    encoding="utf-8",
                )
            consumer = root / "Consumer.asmdef"
            consumer.write_text(
                '{"name":"Consumer","references":'
                '["GUID:fedcba9876543210fedcba9876543210"]}',
                encoding="utf-8",
            )

            self.assertTrue(
                self.validator._references_forbidden_assembly(
                    consumer,
                    "Unity2Foxglove.Ros2Bridge",
                    forbidden_root,
                )
            )


__all__ = ["Phase186AssemblyReferenceTests"]

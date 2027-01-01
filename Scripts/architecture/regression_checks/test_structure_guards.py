"""Regression tests for structural source guards."""

from __future__ import annotations

import importlib.util
import json
import subprocess
import tempfile
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[3]
MODULE_PATH = ROOT / "Scripts" / "architecture" / "structure_guards.py"


def load_module():
    """Load the guard implementation from the checkout under test."""
    spec = importlib.util.spec_from_file_location("structure_guards_under_test", MODULE_PATH)
    module = importlib.util.module_from_spec(spec)
    assert spec.loader is not None
    spec.loader.exec_module(module)
    return module


def write_lines(path: Path, count: int, ending: bytes = b"\n") -> None:
    """Write a file with a deterministic physical line count."""
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(ending.join([b"x"] * count) + (ending if ending else b""))


class StructureGuardTests(unittest.TestCase):
    """Cover file, partial-type, phase-path, and baseline rules."""

    def setUp(self) -> None:
        """Load the implementation under test."""
        self.guards = load_module()

    def test_file_limit_and_baseline_growth(self) -> None:
        """Allow 1000 lines, reject 1001, and enforce a frozen ceiling."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            path = root / "Source.cs"
            write_lines(path, 1000)
            self.assertEqual([], self.guards.violations(root, ["Source.cs"], {"files": {}, "partial_types": {}, "phase_paths": []}))
            write_lines(path, 1001)
            self.assertTrue(self.guards.violations(root, ["Source.cs"], {"files": {}, "partial_types": {}, "phase_paths": []}))
            baseline = {"files": {"Source.cs": 1000}, "partial_types": {}, "phase_paths": []}
            self.assertIn("limit=1000", self.guards.violations(root, ["Source.cs"], baseline)[0])
            write_lines(path, 999)
            self.assertEqual([], self.guards.violations(root, ["Source.cs"], baseline))

    def test_line_endings_and_missing_final_newline(self) -> None:
        """Count CRLF and LF equally and count an unterminated final line."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            lf = root / "lf.py"
            crlf = root / "crlf.py"
            write_lines(lf, 1001)
            write_lines(crlf, 1001, b"\r\n")
            self.assertEqual(self.guards.line_count(lf), self.guards.line_count(crlf))
            unterminated = root / "unterminated.py"
            unterminated.write_bytes(b"x\nx")
            self.assertEqual(2, self.guards.line_count(unterminated))

    def test_excluded_sources_and_golden_file_scope(self) -> None:
        """Skip generated and third-party sources but keep a golden C# file in scope."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            paths = [
                "third-party/vendor.cs",
                "Packages/dev.example.pkg/Runtime/Generated/auto.cs",
                "Packages/dev.example.pkg/Runtime/auto.g.cs",
                "Packages/dev.example.pkg/Runtime/fixture.golden.cs",
            ]
            for path in paths:
                write_lines(root / path, 1001)
            errors = self.guards.violations(root, paths, {"files": {}, "partial_types": {}, "phase_paths": []})
            self.assertEqual(["G1 file=Packages/dev.example.pkg/Runtime/fixture.golden.cs lines=1001 limit=1000"], errors)

    def test_partial_baseline_growth_and_new_type_limit(self) -> None:
        """Reject a baseline partial growth and a new type above 2000 lines."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            first = root / "Packages/dev.example.pkg/Runtime/Thing.A.cs"
            second = root / "Packages/dev.example.pkg/Runtime/Thing.B.cs"
            source = "namespace Demo;\npublic partial class Thing { }\n"
            first.parent.mkdir(parents=True)
            first.write_text(source + "x\n" * 999, encoding="utf-8")
            second.write_text(source + "x\n" * 999, encoding="utf-8")
            paths = ["Packages/dev.example.pkg/Runtime/Thing.A.cs", "Packages/dev.example.pkg/Runtime/Thing.B.cs"]
            key = "Packages/dev.example.pkg|Demo|Thing"
            baseline = {"files": {}, "partial_types": {key: 2000}, "phase_paths": []}
            self.assertTrue(any("G2 partial_type=Packages/dev.example.pkg|Demo|Thing" in error for error in self.guards.violations(root, paths, baseline)))
            new_key = "Packages/dev.example.pkg|Demo|NewThing"
            new_a = root / "Packages/dev.example.pkg/Runtime/New.A.cs"
            new_b = root / "Packages/dev.example.pkg/Runtime/New.B.cs"
            new_a.write_text("namespace Demo;\npublic partial class NewThing { }\n" + "x\n" * 999, encoding="utf-8")
            new_b.write_text("namespace Demo;\npublic partial class NewThing { }\n" + "x\n" * 999, encoding="utf-8")
            paths.extend(["Packages/dev.example.pkg/Runtime/New.A.cs", "Packages/dev.example.pkg/Runtime/New.B.cs"])
            errors = self.guards.violations(root, paths, {"files": {}, "partial_types": {}, "phase_paths": []})
            self.assertTrue(any(new_key in error and "lines=" in error for error in errors))

    def test_partial_names_are_package_scoped_and_file_namespaces_parse(self) -> None:
        """Keep equal type names in separate packages and parse file-scoped namespaces."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            paths = []
            for package in ("dev.example.one", "dev.example.two"):
                path = f"Packages/{package}/Runtime/Thing.cs"
                file_path = root / path
                file_path.parent.mkdir(parents=True, exist_ok=True)
                file_path.write_text("namespace Demo.FileScoped;\npublic partial class Thing { }\n" + "x\n" * 700, encoding="utf-8")
                paths.append(path)
            totals = self.guards._partial_totals(root, paths)
            self.assertEqual(2, len(totals))
            self.assertEqual(702, totals["Packages/dev.example.one|Demo.FileScoped|Thing"])

    def test_phase_paths_and_non_source_files(self) -> None:
        """Reject new phase prefixes, allow a frozen prefix, and ignore DLLs."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            paths = [
                "Scripts/phase1_tool.py",
                "Scripts/PHASE7_tool.py",
                "Scripts/_phase9_tool_.py",
                "Scripts/x/Phase197Thing/A.cs",
                "Packages/dev.example.pkg/Tests/Runtime/Phase1Validation.cs",
                "Packages/dev.example.pkg/Tests/Runtime/Phase9Validation.cs",
                "Scripts/phase185/neutral.py",
                "Scripts/phase197.dll",
            ]
            for path in paths[:-1]:
                write_lines(root / path, 1)
            baseline = {"files": {}, "partial_types": {}, "phase_paths": ["Scripts/phase185"]}
            errors = self.guards.violations(root, paths, baseline)
            self.assertIn("G3 phase_path=Scripts/phase1_tool.py", errors)
            self.assertIn("G3 phase_path=Scripts/PHASE7_tool.py", errors)
            self.assertTrue(any("G3 phase_path=Scripts/_phase9_tool_" in error for error in errors))
            self.assertIn("G3 phase_path=Scripts/x/Phase197Thing", errors)
            self.assertIn("G3 phase_path=Packages/dev.example.pkg/Tests/Runtime/Phase1Validation.cs", errors)
            self.assertIn("G3 phase_path=Packages/dev.example.pkg/Tests/Runtime/Phase9Validation.cs", errors)
            self.assertNotIn("Scripts/phase185", "\n".join(errors))

    def test_baseline_integrity_rejects_new_entries_and_raised_ceilings(self) -> None:
        """Reject a head baseline that widens any trusted base exception."""
        base = {"files": {"old.cs": 1005}, "partial_types": {"pkg|Demo|Thing": 2005}, "phase_paths": ["Scripts/phase185"]}
        head = {"files": {"old.cs": 1006, "new.cs": 1001}, "partial_types": {"pkg|Demo|Thing": 2005, "pkg|Demo|New": 2001}, "phase_paths": ["Scripts/phase185", "Scripts/phase197"]}
        errors = self.guards.baseline_integrity_violations(head, base)
        self.assertIn("BASELINE files raised=old.cs base=1005 head=1006", errors)
        self.assertIn("BASELINE files added=new.cs limit=1001", errors)
        self.assertIn("BASELINE partial_types added=pkg|Demo|New limit=2001", errors)
        self.assertIn("BASELINE phase_paths added=Scripts/phase197", errors)

    def test_stale_baseline_entries_are_rejected(self) -> None:
        """Require baseline entries to match existing above-limit measurements."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / "Source.cs"
            write_lines(source, 1001)
            baseline = {"files": {"Source.cs": 1002, "missing.cs": 1001}, "partial_types": {}, "phase_paths": []}
            errors = self.guards.stale_baseline_violations(root, ["Source.cs"], baseline)
            self.assertIn("BASELINE stale_file=Source.cs ceiling=1002 measured=1001", errors)
            self.assertIn("BASELINE stale_file=missing.cs reason=missing", errors)

    def test_baseline_revision_loader_distinguishes_missing_path_and_revision(self) -> None:
        """Treat a missing baseline path as absent but surface an invalid revision."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            run = lambda *args: subprocess.run(["git", "-C", str(root), *args], check=True, capture_output=True, text=True)
            run("init")
            run("config", "user.email", "tests@example.invalid")
            run("config", "user.name", "Structure Guard Tests")
            (root / "README.md").write_text("fixture\n", encoding="utf-8")
            run("add", "-A")
            run("commit", "-m", "initial")
            missing_revision = run("rev-parse", "HEAD").stdout.strip()
            baseline_path = root / "Scripts" / "architecture" / "structure_guard_baseline.json"
            baseline_path.parent.mkdir(parents=True)
            baseline_path.write_text(json.dumps({"files": {}, "partial_types": {}, "phase_paths": []}), encoding="utf-8")
            run("add", "-A")
            run("commit", "-m", "baseline")
            present_revision = run("rev-parse", "HEAD").stdout.strip()
            original_path = self.guards.BASELINE_PATH
            self.guards.BASELINE_PATH = baseline_path
            try:
                self.assertEqual(
                    {"files": {}, "partial_types": {}, "phase_paths": [], "naming_hygiene_paths": []},
                    self.guards.load_baseline_at_revision(root, present_revision),
                )
                self.assertIsNone(self.guards.load_baseline_at_revision(root, missing_revision))
                with self.assertRaises(RuntimeError):
                    self.guards.load_baseline_at_revision(root, "not-a-revision")
            finally:
                self.guards.BASELINE_PATH = original_path

    def test_write_baseline_only_lowers_and_removes(self) -> None:
        """Lower an existing ceiling, remove a fixed entry, and never add a new one."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            old = root / "old.cs"
            new = root / "new.cs"
            write_lines(old, 1002)
            write_lines(new, 1001)
            baseline_path = root / "baseline.json"
            baseline_path.write_text(json.dumps({"files": {"old.cs": 1005, "gone.cs": 1001}, "partial_types": {}, "phase_paths": []}), encoding="utf-8")
            self.guards.write_baseline(root, ["old.cs", "new.cs"], baseline_path)
            result = json.loads(baseline_path.read_text(encoding="utf-8"))
            self.assertEqual({"old.cs": 1002}, result["files"])

    def test_nested_packages_isolate_partial_types_and_enforce_phase_paths(self) -> None:
        """Keep nested package partial types isolated and guard phase paths at any package depth."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            paths = []
            for pkg in ("Packages/backends/dev.example.pkg", "Packages/backends/dev.example.other"):
                for suffix in ("A", "B"):
                    rel = f"{pkg}/Runtime/SharedThing.{suffix}.cs"
                    file_path = root / rel
                    file_path.parent.mkdir(parents=True, exist_ok=True)
                    file_path.write_text("namespace Demo;\npublic partial class SharedThing { }\n" + "x\n" * 598, encoding="utf-8")
                    paths.append(rel)
            for suffix in ("A", "B", "C"):
                rel = f"Packages/ros2/runtimes/dev.example.pkg/Runtime/BigThing.{suffix}.cs"
                file_path = root / rel
                file_path.parent.mkdir(parents=True, exist_ok=True)
                file_path.write_text("namespace Demo;\npublic partial class BigThing { }\n" + "x\n" * 698, encoding="utf-8")
                paths.append(rel)
            phase_in_scope = (
                "Packages/backends/dev.example.pkg/Runtime/Phase999Fake.cs",
                "Packages/ros2/runtimes/dev.example.pkg/Editor/Phase999Tool.cs",
                "Packages/backends/dev.example.pkg/Tests/Unit/Phase999Tests.cs",
                "Packages/backends/dev.example.pkg/Samples~/Phase999Sample.cs",
            )
            for rel in phase_in_scope:
                write_lines(root / rel, 1)
                paths.append(rel)

            totals = self.guards._partial_totals(root, paths)
            self.assertEqual(1200, totals["Packages/backends/dev.example.pkg|Demo|SharedThing"])
            self.assertEqual(1200, totals["Packages/backends/dev.example.other|Demo|SharedThing"])
            self.assertEqual(2100, totals["Packages/ros2/runtimes/dev.example.pkg|Demo|BigThing"])

            errors = self.guards.violations(root, paths, {"files": {}, "partial_types": {}, "phase_paths": []})
            self.assertIn("G2 partial_type=Packages/ros2/runtimes/dev.example.pkg|Demo|BigThing lines=2100 limit=2000", errors)
            self.assertFalse(any("SharedThing" in error for error in errors), errors)
            for rel in phase_in_scope:
                self.assertIn(f"G3 phase_path={rel}", errors)

    def test_naming_hygiene_surfaces_and_patterns(self) -> None:
        """Enforce G3/G4 naming rules across expanded surfaces and file extensions."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            expected_errors = {
                "Packages/backends/dev.example.pkg/Samples~/Demo/Phase12Sample.cs": (
                    "G3 phase_path=Packages/backends/dev.example.pkg/Samples~/Demo/Phase12Sample.cs",
                ),
                "Packages/backends/dev.example.pkg/Documentation~/Plan242Notes.md": (
                    "G4 naming_hygiene=Packages/backends/dev.example.pkg/Documentation~/Plan242Notes.md",
                ),
                "Packages/ros2/dev.example.pkg/Ros2Package~/msg/plan_12.msg": (
                    "G4 naming_hygiene=Packages/ros2/dev.example.pkg/Ros2Package~/msg/plan_12.msg",
                ),
                "Packages/backends/dev.example.pkg/Tests/Unit/Terun/Fixtures/Phase191Vectors.json": (
                    "G3 phase_path=Packages/backends/dev.example.pkg/Tests/Unit/Terun/Fixtures/Phase191Vectors.json",
                ),
                "Packages/backends/dev.example.pkg/Tests/Unit/Terun/Fixtures/Plan242Snapshot.txt": (
                    "G4 naming_hygiene=Packages/backends/dev.example.pkg/Tests/Unit/Terun/Fixtures/Plan242Snapshot.txt",
                ),
                ".github/workflows/phase_197.yml": (
                    "G3 phase_path=.github/workflows/phase_197.yml",
                ),
                "Unity2Foxglove/Assets/Scenes/MyPlan99.unity": (
                    "G4 naming_hygiene=Unity2Foxglove/Assets/Scenes/MyPlan99.unity",
                ),
                "Tools/bridge/foo_part_1.py": (
                    "G4 naming_hygiene=Tools/bridge/foo_part_1.py",
                ),
                "Tools/bridge/bar-part2.cs": (
                    "G4 naming_hygiene=Tools/bridge/bar-part2.cs",
                ),
                "Tools/bridge/FooPart1.cs": (
                    "G4 naming_hygiene=Tools/bridge/FooPart1.cs",
                ),
                "Tools/bridge/Foo.Part1.cs": (
                    "G4 naming_hygiene=Tools/bridge/Foo.Part1.cs",
                ),
                "Tools/bridge/Foo.part_2.py": (
                    "G4 naming_hygiene=Tools/bridge/Foo.part_2.py",
                ),
                "Packages/backends/dev.example.pkg/Tests/Unit/FooTests2.cs": (
                    "G4 naming_hygiene=Packages/backends/dev.example.pkg/Tests/Unit/FooTests2.cs",
                ),
                "Scripts/smoke/foo_extension_3.py": (
                    "G4 naming_hygiene=Scripts/smoke/foo_extension_3.py",
                ),
                "Scripts/build/01_setup.py": (
                    "G4 naming_hygiene=Scripts/build/01_setup.py",
                ),
                "Packages/backends/dev.example.pkg/Runtime/Decomposed/Foo.cs": (
                    "G4 naming_hygiene=Packages/backends/dev.example.pkg/Runtime/Decomposed",
                ),
                "docs/WorkstreamTracker.md": (
                    "G4 naming_hygiene=docs/WorkstreamTracker.md",
                ),
            }
            for rel in expected_errors:
                write_lines(root / rel, 1)
            errors = self.guards.violations(
                root,
                list(expected_errors),
                {"files": {}, "partial_types": {}, "phase_paths": [], "naming_hygiene_paths": []},
            )
            for rel, messages in expected_errors.items():
                for message in messages:
                    self.assertIn(message, errors, rel)

    def test_naming_hygiene_allows_valid_names_and_excluded_paths(self) -> None:
        """Avoid false positives on doc numbering, domain identifiers, and excluded paths."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            allowed = (
                "docs/00_Overview.md",
                "Packages/backends/dev.example.pkg/Documentation~/01_Prerequisites.md",
                "Packages/ros2/dev.example.pkg/Runtime/Ros2PointCloud2RViz2U2R2Bridge.cs",
                "Packages/backends/dev.example.pkg/Runtime/HandAndEyeV1V2.cs",
                "Packages/backends/dev.example.pkg/Runtime/NetworkStreamReader.cs",
                "Scripts/airplane1.py",
                "Scripts/depart1.py",
                "Packages/backends/dev.example.pkg/Runtime/ThirdParty1.cs",
                "Plan/242_Foo.md",
                "docs/releases/v1.9.8.md",
                "docs/research-workstream-g-closure.md",
                "third-party/Phase1.cs",
                "Packages/backends/dev.example.pkg/Runtime/Generated/Phase1.cs",
                "Packages/backends/dev.example.pkg/Runtime/Phase1.cs.meta",
                "Packages/backends/dev.example.pkg/Runtime/Phase1.g.cs",
            )
            for rel in allowed:
                write_lines(root / rel, 1)
            errors = self.guards.violations(
                root,
                allowed,
                {"files": {}, "partial_types": {}, "phase_paths": [], "naming_hygiene_paths": []},
            )
            self.assertEqual([], errors)

    def test_public_and_workflow_paths_have_zero_baseline_exemptions(self) -> None:
        """Reject exemptions on public package surfaces and workflows even if listed in baseline."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            paths = (
                "Packages/backends/dev.example.pkg/Runtime/Phase12Widget.cs",
                "Packages/backends/dev.example.pkg/Samples~/Demo/Plan242Demo.cs",
                "Packages/backends/dev.example.pkg/Documentation~/Plan242Guide.md",
                ".github/workflows/phase_197.yml",
            )
            for rel in paths:
                write_lines(root / rel, 1)
            baseline = {
                "files": {},
                "partial_types": {},
                "phase_paths": [
                    "Packages/backends/dev.example.pkg/Runtime/Phase12Widget.cs",
                    ".github/workflows/phase_197.yml",
                ],
                "naming_hygiene_paths": [
                    "Packages/backends/dev.example.pkg/Samples~/Demo/Plan242Demo.cs",
                    "Packages/backends/dev.example.pkg/Documentation~/Plan242Guide.md",
                ],
            }
            integrity = self.guards.baseline_integrity_violations(baseline, baseline)
            self.assertIn(
                "BASELINE phase_paths zero_exemption=Packages/backends/dev.example.pkg/Runtime/Phase12Widget.cs",
                integrity,
            )
            self.assertIn("BASELINE phase_paths zero_exemption=.github/workflows/phase_197.yml", integrity)
            self.assertIn(
                "BASELINE naming_hygiene_paths zero_exemption=Packages/backends/dev.example.pkg/Samples~/Demo/Plan242Demo.cs",
                integrity,
            )
            self.assertIn(
                "BASELINE naming_hygiene_paths zero_exemption=Packages/backends/dev.example.pkg/Documentation~/Plan242Guide.md",
                integrity,
            )
            errors = self.guards.violations(root, paths, baseline)
            self.assertIn("G3 phase_path=Packages/backends/dev.example.pkg/Runtime/Phase12Widget.cs", errors)
            self.assertIn("G3 phase_path=.github/workflows/phase_197.yml", errors)
            self.assertIn("G4 naming_hygiene=Packages/backends/dev.example.pkg/Samples~/Demo/Plan242Demo.cs", errors)
            self.assertIn(
                "G4 naming_hygiene=Packages/backends/dev.example.pkg/Documentation~/Plan242Guide.md",
                errors,
            )

    def test_naming_hygiene_baseline_stale_and_write_behavior(self) -> None:
        """Flag stale naming exemptions, reject additions, and prune fixed entries when writing."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            kept = "Scripts/legacy/foo_part_1.py"
            write_lines(root / kept, 1)
            baseline = {
                "files": {},
                "partial_types": {},
                "phase_paths": [],
                "naming_hygiene_paths": [kept, "Scripts/legacy/gone_part_2.py"],
            }
            stale = self.guards.stale_baseline_violations(root, [kept], baseline)
            self.assertEqual(["BASELINE stale_naming_hygiene_path=Scripts/legacy/gone_part_2.py"], stale)
            added = self.guards.baseline_integrity_violations(
                {**baseline, "naming_hygiene_paths": [kept, "Tools/new_part_1.py"]},
                baseline,
            )
            self.assertIn("BASELINE naming_hygiene_paths added=Tools/new_part_1.py", added)
            baseline_path = root / "baseline.json"
            baseline_path.write_text(
                json.dumps(
                    {
                        "files": {},
                        "partial_types": {},
                        "phase_paths": [],
                        "naming_hygiene_paths": [
                            kept,
                            "Scripts/legacy/gone_part_2.py",
                            "Packages/backends/dev.example.pkg/Samples~/Plan99.cs",
                        ],
                    }
                ),
                encoding="utf-8",
            )
            write_lines(root / "Packages/backends/dev.example.pkg/Samples~/Plan99.cs", 1)
            self.guards.write_baseline(
                root,
                [kept, "Packages/backends/dev.example.pkg/Samples~/Plan99.cs"],
                baseline_path,
            )
            result = json.loads(baseline_path.read_text(encoding="utf-8"))
            self.assertEqual([kept], result["naming_hygiene_paths"])

    def test_git_path_loaders_preserve_non_ascii_paths(self) -> None:
        """Read unquoted UTF-8 paths with -z so non-ASCII filenames cannot bypass G3/G4."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            run = lambda *args: subprocess.run(
                ["git", "-C", str(root), *args],
                check=True,
                capture_output=True,
                text=True,
                encoding="utf-8",
            )
            run("init")
            run("config", "user.email", "tests@example.invalid")
            run("config", "user.name", "Structure Guard Tests")
            non_ascii_paths = (
                "docs/Phase242\u8bf4\u660e.md",
                "Packages/backends/dev.example.pkg/Runtime/Plan242\u793a\u4f8b.cs",
            )
            for rel in non_ascii_paths:
                write_lines(root / rel, 1)
            run("add", "-A")
            run("commit", "-m", "non-ascii fixtures")
            head = run("rev-parse", "HEAD").stdout.strip()
            self.assertEqual(sorted(non_ascii_paths), sorted(self.guards.tracked_paths(root)))
            self.assertEqual(sorted(non_ascii_paths), sorted(self.guards.tracked_paths_at_revision(root, head)))
            errors = self.guards.violations(
                root,
                self.guards.tracked_paths(root),
                {"files": {}, "partial_types": {}, "phase_paths": [], "naming_hygiene_paths": []},
            )
            self.assertIn("G3 phase_path=docs/Phase242\u8bf4\u660e.md", errors)
            self.assertIn("G4 naming_hygiene=Packages/backends/dev.example.pkg/Runtime/Plan242\u793a\u4f8b.cs", errors)


if __name__ == "__main__":
    unittest.main()

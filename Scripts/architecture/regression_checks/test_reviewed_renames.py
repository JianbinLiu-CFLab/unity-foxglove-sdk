"""Regression tests for the reviewed renames that the structure and path guards accept."""

from __future__ import annotations

import contextlib
import io
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from Scripts.architecture import reviewed_renames, structure_guards
from Scripts.release import maintained_name_path_guard

BASELINE = "Scripts/architecture/structure_guard_baseline.json"
OLD_TOOL = "Scripts/smoke/oldname/phase1_oldname_tool.py"
NEW_TOOL = "Scripts/smoke/newname/phase1_newname_tool.py"
OLD_PART = "Scripts/smoke/oldname/phase1_oldname_parts/part.py"
NEW_PART = "Scripts/smoke/newname/phase1_newname_parts/part.py"
OLD_FIXTURE = "Packages/dev.example.pkg/Tests/OldFixture.cs"
NEW_FIXTURE = "Packages/dev.example.pkg/Tests/NewFixture.cs"
OLD_TYPE, NEW_TYPE = "Packages/dev.example.pkg|Demo|OldThing", "Packages/dev.example.pkg|Demo|NewThing"
OLD_TYPE_FILES = ("Packages/dev.example.pkg/Runtime/OldThing.A.cs", "Packages/dev.example.pkg/Runtime/OldThing.B.cs", "Packages/dev.example.pkg/Runtime/OldThing.C.cs")
NEW_TYPE_FILES = tuple(path.replace("Old", "New") for path in OLD_TYPE_FILES)
RENAMES = {
    "paths": {OLD_TOOL: NEW_TOOL, OLD_PART: NEW_PART, OLD_FIXTURE: NEW_FIXTURE},
    "partial_types": {OLD_TYPE: NEW_TYPE},
    "file_ceilings": {},
}


class ReviewedRenameTests(unittest.TestCase):
    """Both guards accept only the renames that their trusted base lists."""

    def setUp(self) -> None:
        """Create a repository whose files and baseline use the old names."""
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self._git("init", "--quiet")
        for path in (OLD_TOOL, OLD_PART):
            self._write(path, "x = 1\n")
        self._write(OLD_FIXTURE, "x\n" * 1005)
        self._write_type(OLD_TYPE_FILES, "OldThing")
        self.baseline = {
            "files": {OLD_FIXTURE: 1005},
            "partial_types": {OLD_TYPE: 2100},
            "phase_paths": [OLD_PART.rsplit("/", 1)[0], OLD_TOOL],
        }
        self._write_baseline()

    def _git(self, *arguments: str) -> str:
        """Run Git in the temporary repository."""
        return subprocess.run(["git", *arguments], cwd=self.root, capture_output=True, text=True, encoding="utf-8", check=True).stdout

    def _commit(self) -> str:
        """Commit the current tree and return its revision."""
        self._git("add", "--all")
        self._git("-c", "user.name=test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false", "commit", "--quiet", "--allow-empty", "-m", "tree")
        return self._git("rev-parse", "HEAD").strip()

    def _write(self, relative: str, text: str) -> None:
        """Write one file of the temporary repository."""
        path = self.root / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8", newline="\n")

    def _write_type(self, paths: tuple[str, ...], name: str) -> None:
        """Write a partial type of 2100 lines in three files."""
        for path in paths:
            self._write(path, f"namespace Demo;\npublic partial class {name} {{ }}\n" + "x\n" * 698)

    def _write_baseline(self) -> None:
        """Write the structure baseline of the current tree."""
        self._write(BASELINE, json.dumps(self.baseline))

    def _commit_base(self, renames: object = RENAMES) -> None:
        """Commit the trusted base, with the given rename list if there is one."""
        if renames is not None:
            self._write(reviewed_renames.RENAMES_REL, json.dumps(renames))
        self.base = self._commit()

    def _rename_everything(self) -> None:
        """Apply all renames to the files and the baseline, and drop the list."""
        for old, new in {**RENAMES["paths"], **dict(zip(OLD_TYPE_FILES, NEW_TYPE_FILES))}.items():
            (self.root / new).parent.mkdir(parents=True, exist_ok=True)
            (self.root / old).rename(self.root / new)
        self._write_type(NEW_TYPE_FILES, "NewThing")
        (self.root / reviewed_renames.RENAMES_REL).unlink(missing_ok=True)
        self.baseline = {
            "files": {NEW_FIXTURE: 1005},
            "partial_types": {NEW_TYPE: 2100},
            "phase_paths": [NEW_PART.rsplit("/", 1)[0], NEW_TOOL],
        }
        self._write_baseline()

    def _structure_errors(self) -> list[str]:
        """Run the structure guard on the current tree against the base."""
        self._git("add", "--all")
        output = io.StringIO()
        with (
            mock.patch.object(structure_guards, "REPOSITORY_ROOT", self.root),
            mock.patch.object(structure_guards, "BASELINE_PATH", self.root / BASELINE),
            mock.patch.object(structure_guards.load_baseline, "__defaults__", (self.root / BASELINE,)),
            contextlib.redirect_stdout(output),
        ):
            code = structure_guards.main(["--base-ref", self.base])
        lines = output.getvalue().splitlines()
        self.assertEqual(int(lines != ["STRUCTURE_GUARDS_OK"]), code)
        return [] if code == 0 else lines

    def _path_errors(self) -> list[str]:
        """Run the maintained-name guard on a commit of the current tree against the base."""
        head = self._commit()
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            maintained_name_path_guard.main(["--repository", str(self.root), "--base", self.base, "--head", head])
        return [line for line in output.getvalue().splitlines() if line.startswith("NEW_PHASE_PATH")]

    def test_listed_renames_pass_and_the_change_may_drop_the_list(self) -> None:
        """Both guards accept a complete rename that the base lists."""
        self._commit_base()
        self._rename_everything()
        self.assertEqual([], self._structure_errors())
        self.assertEqual([], self._path_errors())

    def test_renames_without_a_list_on_the_base_are_rejected(self) -> None:
        """A change cannot approve its own renames."""
        self._commit_base(None)
        self._rename_everything()
        self._write(reviewed_renames.RENAMES_REL, json.dumps(RENAMES))
        self.assertEqual(
            [
                f"BASELINE files added={NEW_FIXTURE} limit=1005",
                f"BASELINE partial_types added={NEW_TYPE} limit=2100",
                f"BASELINE phase_paths added={NEW_PART.rsplit('/', 1)[0]}",
                f"BASELINE phase_paths added={NEW_TOOL}",
            ],
            self._structure_errors(),
        )
        self.assertEqual([f"NEW_PHASE_PATH {NEW_PART}", f"NEW_PHASE_PATH {NEW_TOOL}"], self._path_errors())

    def test_unlisted_additions_next_to_listed_renames_are_rejected(self) -> None:
        """A listed rename does not cover other new files, types, or folders."""
        self._commit_base()
        self._rename_everything()
        extra = "Scripts/smoke/newname/phase2_extra.py"
        sibling = NEW_PART.replace("part.py", "extra.py")
        for path in (extra, sibling):
            self._write(path, "x = 1\n")
        self.baseline["phase_paths"].append(extra)
        self._write_baseline()
        self.assertEqual([f"BASELINE phase_paths added={extra}"], self._structure_errors())
        self.assertEqual([f"NEW_PHASE_PATH {sibling}", f"NEW_PHASE_PATH {extra}"], self._path_errors())

    def test_copies_that_keep_the_original_are_rejected(self) -> None:
        """The list does not admit a second copy next to the original."""
        self._commit_base()
        old_baseline = self.baseline
        self._rename_everything()
        for path in (OLD_TOOL, OLD_PART):
            self._write(path, "x = 1\n")
        self._write(OLD_FIXTURE, "x\n")
        self._write(OLD_TYPE_FILES[0], "namespace Demo;\npublic partial class OldThing { }\n")
        self.baseline["phase_paths"] += old_baseline["phase_paths"]
        self._write_baseline()
        self.assertEqual(
            [
                f"BASELINE files added={NEW_FIXTURE} limit=1005",
                f"BASELINE partial_types added={NEW_TYPE} limit=2100",
                f"BASELINE phase_paths added={NEW_PART.rsplit('/', 1)[0]}",
                f"BASELINE phase_paths added={NEW_TOOL}",
            ],
            self._structure_errors(),
        )
        self.assertEqual([f"NEW_PHASE_PATH {NEW_PART}", f"NEW_PHASE_PATH {NEW_TOOL}"], self._path_errors())

    def test_a_type_that_the_base_already_declares_inherits_nothing(self) -> None:
        """A small type of the base cannot take over the ceiling of the original, whatever its declaration is."""
        existing = "Packages/dev.example.pkg/Runtime/Existing.cs"
        rejected = [f"BASELINE partial_types added={NEW_TYPE} limit=2100"]
        cases = (
            (existing, "namespace Demo;\npublic partial class NewThing { }\n", rejected),
            (existing, "namespace Demo;\npublic sealed class NewThing { }\n", rejected),
            (existing, "namespace Demo;\npublic record NewThing;\n", rejected),
            (existing, "namespace Demo;\npublic record struct NewThing;\n", rejected),
            (existing, "namespace Demo;\npublic enum NewThing { A }\n", rejected),
            ("Packages/dev.example.pkg/Runtime/Generated/Existing.g.cs", "namespace Demo;\npublic class NewThing { }\n", rejected),
            (existing, "namespace Other;\npublic class NewThing { }\n", []),
            ("Packages/dev.example.other/Runtime/Existing.cs", "namespace Demo;\npublic class NewThing { }\n", []),
            (existing, "namespace Demo;\npublic class NewThingUser { }\n", []),
        )
        bases = []
        for path, source, _ in cases:
            self._write(path, source)
            self._commit_base()
            bases.append(self.base)
            (self.root / path).unlink()
        self._rename_everything()
        for (path, source, expected), self.base in zip(cases, bases):
            with self.subTest(path=path, source=source):
                self.assertEqual(expected, self._structure_errors())

    def test_an_original_type_that_stays_in_any_form_is_rejected(self) -> None:
        """The original has to be gone, not only no longer partial."""
        self._commit_base()
        self._rename_everything()
        for path in (OLD_TYPE_FILES[0], "Packages/dev.example.pkg/Runtime/Generated/OldThing.g.cs"):
            with self.subTest(path=path):
                self._write(path, "namespace Demo;\npublic sealed class OldThing { }\n")
                self.assertEqual([f"BASELINE partial_types added={NEW_TYPE} limit=2100"], self._structure_errors())
                (self.root / path).unlink()
        self.assertEqual([], self._structure_errors())

    def test_moves_swapped_between_folders_are_rejected(self) -> None:
        """A file that leaves a folder cannot vouch for another one that enters it."""
        outside = "Scripts/other/phase3_oldname_tool.py"
        self._write(outside, "x = 1\n")
        self.baseline["phase_paths"].append(outside)
        self._write_baseline()
        self._commit_base()
        (self.root / OLD_TOOL).rename(self.root / "Scripts/other/phase1_newname_tool.py")
        entered = "Scripts/smoke/oldname/phase3_newname_tool.py"
        (self.root / outside).rename(self.root / entered)
        self.baseline["phase_paths"] = [OLD_PART.rsplit("/", 1)[0], "Scripts/other/phase1_newname_tool.py", entered]
        self._write_baseline()
        self.assertEqual(
            ["BASELINE phase_paths added=Scripts/other/phase1_newname_tool.py", f"BASELINE phase_paths added={entered}"],
            self._structure_errors(),
        )
        self.assertEqual(
            ["NEW_PHASE_PATH Scripts/other/phase1_newname_tool.py", f"NEW_PHASE_PATH {entered}"], self._path_errors()
        )

    def test_entries_whose_original_is_not_in_the_base_admit_nothing(self) -> None:
        """An entry needs an original that the base really contains."""
        missing = "Scripts/smoke/oldname/phase4_missing.py"
        target = "Scripts/smoke/newname/phase4_new.py"
        self._commit_base({**RENAMES, "paths": {**RENAMES["paths"], missing: target}, "partial_types": {"Packages/dev.example.pkg|Demo|Missing": NEW_TYPE}})
        self._rename_everything()
        self._write(target, "x = 1\n")
        self.baseline["phase_paths"].append(target)
        self._write_baseline()
        self.assertEqual(
            [f"BASELINE partial_types added={NEW_TYPE} limit=2100", f"BASELINE phase_paths added={target}"],
            self._structure_errors(),
        )
        self.assertEqual([f"NEW_PHASE_PATH {target}"], self._path_errors())

    def test_a_rename_does_not_raise_a_ceiling(self) -> None:
        """A renamed file or type keeps the ceiling of its original."""
        self._commit_base()
        self._rename_everything()
        self._write(NEW_FIXTURE, "x\n" * 1006)
        self._write(NEW_TYPE_FILES[0], (self.root / NEW_TYPE_FILES[0]).read_text(encoding="utf-8") + "x\n")
        self.baseline["files"][NEW_FIXTURE] = 1006
        self.baseline["partial_types"][NEW_TYPE] = 2101
        self._write_baseline()
        self.assertEqual(
            [
                f"BASELINE files raised={NEW_FIXTURE} base=1005 head=1006",
                f"BASELINE partial_types raised={NEW_TYPE} base=2100 head=2101",
            ],
            self._structure_errors(),
        )

    def test_a_listed_ceiling_allows_exactly_that_many_lines(self) -> None:
        """The base may approve one exact higher ceiling for a renamed file."""
        self._commit_base({**RENAMES, "file_ceilings": {NEW_FIXTURE: 1006}})
        self._rename_everything()
        for lines, expected in ((1006, []), (1007, [f"BASELINE files raised={NEW_FIXTURE} base=1006 head=1007"])):
            with self.subTest(lines=lines):
                self._write(NEW_FIXTURE, "x\n" * lines)
                self.baseline["files"][NEW_FIXTURE] = lines
                self._write_baseline()
                self.assertEqual(expected, self._structure_errors())

    def test_a_malformed_list_stops_both_guards(self) -> None:
        """An ambiguous or unreadable list is an error, not an empty list."""
        malformed = (
            [],
            {"paths": {}},
            {**RENAMES, "extra": {}},
            {**RENAMES, "paths": [OLD_TOOL]},
            {**RENAMES, "paths": {OLD_TOOL: NEW_TOOL, OLD_PART: NEW_TOOL}},
            {**RENAMES, "file_ceilings": {NEW_TOOL + "x": 1006}},
            {**RENAMES, "file_ceilings": {NEW_FIXTURE: "1006"}},
        )
        for renames in malformed:
            with self.subTest(renames=renames):
                self._commit_base(renames)
                with self.assertRaises(ValueError):
                    self._structure_errors()
                with self.assertRaises(ValueError):
                    self._path_errors()

    def test_both_guards_run_as_plain_scripts(self) -> None:
        """Both guards find their shared module without `-m` and from any folder."""
        for module in (structure_guards, maintained_name_path_guard):
            with self.subTest(module=module.__name__):
                completed = subprocess.run([sys.executable, "-B", module.__file__, "--help"], cwd=self.root, capture_output=True, text=True, check=False)
                self.assertEqual((0, ""), (completed.returncode, completed.stderr))

    def test_an_unknown_revision_is_an_error(self) -> None:
        """A base that cannot be read does not count as a base without a list."""
        self._commit_base()
        with self.assertRaises(RuntimeError):
            reviewed_renames.load_reviewed_renames(self.root, "not-a-revision")

    def test_nested_package_phase_paths_are_rejected_unless_reviewed(self) -> None:
        """Both guards enforce phase-numbered paths inside nested package tiers."""
        nested_in_scope = (
            "Packages/backends/dev.example.pkg/Runtime/Phase999Fake.cs",
            "Packages/ros2/runtimes/dev.example.pkg/Editor/Phase999Tool.cs.meta",
            "Packages/backends/dev.example.pkg/Tests/Unit/Phase999Tests.cs",
        )
        nested_out_of_scope = (
            "Packages/backends/dev.example.pkg/Samples~/Phase999Sample.cs",
            "Packages/phase999/dev.example.pkg/README.md",
        )
        for path in nested_in_scope:
            self.assertTrue(maintained_name_path_guard.is_maintained_path(path), path)
        for path in nested_out_of_scope:
            self.assertFalse(maintained_name_path_guard.is_maintained_path(path), path)
        self.assertEqual(
            [f"NEW_PHASE_PATH {path}" for path in sorted(nested_in_scope)],
            maintained_name_path_guard.check_new_paths([*nested_in_scope, *nested_out_of_scope], baseline_paths=()),
        )
        self._commit_base(None)
        for path in (*nested_in_scope, *nested_out_of_scope):
            self._write(path, "x\n")
        self.assertEqual([f"NEW_PHASE_PATH {path}" for path in sorted(nested_in_scope)], self._path_errors())


if __name__ == "__main__":
    unittest.main()

"""Regression tests for renamed owner files in the Phase197 lifecycle owner map."""

from __future__ import annotations

import json
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from Scripts.validation.plan_audit import lifecycle_ownership

MANAGER = Path(lifecycle_ownership.OWNER_PATH_PREFIXES["FoxgloveManager"])
OLD = MANAGER / "FoxgloveManager.OldRoute.cs"
NEW = MANAGER / "FoxgloveManager.NewRoute.cs"


def _partial_source(word: str) -> str:
    """Return a Manager partial in which most lines contain the given word."""
    shared = "".join(f"        private int _shared{index};\n" for index in range(8))
    named = "".join(f"        private int _{word}Setting{index};\n" for index in range(10))
    return "namespace Unity.FoxgloveSDK.Components\n{\n    public partial class FoxgloveManager\n    {\n" + shared + named + "    }\n}\n"


class LifecycleOwnerRenameTests(unittest.TestCase):
    """The owner map trusts only the owner renames that the audited base lists."""

    def setUp(self) -> None:
        """Create a repository whose first commit is the audited base."""
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self._git("init", "--quiet")
        self._write(OLD, _partial_source("oldRoute"))
        self._commit_base()

    def _git(self, *arguments: str) -> str:
        """Run Git in the temporary repository."""
        return subprocess.run(["git", *arguments], cwd=self.root, capture_output=True, text=True, encoding="utf-8", check=True).stdout

    def _commit_base(self) -> None:
        """Commit the current tree and use it as the audited base."""
        self._git("add", "--all")
        self._git("-c", "user.name=test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false", "commit", "--quiet", "-m", "base")
        self.base = self._git("rev-parse", "HEAD").strip()

    def _write(self, relative: Path, text: str) -> None:
        """Write one source file of the temporary repository."""
        path = self.root / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8", newline="\n")

    def _list_rename(self, old: Path) -> None:
        """List the rename of one file to the new owner path."""
        self._write(Path(lifecycle_ownership.OWNER_RENAMES_REL), json.dumps({old.as_posix(): NEW.as_posix()}))

    def _manager_files(self) -> tuple[list[str], list[str]]:
        """Return the trusted and untrusted Manager files of the staged tree."""
        self._git("add", "--all")
        output = self.root / "build" / "owner-map"
        output.mkdir(parents=True, exist_ok=True)
        with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", self.root), mock.patch.object(lifecycle_ownership, "OUTPUT", output):
            lifecycle_ownership._owner_map(self.base)
        manager = json.loads((output / "owner-map.json").read_text(encoding="utf-8"))["FoxgloveManager"]
        return manager["files"], manager["untrusted_files"]

    def test_listed_rename_keeps_its_trust(self) -> None:
        """A rename that the base lists stays trusted, whatever else changes in the file."""
        self._list_rename(OLD)
        self._commit_base()
        (self.root / OLD).unlink()
        self._write(NEW, _partial_source("newRoute"))
        self.assertEqual(([NEW.as_posix()], []), self._manager_files())

    def test_unlisted_rename_stays_untrusted(self) -> None:
        """Identical contents do not make a rename trusted."""
        (self.root / OLD).unlink()
        self._write(NEW, _partial_source("oldRoute"))
        self.assertEqual(([], [NEW.as_posix()]), self._manager_files())

    def test_rename_listed_only_by_the_audited_change_stays_untrusted(self) -> None:
        """A change cannot approve its own rename."""
        self._list_rename(OLD)
        (self.root / OLD).unlink()
        self._write(NEW, _partial_source("oldRoute"))
        self.assertEqual(([], [NEW.as_posix()]), self._manager_files())

    def test_listed_rename_needs_the_original_to_be_gone(self) -> None:
        """The list does not admit an additional file next to the original."""
        self._list_rename(OLD)
        self._commit_base()
        self._write(NEW, _partial_source("oldRoute"))
        self.assertEqual(([OLD.as_posix()], [NEW.as_posix()]), self._manager_files())

    def test_listed_rename_needs_an_original_in_the_base_folder(self) -> None:
        """An entry whose old path is no file of the owner folder admits nothing."""
        for old in (MANAGER / "FoxgloveManager.Unknown.cs", MANAGER.parent / "Other" / OLD.name):
            with self.subTest(old=old.as_posix()):
                self._write(MANAGER.parent / "Other" / OLD.name, _partial_source("oldRoute"))
                (self.root / NEW).unlink(missing_ok=True)
                self._list_rename(old)
                self._commit_base()
                (self.root / MANAGER.parent / "Other" / OLD.name).unlink()
                self._write(NEW, _partial_source("oldRoute"))
                self.assertEqual(([OLD.as_posix()], [NEW.as_posix()]), self._manager_files())

    def test_simultaneous_moves_across_the_folder_stay_untrusted(self) -> None:
        """An owner file that leaves the folder cannot vouch for one that enters it."""
        outside = MANAGER.parent / "Other"
        self._write(outside / "FoxgloveManager.Incoming.cs", _partial_source("newRoute"))
        self._commit_base()
        (self.root / OLD).unlink()
        self._write(outside / OLD.name, _partial_source("oldRoute"))
        (self.root / outside / "FoxgloveManager.Incoming.cs").unlink()
        self._write(NEW, _partial_source("newRoute"))
        self.assertEqual(([], [NEW.as_posix(), (outside / OLD.name).as_posix()]), self._manager_files())

    def test_deletion_next_to_a_copy_stays_untrusted(self) -> None:
        """A deleted owner file cannot vouch for a copy of another file."""
        self._write(MANAGER.parent / "Template.cs", _partial_source("newRoute"))
        self._commit_base()
        (self.root / OLD).unlink()
        self._write(NEW, _partial_source("newRoute"))
        self.assertEqual(([], [NEW.as_posix()]), self._manager_files())

    def _move_from_former_package(self, text: str) -> None:
        """Commit a base with the former package folder and move its owner file, now with the given text."""
        former = Path("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager") / OLD.name
        (self.root / OLD).unlink()
        self._write(former, _partial_source("oldRoute"))
        self._commit_base()
        (self.root / former).unlink()
        self._write(OLD, text)

    def test_unchanged_file_of_a_moved_package_keeps_its_trust(self) -> None:
        """A package move keeps the trust of an owner file with the same bytes."""
        self._move_from_former_package(_partial_source("oldRoute"))
        self.assertEqual(([OLD.as_posix()], []), self._manager_files())

    def test_changed_file_of_a_moved_package_stays_untrusted(self) -> None:
        """A package move does not admit a change of the owner file."""
        self._move_from_former_package(_partial_source("newRoute"))
        self.assertEqual(([], [OLD.as_posix()]), self._manager_files())

    def test_file_added_with_a_package_move_stays_untrusted(self) -> None:
        """A copy under a new name does not inherit trust from the move."""
        self._move_from_former_package(_partial_source("oldRoute"))
        self._write(NEW, _partial_source("oldRoute"))
        self.assertEqual(([OLD.as_posix()], [NEW.as_posix()]), self._manager_files())

    def test_package_move_needs_the_original_to_be_gone(self) -> None:
        """A copy of the former package is not a move."""
        former = Path("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager") / OLD.name
        self._move_from_former_package(_partial_source("oldRoute"))
        self._write(former, _partial_source("oldRoute"))
        self.assertIn(OLD.as_posix(), self._manager_files()[1])

    def test_former_package_is_ignored_once_the_base_has_the_new_folder(self) -> None:
        """After the move has landed, the former folder cannot vouch for a file."""
        former = Path("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager") / NEW.name
        self._write(former, _partial_source("newRoute"))
        self._commit_base()
        (self.root / former).unlink()
        self._write(NEW, _partial_source("newRoute"))
        self.assertEqual(([OLD.as_posix()], [NEW.as_posix()]), self._manager_files())

    def test_canonical_tests_are_compared_with_their_former_location(self) -> None:
        """The canonical test source and project are read from the package folder of the base."""
        source = (
            f"namespace {lifecycle_ownership.CANONICAL_TEST_NAMESPACE} {{\n"
            f"public sealed class {lifecycle_ownership.CANONICAL_TEST_CLASS} {{\n"
            + "\n".join(f"public void {name}() {{}}" for name in lifecycle_ownership.EXPECTED_TEST_NAMES)
            + "\n}}\n"
        )
        files = {
            lifecycle_ownership.TEST_REL: source,
            lifecycle_ownership.TEST_PROJECT_REL: '<Compile Include="**/*.cs" />\n',
            Path(lifecycle_ownership.TEST_PROJECT_REL).with_name("Directory.Build.props").as_posix(): "<Project />\n",
        }
        moved = {path.replace("Packages/backends/dev.terun.foxglove/", "Packages/dev.unity2foxglove.sdk/"): text for path, text in files.items()}
        (self.root / OLD).unlink()
        for path, text in moved.items():
            self._write(Path(path), text)
        self._commit_base()
        for path in moved:
            (self.root / path).unlink()
        for path, text in files.items():
            self._write(Path(path), text)
        with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", self.root):
            self.assertEqual([], lifecycle_ownership._canonical_test_source_issues(self.base))
            self._write(Path(lifecycle_ownership.TEST_REL), source + "// changed\n")
            self.assertEqual([f"canonical source changed:{lifecycle_ownership.TEST_REL}"], lifecycle_ownership._canonical_test_source_issues(self.base))


if __name__ == "__main__":
    unittest.main()

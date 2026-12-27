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
    """The owner map trusts a renamed owner file and no other new owner file."""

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

    def _manager_files(self) -> tuple[list[str], list[str]]:
        """Return the trusted and untrusted Manager files of the staged tree."""
        self._git("add", "--all")
        output = self.root / "build" / "owner-map"
        output.mkdir(parents=True, exist_ok=True)
        with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", self.root), mock.patch.object(lifecycle_ownership, "OUTPUT", output):
            lifecycle_ownership._owner_map(self.base)
        manager = json.loads((output / "owner-map.json").read_text(encoding="utf-8"))["FoxgloveManager"]
        return manager["files"], manager["untrusted_files"]

    def test_renamed_owner_file_keeps_its_trust(self) -> None:
        """A rename that also replaces a name on most lines stays trusted."""
        (self.root / OLD).unlink()
        self._write(NEW, _partial_source("newRoute"))
        self.assertEqual(([NEW.as_posix()], []), self._manager_files())

    def test_added_owner_file_stays_untrusted(self) -> None:
        """A copy next to the original is not a rename."""
        self._write(NEW, _partial_source("newRoute"))
        self.assertEqual(([OLD.as_posix()], [NEW.as_posix()]), self._manager_files())

    def test_one_removed_file_vouches_for_one_new_file(self) -> None:
        """Splitting an owner file leaves the additional file untrusted."""
        (self.root / OLD).unlink()
        extra = MANAGER / "FoxgloveManager.ExtraRoute.cs"
        self._write(NEW, _partial_source("newRoute"))
        self._write(extra, _partial_source("extraRoute"))
        trusted, untrusted = self._manager_files()
        self.assertEqual((1, 1), (len(trusted), len(untrusted)))
        self.assertEqual({NEW.as_posix(), extra.as_posix()}, {*trusted, *untrusted})

    def test_files_that_were_no_owner_files_stay_untrusted(self) -> None:
        """Neither a helper in the same folder nor a file from another folder can become an owner file."""
        for origin in (MANAGER / "RouteHelper.cs", MANAGER.parent / "Other" / "FoxgloveManager.Route.cs"):
            with self.subTest(origin=origin.as_posix()):
                (self.root / NEW).unlink(missing_ok=True)
                self._write(origin, _partial_source("newRoute"))
                self._commit_base()
                (self.root / origin).unlink()
                self._write(NEW, _partial_source("newRoute"))
                self.assertEqual(([OLD.as_posix()], [NEW.as_posix()]), self._manager_files())


if __name__ == "__main__":
    unittest.main()

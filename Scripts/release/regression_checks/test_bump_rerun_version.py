# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Regression tests for releases of the Rerun package with bump_version.py."""

from __future__ import annotations

import contextlib
import io
import json
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from Scripts.release import bump_version as tool

CHANGELOG = "# Changelog\n\n---\n\n## Unreleased\n\n### Added\n\n- Replay.\n"
FILES = {
    "Packages/dev.unity2foxglove.rerun/package.json":
        '{\n  "name": "dev.unity2foxglove.rerun",\n  "version": "0.4.0",\n  "unity": "6000.0"\n}\n',
    "Scripts/package/validate_rerun_package.py": 'import json\nPACKAGE_VERSION = "0.4.0"\n',
    "Packages/dev.unity2foxglove.rerun/CHANGELOG.md": CHANGELOG,
}


class BumpRerunVersionTests(unittest.TestCase):
    """A release of the Rerun package changes only its own files, or nothing."""

    def setUp(self) -> None:
        """Create the three files that hold the version."""
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.files = [self.root / path for path in FILES]
        for path, text in zip(self.files, FILES.values()):
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(text.encode("utf-8"))

    def bump(self, *arguments: str) -> tuple[object, str]:
        """Return the exit code and everything that was printed."""
        output = io.StringIO()
        with (contextlib.redirect_stdout(output), contextlib.redirect_stderr(output),
              mock.patch.object(tool, "resolve_repo_root", return_value=self.root),
              mock.patch.object(sys, "argv", ["bump_version.py", "--package", "rerun", *arguments])):
            try:
                code = tool.main()
            except SystemExit as stop:
                code = stop.code
        return code, output.getvalue()

    def contents(self) -> list[bytes]:
        """Return the bytes of the three files."""
        return [path.read_bytes() for path in self.files]

    def test_new_version_is_written_everywhere(self) -> None:
        """The manifest, the package check and the changelog get the new version."""
        code, output = self.bump("0.5.0", "--date", "2027-01-15")
        self.assertEqual(0, code, output)
        manifest, check, changelog = (data.decode("utf-8") for data in self.contents())
        self.assertEqual("0.5.0", json.loads(manifest)["version"])
        self.assertEqual('import json\nPACKAGE_VERSION = "0.5.0"\n', check)
        self.assertEqual(CHANGELOG.replace("## Unreleased\n", "## Unreleased\n\n## 0.5.0 - 2027-01-15\n"), changelog)
        self.assertIn("rerun-v0.5.0", output)

    def test_only_new_notes_go_into_the_next_version(self) -> None:
        """The notes of an earlier version stay where they are."""
        self.bump("0.5.0", "--date", "2027-01-15")
        path = self.files[2]
        path.write_text(path.read_text(encoding="utf-8").replace("## Unreleased\n", "## Unreleased\n\n- New.\n"), encoding="utf-8")
        code, output = self.bump("0.10.0", "--date", "2027-02-01")
        self.assertEqual(0, code, output)
        self.assertIn("## Unreleased\n\n## 0.10.0 - 2027-02-01\n\n- New.\n\n## 0.5.0 - 2027-01-15\n\n### Added\n",
                      path.read_text(encoding="utf-8"))

    def test_dry_run_writes_nothing(self) -> None:
        """A dry run reports the same steps without changing a file."""
        before = self.contents()
        code, output = self.bump("0.5.0", "--date", "2027-01-15", "--dry-run")
        self.assertEqual((0, before), (code, self.contents()), output)
        for path in FILES:
            self.assertIn(path, output)

    def test_wrong_requests_change_nothing(self) -> None:
        """A version that is not newer, a wrong date or an unexpected file changes nothing."""
        for name, arguments, file, text in (
            ("same version", ("0.4.0",), None, None),
            ("older version", ("0.3.9",), None, None),
            ("smaller than two digits", ("0.10.0",), 0, '{"version": "0.11.0"}'),
            ("not a version", ("0.5",), None, None),
            ("leading zero", ("0.05.0",), None, None),
            ("not a date", ("0.5.0", "--date", "15.01.2027"), None, None),
            ("nothing to release", ("0.5.0",), 2, "# Changelog\n\n## Unreleased\n\n## 0.4.0 - 2026-05-17\n\n- Old.\n"),
            ("no unreleased notes", ("0.5.0",), 2, CHANGELOG.replace("## Unreleased", "## Next")),
            ("different versions", ("0.5.0",), 1, 'PACKAGE_VERSION = "0.4.1"\n'),
            ("no version in the check", ("0.5.0",), 1, "import json\n"),
        ):
            with self.subTest(name):
                original = self.contents()
                if file is not None:
                    self.files[file].write_text(text, encoding="utf-8")
                before = self.contents()
                code, output = self.bump(*arguments)
                self.assertNotIn(code, (0, None), output)
                self.assertEqual(before, self.contents())
                for path, data in zip(self.files, original):
                    path.write_bytes(data)

    def test_failed_write_changes_nothing(self) -> None:
        """All files get their old bytes back, no matter which one cannot be written completely."""
        before = self.contents()
        write_text = Path.write_text
        for broken in self.files:
            def write(path: Path, *arguments, **options) -> int:
                """Write half of the broken file."""
                if path != broken:
                    return write_text(path, *arguments, **options)
                path.write_bytes(b"half")
                raise OSError("The disk is full.")

            with self.subTest(broken.name), mock.patch.object(Path, "write_text", write):
                code, _ = self.bump("0.5.0")
                self.assertEqual("Nothing was changed. The disk is full.", code)
                self.assertEqual(before, self.contents())

    def test_files_that_stay_changed_are_named(self) -> None:
        """The other files are restored, and the message does not claim that nothing was changed."""
        before = self.contents()
        write_bytes = Path.write_bytes
        self.files[2].write_text("# Changelog\n", encoding="utf-8")

        def restore(path: Path, data: bytes) -> int:
            """Fail for the file that is restored first."""
            if path == self.files[1]:
                raise OSError("The file is locked.")
            return write_bytes(path, data)

        with (mock.patch.object(Path, "write_bytes", restore),
              self.assertRaisesRegex(RuntimeError, r"validate_rerun_package\.py \(The file is locked\.\)")):
            self.bump("0.5.0")
        self.assertEqual(before[0], self.files[0].read_bytes())


if __name__ == "__main__":
    unittest.main()

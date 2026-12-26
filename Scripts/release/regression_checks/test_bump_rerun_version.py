# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Regression tests for the version helper of the Rerun package."""

from __future__ import annotations

import contextlib
import io
import json
import tempfile
import unittest
from pathlib import Path

from Scripts.release import bump_rerun_version as helper

CHANGELOG = "# Changelog\n\n---\n\n## Unreleased\n\n### Added\n\n- Replay.\n\n## 0.4.0 - 2026-05-17\n\n- Old.\n"


class BumpRerunVersionTests(unittest.TestCase):
    """The helper changes only the files of the Rerun package release, or nothing."""

    def setUp(self) -> None:
        """Create the three files that hold the version."""
        self._folder = tempfile.TemporaryDirectory()
        self.addCleanup(self._folder.cleanup)
        self.root = Path(self._folder.name)
        self.files = [self.root / path for path in (helper.MANIFEST, helper.VALIDATOR, helper.CHANGELOG)]
        for path, text in zip(self.files, (
            '{\n  "name": "dev.unity2foxglove.rerun",\n  "version": "0.4.0",\n  "unity": "6000.0"\n}\n',
            'import json\nPACKAGE_VERSION = "0.4.0"\n',
            CHANGELOG,
        )):
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(text.encode("utf-8"))

    def run_helper(self, *arguments: str) -> tuple[int, str]:
        """Return the exit code and everything that was printed."""
        output = io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            try:
                code = helper.main(list(arguments), root=self.root)
            except SystemExit as stop:
                code = stop.code
        return code, output.getvalue()

    def contents(self) -> list[bytes]:
        """Return the bytes of the three files."""
        return [path.read_bytes() for path in self.files]

    def test_new_version_is_written_everywhere(self) -> None:
        """The manifest, the package check and the changelog get the new version."""
        code, output = self.run_helper("0.5.0", "--date", "2027-01-15")
        self.assertEqual(0, code, output)
        manifest, validator, changelog = (data.decode("utf-8") for data in self.contents())
        self.assertEqual("0.5.0", json.loads(manifest)["version"])
        self.assertEqual('import json\nPACKAGE_VERSION = "0.5.0"\n', validator)
        self.assertEqual(CHANGELOG.replace("## Unreleased\n", "## Unreleased\n\n## 0.5.0 - 2027-01-15\n"), changelog)
        self.assertIn("rerun-v0.5.0", output)

    def test_line_endings_stay(self) -> None:
        """A file with Windows line endings keeps them."""
        self.files[2].write_bytes(CHANGELOG.replace("\n", "\r\n").encode("utf-8"))
        self.assertEqual(0, self.run_helper("0.5.0", "--date", "2027-01-15")[0])
        text = self.files[2].read_bytes().decode("utf-8")
        self.assertEqual(text.count("\n"), text.count("\r\n"))
        self.assertIn("## Unreleased\r\n\r\n## 0.5.0 - 2027-01-15\r\n", text)

    def test_dry_run_writes_nothing(self) -> None:
        """A dry run reports the same steps without changing a file."""
        before = self.contents()
        code, output = self.run_helper("0.5.0", "--date", "2027-01-15", "--dry-run")
        self.assertEqual((0, before), (code, self.contents()), output)

    def test_wrong_requests_write_nothing(self) -> None:
        """A version that is not newer, a wrong date or an unexpected file stops the helper before it writes."""
        empty = CHANGELOG.replace("### Added\n\n- Replay.\n\n", "")
        for name, arguments, file, text in (
            ("same version", ("0.4.0",), None, None),
            ("older version", ("0.3.9",), None, None),
            ("smaller than two digits", ("0.10.0",), 0, '{"version": "0.11.0"}'),
            ("not a version", ("0.5",), None, None),
            ("leading zero", ("0.05.0",), None, None),
            ("not a date", ("0.5.0", "--date", "15.01.2027"), None, None),
            ("nothing to release", ("0.5.0",), 2, empty),
            ("no unreleased notes", ("0.5.0",), 2, CHANGELOG.replace("## Unreleased", "## Next")),
            ("different versions", ("0.5.0",), 1, 'PACKAGE_VERSION = "0.4.1"\n'),
            ("no version in the check", ("0.5.0",), 1, "import json\n"),
        ):
            with self.subTest(name):
                original = self.contents()
                if file is not None:
                    self.files[file].write_text(text, encoding="utf-8")
                before = self.contents()
                code, output = self.run_helper(*arguments)
                self.assertNotEqual(0, code)
                self.assertTrue(output.strip())
                self.assertEqual(before, self.contents())
                for path, data in zip(self.files, original):
                    path.write_bytes(data)


if __name__ == "__main__":
    unittest.main()

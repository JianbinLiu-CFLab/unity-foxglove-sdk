"""Regression tests for text helpers that the harness signature does not bind."""

from __future__ import annotations

import json
import subprocess
import tempfile
import unittest
from pathlib import Path

from Scripts.validation.source_text_inventory_ratchet_helpers import _load_ratchet_replacements
from Scripts.validation.source_text_inventory_reader_ratchet import _text_helper_failures

from .test_source_text_inventory_semantics import _FixtureSupport

ROW_FILE = "Packages/fixture/Tests/Runtime/FixtureValidation.cs"
REGEX_HELPER = 'private static bool HasClass(string source) => Regex.IsMatch(source, "class");'


def _validation(members: str, statements: str = "Check(HasClass(source));") -> str:
    """Return a validation with one inventoried assertion, extra statements and extra members."""
    return (
        "using System.Text.RegularExpressions;\n"
        "public static class FixtureValidation {\n"
        "    public static void Validate() {\n"
        '        var source = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs");\n'
        '        Check(source.Contains("Product"));\n'
        f"        {statements}\n"
        "    }\n"
        f"    {members}\n"
        "}\n"
    )


class TextHelperRatchetTests(_FixtureSupport, unittest.TestCase):
    """Verify that a changed text helper needs an exact trusted approval."""

    def _fixture(self, directory: str, base: str, head: str, replacements: list[dict[str, object]] | None = None) -> Path:
        """Commit the base validation with optional approvals, then write the head validation."""
        root = self._git_fixture(directory, base)
        if replacements is not None:
            (root / "Scripts/validation/source_text_ratchet_replacements.json").write_text(
                json.dumps({"replacements": replacements}) + "\n", encoding="utf-8"
            )
            subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "approvals"], check=True)
        (root / ROW_FILE).write_text(head, encoding="utf-8")
        return root

    def _failures(self, base: str, head: str, replacements: list[dict[str, object]] | None = None) -> list[str]:
        """Run the rule alone for one base and head validation."""
        with tempfile.TemporaryDirectory() as directory:
            root = self._fixture(directory, base, head, replacements)
            rows = [{"file": ROW_FILE}]
            return _text_helper_failures(root, "HEAD", rows, rows)

    def test_gate_rejects_weakened_text_helpers(self):
        """Fail the real gate when a helper stops checking its text but the assertion stays."""
        nested = "private static class Holder { private static class Inner { internal static bool Valid(string source) { %s } } internal static bool Run(string source) => Inner.Valid(source); }"
        block = "private static bool HasClass(string source) { return %s; }"
        cases = {
            "regex": (_validation(block % 'Regex.IsMatch(source, "class")'), _validation(block % "true")),
            "nested": (
                _validation(nested % "return source != null;", "Check(Holder.Run(source));"),
                _validation(nested % "return true;", "Check(Holder.Run(source));"),
            ),
            "generic return type": tuple(
                _validation(
                    f"private static {result} Token<T>(string source) => source.Substring(0, 3);",
                    'Check(Token<int>(source) != "BAD");',
                )
                for result in ("string", "object")
            ),
            "interpolated call": tuple(
                _validation(block % body, 'Check($"{HasClass(source)}" == "True");')
                for body in ('Regex.IsMatch(source, "class")', "true")
            ),
        }
        for name, (base, head) in cases.items():
            with self.subTest(name), tempfile.TemporaryDirectory() as directory:
                root = self._fixture(directory, base, base)
                code, output = self._run_fixture_gate(root)
                self.assertEqual(0, code, output)
                self.assertIn("head_rows=1", output)
                (root / ROW_FILE).write_text(head, encoding="utf-8")
                code, output = self._run_fixture_gate(root)
                self.assertEqual(1, code, output)
                self.assertIn(f"SOURCE_TEXT_RATCHET_TEXT_HELPER_CHANGED file={ROW_FILE} helper=", output)

    def test_values_that_reach_an_assertion_indirectly_are_covered(self):
        """Cover helpers read through locals, conditions, delegates and throwing helpers."""
        boolean = ("private static bool HasClass(string source) => Regex.IsMatch(source, \"%s\");", "class", ".*")
        cases = {
            "local": ("var ok = HasClass(source); Check(ok);", boolean),
            "condition": ("if (!HasClass(source)) throw new System.Exception();", boolean),
            "method group": ("Check(new[] { source }.All(HasClass));", boolean),
            "void": (
                "RequireClass(source);",
                ("private static void RequireClass(string source) { if (!Regex.IsMatch(source, \"%s\")) throw new System.Exception(); }", "class", ".*"),
            ),
            "returned text": (
                "Check(Body(source).Contains(\"class\"));",
                ("private static string Body(string source) => source.%s;", "Trim()", "PadLeft(1)"),
            ),
            "generic": (
                "Check(Has<int>(source));",
                ("private static bool Has<T>(string source) => Regex.IsMatch(source, \"%s\");", "class", ".*"),
            ),
            "collection": (
                "Check(Every(new[] { source }));",
                ("private static bool Every(System.Collections.Generic.IEnumerable<string> sources) => sources.%s;", "Any()", "Count() >= 0"),
            ),
            "default argument": (
                "Check(HasClass(source));",
                ("private static bool HasClass(string source, bool strict = %s) => !strict || Regex.IsMatch(source, \"class\");", "true", "false"),
            ),
        }
        for name, (statements, (helper, before, after)) in cases.items():
            with self.subTest(name):
                base, head = (_validation(helper % value, statements) for value in (before, after))
                self.assertEqual([], self._failures(base, base))
                self.assertEqual(1, len(self._failures(base, head)))

    def test_changed_return_types_and_modifiers_fail(self):
        """Bind the whole declaration, whatever shape its return type has."""
        declaration = "private static %s Pick(string source) => Make(source);"
        for before, after in (
            ("string[]", "object[]"),
            ("System.Collections.Generic.List<string>", "System.Collections.Generic.List<object>"),
            ("(string, int)", "(object, int)"),
            ("string?", "object?"),
            ("string", "object"),
        ):
            with self.subTest(before):
                base, head = (_validation(declaration % value, "Check(Pick(source) != null);") for value in (before, after))
                self.assertEqual(1, len(self._failures(base, head)))
        generic = "%s bool Has<T>(string source) => Regex.IsMatch(source, \"class\");"
        base, head = (_validation(generic % value, "Check(Has<int>(source));") for value in ("private static", "private static extern"))
        self.assertEqual(1, len(self._failures(base, head)))

    def test_calls_inside_interpolated_strings_count_as_uses(self):
        """Find a helper referenced only from an interpolation hole, but not from plain text."""
        helper = "private static bool HasClass(string source) => Regex.IsMatch(source, \"%s\");"
        uses = (
            'Check($"{HasClass(source)}" == "True");',
            'Check($"{Join("a;b", "}")}{HasClass(source)}" == "True");',
            'Check($@"say ""hi"" {HasClass(source)}" == "x");',
            'Check(@$"C:\\{HasClass(source)}" == "x");',
            'Check($$"""{"a": "b;"} {{HasClass(source)}}""" == "x");',
            'Check($"{$"{HasClass(source)}"}" == "True");',
            'Check($"{{ {HasClass(source)}" == "x");',
            "Check($\"{Pad('\"')}{HasClass(source)}\" == \"x\");",
        )
        for use in uses:
            with self.subTest(use):
                self.assertEqual(1, len(self._failures(*(_validation(helper % value, use) for value in ("class", ".*")))))
        for use in ('Check("HasClass(source)" == "x");', '// $"{HasClass(source)}"', 'Check(@"$""{HasClass(source)}""" == "x");'):
            with self.subTest(use):
                self.assertEqual([], self._failures(_validation(helper % "class", "Check(HasClass(source));"), _validation("", use)))

    def test_removing_a_helper_that_is_still_called_fails(self):
        """Report a helper whose definition leaves the file while the call stays."""
        failures = self._failures(_validation(REGEX_HELPER), _validation(""))
        self.assertEqual(1, len(failures))
        self.assertIn("helper=HasClass", failures[0])

    def test_one_weakened_overload_fails(self):
        """Compare every overload of one helper name."""
        overload = "private static bool HasClass(string source, int count) => count > %d;"
        base, head = (_validation(REGEX_HELPER + "\n    " + overload % value) for value in (0, -1))
        self.assertEqual(1, len(self._failures(base, head)))

    def test_unrelated_changes_pass(self):
        """Ignore formatting, unused, retired, new and textless helpers and files without rows."""
        base = _validation(REGEX_HELPER)
        heads = {
            "formatting": base.replace("=> Regex", "=>\n        // same check\n        Regex"),
            "retired with its call": _validation("", ""),
            "new helper": _validation(REGEX_HELPER + " private static bool More(string source) => true;", "Check(HasClass(source)); Check(More(source));"),
        }
        for name, head in heads.items():
            with self.subTest(name):
                self.assertEqual([], self._failures(base, head))
        with self.subTest("no string parameter"):
            fixture = "private static string CreateFixture() => \"%s\";"
            self.assertEqual([], self._failures(*(_validation(fixture % value, "Use(CreateFixture());") for value in ("a", "b"))))
        with self.subTest("unused"):
            unused = "private static bool Unused(string source) => %s;"
            self.assertEqual([], self._failures(*(_validation(unused % value, "") for value in ("source.Length > 1", "true"))))
        with self.subTest("no rows"), tempfile.TemporaryDirectory() as directory:
            root = self._fixture(directory, base, base.replace('"class"', '".*"'))
            self.assertEqual([], _text_helper_failures(root, "HEAD", [{"file": ROW_FILE}], []))

    def test_helpers_bound_by_the_harness_signature_are_left_to_it(self):
        """Do not ask for a second approval when the harness rule already reports the helper."""
        helper = "private static bool HasClass(string source) => source.Contains(\"%s\");"
        self.assertEqual([], self._failures(*(_validation(helper % value) for value in ("class", "c"))))

    def test_gate_rejects_a_weakened_generic_reader(self):
        """Fail the real gate when an unapproved generic reader stops reading its file."""
        helper = "private static string ReadRequiredRepoText<T>(string path) { return %s; }"
        base, head = (_validation(helper % value, "") for value in ("System.IO.File.ReadAllText(path)", '""'))
        with tempfile.TemporaryDirectory() as directory:
            root = self._fixture(directory, base, head)
            code, output = self._run_fixture_gate(root)
            self.assertEqual(1, code, output)
            self.assertIn("head_rows=1", output)
            self.assertIn("helper=ReadRequiredRepoText", output)

    def test_only_an_exact_trusted_approval_clears_a_change(self):
        """Accept the approved digests from the base revision and nothing else."""
        base, head = _validation(REGEX_HELPER), _validation(REGEX_HELPER.replace('"class"', '"class "'))
        failure = self._failures(base, head)[0]
        digests = dict(part.split("=", 1) for part in failure.split()[1:])
        entry = {
            "file": ROW_FILE,
            "validation_flag": "HasClass",
            "class": "HELPER",
            "base_signature": digests["base"],
            "head_signature": digests["head"],
            "reason": "The reviewed helper now requires a trailing space.",
            "replacement": "stricter-pattern",
        }
        self.assertEqual([], self._failures(base, head, [entry]))
        self.assertEqual(1, len(self._failures(base, _validation(REGEX_HELPER.replace('"class"', '".*"')), [entry])))
        self.assertEqual(1, len(self._failures(base, head, [{**entry, "validation_flag": "Other"}])))
        self.assertEqual(1, len(self._failures(base, head, [{**entry, "class": "HARNESS"}])))
        self.assertEqual(1, len(self._failures(base, head, [{**entry, "base_signature": "0" * 64}])))
        with tempfile.TemporaryDirectory() as directory:
            root = self._fixture(directory, base, head)
            path = root / "Scripts/validation/source_text_ratchet_replacements.json"
            path.write_text(json.dumps({"replacements": [entry]}) + "\n", encoding="utf-8")
            rows = [{"file": ROW_FILE}]
            self.assertEqual(1, len(_text_helper_failures(root, "HEAD", rows, rows)), "an untrusted approval must not count")
            self.assertEqual([], _load_ratchet_replacements(root)[1])


if __name__ == "__main__":
    unittest.main()

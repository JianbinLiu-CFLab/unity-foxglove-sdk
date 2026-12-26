"""Exercise structural validation retirement through the trusted inventory gate."""

import contextlib
import hashlib
import io
import json
import subprocess
import tempfile
import unittest

from Scripts.validation.source_text_inventory import main

from .test_source_text_inventory_semantics import _FixtureSupport


class SourceTextInventoryRetirementTests(_FixtureSupport, unittest.TestCase):
    """Limit automatic retirement to deleted, non-default Structural known failures."""

    def _run_retirement(self, case):
        """Compare two committed snapshots through the inventory CLI."""
        with tempfile.TemporaryDirectory() as directory:
            root = self._git_fixture(directory)
            runtime = root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime"
            original = root / "Packages/fixture/Tests/Runtime/FixtureValidation.cs"
            validation = runtime / original.name
            if case == "outside_runtime":
                validation = runtime.parent / "Unit" / original.name
                validation.parent.mkdir()
            original.unlink()
            source = (
                "public static class FixtureValidation {\n"
                "    private static string ReadRepoText(string path) => ReadRequiredRepoText(path);\n"
                "    public static void Validate() {\n"
                '        var source = ReadRepoText("Packages/fixture/Runtime/Product.cs");\n'
                '        Check(source.Contains("Product") && source.Contains("sealed"));\n'
                "    }\n"
                "}\n"
            )
            validation.write_text(source, encoding="utf-8")
            registry = runtime / "PhaseValidationRegistry.cs"
            evidence = "Behavior" if case == "behavior" else "Structural"
            default_option = {
                "default_enabled": "includeInDefault: true, ",
                "default_implicit": "",
            }.get(case, "includeInDefault: false, ")
            entry = (f'    Ci("--phase-fixture", "fixture", FixtureValidation.Validate,\n'
                     f"        {default_option}evidence: ValidationEvidence.{evidence}),\n")
            survivor = '    Ci("--phase-other", "other", OtherValidation.Validate, evidence: ValidationEvidence.Behavior),\n'
            registry.write_text(entry + survivor, encoding="utf-8")
            known_failures = root / "Scripts/validation/ci_safe_known_failures.txt"
            known_failure = "  --phase-fixture  # Fixture failure\n"
            base_failures = "# --phase-fixture\n" if case == "head_only_known_failure" else known_failure
            known_failures.write_text(base_failures, encoding="utf-8")
            project = runtime / "FoxgloveSdk.Tests.csproj"
            include = "FixtureValidation.cs" if case != "outside_runtime" else "../Unit/FixtureValidation.cs"
            compile_line = f'    <Compile Include="{include}" />\n'
            project.write_text(f"<Project><ItemGroup>\n{compile_line}</ItemGroup></Project>\n", encoding="utf-8")
            subprocess.run(["git", "add", "-A"], cwd=root, check=True)
            subprocess.run(["git", "commit", "-qm", "register fixture validation"], cwd=root, check=True)

            if case == "partial":
                validation.write_text(source.replace(' && source.Contains("sealed")', ""), encoding="utf-8")
            else:
                validation.unlink()
                project.write_text("<Project><ItemGroup>\n</ItemGroup></Project>\n", encoding="utf-8")
            if case not in {"registered", "partial"}:
                if case == "registry_edit":
                    survivor = survivor.replace('"other"', '"altered"')
                registry.write_text(survivor, encoding="utf-8")
            if case in {"complete", "head_only_known_failure"}:
                known_failures.write_text(known_failure if case == "head_only_known_failure" else "", encoding="utf-8")
            subprocess.run(["git", "add", "-A"], cwd=root, check=True)
            subprocess.run(["git", "commit", "-qm", "apply candidate retirement"], cwd=root, check=True)
            output = io.StringIO()
            with contextlib.redirect_stdout(output):
                code = main(["--root", str(root), "--base-ref", "HEAD^", "--output", str(root / "inventory")])
            return code, output.getvalue()

    def test_retires_a_deleted_structural_validation_without_approval(self):
        """Allow exact deletion of a Structural known failure excluded from the default run."""
        code, output = self._run_retirement("complete")
        self.assertEqual(0, code, output)
        self.assertIn("SOURCE_TEXT_RATCHET_RETIREMENT_VERIFIED", output)
        self.assertIn("helper=ReadRepoText", output)
        self.assertIn("unacknowledged=0", output)

    def test_keeps_the_count_ratchet_for_ineligible_retirements(self):
        """Keep the existing count failures for candidates outside the retirement contract."""
        cases = (
            "registered", "behavior", "partial", "registry_edit", "outside_runtime",
            "head_only_known_failure", "default_enabled", "default_implicit",
        )
        for case in cases:
            with self.subTest(case=case):
                code, output = self._run_retirement(case)
                self.assertEqual(1, code, output)
                self.assertIn("SOURCE_TEXT_RATCHET_CLASS_C_DECREASE", output)
                self.assertNotIn("SOURCE_TEXT_RATCHET_RETIREMENT_VERIFIED", output)

    def _run_behavior_retirement(self, case):
        """Delete an approved Behavior validation whose helper another validation binds to."""
        from Scripts.validation.source_text_inventory import inventory
        from Scripts.validation.source_text_inventory_ratchet_helpers import (
            _ratchet_assertion_semantics, _ratchet_change_tokens, _ratchet_harness_signature,
            _ratchet_key_signature, RATCHET_REPLACEMENTS_PATH,
        )

        with tempfile.TemporaryDirectory() as directory:
            root = self._git_fixture(directory, validation_text=(
                "public static class FixtureValidation {\n"
                "    public static void Validate() {\n"
                "        dynamic reader = new object();\n"
                '        var source = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs");\n'
                '        Check(source.Contains("Product") && reader.SourceMethod(source) != null);\n'
                "    }\n}\n"
            ))
            retired_file = "Packages/fixture/Tests/Runtime/RetiredValidation.cs"
            retired = root / retired_file
            retired.write_text(
                "public static class RetiredValidation {\n"
                "    internal static string SourceMethod(string path) => ReadRequiredRepoText(path);\n"
                "    public static void Validate() {\n"
                '        Check(SourceMethod("Packages/fixture/Runtime/Product.cs").Contains("sealed"));\n'
                "    }\n}\n",
                encoding="utf-8",
            )
            registry = root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs"
            consumer_entry = 'Ci("--phase-fixture", "fixture", FixtureValidation.Validate, evidence: ValidationEvidence.Behavior),\n'
            retired_entry = 'Ci("--phase-retired", "retired", RetiredValidation.Validate, includeInDefault: false, evidence: ValidationEvidence.Behavior),\n'
            registry.write_text(consumer_entry + retired_entry, encoding="utf-8")
            test_file = "Unity2Foxglove/Assets/Tests/EditMode/ProductTests.cs"
            test_source = "class ProductTests { [NUnit.Framework.Test] public void Sealed() { NUnit.Framework.Assert.IsTrue(typeof(Product).IsSealed); } }\n"
            (root / test_file).parent.mkdir(parents=True)
            (root / test_file).write_text(test_source, encoding="utf-8")

            c_key = (retired_file.lower(), "--phase-retired", "C")
            harness_key = ("packages/fixture/tests/runtime/fixturevalidation.cs", "--phase-fixture")
            base_rows = inventory(root)
            retired_text = retired.read_text(encoding="utf-8")
            retired.unlink()
            head_rows = inventory(root)
            retired.write_text(retired_text, encoding="utf-8")
            entries = []
            if case != "no_c_approval":
                entries.append({
                    "file": retired_file, "validation_flag": c_key[1], "class": "C",
                    "base_signature": _ratchet_key_signature(
                        _ratchet_change_tokens(base_rows)[c_key], _ratchet_assertion_semantics(base_rows)[c_key]),
                    "head_signature": _ratchet_key_signature(None, None),
                    "reason": "The EditMode test queries the compiled product type.",
                    "replacement": "ProductTests.Sealed",
                    "behavior_tests": [{"file": test_file, "test": "ProductTests.Sealed", "lane": "unity-editmode",
                                        "sha256": hashlib.sha256(test_source.encode()).hexdigest()}],
                })
            if case != "no_harness_approval":
                entries.append({
                    "file": "Packages/fixture/Tests/Runtime/FixtureValidation.cs",
                    "validation_flag": harness_key[1], "class": "HARNESS",
                    "base_signature": _ratchet_harness_signature(base_rows, harness_key),
                    "head_signature": _ratchet_harness_signature(head_rows, harness_key),
                    "reason": "Retiring the validation removes a helper this consumer binds to.",
                    "replacement": "FixtureValidation.Validate",
                })
            (root / RATCHET_REPLACEMENTS_PATH).write_text(json.dumps({
                "replacements": entries, "required_behavior_runs": {"unity-editmode": ["ProductTests.Sealed"]},
            }), encoding="utf-8")
            subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "trusted approvals"], check=True)

            retired.unlink()
            if case == "registry_edit":
                consumer_entry = consumer_entry.replace('"fixture", ', '"altered", ')
            registry.write_text(consumer_entry, encoding="utf-8")
            subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "retire validation"], check=True)
            output = io.StringIO()
            with contextlib.redirect_stdout(output):
                code = main(["--root", str(root), "--base-ref", "HEAD^", "--output", str(root / "inventory")])
            return code, output.getvalue()

    def test_approved_behavior_retirement_clears_bound_helper_changes(self):
        """Let exact harness approvals pass when the only changed helpers belong to a retired validation."""
        code, output = self._run_behavior_retirement("approved")
        self.assertEqual(0, code, output)
        self.assertIn("SOURCE_TEXT_RATCHET_BEHAVIOR_RETIREMENT_VERIFIED", output)
        self.assertIn("SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_APPROVED", output)

    def test_behavior_retirement_keeps_unapproved_changes_failing(self):
        """Keep failures when an approval is missing or the registry changes beyond the retired entry."""
        expectations = {
            "no_harness_approval": ("SOURCE_TEXT_RATCHET_HARNESS_CHANGED", True),
            "no_c_approval": ("SOURCE_TEXT_RATCHET_CLASS_C_DECREASE", False),
            "registry_edit": ("SOURCE_TEXT_RATCHET_HARNESS_CHANGED", False),
        }
        for case, (failure, verified) in expectations.items():
            with self.subTest(case=case):
                code, output = self._run_behavior_retirement(case)
                self.assertEqual(1, code, output)
                self.assertIn(failure, output)
                self.assertEqual(verified, "SOURCE_TEXT_RATCHET_BEHAVIOR_RETIREMENT_VERIFIED" in output, output)

    def _run_reader_approved_helper(self, approve_reader, *, stale_harness=False, change_second_helper=False):
        """Exercise trusted HARNESS and READER approvals for a change that also edits product code."""
        from Scripts.validation.source_text_inventory import inventory
        from Scripts.validation.source_text_inventory_ratchet_helpers import (
            _helper_signature_records, _ratchet_harness_signature, RATCHET_REPLACEMENTS_PATH,
        )

        def text(extra, second_extra=""):
            """Return the validation with an optional extra statement in its source helper."""
            return (
                "public static class FixtureValidation {\n"
                "    public static void Validate() { SourceGuards(); SourceTypeGuards(); }\n"
                "    private static void SourceGuards() {\n"
                '        var source = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs");\n'
                f"{extra}"
                '        Check(source.Contains("Product"));\n'
                "    }\n"
                "    private static void SourceTypeGuards() {\n"
                '        var source = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs");\n'
                f"{second_extra}"
                '        Check(source.Contains("class"));\n'
                "    }\n}\n"
            )

        with tempfile.TemporaryDirectory() as directory:
            root = self._git_fixture(directory, validation_text=text(""))
            fixture = "Packages/fixture/Tests/Runtime/FixtureValidation.cs"
            path = root / fixture
            key = (fixture.lower(), "--phase-fixture")
            length_statement = '        var length = source.Length;\n'
            head_text = text(length_statement, length_statement if change_second_helper else "")
            base_rows, base_helper = inventory(root), _helper_signature_records(text(""))["SourceGuards"]
            path.write_text(head_text, encoding="utf-8")
            head_rows, head_helper = inventory(root), _helper_signature_records(head_text)["SourceGuards"]
            path.write_text(text(""), encoding="utf-8")
            entries = [{
                "file": fixture, "validation_flag": key[1], "class": "HARNESS",
                "base_signature": _ratchet_harness_signature(base_rows, key),
                "head_signature": _ratchet_harness_signature(head_rows, key),
                "reason": "The reviewed helper edit changes this validation harness.",
                "replacement": "FixtureValidation.SourceGuards",
            }]
            if stale_harness:
                entries[0]["head_signature"] = hashlib.sha256(b"previous candidate").hexdigest()
            if approve_reader:
                entries.append({
                    "file": fixture, "validation_flag": "SourceGuards", "class": "READER",
                    "base_signature": base_helper, "head_signature": head_helper,
                    "reason": "The reviewed source helper body change is exact.",
                    "replacement": "FixtureValidation.SourceGuards",
                })
            (root / RATCHET_REPLACEMENTS_PATH).write_text(json.dumps({"replacements": entries}), encoding="utf-8")
            subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "trusted approvals"], check=True)
            path.write_text(head_text, encoding="utf-8")
            (root / "Packages/fixture/Runtime/Product.cs").write_text(
                "public sealed class Product { public int Id; }\n", encoding="utf-8")
            return self._run_fixture_gate(root)

    def test_reader_approved_helper_change_allows_exact_harness_approvals(self):
        """An exactly approved helper body change no longer blocks exact harness approvals."""
        code, output = self._run_reader_approved_helper(approve_reader=True)
        self.assertEqual(0, code, output)
        self.assertIn("SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_APPROVED", output)

    def test_unapproved_helper_change_still_blocks_harness_approvals(self):
        """A helper body change without a trusted reader approval keeps the harness failure."""
        code, output = self._run_reader_approved_helper(approve_reader=False)
        self.assertEqual(1, code, output)
        self.assertIn("SOURCE_TEXT_RATCHET_HARNESS_CHANGED", output)
        self.assertNotIn("SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_APPROVED", output)

    def test_exact_reader_requires_matching_harness_and_all_changed_helpers(self):
        """Reject a stale harness signature and a second helper without its own reader approval."""
        for case in ({"stale_harness": True}, {"change_second_helper": True}):
            with self.subTest(case=case):
                code, output = self._run_reader_approved_helper(approve_reader=True, **case)
                self.assertEqual(1, code, output)
                self.assertIn("SOURCE_TEXT_RATCHET_READER_APPROVED", output)
                if "stale_harness" in case:
                    self.assertIn("SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_MISMATCH", output)
                else:
                    self.assertIn("helper=SourceTypeGuards", output)
                self.assertIn("SOURCE_TEXT_RATCHET_HARNESS_CHANGED", output)
                self.assertNotIn("SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_APPROVED", output)

    def _run_reader_deletion(self, *, reader_approval="exact", change_other_reader=False, stale_harness=False):
        """Exercise a directory reader deletion and a harness transition in the same file."""
        from Scripts.validation.source_text_inventory import inventory
        from Scripts.validation.source_text_inventory_ratchet_helpers import (
            _helper_signature_records, _ratchet_harness_signature, RATCHET_REPLACEMENTS_PATH,
        )

        read_directory = (
            "    private static string ReadDirectory(string path) {\n"
            '        return string.Concat(Directory.GetFiles(path, "*.cs").Select(File.ReadAllText));\n'
            "    }\n"
        )
        source = (
            "public static class FixtureValidation {\n"
            '    public static void Validate() { ReadDirectory("Packages/fixture/Runtime"); SourceGuards(); }\n'
            f"{read_directory}"
            "    private static void SourceGuards() {\n"
            '        var source = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs");\n'
            '        Check(source.Contains("Product"));\n'
            "    }\n"
            "}\n"
        )
        candidate = source.replace(read_directory, "").replace(
            'ReadDirectory("Packages/fixture/Runtime"); ', "",
        )
        if change_other_reader:
            candidate = candidate.replace('        Check(source.Contains("Product"));', (
                "        var length = source.Length;\n"
                '        Check(source.Contains("Product"));'
            ))

        with tempfile.TemporaryDirectory() as directory:
            root = self._git_fixture(directory, validation_text=source)
            fixture = "Packages/fixture/Tests/Runtime/FixtureValidation.cs"
            file = root / fixture
            key = (fixture.lower(), "--phase-fixture")
            base_rows = inventory(root)
            file.write_text(candidate, encoding="utf-8")
            head_rows = inventory(root)
            file.write_text(source, encoding="utf-8")
            entries = [{
                "file": fixture, "validation_flag": key[1], "class": "HARNESS",
                "base_signature": _ratchet_harness_signature(base_rows, key),
                "head_signature": (
                    hashlib.sha256(b"stale harness").hexdigest()
                    if stale_harness else _ratchet_harness_signature(head_rows, key)
                ),
                "reason": "The reviewed validation drops its unused directory read.",
                "replacement": "FixtureValidation.SourceGuards",
            }]
            if reader_approval != "missing":
                entries.append({
                    "file": fixture, "validation_flag": "ReadDirectory", "class": "READER",
                    "base_signature": _helper_signature_records(source)["ReadDirectory"],
                    "head_signature": hashlib.sha256(
                        b"" if reader_approval == "exact" else b"other reader"
                    ).hexdigest(),
                    "reason": "The reviewed reader is deleted.",
                    "replacement": "FixtureValidation.SourceGuards",
                })
            (root / RATCHET_REPLACEMENTS_PATH).write_text(
                json.dumps({"replacements": entries}), encoding="utf-8",
            )
            subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "trusted approvals"], check=True)
            file.write_text(candidate, encoding="utf-8")
            return self._run_fixture_gate(root)

    def test_exact_reader_deletion_allows_exact_harness_approval(self):
        """An exact trusted deletion can coexist with a separately approved harness change."""
        code, output = self._run_reader_deletion()
        self.assertEqual(0, code, output)
        self.assertIn("SOURCE_TEXT_RATCHET_READER_APPROVED", output)
        self.assertIn("SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_APPROVED", output)

    def test_reader_deletion_still_requires_exact_reader_and_harness_approvals(self):
        """Missing or stale approval and an unrelated reader edit all fail closed."""
        for options, expected in (
            ({"reader_approval": "missing"}, "SOURCE_TEXT_RATCHET_HELPER_CHANGED"),
            ({"reader_approval": "stale"}, "SOURCE_TEXT_RATCHET_READER_CHANGED"),
            ({"stale_harness": True}, "SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_MISMATCH"),
            ({"change_other_reader": True}, "helper=SourceGuards"),
        ):
            with self.subTest(options=options):
                code, output = self._run_reader_deletion(**options)
                self.assertEqual(1, code, output)
                self.assertIn(expected, output)
                self.assertIn("SOURCE_TEXT_RATCHET_HARNESS_CHANGED", output)
                self.assertNotIn("SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_APPROVED", output)

    def _run_extended_approved_retirement(self, case):
        """Exercise multi-line Structural/Local registry entries, csproj projection, and Decomposed companions."""
        from Scripts.validation.source_text_inventory import inventory
        from Scripts.validation.source_text_inventory_ratchet_helpers import (
            _ratchet_assertion_semantics, _ratchet_change_tokens, _ratchet_key_signature,
            RATCHET_APPROVALS_PATH, RATCHET_REPLACEMENTS_PATH,
        )

        with tempfile.TemporaryDirectory() as directory:
            root = self._git_fixture(directory)
            runtime = root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime"
            (root / "README.md").write_text("# Runtime Doc\n", encoding="utf-8")
            struct_path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/StructRetiredValidation.cs"
            local_path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/LocalRetiredValidation.cs"
            zero_path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/ZeroShellValidation.cs"
            decomposed_path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/StructRetiredValidation/Companion.cs"
            (root / struct_path).write_text(
                "public static class StructRetiredValidation {\n"
                "    internal static string ReadRepoText(string p) => ReadRequiredRepoText(p);\n"
                "    public static void Validate() {\n"
                '        var src = ReadRepoText("Packages/fixture/Runtime/Product.cs");\n'
                '        Check(!src.Contains("Forbidden"));\n'
                "    }\n}\n",
                encoding="utf-8",
            )
            (root / decomposed_path).parent.mkdir(parents=True, exist_ok=True)
            if case == "decomposed_unapproved_row":
                (root / decomposed_path).write_text(
                    "public static class StructRetiredCompanion {\n"
                    "    public static void Validate() {\n"
                    '        var src = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs");\n'
                    '        Check(!src.Contains("Bad"));\n'
                    "    }\n}\n",
                    encoding="utf-8",
                )
            else:
                (root / decomposed_path).write_text(
                    "public static class StructRetiredCompanion {\n"
                    "    internal static string ReadRepoText(string p) => ReadRequiredRepoText(p);\n"
                    "}\n",
                    encoding="utf-8",
                )
            (root / local_path).write_text(
                "public static class LocalRetiredValidation {\n"
                "    internal static string ReadRepoText(string p) => ReadRequiredRepoText(p);\n"
                "    public static void Validate() {\n"
                '        var doc = ReadRepoText("README.md");\n'
                '        Check(doc.Contains("Runtime"));\n'
                "    }\n}\n",
                encoding="utf-8",
            )
            zero_src = (
                "public static class ZeroShellValidation {\n"
                "    internal static string ReadRepoText(string p) => ReadRequiredRepoText(p);\n"
                "    public static void Validate() { Check(1 + 1 == 2); }\n}\n"
            )
            (root / zero_path).write_text(zero_src, encoding="utf-8")
            registry = runtime / "PhaseValidationRegistry.cs"
            survivor = '    Ci("--phase-fixture", "fixture", FixtureValidation.Validate, evidence: ValidationEvidence.Behavior),\n'
            struct_entry = (
                '    Ci("--phase-struct",\n'
                '        "Phase struct (parentheses, commas)",\n'
                '        StructRetiredValidation.Validate,\n'
                '        includeInDefault: false,\n'
                '        evidence: ValidationEvidence.Structural),\n'
            )
            local_entry = (
                '    Local("--phase-local", "Phase local (doc)", LocalRetiredValidation.Validate,\n'
                '        evidence: ValidationEvidence.Behavior | ValidationEvidence.Conformance),\n'
            )
            zero_entry = (
                '    Ci("--phase-zero", "Phase zero shell", ZeroShellValidation.Validate,\n'
                '        evidence: ValidationEvidence.Structural),\n'
            )
            registry.write_text(survivor + struct_entry + local_entry + zero_entry, encoding="utf-8")
            project = runtime / "FoxgloveSdk.Tests.csproj"
            keep_compile = '    <Compile Include="OtherValidation.cs" />\n'
            struct_compile = '    <Compile Include="StructRetiredValidation.cs" />\n'
            local_compile = (
                '    <Compile Include="LocalRetiredValidation.cs"\n'
                '             Condition="true" />\n'
            )
            zero_compile = '    <Compile Include="ZeroShellValidation.cs" />\n'
            glob_compile = '    <Compile Include="Decomposed/**/*.cs" />\n'
            project.write_text(
                "<Project><ItemGroup>\n"
                + keep_compile + struct_compile + local_compile + zero_compile + glob_compile
                + "</ItemGroup></Project>\n",
                encoding="utf-8",
            )
            test_file = "Packages/fixture/Tests/Unit/ContractReplacementTests.cs"
            test_source = "public sealed class ContractReplacementTests {}\n"
            (root / test_file).parent.mkdir(parents=True, exist_ok=True)
            (root / test_file).write_text(test_source, encoding="utf-8")
            test_sha = hashlib.sha256(test_source.encode()).hexdigest()

            def git_blob(rel_path: str) -> str:
                """Return the Git blob SHA-1 hash for a relative file path in the fixture repo."""
                return subprocess.check_output(
                    ["git", "-C", str(root), "hash-object", rel_path], text=True
                ).strip()

            base_rows = inventory(root)
            tokens = _ratchet_change_tokens(base_rows)
            semantics = _ratchet_assertion_semantics(base_rows)
            empty_sig = _ratchet_key_signature(None, None)
            entries = []
            if case == "approvals_only":
                (root / RATCHET_APPROVALS_PATH).write_text(json.dumps({
                    "approvals": [{
                        "file": struct_path, "validation_flag": "--phase-struct", "class": "A",
                        "base_count": 1, "head_count": 0,
                        "reason": "Approvals without behavior_tests must not retire a validation.",
                        "replacement": "ContractReplacementTests",
                    }]
                }) + "\n", encoding="utf-8")
            else:
                key_a = (struct_path.lower(), "--phase-struct", "A")
                entries.append({
                    "file": struct_path, "validation_flag": "--phase-struct", "class": "A",
                    "base_signature": _ratchet_key_signature(tokens[key_a], semantics[key_a]),
                    "head_signature": empty_sig,
                    "reason": "Replace structural Class A check with Roslyn negative contract test.",
                    "replacement": "ContractReplacementTests",
                    "behavior_tests": [{"file": test_file, "test": "ContractReplacementTests.CheckA",
                                        "lane": "sdk-xunit", "sha256": test_sha}],
                })
            key_b = (local_path.lower(), "--phase-local", "B")
            entries.append({
                "file": local_path, "validation_flag": "--phase-local", "class": "B",
                "base_signature": _ratchet_key_signature(tokens[key_b], semantics[key_b]),
                "head_signature": empty_sig,
                "reason": "Replace local Class B doc check with structured Markdown contract test.",
                "replacement": "ContractReplacementTests",
                "behavior_tests": [{"file": test_file, "test": "ContractReplacementTests.CheckB",
                                    "lane": "sdk-xunit", "sha256": test_sha}],
            })
            if case not in {"zero_row_unapproved", "zero_row_wrong_blob"}:
                entries.append({
                    "file": zero_path, "validation_flag": "--phase-zero", "class": "RETIRE",
                    "base_signature": git_blob(zero_path),
                    "head_signature": "0" * 40,
                    "reason": "Approve exact zero-row runtime validation deletion backed by behavior test.",
                    "replacement": "ContractReplacementTests",
                    "behavior_tests": [{"file": test_file, "test": "ContractReplacementTests.CheckA",
                                        "lane": "sdk-xunit", "sha256": test_sha}],
                })
            elif case == "zero_row_wrong_blob":
                entries.append({
                    "file": zero_path, "validation_flag": "--phase-zero", "class": "RETIRE",
                    "base_signature": "f" * 40,
                    "head_signature": "0" * 40,
                    "reason": "Wrong blob hash must fail closed when retiring a zero-row validation.",
                    "replacement": "ContractReplacementTests",
                    "behavior_tests": [{"file": test_file, "test": "ContractReplacementTests.CheckA",
                                        "lane": "sdk-xunit", "sha256": test_sha}],
                })
            if case not in {"decomposed_unapproved_row", "zero_row_companion_unapproved"}:
                entries.append({
                    "file": decomposed_path, "validation_flag": "--phase-struct", "class": "RETIRE",
                    "base_signature": git_blob(decomposed_path),
                    "head_signature": "0" * 40,
                    "reason": "Approve exact zero-row Decomposed companion deletion backed by behavior test.",
                    "replacement": "ContractReplacementTests",
                    "behavior_tests": [{"file": test_file, "test": "ContractReplacementTests.CheckA",
                                        "lane": "sdk-xunit", "sha256": test_sha}],
                })
            (root / RATCHET_REPLACEMENTS_PATH).write_text(json.dumps({
                "replacements": entries,
                "required_behavior_runs": {"sdk-xunit": ["ContractReplacementTests.CheckA", "ContractReplacementTests.CheckB"]},
            }), encoding="utf-8")
            subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "seed-extended-retirement"], check=True)

            for removed in (struct_path, decomposed_path, local_path, zero_path):
                (root / removed).unlink()
            registry.write_text(survivor, encoding="utf-8")
            if case == "missing_csproj_removal":
                project.write_text(
                    "<Project><ItemGroup>\n" + keep_compile + struct_compile + glob_compile + "</ItemGroup></Project>\n",
                    encoding="utf-8",
                )
            elif case == "csproj_extra_edit":
                project.write_text(
                    "<Project><ItemGroup>\n" + keep_compile.replace("Other", "Edited") + glob_compile + "</ItemGroup></Project>\n",
                    encoding="utf-8",
                )
            else:
                project.write_text(
                    "<Project><ItemGroup>\n" + keep_compile + glob_compile + "</ItemGroup></Project>\n",
                    encoding="utf-8",
                )
            subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "apply-extended-retirement"], check=True)
            output = io.StringIO()
            with contextlib.redirect_stdout(output):
                code = main(["--root", str(root), "--base-ref", "HEAD^", "--output", str(root / "inventory")])
            return code, output.getvalue()

    def test_extended_approved_retirement_accepts_multiline_structural_local_csproj_and_companions(self):
        """Retire multi-line Structural, Local, zero-row shell, and Decomposed companions with exact projections."""
        code, output = self._run_extended_approved_retirement("exact")
        self.assertEqual(0, code, output)
        self.assertEqual(4, output.count("SOURCE_TEXT_RATCHET_BEHAVIOR_RETIREMENT_VERIFIED"), output)

    def test_extended_approved_retirement_fails_closed_on_csproj_approval_and_companion_violations(self):
        """Reject csproj drift, approvals-only retirement, unapproved zero-row deletions, and unapproved companions."""
        for case in (
            "missing_csproj_removal",
            "csproj_extra_edit",
            "approvals_only",
            "decomposed_unapproved_row",
            "zero_row_unapproved",
            "zero_row_wrong_blob",
            "zero_row_companion_unapproved",
        ):
            with self.subTest(case=case):
                code, output = self._run_extended_approved_retirement(case)
                self.assertEqual(1, code, output)
                if case == "decomposed_unapproved_row":
                    self.assertNotIn("Companion.cs flags=", output)
                    self.assertIn("SOURCE_TEXT_RATCHET_CLASS_A_DECREASE", output)
                else:
                    self.assertNotIn("SOURCE_TEXT_RATCHET_BEHAVIOR_RETIREMENT_VERIFIED", output)
                    self.assertIn("SOURCE_TEXT_RATCHET_RETIREMENT_INVALID", output)

    def test_retirement_projection_fails_closed_without_local_reader_helper(self):
        """Fail closed on registry/csproj drift and unapproved zero-row deletions even with zero local reader helpers."""
        from Scripts.validation.source_text_inventory import inventory
        from Scripts.validation.source_text_inventory_ratchet_helpers import (
            _ratchet_assertion_semantics, _ratchet_change_tokens, _ratchet_key_signature,
            RATCHET_REPLACEMENTS_PATH,
        )

        for case in ("exact", "registry_extra_edit", "missing_csproj_removal", "zero_row_behavior_no_approval"):
            with self.subTest(case=case), tempfile.TemporaryDirectory() as directory:
                root = self._git_fixture(directory)
                runtime = root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime"
                target_path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/DirectReaderValidation.cs"
                if case == "zero_row_behavior_no_approval":
                    (root / target_path).write_text(
                        "public static class DirectReaderValidation {\n"
                        "    public static void Validate() {\n"
                        "        Check(2 + 2 == 4);\n"
                        "    }\n}\n",
                        encoding="utf-8",
                    )
                else:
                    (root / target_path).write_text(
                        "public static class DirectReaderValidation {\n"
                        "    public static void Validate() {\n"
                        '        var src = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs");\n'
                        '        Check(!src.Contains("Forbidden"));\n'
                        "    }\n}\n",
                        encoding="utf-8",
                    )
                registry = runtime / "PhaseValidationRegistry.cs"
                survivor = '    Ci("--phase-fixture", "fixture", FixtureValidation.Validate, evidence: ValidationEvidence.Behavior),\n'
                target_entry = '    Ci("--phase-direct", "direct", DirectReaderValidation.Validate, evidence: ValidationEvidence.Behavior),\n'
                registry.write_text(survivor + target_entry, encoding="utf-8")
                project = runtime / "FoxgloveSdk.Tests.csproj"
                keep_compile = '    <Compile Include="OtherValidation.cs" />\n'
                target_compile = '    <Compile Include="DirectReaderValidation.cs" />\n'
                project.write_text(
                    "<Project><ItemGroup>\n" + keep_compile + target_compile + "</ItemGroup></Project>\n",
                    encoding="utf-8",
                )
                test_file = "Packages/fixture/Tests/Unit/DirectReplacementTests.cs"
                test_source = "public sealed class DirectReplacementTests {}\n"
                (root / test_file).parent.mkdir(parents=True, exist_ok=True)
                (root / test_file).write_text(test_source, encoding="utf-8")
                test_sha = hashlib.sha256(test_source.encode()).hexdigest()

                base_rows = inventory(root)
                entries = []
                if case != "zero_row_behavior_no_approval":
                    tokens = _ratchet_change_tokens(base_rows)
                    semantics = _ratchet_assertion_semantics(base_rows)
                    key_a = (target_path.lower(), "--phase-direct", "A")
                    entries.append({
                        "file": target_path, "validation_flag": "--phase-direct", "class": "A",
                        "base_signature": _ratchet_key_signature(tokens[key_a], semantics[key_a]),
                        "head_signature": _ratchet_key_signature(None, None),
                        "reason": "Replace Class A check with Roslyn negative contract test.",
                        "replacement": "DirectReplacementTests",
                        "behavior_tests": [{"file": test_file, "test": "DirectReplacementTests.CheckA",
                                            "lane": "sdk-xunit", "sha256": test_sha}],
                    })
                (root / RATCHET_REPLACEMENTS_PATH).write_text(json.dumps({
                    "replacements": entries,
                    "required_behavior_runs": {"sdk-xunit": ["DirectReplacementTests.CheckA"]},
                }), encoding="utf-8")
                subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
                subprocess.run(["git", "-C", str(root), "commit", "-qm", "seed-direct-reader"], check=True)

                (root / target_path).unlink()
                if case == "registry_extra_edit":
                    registry.write_text(survivor.replace('"fixture"', '"tampered"'), encoding="utf-8")
                else:
                    registry.write_text(survivor, encoding="utf-8")
                if case == "missing_csproj_removal":
                    project.write_text(
                        "<Project><ItemGroup>\n" + keep_compile + target_compile + "</ItemGroup></Project>\n",
                        encoding="utf-8",
                    )
                else:
                    project.write_text(
                        "<Project><ItemGroup>\n" + keep_compile + "</ItemGroup></Project>\n",
                        encoding="utf-8",
                    )
                subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
                subprocess.run(["git", "-C", str(root), "commit", "-qm", "retire-direct-reader"], check=True)
                output = io.StringIO()
                with contextlib.redirect_stdout(output):
                    code = main(["--root", str(root), "--base-ref", "HEAD^", "--output", str(root / "inventory")])
                text = output.getvalue()
                if case == "exact":
                    self.assertEqual(0, code, text)
                    self.assertIn("SOURCE_TEXT_RATCHET_BEHAVIOR_RETIREMENT_VERIFIED", text)
                else:
                    self.assertEqual(1, code, text)
                    self.assertIn("SOURCE_TEXT_RATCHET_RETIREMENT_INVALID", text)
                    self.assertNotIn("SOURCE_TEXT_RATCHET_BEHAVIOR_RETIREMENT_VERIFIED", text)

    def test_git_rename_cannot_bypass_retirement_gate(self):
        """Reject every unapproved runtime rename/move and accept only exact trusted-base RENAME approvals."""
        from Scripts.validation.source_text_inventory import inventory
        from Scripts.validation.source_text_inventory_ratchet_helpers import (
            _ratchet_assertion_semantics, _ratchet_change_tokens, _ratchet_key_signature,
            RATCHET_REPLACEMENTS_PATH,
        )

        cases = (
            "move_to_docs_drop_reg_zero_row", "rename_in_runtime_drop_reg_zero_row", "move_approved_class_a_tamper_reg",
            "unapproved_top_level_rename", "unapproved_decomposed_rename", "approved_rename_registry_drift",
            "approved_rename_project_drift", "approved_rename_blob_drift", "approved_top_level_rename",
            "approved_decomposed_rename",
        )
        for case in cases:
            with self.subTest(case=case), tempfile.TemporaryDirectory() as directory:
                root = self._git_fixture(directory)
                runtime = root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime"
                is_decomposed = "decomposed" in case
                target_path = (
                    "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/DirectReaderValidation/Validate.cs"
                    if is_decomposed else "Packages/dev.unity2foxglove.sdk/Tests/Runtime/DirectReaderValidation.cs"
                )
                new_path = (
                    "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/DirectReaderValidation/RunBehavior.cs"
                    if is_decomposed else "Packages/dev.unity2foxglove.sdk/Tests/Runtime/DirectReaderRenamed.cs"
                )
                (root / target_path).parent.mkdir(parents=True, exist_ok=True)
                source_text = (
                    'public static class DirectReaderValidation { public static void Validate() { var src = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs"); Check(!src.Contains("Forbidden")); } }\n'
                    if case == "move_approved_class_a_tamper_reg"
                    else "public static partial class DirectReaderValidation { public static void Validate() { Check(2 + 2 == 4); } }\n"
                )
                (root / target_path).write_text(source_text, encoding="utf-8")
                registry = runtime / "PhaseValidationRegistry.cs"
                survivor = '    Ci("--phase-fixture", "fixture", FixtureValidation.Validate, evidence: ValidationEvidence.Behavior),\n'
                target_entry = '    Ci("--phase-direct", "direct", DirectReaderValidation.Validate, evidence: ValidationEvidence.Behavior),\n'
                base_reg_text = survivor + target_entry
                registry.write_text(base_reg_text, encoding="utf-8")
                project = runtime / "FoxgloveSdk.Tests.csproj"
                keep_compile = '    <Compile Include="OtherValidation.cs" />\n'
                base_compile = '    <Compile Include="Decomposed/**/*.cs" />\n' if is_decomposed else '    <Compile Include="DirectReaderValidation.cs" />\n'
                base_proj_text = f"<Project><ItemGroup>\n{keep_compile}{base_compile}</ItemGroup></Project>\n"
                project.write_text(base_proj_text, encoding="utf-8")
                test_file = "Packages/fixture/Tests/Unit/DirectReplacementTests.cs"
                test_source = "public sealed class DirectReplacementTests {}\n"
                (root / test_file).parent.mkdir(parents=True, exist_ok=True)
                (root / test_file).write_text(test_source, encoding="utf-8")
                test_sha = hashlib.sha256(test_source.encode()).hexdigest()

                def sha256_lf(text: str) -> str:
                    """Return LF-normalized SHA-256 hex digest for fixture text."""
                    return hashlib.sha256(text.replace("\r\n", "\n").encode("utf-8")).hexdigest()

                def git_blob_bytes(text: str) -> str:
                    """Return the Git blob SHA-1 for text content."""
                    return subprocess.check_output(["git", "-C", str(root), "hash-object", "--stdin"], input=text.encode("utf-8")).decode("ascii").strip()

                head_reg_text = base_reg_text
                head_proj_text = base_proj_text if is_decomposed else f'<Project><ItemGroup>\n{keep_compile}    <Compile Include="DirectReaderRenamed.cs" />\n</ItemGroup></Project>\n'
                entries = []
                if case == "move_approved_class_a_tamper_reg":
                    base_rows = inventory(root)
                    tokens, semantics = _ratchet_change_tokens(base_rows), _ratchet_assertion_semantics(base_rows)
                    key_a = (target_path.lower(), "--phase-direct", "A")
                    entries.append({
                        "file": target_path, "validation_flag": "--phase-direct", "class": "A",
                        "base_signature": _ratchet_key_signature(tokens[key_a], semantics[key_a]),
                        "head_signature": _ratchet_key_signature(None, None),
                        "reason": "Replace Class A check with Roslyn negative contract test.",
                        "replacement": "DirectReplacementTests",
                        "behavior_tests": [{"file": test_file, "test": "DirectReplacementTests.CheckA", "lane": "sdk-xunit", "sha256": test_sha}],
                    })
                elif case.startswith("approved_"):
                    entries.append({
                        "file": target_path, "validation_flag": "--phase-direct", "class": "RENAME",
                        "base_signature": git_blob_bytes(source_text), "head_signature": git_blob_bytes(source_text),
                        "reason": "Explicit reviewed rename of zero-row runtime validation file.", "replacement": new_path,
                        "rename_evidence": {
                            "registry_before_sha256": sha256_lf(base_reg_text), "registry_after_sha256": sha256_lf(head_reg_text),
                            "project_before_sha256": sha256_lf(base_proj_text), "project_after_sha256": sha256_lf(head_proj_text),
                        },
                    })
                (root / RATCHET_REPLACEMENTS_PATH).write_text(json.dumps({
                    "replacements": entries,
                    "required_behavior_runs": {"sdk-xunit": ["DirectReplacementTests.CheckA"]},
                }), encoding="utf-8")
                subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
                subprocess.run(["git", "-C", str(root), "commit", "-qm", "seed-rename-case"], check=True)

                if case in {"move_to_docs_drop_reg_zero_row", "move_approved_class_a_tamper_reg"}:
                    dest = root / "Docs/Archive/DirectReaderValidation.cs"
                    dest.parent.mkdir(parents=True, exist_ok=True)
                    dest.write_text(source_text, encoding="utf-8")
                    (root / target_path).unlink()
                    registry.write_text(
                        survivor.replace('"fixture"', '"tampered"') if case == "move_approved_class_a_tamper_reg" else survivor,
                        encoding="utf-8",
                    )
                    project.write_text(f"<Project><ItemGroup>\n{keep_compile}</ItemGroup></Project>\n", encoding="utf-8")
                elif case == "rename_in_runtime_drop_reg_zero_row":
                    (root / new_path).write_text(source_text, encoding="utf-8")
                    (root / target_path).unlink()
                    registry.write_text(survivor, encoding="utf-8")
                    project.write_text(f"<Project><ItemGroup>\n{keep_compile}</ItemGroup></Project>\n", encoding="utf-8")
                else:
                    actual_src = source_text + "// drift\n" if case == "approved_rename_blob_drift" else source_text
                    actual_reg = (
                        head_reg_text.replace('Ci("--phase-direct"', 'Local("--phase-direct"')
                        if case == "approved_rename_registry_drift" else head_reg_text
                    )
                    actual_proj = (
                        head_proj_text.replace('DirectReaderRenamed.cs"', 'DirectReaderRenamed.cs" Condition="false"')
                        if case == "approved_rename_project_drift" else head_proj_text
                    )
                    (root / new_path).write_text(actual_src, encoding="utf-8")
                    (root / target_path).unlink()
                    registry.write_text(actual_reg, encoding="utf-8")
                    project.write_text(actual_proj, encoding="utf-8")

                subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
                subprocess.run(["git", "-C", str(root), "commit", "-qm", "apply-rename-case"], check=True)
                output = io.StringIO()
                with contextlib.redirect_stdout(output):
                    code = main(["--root", str(root), "--base-ref", "HEAD^", "--output", str(root / "inventory")])
                text = output.getvalue()
                if case in {"approved_top_level_rename", "approved_decomposed_rename"}:
                    self.assertEqual(0, code, text)
                    self.assertIn("SOURCE_TEXT_RATCHET_RENAME_VERIFIED", text)
                else:
                    self.assertEqual(1, code, text)
                    self.assertIn("SOURCE_TEXT_RATCHET_RETIREMENT_INVALID", text)

    def test_standalone_zero_row_helper_deletion_requires_empty_flag_retire_approval(self):
        """Allow deleting an obsolete zero-row Decomposed helper with empty-flag RETIRE while blocking registered entrypoints."""
        from Scripts.validation.source_text_inventory import inventory
        from Scripts.validation.source_text_inventory_ratchet_helpers import (
            _ratchet_harness_signature, RATCHET_REPLACEMENTS_PATH,
        )

        cases = (
            "approved_helper_cleanup",
            "approved_reader_helper_with_harness",
            "helper_cleanup_with_registry_drift",
            "unapproved_helper_cleanup",
            "forged_empty_flag_on_registered",
        )
        for case in cases:
            with self.subTest(case=case), tempfile.TemporaryDirectory() as directory:
                root = self._git_fixture(directory)
                runtime = root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime"
                main_path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/MainActiveValidation.cs"
                helper_path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/MainActiveValidation/ObsoleteHelper.cs"
                zero_reg_path = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/RegisteredZeroValidation.cs"
                (root / main_path).write_text(
                    "public static partial class MainActiveValidation {\n"
                    "    public static void Validate() {\n"
                    '        var src = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs");\n'
                    '        Check(!src.Contains("Forbidden"));\n'
                    "    }\n}\n",
                    encoding="utf-8",
                )
                (root / helper_path).parent.mkdir(parents=True, exist_ok=True)
                if case == "approved_reader_helper_with_harness":
                    helper_source = (
                        "public static partial class MainActiveValidation {\n"
                        "    internal static string ReadUnusedHelper(string p) => ReadRequiredRepoText(p);\n"
                        "}\n"
                    )
                else:
                    helper_source = (
                        "internal static class ObsoleteHelper {\n"
                        "    internal static int ObsoleteCount() => 0;\n"
                        "}\n"
                    )
                (root / helper_path).write_text(helper_source, encoding="utf-8")
                (root / zero_reg_path).write_text(
                    "public static class RegisteredZeroValidation {\n"
                    "    public static void Validate() { Check(1 == 1); }\n"
                    "}\n",
                    encoding="utf-8",
                )
                registry = runtime / "PhaseValidationRegistry.cs"
                registry_text = (
                    '    Ci("--phase-fixture", "fixture", FixtureValidation.Validate, evidence: ValidationEvidence.Behavior),\n'
                    '    Ci("--phase-main", "main", MainActiveValidation.Validate, evidence: ValidationEvidence.Behavior),\n'
                    '    Ci("--phase-reg-zero", "reg zero", RegisteredZeroValidation.Validate, evidence: ValidationEvidence.Behavior),\n'
                )
                registry.write_text(registry_text, encoding="utf-8")
                project = runtime / "FoxgloveSdk.Tests.csproj"
                project_text = (
                    "<Project><ItemGroup>\n"
                    '    <Compile Include="MainActiveValidation.cs" />\n'
                    '    <Compile Include="RegisteredZeroValidation.cs" />\n'
                    '    <Compile Include="Decomposed/**/*.cs" />\n'
                    "</ItemGroup></Project>\n"
                )
                project.write_text(project_text, encoding="utf-8")
                test_file = "Packages/fixture/Tests/Unit/HelperCleanupContractTests.cs"
                test_source = "public sealed class HelperCleanupContractTests {}\n"
                (root / test_file).parent.mkdir(parents=True, exist_ok=True)
                (root / test_file).write_text(test_source, encoding="utf-8")
                test_sha = hashlib.sha256(test_source.encode()).hexdigest()

                def git_blob(rel_path: str) -> str:
                    """Return the Git blob SHA-1 hash for a relative file path in the fixture repo."""
                    return subprocess.check_output(
                        ["git", "-C", str(root), "hash-object", rel_path], text=True
                    ).strip()

                entries = []
                if case in {"approved_helper_cleanup", "approved_reader_helper_with_harness", "helper_cleanup_with_registry_drift"}:
                    entries.append({
                        "file": helper_path, "validation_flag": "", "class": "RETIRE",
                        "base_signature": git_blob(helper_path),
                        "head_signature": "0" * 40,
                        "reason": "Remove obsolete zero-row Decomposed helper while keeping MainActiveValidation intact.",
                        "replacement": "HelperCleanupContractTests",
                        "behavior_tests": [{"file": test_file, "test": "HelperCleanupContractTests.Guard",
                                            "lane": "sdk-xunit", "sha256": test_sha}],
                    })
                if case == "approved_reader_helper_with_harness":
                    base_rows = inventory(root)
                    (root / helper_path).unlink()
                    head_rows = inventory(root)
                    (root / helper_path).write_text(helper_source, encoding="utf-8")
                    hkey = (main_path.lower(), "--phase-main")
                    entries.append({
                        "file": main_path, "validation_flag": "--phase-main", "class": "HARNESS",
                        "base_signature": _ratchet_harness_signature(base_rows, hkey),
                        "head_signature": _ratchet_harness_signature(head_rows, hkey),
                        "reason": "Deleting the obsolete partial reader helper updates MainActiveValidation harness signature.",
                        "replacement": "HelperCleanupContractTests",
                    })
                elif case == "forged_empty_flag_on_registered":
                    entries.append({
                        "file": zero_reg_path, "validation_flag": "", "class": "RETIRE",
                        "base_signature": git_blob(zero_reg_path),
                        "head_signature": "0" * 40,
                        "reason": "Attempt to delete a registered validation using empty-flag helper retirement.",
                        "replacement": "HelperCleanupContractTests",
                        "behavior_tests": [{"file": test_file, "test": "HelperCleanupContractTests.Guard",
                                            "lane": "sdk-xunit", "sha256": test_sha}],
                    })
                (root / RATCHET_REPLACEMENTS_PATH).write_text(json.dumps({
                    "replacements": entries,
                    "required_behavior_runs": {"sdk-xunit": ["HelperCleanupContractTests.Guard"]},
                }), encoding="utf-8")
                subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
                subprocess.run(["git", "-C", str(root), "commit", "-qm", "seed-helper-cleanup"], check=True)

                if case == "forged_empty_flag_on_registered":
                    (root / zero_reg_path).unlink()
                    project.write_text(
                        project_text.replace('    <Compile Include="RegisteredZeroValidation.cs" />\n', ""),
                        encoding="utf-8",
                    )
                elif case == "helper_cleanup_with_registry_drift":
                    (root / helper_path).unlink()
                    registry.write_text(
                        registry_text.replace('Ci("--phase-main"', 'Local("--phase-main"'),
                        encoding="utf-8",
                    )
                else:
                    (root / helper_path).unlink()
                subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
                subprocess.run(["git", "-C", str(root), "commit", "-qm", "apply-helper-cleanup"], check=True)
                output = io.StringIO()
                with contextlib.redirect_stdout(output):
                    code = main(["--root", str(root), "--base-ref", "HEAD^", "--output", str(root / "inventory")])
                text = output.getvalue()
                if case in {"approved_helper_cleanup", "approved_reader_helper_with_harness"}:
                    self.assertEqual(0, code, text)
                    self.assertIn("SOURCE_TEXT_RATCHET_HELPER_RETIREMENT_VERIFIED", text)
                else:
                    self.assertEqual(1, code, text)
                    self.assertIn("SOURCE_TEXT_RATCHET_RETIREMENT_INVALID", text)

"""Exercise structural validation retirement through the trusted inventory gate."""

import contextlib
import io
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

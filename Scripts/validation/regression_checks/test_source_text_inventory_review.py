"""Exercise source inventory review regressions through real Git fixture gates."""

from __future__ import annotations

import subprocess
import sys
import tempfile
import unittest
import json
import hashlib
from pathlib import Path

from .test_source_text_inventory_semantics import _FixtureSupport


class SourceTextInventoryReviewTests(_FixtureSupport, unittest.TestCase):
    """Keep helper arguments and branch exits bound to existing inventory rows."""

    def test_registered_behavior_must_execute_in_its_own_ci_report(self):
        """A missing result, skipped case or same-named method in another class cannot pass."""
        from Scripts.validation import source_text_inventory_behavior as behavior

        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            catalog = root / behavior.REPLACEMENTS
            catalog.parent.mkdir(parents=True)
            report = root / "results.xml"
            method = "Demo.ProductTests.ConstructsProduct"
            trx = ('<TestRun xmlns="urn:trx"><TestDefinitions><UnitTest id="1">'
                   '<TestMethod className="Demo.ProductTests" name="ConstructsProduct"/>'
                   '</UnitTest><UnitTest id="2"><TestMethod className="Other.ProductTests" '
                   'name="ConstructsProduct"/></UnitTest></TestDefinitions><Results>{}</Results></TestRun>')
            nunit = '<test-run><test-suite>{}</test-suite></test-run>'
            for lane, template, row, other, outcome in [
                ("sdk-xunit", trx, '<UnitTestResult testId="1" outcome="{}"/>',
                 '<UnitTestResult testId="2" outcome="Passed"/>', "NotExecuted"),
                ("bridge-xunit", trx, '<UnitTestResult testId="1" outcome="{}"/>',
                 '<UnitTestResult testId="2" outcome="Passed"/>', "NotExecuted"),
                ("unity-editmode", nunit, '<test-case classname="Demo.ProductTests" methodname="ConstructsProduct" result="{}"/>',
                 '<test-case classname="Other.ProductTests" methodname="ConstructsProduct" result="Passed"/>', "Skipped"),
            ]:
                catalog.write_text(json.dumps({"replacements": [], "required_behavior_runs": {lane: [method]}}))
                command = [sys.executable, "-I", "-B", str(Path(behavior.__file__)), lane, str(report), "--root", str(root)]
                for rows, expected in [(row.format("Passed"), 0), (other, 1), ("", 1),
                                       (row.format("Passed") + row.format(outcome), 1), (row.format("Failed"), 1)]:
                    with self.subTest(lane=lane, rows=rows):
                        report.write_text(template.format(rows))
                        run = subprocess.run(command, capture_output=True, text=True)
                        self.assertEqual(expected, run.returncode, run.stdout + run.stderr)
                        if expected:
                            self.assertIn(method, run.stdout)
                report.unlink()
                self.assertEqual(1, subprocess.run(command, capture_output=True).returncode)

    def test_dotnet_workflow_verifies_bridge_xunit_behavior_report(self):
        """Linux xUnit workflow must verify bridge-xunit registrations against the ROS2 Bridge TRX."""
        root = Path(__file__).resolve().parents[3]
        workflow = (root / ".github" / "workflows" / "dotnet-tests.yml").read_text(encoding="utf-8")
        run_step = (
            "dotnet test --no-restore Packages/dev.unity2foxglove.ros2bridge/Tests/Unit/"
            "Unity2Foxglove.Ros2Bridge.UnitTests.csproj --logger \"trx;LogFileName=unit-tests-ros2bridge.trx\" "
            "--results-directory build/TestResults/Ros2Bridge"
        )
        verify_step = (
            "python3 -I -B Scripts/validation/source_text_inventory_behavior.py "
            "bridge-xunit build/TestResults/Ros2Bridge/unit-tests-ros2bridge.trx"
        )
        run_index = workflow.find(run_step)
        verify_index = workflow.find(verify_step)
        self.assertGreaterEqual(run_index, 0, "Missing ROS2 Bridge xUnit TRX step in dotnet-tests.yml")
        self.assertGreater(verify_index, run_index, "Missing bridge-xunit verification step after ROS2 Bridge xUnit run")
        self.assertIn("name: ros2bridge-unit-test-results", workflow)
        self.assertIn("path: build/TestResults/Ros2Bridge", workflow)

    def test_registered_runs_survive_cleanup_of_the_last_migration_approval(self):
        """Cleaning up the historical approval must preserve the independently registered run."""
        from Scripts.validation.source_text_inventory_behavior import REPLACEMENTS

        with tempfile.TemporaryDirectory() as directory:
            root = self._git_fixture(directory)
            catalog = root / REPLACEMENTS
            name = "ProductTests.ConstructsProduct"
            runs = {"sdk-xunit": [name]}
            approval = {"file": "Packages/fixture/Tests/Runtime/FixtureValidation.cs",
                        "class": "C", "validation_flag": "--phase-fixture",
                        "base_signature": "1" * 64, "head_signature": "2" * 64,
                        "reason": "The reviewed behavior test exercises the product.",
                        "replacement": name, "behavior_tests": [{"file": "Tests/ProductTests.cs",
                            "lane": "sdk-xunit", "test": name, "sha256": "3" * 64}]}
            catalog.write_text(json.dumps({"replacements": [approval], "required_behavior_runs": runs}))
            subprocess.run(["git", "-C", str(root), "add", str(catalog)], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "shipped migration"], check=True)
            catalog.write_text(json.dumps({"replacements": [], "required_behavior_runs": runs}))
            code, output = self._run_fixture_gate(root)
            self.assertEqual(0, code, output)
            subprocess.run(["git", "-C", str(root), "commit", "-qam", "clean historical approval"], check=True)
            catalog.write_text(json.dumps({"replacements": []}))
            code, output = self._run_fixture_gate(root)
            self.assertEqual(1, code, output)
            self.assertIn(f"missing registered behavior test in sdk-xunit: {name}", output)

    def test_behavior_migration_requires_the_trusted_transition_and_reviewed_test(self):
        """Permit a Class C retirement only for the exact reviewed replacement."""
        from Scripts.validation.source_text_inventory import inventory
        from Scripts.validation.source_text_inventory_ratchet_helpers import (
            _ratchet_assertion_semantics, _ratchet_change_tokens, _ratchet_key_signature,
            RATCHET_REPLACEMENTS_PATH,
        )

        with tempfile.TemporaryDirectory() as directory:
            root = self._git_fixture(directory)
            fixture = "Packages/fixture/Tests/Runtime/FixtureValidation.cs"
            path = root / fixture
            before = path.read_text(encoding="utf-8")
            after = before.replace('        Check(source.Contains("Product"));\n', "")
            test_file = "Unity2Foxglove/Assets/Tests/EditMode/ProductTests.cs"
            test = root / test_file
            test.parent.mkdir(parents=True)
            test_source = (
                "using NUnit.Framework;\npublic class ProductTests {\n"
                "    [Test] public void ConstructsProduct() { Assert.IsNotNull(new Product()); }\n}\n"
            )
            key = (fixture.lower(), "--phase-fixture", "C")
            rows = inventory(root)
            approval = {
                "file": fixture, "validation_flag": key[1], "class": "C",
                "base_signature": _ratchet_key_signature(
                    _ratchet_change_tokens(rows)[key], _ratchet_assertion_semantics(rows)[key]),
                "head_signature": _ratchet_key_signature(None, None),
                "reason": "The reviewed EditMode test constructs the actual product.",
                "replacement": "Construct the product through its public constructor.",
                "behavior_tests": [{
                    "file": test_file, "test": "ProductTests.ConstructsProduct", "lane": "unity-editmode",
                    "sha256": hashlib.sha256(test_source.encode()).hexdigest(),
                }],
            }
            approvals = root / RATCHET_REPLACEMENTS_PATH
            approvals.write_text(json.dumps({"replacements": [approval]}), encoding="utf-8")
            path.write_text(after, encoding="utf-8")
            test.write_bytes(test_source.replace("\n", "\r\n").encode())
            code, output = self._run_fixture_gate(root)
            self.assertEqual(1, code, output)
            self.assertIn("CLASS_C_DECREASE", output)

            subprocess.run(["git", "-C", str(root), "add", str(approvals)], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "approve migration"], check=True)
            path.write_text(before, encoding="utf-8")
            self.assertEqual(0, self._run_fixture_gate(root)[0])
            path.write_text(after, encoding="utf-8")
            code, output = self._run_fixture_gate(root)
            self.assertEqual(1, code, output)
            self.assertIn("ProductTests.ConstructsProduct", output)
            required = {"unity-editmode": ["ProductTests.ConstructsProduct"]}
            approvals.write_text(json.dumps({"replacements": [approval], "required_behavior_runs": required}))
            code, output = self._run_fixture_gate(root)
            self.assertEqual(0, code, output)
            self.assertIn("BEHAVIOR_MIGRATION_APPROVED", output)

            test.write_text(test_source.replace("Assert.IsNotNull(new Product());", ""), encoding="utf-8")
            code, output = self._run_fixture_gate(root)
            self.assertEqual(1, code, output)
            self.assertIn("CLASS_C_DECREASE", output)
            test.unlink()
            code, output = self._run_fixture_gate(root)
            self.assertEqual(1, code, output)
            self.assertIn("CLASS_C_DECREASE", output)

            test.write_bytes(test_source.replace("\n", "\r\n").encode())
            for field in ("base_signature", "head_signature"):
                with self.subTest(field=field):
                    stale = dict(approval, **{field: "0" * 64})
                    approvals.write_text(json.dumps({"replacements": [stale], "required_behavior_runs": required}), encoding="utf-8")
                    subprocess.run(["git", "-C", str(root), "add", str(approvals)], check=True)
                    subprocess.run(["git", "-C", str(root), "commit", "-qm", "stale signature"], check=True)
                    code, output = self._run_fixture_gate(root)
                    self.assertEqual(1, code, output)
                    self.assertIn("CLASS_C_DECREASE", output)

            approvals.write_text(json.dumps({"replacements": [approval], "required_behavior_runs": required}))
            subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "ship behavior migration"], check=True)
            test.write_text(test_source.replace("IsNotNull(new Product())", "IsInstanceOf<Product>(new Product())"))
            self.assertEqual(0, self._run_fixture_gate(root)[0])
            for payload in ({"replacements": []}, {"replacements": [approval],
                            "required_behavior_runs": {"unity-playmode": ["ProductTests.ConstructsProduct"]}}):
                approvals.write_text(json.dumps(payload))
                code, output = self._run_fixture_gate(root)
                self.assertEqual(1, code, output)
                self.assertIn("ProductTests.ConstructsProduct", output)

    def test_behavior_migration_keeps_the_surviving_assertion_pinned(self):
        """A partial retirement must retain the reviewed content of the surviving row."""
        from Scripts.validation.source_text_inventory import inventory
        from Scripts.validation.source_text_inventory_ratchet_helpers import (
            _ratchet_assertion_semantics, _ratchet_change_tokens, _ratchet_harness_signature, _ratchet_key_signature,
            RATCHET_REPLACEMENTS_PATH,
        )

        with tempfile.TemporaryDirectory() as directory:
            root = self._git_fixture(directory)
            fixture = "Packages/fixture/Tests/Runtime/FixtureValidation.cs"
            path = root / fixture
            after = path.read_text(encoding="utf-8")
            row = '        Check(source.Contains("Product"));'
            before = after.replace(row, row + "\n" + row.replace("Product", "sealed"))
            key = (fixture.lower(), "--phase-fixture", "C")

            def signatures(source):
                """Compute the independent assertion and harness signatures."""
                path.write_text(source, encoding="utf-8")
                rows = inventory(root)
                assertion = _ratchet_key_signature(
                    _ratchet_change_tokens(rows)[key], _ratchet_assertion_semantics(rows)[key])
                return assertion, _ratchet_harness_signature(rows, key[:2])

            target = "Unity2Foxglove/Assets/Tests/EditMode/ProductTests.cs"
            (root / target).parent.mkdir(parents=True)
            evidence = b"class ProductTests { [NUnit.Framework.Test] public void Sealed() { NUnit.Framework.Assert.IsTrue(typeof(Product).IsSealed); } }"
            (root / target).write_bytes(evidence)
            base_assertion, base_harness = signatures(before)
            head_assertion, head_harness = signatures(after)
            approval = {
                "file": fixture, "validation_flag": key[1], "class": "C",
                "base_signature": base_assertion, "head_signature": head_assertion,
                "reason": "The EditMode test queries the compiled product type.",
                "replacement": "ProductTests.Sealed",
                "behavior_tests": [{"file": target, "test": "ProductTests.Sealed", "lane": "unity-editmode",
                                    "sha256": hashlib.sha256(evidence).hexdigest()}],
            }
            path.write_text(before, encoding="utf-8")
            harness = {
                "file": fixture, "validation_flag": key[1], "class": "HARNESS",
                "base_signature": base_harness, "head_signature": head_harness,
                "reason": "Removing the second assertion changes this validation harness.",
                "replacement": "FixtureValidation.Validate",
            }
            (root / RATCHET_REPLACEMENTS_PATH).write_text(
                json.dumps({"replacements": [approval, harness], "required_behavior_runs": {
                    "unity-editmode": ["ProductTests.Sealed"]}}), encoding="utf-8")
            subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "approve partial retirement"], check=True)
            path.write_text(after, encoding="utf-8")
            code, output = self._run_fixture_gate(root)
            self.assertEqual(0, code, output)
            self.assertIn("BEHAVIOR_MIGRATION_APPROVED", output)
            path.write_text(after.replace(row, row.replace("Product", "Other")), encoding="utf-8")
            code, output = self._run_fixture_gate(root)
            self.assertEqual(1, code, output)
            self.assertIn("CLASS_C_DECREASE", output)

    def _harness_replacement_fixture(self, directory, head_signature=None):
        """Create a fixture with one exact trusted harness transition."""
        from Scripts.validation.source_text_inventory import inventory
        from Scripts.validation.source_text_inventory_ratchet_helpers import (
            _ratchet_harness_signature,
        )

        root = self._git_fixture(
            directory,
            validation_text=(
                "public static class FixtureValidation {\n"
                "    private static void Other() { Check(true); }\n"
                "    public static void Validate() {\n"
                '        var source = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs");\n'
                '        Check(source.Contains("Product"));\n'
                "    }\n}\n"
            ),
        )
        validation = root / "Packages/fixture/Tests/Runtime/FixtureValidation.cs"
        original = validation.read_text(encoding="utf-8")
        key = ("packages/fixture/tests/runtime/fixturevalidation.cs", "--phase-fixture")
        base_signature = _ratchet_harness_signature(inventory(root), key)
        validation.write_text(
            original.replace(
                "Check(true);",
                "Check(false);",
            ),
            encoding="utf-8",
        )
        approved_head = head_signature or _ratchet_harness_signature(inventory(root), key)
        validation.write_text(original, encoding="utf-8")
        replacements = root / "Scripts/validation/source_text_ratchet_replacements.json"
        replacements.write_text(
            json.dumps({"replacements": [{
                "file": "Packages/fixture/Tests/Runtime/FixtureValidation.cs",
                "validation_flag": "--phase-fixture",
                "class": "HARNESS",
                "base_signature": base_signature,
                "head_signature": approved_head,
                "reason": "Approve the exact reviewed harness transition for this validation consumer.",
                "replacement": "harness-transition",
            }]}) + "\n",
            encoding="utf-8",
        )
        subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
        subprocess.run(["git", "-C", str(root), "commit", "-qm", "trusted-harness-replacement"], check=True)
        validation.write_text(
            original.replace(
                "Check(true);",
                "Check(false);",
            ),
            encoding="utf-8",
        )
        return root

    def test_exact_harness_replacement_passes(self):
        """Allow one exact trusted harness transition without a helper change."""
        with tempfile.TemporaryDirectory() as directory:
            root = self._harness_replacement_fixture(directory)
            code, output = self._run_fixture_gate(root)
            self.assertEqual(0, code, output)
            self.assertIn("SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_APPROVED", output)

    def test_harness_replacement_signature_mismatch_fails(self):
        """Reject a harness approval with a different trusted head signature."""
        with tempfile.TemporaryDirectory() as directory:
            root = self._harness_replacement_fixture(directory, head_signature="0" * 64)
            code, output = self._run_fixture_gate(root)
            self.assertEqual(1, code, output)
            self.assertIn("SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_MISMATCH", output)
            self.assertIn("SOURCE_TEXT_RATCHET_HARNESS_CHANGED", output)

    def test_harness_replacement_rejects_extra_changed_source_path(self):
        """Reject an exact harness approval when another C# source path changes."""
        with tempfile.TemporaryDirectory() as directory:
            root = self._harness_replacement_fixture(directory)
            validation = root / "Packages/fixture/Tests/Runtime/FixtureValidation.cs"
            validation.write_text(
                validation.read_text(encoding="utf-8").replace(
                    "Check(false);",
                    "Check(true);",
                ),
                encoding="utf-8",
            )
            external = root / "Packages/fixture/Tests/Runtime/External.cs"
            external.write_text(
                "public static class External {\n"
                "    public static string Normalize(string source) => source.Trim();\n"
                "}\n",
                encoding="utf-8",
            )
            subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "trusted-external"], check=True)
            validation.write_text(
                validation.read_text(encoding="utf-8").replace(
                    "Check(true);",
                    "Check(false);",
                ),
                encoding="utf-8",
            )
            external.write_text(
                "public static class External {\n"
                '    public static string Normalize(string source) => "Other";\n'
                "}\n",
                encoding="utf-8",
            )
            code, output = self._run_fixture_gate(root)
            self.assertEqual(1, code, output)
            self.assertNotIn("SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_APPROVED", output)
            self.assertIn("SOURCE_TEXT_RATCHET_HARNESS_SCOPE_CHANGED", output)

    def _approval_fixture(self, directory, validations, approved, mismatch=()):
        """Create trusted exact approvals for base-to-head edits across several validation files."""
        from Scripts.validation.source_text_inventory import inventory
        from Scripts.validation.source_text_inventory_ratchet_helpers import (
            _ratchet_assertion_semantics,
            _ratchet_change_tokens,
            _ratchet_harness_signature,
            _ratchet_key_signature,
        )

        root = self._git_fixture(directory)
        runtime = root / "Packages/fixture/Tests/Runtime"
        registry = root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs"
        registry.write_text(
            "".join(
                f'Ci("{flag}", "fixture", {name}.Validate, evidence: ValidationEvidence.Behavior),\n'
                for name, (flag, _, _) in validations.items()
            ),
            encoding="utf-8",
        )

        def write(index):
            """Write the base (1) or head (2) text of every fixture validation."""
            for name, texts in validations.items():
                (runtime / f"{name}.cs").write_text(texts[index], encoding="utf-8")

        def signature(rows, name, row_class):
            """Return the ratchet signature one approval entry pins."""
            key = (f"packages/fixture/tests/runtime/{name.lower()}.cs", validations[name][0])
            if row_class == "HARNESS":
                return _ratchet_harness_signature(rows, key)
            key = (*key, row_class)
            return _ratchet_key_signature(
                _ratchet_change_tokens(rows).get(key), _ratchet_assertion_semantics(rows).get(key)
            )

        write(1)
        base_rows = inventory(root)
        write(2)
        head_rows = inventory(root)
        write(1)
        entries = [
            {
                "file": f"Packages/fixture/Tests/Runtime/{name}.cs",
                "validation_flag": validations[name][0],
                "class": row_class,
                "base_signature": signature(base_rows, name, row_class),
                "head_signature": "0" * 64 if (name, row_class) in mismatch else signature(head_rows, name, row_class),
                "reason": "Approve the exact reviewed transition for this validation consumer.",
                "replacement": f"{name}-{row_class}",
            }
            for name, row_class in approved
        ]
        (root / "Scripts/validation/source_text_ratchet_replacements.json").write_text(
            json.dumps({"replacements": entries}) + "\n", encoding="utf-8"
        )
        subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
        subprocess.run(["git", "-C", str(root), "commit", "-qm", "trusted-approvals"], check=True)
        write(2)
        return root

    @staticmethod
    def _validation(name, base_check, head_check):
        """Return one flag plus base and head texts for a source-reading validation."""
        def text(check):
            """Return one validation whose helper runs the given check."""
            return (
                f"public static class {name} {{\n"
                "    public static void Validate() { Run(); }\n"
                "    private static void Run() {\n"
                '        var source = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs");\n'
                f"        {check}\n"
                "    }\n}\n"
            )
        return f"--phase-{name.lower()}", text(base_check), text(head_check)

    def test_harness_replacement_allows_changed_product_source_outside_tests(self):
        """Allow an exact harness approval when only product code outside Tests also changes."""
        with tempfile.TemporaryDirectory() as directory:
            root = self._harness_replacement_fixture(directory)
            (root / "Packages/fixture/Runtime/Product.cs").write_text(
                "public sealed class Product { public int Value; }\n", encoding="utf-8"
            )
            code, output = self._run_fixture_gate(root)
            self.assertEqual(0, code, output)
            self.assertIn("SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_APPROVED", output)

    def test_harness_replacement_rejects_test_source_renamed_out_of_tests(self):
        """Reject an exact harness approval when an existing test source moves out of Tests."""
        with tempfile.TemporaryDirectory() as directory:
            root = self._harness_replacement_fixture(directory)
            validation = root / "Packages/fixture/Tests/Runtime/FixtureValidation.cs"
            head_validation = validation.read_text(encoding="utf-8")
            validation.write_text(head_validation.replace("Check(false);", "Check(true);"), encoding="utf-8")
            external = root / "Packages/fixture/Tests/Runtime/External.cs"
            external.write_text(
                "public static class External {\n"
                "    public static string Normalize(string source) => source.Trim();\n"
                "}\n",
                encoding="utf-8",
            )
            subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "trusted-external"], check=True)
            validation.write_text(head_validation, encoding="utf-8")
            subprocess.run(
                ["git", "-C", str(root), "mv", str(external), str(root / "Packages/fixture/Runtime/External.cs")],
                check=True,
            )
            code, output = self._run_fixture_gate(root)
            self.assertEqual(1, code, output)
            self.assertNotIn("SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_APPROVED", output)
            self.assertIn("SOURCE_TEXT_RATCHET_HARNESS_SCOPE_CHANGED", output)

    def test_harness_replacement_allows_added_test_source(self):
        """Allow an exact harness approval when the change also adds a new test source file."""
        with tempfile.TemporaryDirectory() as directory:
            root = self._harness_replacement_fixture(directory)
            added = root / "Packages/fixture/Tests/Unit/AddedBehaviorTests.cs"
            added.parent.mkdir(parents=True)
            added.write_text("public sealed class AddedBehaviorTests { }\n", encoding="utf-8")
            subprocess.run(["git", "-C", str(root), "add", "-N", str(added)], check=True)
            code, output = self._run_fixture_gate(root)
            self.assertEqual(0, code, output)
            self.assertIn("SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_APPROVED", output)

    def test_empty_harness_source_requires_the_reviewed_git_blobs(self):
        """Only an exact trusted blob pair with no inventory rows may accompany a harness change."""
        from Scripts.validation.source_text_inventory import main
        import contextlib
        import io

        fixture_path = "Packages/dev.unity2foxglove.sdk/Tests/Unit/Sensors/ImuInboundTests.cs"
        row_source = (
            'public static class FixtureRow { public static void Validate() {\n'
            '    var source = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs");\n'
            '    Check(source.Contains("Product"));\n} }\n'
        ).encode()
        cases = ("exact", "wrong-base", "wrong-head", "head-only", "other-path",
                 "base-row", "head-row", "dirty-tree", "absent-head", "unlisted-approval")
        for case in cases:
            with self.subTest(case=case), tempfile.TemporaryDirectory() as directory:
                root = self._harness_replacement_fixture(directory)
                changed = fixture_path
                if case in ("other-path", "unlisted-approval"):
                    changed = fixture_path.replace("ImuInboundTests.cs", "AnotherFixture.cs")
                source = root / changed
                source.parent.mkdir(parents=True, exist_ok=True)
                before = row_source if case == "base-row" else b"public class OldFixture {}\n"
                after = row_source if case == "head-row" else b"public class NewFixture {}\n"
                source.write_bytes(before)

                def git(*args, data=None):
                    """Run Git in this isolated fixture and return its object ID or output."""
                    return subprocess.check_output(["git", *args], cwd=root, input=data).decode().strip()

                contract = root / "Scripts/validation/source_text_ratchet_replacements.json"
                document = json.loads(contract.read_bytes())
                document["replacements"].append({
                    "file": changed if case == "unlisted-approval" else fixture_path,
                    "validation_flag": "", "class": "HARNESS_BLOB",
                    "base_signature": git("hash-object", "--stdin", data=before),
                    "head_signature": git("hash-object", "--stdin", data=after),
                    "reason": "Approve the reviewed zero-row fixture source transition.",
                    "replacement": "Reviewed fixture change",
                })
                if case == "wrong-base":
                    document["replacements"][-1]["base_signature"] = "0" * 40
                elif case == "wrong-head":
                    document["replacements"][-1]["head_signature"] = "0" * 40
                approved = json.dumps(document)
                if case != "head-only":
                    contract.write_text(approved, encoding="utf-8")
                git("add", "--", changed, str(contract))
                git("commit", "-qm", "approve fixture")
                trusted = git("rev-parse", "HEAD")
                if case == "head-only":
                    contract.write_text(approved, encoding="utf-8")
                if case == "absent-head":
                    source.unlink()
                else:
                    source.write_bytes(after)
                git("add", "-A")
                git("commit", "-qm", "consume approval")
                if case == "dirty-tree":
                    source.write_bytes(after + b"// additional changes\n")
                output = io.StringIO()
                with contextlib.redirect_stdout(output):
                    code = main(["--root", str(root), "--base-ref", trusted, "--output", str(root / "build/inventory")])
                self.assertEqual(0 if case == "exact" else 1, code, output.getvalue())
                marker = "SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_APPROVED"
                self.assertEqual(case == "exact", marker in output.getvalue(), output.getvalue())

    def test_base_row_file_retired_to_zero_rows_requires_exact_harness_blob(self):
        """Allow a base-row file to reach zero rows with live Assert calls only under exact trusted approvals."""
        from Scripts.validation.source_text_inventory import main
        import contextlib
        import io
        from Scripts.validation.source_text_inventory_ratchet_helpers import (
            _ratchet_assertion_semantics,
            _ratchet_change_tokens,
            _ratchet_harness_signature,
            _ratchet_key_signature,
        )

        target = "Packages/dev.unity2foxglove.sdk/Tests/Unit/ComponentMessagePack/ComponentPublisherSerializationBoundaryTests.cs"
        before = (
            "using Xunit;\n"
            "public static class FixtureTests {\n"
            "    public static void Validate() {\n"
            '        var source = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs");\n'
            '        Check(source.Contains("Product"));\n'
            "    }\n"
            "    [Fact] public static void ChecksBehavior() { Assert.True(true); }\n"
            "}\n"
        ).encode()
        after = (
            "using Xunit;\n"
            "public static class FixtureTests {\n"
            "    [Fact] public static void ChecksBehavior() { Assert.True(true); }\n"
            "}\n"
        ).encode()
        cases = ("exact", "wrong-head", "wrong-base", "missing-blob", "dirty-tree", "missing-c-approval")
        for case in cases:
            with self.subTest(case=case), tempfile.TemporaryDirectory() as directory:
                root = self._harness_replacement_fixture(directory)
                product = root / "Packages/fixture/Runtime/Product.cs"
                product.parent.mkdir(parents=True, exist_ok=True)
                product.write_text("public sealed class Product {}\n", encoding="utf-8")
                source = root / target
                source.parent.mkdir(parents=True, exist_ok=True)
                source.write_bytes(before)
                contract = root / "Scripts/validation/source_text_ratchet_replacements.json"
                repl = root / "Packages/fixture/Tests/Unit/ReplacementTests.cs"
                repl.parent.mkdir(parents=True, exist_ok=True)
                repl.write_bytes(b"public sealed class ReplacementTests {}\n")

                def git(*args, data=None):
                    """Run Git in this isolated fixture and return its output."""
                    return subprocess.check_output(["git", *args], cwd=root, input=data).decode().strip()

                git("add", "-A")
                git("commit", "-qm", "seed")

                out_dir = root / "build/seed"
                with contextlib.redirect_stdout(io.StringIO()):
                    self.assertEqual(0, main(["--root", str(root), "--output", str(out_dir)]))
                import csv
                with (out_dir / "source_text_inventory.csv").open(encoding="utf-8", newline="") as handle:
                    base_rows = list(csv.DictReader(handle))
                for row in base_rows:
                    row["line"] = int(row["line"])
                    row["comment_only"] = row.get("comment_only", "") == "True"
                key = (target.casefold(), "<unit>", "C")
                harness_key = (target.casefold(), "<unit>")
                base_c_sig = _ratchet_key_signature(
                    _ratchet_change_tokens(base_rows).get(key),
                    _ratchet_assertion_semantics(base_rows).get(key),
                )
                head_c_sig = _ratchet_key_signature(None, None)
                base_h_sig = _ratchet_harness_signature(base_rows, harness_key)
                head_h_sig = _ratchet_harness_signature([], harness_key)
                repl_sha = hashlib.sha256(repl.read_bytes()).hexdigest()
                document = json.loads(contract.read_bytes())
                document.setdefault("required_behavior_runs", {}).setdefault("sdk-xunit", []).append("Fixture.Replacement")
                entries = []
                document["replacements"] = entries
                entries.append({
                    "file": target, "validation_flag": "<unit>", "class": "HARNESS",
                    "base_signature": base_h_sig, "head_signature": head_h_sig,
                    "reason": "Approve exact harness transition for zero-row fixture.",
                    "replacement": "ReplacementTests",
                })
                if case != "missing-c-approval":
                    entries.append({
                        "file": target, "validation_flag": "<unit>", "class": "C",
                        "base_signature": base_c_sig, "head_signature": head_c_sig,
                        "reason": "Migrate single Class C check to ReplacementTests.",
                        "replacement": "ReplacementTests",
                        "behavior_tests": [{
                            "test": "Fixture.Replacement",
                            "file": "Packages/fixture/Tests/Unit/ReplacementTests.cs",
                            "sha256": repl_sha, "lane": "sdk-xunit",
                        }],
                    })
                if case != "missing-blob":
                    entries.append({
                        "file": target, "validation_flag": "", "class": "HARNESS_BLOB",
                        "base_signature": "0" * 40 if case == "wrong-base" else git("hash-object", "--stdin", data=before),
                        "head_signature": "0" * 40 if case == "wrong-head" else git("hash-object", "--stdin", data=after),
                        "reason": "Pin exact base and head Git blobs for zero-row transition.",
                        "replacement": "ReplacementTests",
                    })
                contract.write_text(json.dumps(document), encoding="utf-8")
                git("add", str(contract))
                git("commit", "-qm", "approve")
                trusted = git("rev-parse", "HEAD")
                source.write_bytes(after)
                git("add", str(source))
                git("commit", "-qm", "migrate")
                if case == "dirty-tree":
                    source.write_bytes(after + b"// dirty\n")
                output = io.StringIO()
                with contextlib.redirect_stdout(output):
                    code = main(["--root", str(root), "--base-ref", trusted, "--output", str(root / "build/head")])
                self.assertEqual(0 if case == "exact" else 1, code, output.getvalue())
                if case == "exact":
                    self.assertIn("SOURCE_TEXT_RATCHET_REPLACEMENT_APPROVED", output.getvalue())

    def test_harness_replacements_cover_several_validation_files(self):
        """Allow exact harness approvals for every changed validation file in one change."""
        with tempfile.TemporaryDirectory() as directory:
            validations = {
                "FirstValidation": self._validation("FirstValidation", 'Check(source.Contains("Product"));', 'Check(source.Contains("class Product"));'),
                "SecondValidation": self._validation("SecondValidation", 'Check(source.Contains("sealed"));', 'Check(source.Contains("sealed class"));'),
            }
            root = self._approval_fixture(
                directory,
                validations,
                [("FirstValidation", "HARNESS"), ("FirstValidation", "C"), ("SecondValidation", "HARNESS"), ("SecondValidation", "C")],
            )
            code, output = self._run_fixture_gate(root)
            self.assertEqual(0, code, output)
            self.assertEqual(2, output.count("SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_APPROVED"), output)

    def test_harness_replacements_reject_unapproved_changed_validation_file(self):
        """Reject harness approvals when another changed validation file has no harness approval."""
        with tempfile.TemporaryDirectory() as directory:
            validations = {
                "FirstValidation": self._validation("FirstValidation", 'Check(source.Contains("Product"));', 'Check(source.Contains("class Product"));'),
                "SecondValidation": self._validation("SecondValidation", 'Check(source.Contains("sealed"));', 'Check(source.Contains("sealed class"));'),
            }
            root = self._approval_fixture(
                directory,
                validations,
                [("FirstValidation", "HARNESS"), ("FirstValidation", "C"), ("SecondValidation", "C")],
            )
            code, output = self._run_fixture_gate(root)
            self.assertEqual(1, code, output)
            self.assertNotIn("SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_APPROVED", output)
            self.assertIn("SOURCE_TEXT_RATCHET_HARNESS_SCOPE_CHANGED", output)

    def test_exact_class_a_replacement_passes(self):
        """Allow one exact trusted Class A assertion replacement."""
        with tempfile.TemporaryDirectory() as directory:
            validations = {
                "FixtureValidation": self._validation("FixtureValidation", 'Check(!source.Contains("Forbidden"));', 'Check(!source.Contains("Banned"));'),
            }
            root = self._approval_fixture(directory, validations, [("FixtureValidation", "HARNESS"), ("FixtureValidation", "A")])
            code, output = self._run_fixture_gate(root)
            self.assertEqual(0, code, output)
            self.assertIn("SOURCE_TEXT_RATCHET_REPLACEMENT_APPROVED", output)

    def test_class_a_replacement_signature_mismatch_fails(self):
        """Reject a Class A replacement whose trusted head signature differs."""
        with tempfile.TemporaryDirectory() as directory:
            validations = {
                "FixtureValidation": self._validation("FixtureValidation", 'Check(!source.Contains("Forbidden"));', 'Check(!source.Contains("Banned"));'),
            }
            root = self._approval_fixture(
                directory,
                validations,
                [("FixtureValidation", "HARNESS"), ("FixtureValidation", "A")],
                mismatch=[("FixtureValidation", "A")],
            )
            code, output = self._run_fixture_gate(root)
            self.assertEqual(1, code, output)
            self.assertIn("SOURCE_TEXT_RATCHET_REPLACEMENT_MISMATCH", output)
            self.assertIn("SOURCE_TEXT_RATCHET_ASSERTION_CHANGED file=packages/fixture/tests/runtime/fixturevalidation.cs flag=--phase-fixturevalidation class=A", output)

    def _run_migration_cli(self, root, approval=None, trusted_base=None):
        """Run the proposed checker with an optional workflow migration approval."""
        args = [
            sys.executable,
            "-B",
            str(root / "Scripts/validation/source_text_inventory.py"),
            "--root",
            str(root),
            "--base-ref",
            "HEAD",
            "--output",
            str(root / "build/inventory"),
        ]
        if approval is not None:
            args.extend(["--parser-migration-approval", str(approval)])
        if trusted_base is not None:
            args.extend(["--trusted-base-inventory", str(trusted_base)])
        return subprocess.run(args, capture_output=True, text=True, check=False)

    def test_versioned_parser_maintenance_requires_exact_scope_and_fingerprints(self):
        """Allow only an exact protected approval for a versioned parser maintenance change."""
        with tempfile.TemporaryDirectory() as directory:
            root = self._git_fixture(directory)
            checker = root / "Scripts/validation/source_text_inventory.py"
            original = checker.read_text(encoding="utf-8")
            maintenance = (
                "\n_original_inventory = inventory\n"
                "def inventory(root):\n"
                "    rows = _original_inventory(root)\n"
                "    for row in rows:\n"
                "        row['harness_signature'] = row['legacy_harness_signature']\n"
                "    return rows\n"
            )
            checker.write_text(
                original.replace("\nif __name__ == \"__main__\":", maintenance + "\nif __name__ == \"__main__\":"),
                encoding="utf-8",
            )
            result = self._run_migration_cli(root)
            self.assertEqual(1, result.returncode, result.stdout + result.stderr)
            evidence = json.loads(
                (root / "build/inventory/parser_migration_evidence.json").read_text(encoding="utf-8")
            )
            approval = root / "build/versioned-parser-approval.json"
            approval.write_text(
                json.dumps({
                    **evidence["fingerprints"],
                    "scope": "versioned-parser-maintenance",
                    "reason": "Reviewed exact parser maintenance change.",
                }),
                encoding="utf-8",
            )
            result = self._run_migration_cli(root, approval)
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)
            self.assertIn("PARSER_MIGRATION_APPROVED", result.stdout)
            approval.write_text(
                json.dumps({
                    **evidence["fingerprints"],
                    "scope": "versioned-parser-maintenance",
                    "parser_changes_sha256": "0" * 64,
                    "reason": "Reviewed exact parser maintenance change.",
                }),
                encoding="utf-8",
            )
            result = self._run_migration_cli(root, approval)
            self.assertEqual(1, result.returncode, result.stdout + result.stderr)
            self.assertIn("PARSER_MIGRATION_REJECTED", result.stdout)

    def test_external_helper_index_ignores_unscanned_performance_sources(self):
        """Keep unrelated performance sources out of validation helper resolution."""
        from Scripts.validation.source_text_inventory import _ExternalHelperIndex

        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            runtime = root / "Packages" / "fixture" / "Tests" / "Runtime"
            runtime.mkdir(parents=True)
            performance = root / "Packages" / "fixture" / "Tests" / "Performance"
            performance.mkdir(parents=True)
            performance_file = performance / "Unrelated.cs"
            performance_file.write_text("public sealed class Unrelated {}\n", encoding="utf-8")
            index = _ExternalHelperIndex(root)
            self.assertNotIn(performance_file, index.units)

    def test_cli_reuses_trusted_base_inventory_report(self):
        """Allow the workflow's trusted base report to replace a duplicate base scan."""
        from Scripts.validation.source_text_inventory import inventory
        from Scripts.validation.source_text_inventory_report import write_report

        with tempfile.TemporaryDirectory() as directory:
            root = self._git_fixture(directory)
            trusted = root / "build" / "trusted-inventory"
            write_report(inventory(root), trusted)
            result = self._run_migration_cli(root, trusted_base=trusted)
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)
            self.assertIn("SOURCE_TEXT_INVENTORY_BASE_OK", result.stdout)

    def test_signature_cache_isolates_callers_and_resolved_roots(self):
        """Keep result reuse scoped to caller paths, actual candidates, and source indexes."""
        from types import SimpleNamespace
        from unittest.mock import Mock, patch
        from Scripts.validation.source_text_inventory import _ExternalHelperIndex

        root = Path.cwd() / "build/tmp/signature-memory"
        local, other = root / "A.cs", root / "B.cs"
        method = SimpleNamespace(body_start=1)
        records = [(local, (), SimpleNamespace(start=1)), (local, (), SimpleNamespace(start=2)),
                   (other, (), SimpleNamespace(start=1))]
        closures = {(local, 1): ({"first"}, {local}), (local, 2): ({"second"}, {local}),
                    (other, 1): ({"other"}, {other})}
        with patch.object(Path, "glob", return_value=()):
            first, fresh = (_ExternalHelperIndex(root) for _ in range(2))
        for index in (first, fresh):
            index.units = {path: {"regions": [(0, 2, "Checks")]} for path in (local, other)}
            index._calls = Mock()
            index._closure = Mock(side_effect=lambda record: closures[(record[0], record[2].start)])
        requests = (
            (local, (records[0],)), (other, (records[0],)), (other, (records[1],)),
            (other, (records[0],)), (other, (records[0], records[1])),
            (other, (records[1], records[0], records[1])), (other, (records[2],)), (other, ()),
        )
        signatures = []
        for caller, selected in requests:
            first._calls.return_value = selected
            signatures.append(first.signature(caller, method, "same-expression"))
        self.assertEqual("", signatures[0])
        self.assertTrue(signatures[1])
        self.assertNotEqual(signatures[1], signatures[2])
        self.assertEqual(signatures[1], signatures[3])
        self.assertEqual(signatures[4], signatures[5])
        self.assertEqual(["", ""], signatures[6:])
        self.assertEqual(len(requests), first._calls.call_count)
        closures[(local, 1)] = ({"changed"}, {local})
        fresh._calls.return_value = (records[0],)
        self.assertNotEqual(signatures[1], fresh.signature(other, method, "same-expression"))

    def test_later_catch_ignores_unrelated_handlers_and_comments(self):
        """Keep other try chains, later handlers, and comments outside a catch prefix."""
        cases = (
            (
                'try { System.Console.WriteLine(0); } '
                'catch (System.Exception e) when (string.IsNullOrEmpty("unrelated")) { } '
                'try { int.Parse("invalid"); } catch (System.Exception) { Check(source.Contains("Product")); }',
                '"unrelated"', '""',
            ),
            (
                'try { int.Parse("invalid"); } '
                'catch (System.Exception e) when (string.IsNullOrEmpty("reject")) { } '
                'catch (System.Exception) { Check(source.Contains("Product")); }',
                ") when (", ") /* unchanged filter */ when (",
            ),
            (
                'try { int.Parse("invalid"); } catch (System.ArgumentException) { } '
                'catch (System.FormatException) { Check(source.Contains("Product")); } '
                'catch (System.Exception) { System.Console.WriteLine("later"); }',
                '"later"', '"changed-later"',
            ),
        )
        for body, old, new in cases:
            with self.subTest(change=old):
                self._assert_flow_mutation(body, old, new, 0)

    def test_call_sites_keep_generic_same_file_helper_calls(self):
        """Record generic helper invocations as call edges, exactly like the non-generic form."""
        from Scripts.validation import source_text_inventory_flow as flow

        text = (
            "public static class FixtureValidation {\n"
            "    private static T Read<T>(T value) => value;\n"
            "    public static void Validate() {\n"
            "        Read<bool>(true);\n"
            "        Read<List<string>>(null);\n"
            "        Read<Outer.Inner<int>>(null);\n"
            "        Read(1);\n"
            "    }\n}\n"
        )
        masked = flow._strip_csharp_comments_and_strings(text)
        validate = next(method for method in flow._method_infos(text, masked) if method.name == "Validate")
        calls = list(flow._call_sites(text, masked, validate, {"Read"}))
        self.assertEqual(["Read"] * 4, [name for name, _ in calls])
        self.assertEqual(["("] * 4, [text[index] for _, index in calls])

    def test_unused_nested_barriers_preserve_outer_assertion(self):
        """Keep uncalled local-function and lambda barriers out of the enclosing method."""
        cases = (
            (
                "async System.Threading.Tasks.Task Unused() { await System.Threading.Tasks.Task.Delay(0); }",
                "Delay(0)",
                "Delay(-1)",
            ),
            ("void Unused() { System.Environment.Exit(0); }", "Exit(0)", "Exit(1)"),
            (
                "System.Func<System.Threading.Tasks.Task<string>> unused = async () => "
                '{ return await System.Threading.Tasks.Task.FromResult("before"); };',
                '"before"',
                '"after"',
            ),
            ('System.Action unused = () => { System.Environment.FailFast("before"); };', '"before"', '"after"'),
        )
        for prelude, old, new in cases:
            with self.subTest(prelude=prelude):
                self._assert_flow_mutation(prelude + ' Check(source.Contains("Product"));', old, new, 0)

    def test_execution_barrier_comments_and_unrelated_checks_are_strengthening(self):
        """Allow comments and unrelated checks around an unchanged execution barrier."""
        for prelude, async_entry in (
            ("await System.Threading.Tasks.Task.Delay(0);", True),
            ("System.Environment.Exit(0);", False),
        ):
            with self.subTest(prelude=prelude):
                self._assert_flow_mutation(
                    prelude + ' Check(source.Contains("Product"));',
                    prelude,
                    "/* unchanged execution */ " + prelude + " Check(1 + 1 == 2);",
                    0,
                    async_entry=async_entry,
                )



    def test_unrelated_branch_conditions_preserve_else_binding(self):
        """Keep unrelated preceding and nested branches out of an assertion's else chain."""
        cases = (
            (
                "if (source.Length < -1) { } System.Console.WriteLine(0); "
                'if (source.Length < 0) { } else { Check(source.Contains("Product")); }',
                "source.Length < -1",
                "source.Length >= 0",
            ),
            (
                'if (source.Length < 0) { if (source.Length >= 0) { } } else { Check(source.Contains("Product")); }',
                "source.Length >= 0",
                "source.Length < 0",
            ),
        )
        for body, old, new in cases:
            with self.subTest(body=body):
                self._assert_flow_mutation(body, old, new, 0)

    def _assert_flow_mutation(self, body, old, new, expected, async_entry=False, remove_product=False):
        """Observe a control-flow mutation through the real CLI and fixture Git baseline."""
        with tempfile.TemporaryDirectory() as directory:
            modifiers = "public static async void" if async_entry else "public static void"
            root = self._git_fixture(
                directory,
                validation_text=(
                    "public static class FixtureValidation {\n"
                    f"    {modifiers} Validate() {{\n"
                    '        var source = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs");\n'
                    f"        {body}\n"
                    "    }\n}\n"
                ),
            )
            validation = root / "Packages/fixture/Tests/Runtime/FixtureValidation.cs"
            validation.write_text(
                validation.read_text(encoding="utf-8").replace(old, new, 1), encoding="utf-8"
            )
            if remove_product:
                product = root / "Packages/fixture/Runtime/Product.cs"
                product.write_text("public sealed class Other {}\n", encoding="utf-8")
            code, output = self._run_fixture_gate(root)
            self.assertEqual(expected, code, output)
            if expected:
                self.assertIn('field": "reachability"', output)




    def test_unrelated_local_edits_preserve_helper_binding(self):
        """Allow unrelated checks, locals, and writes occurring after the helper call."""
        with tempfile.TemporaryDirectory() as directory:
            root = self._argument_fixture(
                directory,
                "bool unrelated = true; bool shouldRun = true;",
                "RunChecks(shouldRun); shouldRun = true;",
            )
            validation = root / "Packages/fixture/Tests/Runtime/FixtureValidation.cs"
            validation.write_text(
                validation.read_text(encoding="utf-8").replace("unrelated = true", "unrelated = false").replace(
                    "RunChecks(shouldRun); shouldRun = true;", "Check(1 + 1 == 2); RunChecks(shouldRun); shouldRun = false;"
                ),
                encoding="utf-8",
            )
            code, output = self._run_fixture_gate(root)
            self.assertEqual(0, code, output)


    def _argument_fixture(self, directory, statements, call_statement):
        """Create a registered assertion helper with caller-local argument setup."""
        return self._git_fixture(
            directory,
            validation_text=(
                "public static class FixtureValidation {\n"
                "    private static void RunChecks(bool enabled) {\n"
                '        var source = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs");\n'
                '        if (enabled) Check(source.Contains("Product"));\n'
                "    }\n"
                "    public static void Validate() {\n"
                f"        {statements}\n"
                f"        {call_statement}\n"
                "    }\n}\n"
            ),
        )









    def _assert_preprocessor_change_rejected(self, branches, old, new, close_count=1):
        """Run the real gate after changing an assertion's preprocessor branch history."""
        with tempfile.TemporaryDirectory() as directory:
            root = self._git_fixture(
                directory,
                validation_text=(
                    "public static class FixtureValidation {\n"
                    "    public static void Validate() {\n"
                    '        var source = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs");\n'
                    + branches
                    + '        Check(source.Contains("Product"));\n'
                    + "#endif\n" * close_count
                    + "    }\n}\n"
                ),
            )
            validation = root / "Packages/fixture/Tests/Runtime/FixtureValidation.cs"
            validation.write_text(
                validation.read_text(encoding="utf-8").replace(old, new, 1), encoding="utf-8"
            )
            code, output = self._run_fixture_gate(root)
            self.assertEqual(1, code, output)
            self.assertIn('field": "reachability"', output)

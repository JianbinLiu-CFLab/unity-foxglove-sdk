"""Regression tests for retiring base-row test files to zero inventory rows via HARNESS_BLOB."""

from __future__ import annotations

import contextlib
import csv
import hashlib
import io
import json
import subprocess
import tempfile
import unittest
from pathlib import Path

from Scripts.validation.regression_checks import (
    test_source_text_inventory_review as _review_tests,
)
from Scripts.validation.source_text_inventory import main
from Scripts.validation.source_text_inventory_ratchet_helpers import (
    _ratchet_assertion_semantics,
    _ratchet_change_tokens,
    _ratchet_harness_signature,
    _ratchet_key_signature,
)


class SourceTextInventoryZeroRowBlobTests(unittest.TestCase):
    """Verify exact HARNESS_BLOB and HARNESS approvals for base-row files retired to zero rows."""

    def test_base_row_file_retired_to_zero_rows_requires_exact_harness_and_blob(self):
        """Allow zero rows with live Assert calls only when C, HARNESS, and HARNESS_BLOB all match."""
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
        cases = (
            "exact",
            "wrong-head",
            "wrong-base",
            "missing-blob",
            "dirty-tree",
            "missing-c-approval",
            "missing-harness",
            "wrong-harness",
        )
        helper = _review_tests.SourceTextInventoryReviewTests()
        for case in cases:
            with self.subTest(case=case), tempfile.TemporaryDirectory() as directory:
                root = helper._harness_replacement_fixture(directory)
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
                entries: list[dict[str, object]] = []
                document["replacements"] = entries
                if case != "missing-harness":
                    entries.append({
                        "file": target, "validation_flag": "<unit>", "class": "HARNESS",
                        "base_signature": base_h_sig,
                        "head_signature": "0" * 64 if case == "wrong-harness" else head_h_sig,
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

    def test_dynamic_zero_row_ab_behavior_migration_and_fail_closed_cases(self):
        """Allow unlisted Tests/Unit files to retire A and B rows to zero only via behavior_tests, HARNESS, and HARNESS_BLOB."""
        target = "Packages/fixture/Tests/Unit/DynamicZeroRowContractsTests.cs"
        before = (
            "using Xunit;\n"
            "public static class DynamicZeroRowContractsTests {\n"
            "    public static void Validate() {\n"
            '        var source = ReadRequiredRepoText("Packages/fixture/Runtime/Product.cs");\n'
            '        var doc = ReadRequiredRepoText("README.md");\n'
            '        Check(!source.Contains("Forbidden"));\n'
            '        Check(doc.Contains("Fixture"));\n'
            "    }\n"
            "    [Fact] public static void ChecksBehavior() { Assert.True(true); }\n"
            "}\n"
        ).encode()
        after = (
            "using Xunit;\n"
            "public static class DynamicZeroRowContractsTests {\n"
            "    [Fact] public static void ChecksBehavior() { Assert.True(true); }\n"
            "}\n"
        ).encode()
        cases = (
            "exact",
            "wrong-sha256",
            "missing-run-registration",
            "approvals-only-class-a",
            "missing-harness",
            "wrong-blob",
            "zero-to-zero-forged",
        )
        helper = _review_tests.SourceTextInventoryReviewTests()
        for case in cases:
            with self.subTest(case=case), tempfile.TemporaryDirectory() as directory:
                root = helper._harness_replacement_fixture(directory)
                product = root / "Packages/fixture/Runtime/Product.cs"
                product.parent.mkdir(parents=True, exist_ok=True)
                product.write_text("public sealed class Product {}\n", encoding="utf-8")
                (root / "README.md").write_text("# Fixture\n", encoding="utf-8")
                source = root / target
                source.parent.mkdir(parents=True, exist_ok=True)
                initial = (
                    b"using Xunit;\npublic static class DynamicZeroRowContractsTests {\n"
                    b"    [Fact] public static void Old() { Assert.True(true); }\n}\n"
                    if case == "zero-to-zero-forged"
                    else before
                )
                source.write_bytes(initial)
                contract = root / "Scripts/validation/source_text_ratchet_replacements.json"
                approvals_path = root / "Scripts/validation/source_text_ratchet_approvals.json"
                repl = root / "Packages/fixture/Tests/Unit/ReplacementAbTests.cs"
                repl.parent.mkdir(parents=True, exist_ok=True)
                repl.write_bytes(b"public sealed class ReplacementAbTests {}\n")

                def git(*args, data=None):
                    """Run Git in this isolated fixture and return its output."""
                    return subprocess.check_output(["git", *args], cwd=root, input=data).decode().strip()

                if case == "zero-to-zero-forged":
                    git("add", "--", str(product), str(root / "README.md"), str(source), str(repl))
                else:
                    git("add", "-A")
                git("commit", "-qm", "seed-ab")

                out_dir = root / "build/seed"
                with contextlib.redirect_stdout(io.StringIO()):
                    self.assertEqual(0, main(["--root", str(root), "--output", str(out_dir)]))
                with (out_dir / "source_text_inventory.csv").open(encoding="utf-8", newline="") as handle:
                    base_rows = list(csv.DictReader(handle))
                for row in base_rows:
                    row["line"] = int(row["line"])
                    row["comment_only"] = row.get("comment_only", "") == "True"
                tokens = _ratchet_change_tokens(base_rows)
                semantics = _ratchet_assertion_semantics(base_rows)
                key_a = (target.casefold(), "<unit>", "A")
                key_b = (target.casefold(), "<unit>", "B")
                harness_key = (target.casefold(), "<unit>")
                empty_sig = _ratchet_key_signature(None, None)
                base_h_sig = (
                    "1" * 64
                    if case == "zero-to-zero-forged"
                    else _ratchet_harness_signature(base_rows, harness_key)
                )
                head_h_sig = _ratchet_harness_signature([], harness_key)
                repl_sha = "0" * 64 if case == "wrong-sha256" else hashlib.sha256(repl.read_bytes()).hexdigest()
                document = json.loads(contract.read_bytes())
                if case != "missing-run-registration":
                    document.setdefault("required_behavior_runs", {}).setdefault("sdk-xunit", []).append(
                        "Fixture.ReplacementAb"
                    )
                entries: list[dict[str, object]] = list(document.get("replacements", []))
                if case != "missing-harness":
                    entries.append({
                        "file": target, "validation_flag": "<unit>", "class": "HARNESS",
                        "base_signature": base_h_sig, "head_signature": head_h_sig,
                        "reason": "Approve exact harness transition for dynamic zero-row file.",
                        "replacement": "ReplacementAbTests",
                    })
                if case != "approvals-only-class-a":
                    entries.append({
                        "file": target, "validation_flag": "<unit>", "class": "A",
                        "base_signature": (
                            "2" * 64
                            if case == "zero-to-zero-forged"
                            else _ratchet_key_signature(tokens.get(key_a), semantics.get(key_a))
                        ),
                        "head_signature": empty_sig,
                        "reason": "Migrate Class A negative boundary check to ReplacementAbTests.",
                        "replacement": "ReplacementAbTests",
                        "behavior_tests": [{
                            "test": "Fixture.ReplacementAb",
                            "file": "Packages/fixture/Tests/Unit/ReplacementAbTests.cs",
                            "sha256": repl_sha, "lane": "sdk-xunit",
                        }],
                    })
                else:
                    approvals_path.write_text(json.dumps({
                        "approvals": [{
                            "file": target, "validation_flag": "<unit>", "class": "A",
                            "base_count": 1, "head_count": 0,
                            "reason": "Legacy approval without behavior_tests must not unlock dynamic zero-row.",
                            "replacement": "ReplacementAbTests",
                        }]
                    }) + "\n", encoding="utf-8")
                if case != "zero-to-zero-forged":
                    entries.append({
                        "file": target, "validation_flag": "<unit>", "class": "B",
                        "base_signature": _ratchet_key_signature(tokens.get(key_b), semantics.get(key_b)),
                        "head_signature": empty_sig,
                        "reason": "Migrate Class B document contract check to ReplacementAbTests.",
                        "replacement": "ReplacementAbTests",
                        "behavior_tests": [{
                            "test": "Fixture.ReplacementAb",
                            "file": "Packages/fixture/Tests/Unit/ReplacementAbTests.cs",
                            "sha256": repl_sha, "lane": "sdk-xunit",
                        }],
                    })
                entries.append({
                    "file": target, "validation_flag": "", "class": "HARNESS_BLOB",
                    "base_signature": git("hash-object", "--stdin", data=initial),
                    "head_signature": "0" * 40 if case == "wrong-blob" else git("hash-object", "--stdin", data=after),
                    "reason": "Pin exact base and head Git blobs for dynamic zero-row transition.",
                    "replacement": "ReplacementAbTests",
                })
                document["replacements"] = entries
                contract.write_text(json.dumps(document), encoding="utf-8")
                if case == "zero-to-zero-forged":
                    git("add", "--", str(contract))
                else:
                    git("add", "-A")
                git("commit", "-qm", "approve-ab")
                trusted = git("rev-parse", "HEAD")
                source.write_bytes(after)
                if case == "zero-to-zero-forged":
                    git("add", "-A")
                else:
                    git("add", str(source))
                git("commit", "-qm", "migrate-ab")
                output = io.StringIO()
                with contextlib.redirect_stdout(output):
                    code = main(["--root", str(root), "--base-ref", trusted, "--output", str(root / "build/head")])
                self.assertEqual(0 if case == "exact" else 1, code, output.getvalue())
                if case == "exact":
                    self.assertEqual(2, output.getvalue().count("SOURCE_TEXT_RATCHET_BEHAVIOR_MIGRATION_APPROVED"), output.getvalue())

    def test_class_b_partial_decrease_requires_exact_behavior_replacement(self):
        """Require exact Class B signature and behavior_tests when reducing a multi-row Class B key."""
        helper = _review_tests.SourceTextInventoryReviewTests()
        with tempfile.TemporaryDirectory() as directory:
            root = helper._harness_replacement_fixture(directory)
            (root / "README.md").write_text("# First\n## Second\n", encoding="utf-8")
            target = "Packages/fixture/Tests/Runtime/ClassBValidation.cs"
            before = (
                "public static class ClassBValidation {\n"
                "    public static void Validate() {\n"
                '        var doc = ReadRequiredRepoText("README.md");\n'
                '        Check(doc.Contains("First"));\n'
                '        Check(doc.Contains("Second"));\n'
                "    }\n}\n"
            )
            after = before.replace('        Check(doc.Contains("Second"));\n', "")
            source = root / target
            source.parent.mkdir(parents=True, exist_ok=True)
            source.write_text(before, encoding="utf-8")
            repl = root / "Packages/fixture/Tests/Unit/DocContractTests.cs"
            repl.parent.mkdir(parents=True, exist_ok=True)
            repl.write_bytes(b"public sealed class DocContractTests {}\n")
            registry = root / "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs"
            registry.parent.mkdir(parents=True, exist_ok=True)
            registry.write_text(
                'Ci("--phase-classb", "classb", ClassBValidation.Validate, evidence: ValidationEvidence.Structural),\n',
                encoding="utf-8",
            )
            subprocess.run(["git", "-C", str(root), "add", "-A"], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "seed-classb"], check=True)

            from Scripts.validation.source_text_inventory import inventory
            base_rows = inventory(root)
            source.write_text(after, encoding="utf-8")
            head_rows = inventory(root)
            source.write_text(before, encoding="utf-8")

            key = (target.casefold(), "--phase-classb", "B")
            hkey = (target.casefold(), "--phase-classb")
            contract = root / "Scripts/validation/source_text_ratchet_replacements.json"
            document = json.loads(contract.read_bytes())
            document.setdefault("required_behavior_runs", {}).setdefault("sdk-xunit", []).append("Fixture.DocContract")
            document["replacements"] = [
                {
                    "file": target, "validation_flag": "--phase-classb", "class": "B",
                    "base_signature": _ratchet_key_signature(
                        _ratchet_change_tokens(base_rows)[key], _ratchet_assertion_semantics(base_rows)[key],
                    ),
                    "head_signature": _ratchet_key_signature(
                        _ratchet_change_tokens(head_rows)[key], _ratchet_assertion_semantics(head_rows)[key],
                    ),
                    "reason": "Migrate Second heading check to structured Markdown contract test.",
                    "replacement": "DocContractTests",
                    "behavior_tests": [{
                        "test": "Fixture.DocContract",
                        "file": "Packages/fixture/Tests/Unit/DocContractTests.cs",
                        "sha256": hashlib.sha256(repl.read_bytes()).hexdigest(),
                        "lane": "sdk-xunit",
                    }],
                },
                {
                    "file": target, "validation_flag": "--phase-classb", "class": "HARNESS",
                    "base_signature": _ratchet_harness_signature(base_rows, hkey),
                    "head_signature": _ratchet_harness_signature(head_rows, hkey),
                    "reason": "Approve exact harness transition for partial Class B migration.",
                    "replacement": "DocContractTests",
                },
            ]
            contract.write_text(json.dumps(document), encoding="utf-8")
            subprocess.run(["git", "-C", str(root), "add", str(contract)], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "approve-classb"], check=True)
            source.write_text(after, encoding="utf-8")
            output = io.StringIO()
            with contextlib.redirect_stdout(output):
                code = main(["--root", str(root), "--base-ref", "HEAD", "--output", str(root / "build/head")])
            self.assertEqual(0, code, output.getvalue())
            self.assertIn("SOURCE_TEXT_RATCHET_BEHAVIOR_MIGRATION_APPROVED", output.getvalue())
            self.assertIn("SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_APPROVED", output.getvalue())


if __name__ == "__main__":
    unittest.main()

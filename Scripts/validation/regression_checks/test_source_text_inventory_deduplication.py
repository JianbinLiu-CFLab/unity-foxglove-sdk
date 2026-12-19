"""Exercise reviewed source assertion deduplication through the trusted inventory gate."""

from __future__ import annotations

import hashlib
import json
import subprocess
import tempfile
import unittest
from collections import Counter
from pathlib import Path

from .test_source_text_inventory_semantics import _FixtureSupport


ROOT = Path(__file__).resolve().parents[3]


def _catalog_keys(path: Path, collection: str) -> list[tuple[str, str, str]]:
    """Return catalog identity keys using the ratchet path normalizer."""
    from Scripts.validation.source_text_inventory_ratchet_helpers import _ratchet_path

    payload = json.loads(path.read_text(encoding="utf-8"))
    entries = payload[collection]
    if collection == "replacements":
        return [
            (
                _ratchet_path(entry["file"]),
                str(entry["validation_flag"]).strip(),
                str(entry["class"]),
            )
            for entry in entries
        ]
    return [
        (
            _ratchet_path(entry["file"]),
            str(entry["validation_flag"]).strip(),
            str(entry["class"]).strip(),
        )
        for entry in entries
    ]


class SourceTextDeduplicationTests(_FixtureSupport, unittest.TestCase):
    """Verify retained source assertions through the trusted inventory gate."""

    def test_head_ratchet_catalogs_load_without_errors(self):
        """Load both HEAD ratchet catalogs through the production validators without errors."""
        from Scripts.validation.source_text_inventory_ratchet_helpers import (
            _load_ratchet_approvals, _load_ratchet_catalog,
        )

        replacements, runs, replacement_errors = _load_ratchet_catalog(ROOT)
        approvals, approval_errors = _load_ratchet_approvals(ROOT)
        self.assertTrue(replacements)
        self.assertTrue(runs)
        self.assertTrue(approvals)
        self.assertEqual([], replacement_errors)
        self.assertEqual([], approval_errors)

    def test_replacements_catalog_has_unique_keys(self):
        """Reject duplicate replacement identities before the trusted catalog is merged."""
        path = ROOT / "Scripts/validation/source_text_ratchet_replacements.json"
        keys = _catalog_keys(path, "replacements")
        duplicates = sorted(key for key, count in Counter(keys).items() if count > 1)
        self.assertEqual([], duplicates, f"duplicate replacement keys: {duplicates}")

    def test_approvals_catalog_has_unique_keys(self):
        """Reject duplicate count-approval identities before the trusted catalog is merged."""
        path = ROOT / "Scripts/validation/source_text_ratchet_approvals.json"
        keys = _catalog_keys(path, "approvals")
        duplicates = sorted(key for key, count in Counter(keys).items() if count > 1)
        self.assertEqual([], duplicates, f"duplicate approval keys: {duplicates}")

    def test_catalog_keys_follow_ratchet_path_normalization(self):
        """Treat path separators, case, repeated relative prefixes, and whitespace like the checker."""
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            replacement = {
                "file": " ./Packages\\Fixture\\Validation.cs",
                "validation_flag": " --phase-fixture ",
                "class": "C",
            }
            replacement_variant = {
                **replacement,
                "file": "././packages/fixture/validation.cs",
                "validation_flag": "--phase-fixture",
            }
            approvals = {
                "file": " ./Packages\\Fixture\\Validation.cs",
                "validation_flag": " --phase-fixture ",
                "class": " B ",
            }
            approval_variant = {
                **approvals,
                "file": "././packages/fixture/validation.cs",
                "validation_flag": "--phase-fixture",
                "class": "B",
            }
            replacements_path = root / "replacements.json"
            approvals_path = root / "approvals.json"
            replacements_path.write_text(
                json.dumps({"replacements": [replacement, replacement_variant]}), encoding="utf-8"
            )
            approvals_path.write_text(
                json.dumps({"approvals": [approvals, approval_variant]}), encoding="utf-8"
            )

            replacement_keys = _catalog_keys(replacements_path, "replacements")
            approval_keys = _catalog_keys(approvals_path, "approvals")
            self.assertEqual(replacement_keys[0], replacement_keys[1])
            self.assertEqual(approval_keys[0], approval_keys[1])

    def _source_deduplication_fixture(self, directory, introduce_predicate=False, stored_predicate=False):
        """Build exact before and after proofs for a deduplication fixture."""
        from Scripts.validation.source_text_inventory import inventory
        from Scripts.validation.source_text_inventory_ratchet_helpers import (
            _ratchet_assertion_semantics, _ratchet_change_tokens, _ratchet_harness_signature, _ratchet_key_signature,
        )

        root = self._git_fixture(directory)
        fixture = "Packages/fixture/Tests/Runtime/FixtureValidation.cs"
        validation = root / fixture
        after = validation.read_text(encoding="utf-8")
        check = 'Check(source.Contains("Product"));'
        before = after.replace(check, 'Check(source.Contains("Product") && source.Contains("duct"));')
        if stored_predicate:
            after = after.replace(check, 'var productIndex = source.IndexOf("Product");\n        Check(productIndex >= 0);')
            before = after.replace("Check(productIndex >= 0);", 'Check(productIndex >= 0 && source.Contains("duct"));')
        if introduce_predicate:
            before = before.replace('"duct"));', '"duct") && source.Contains("sealed"));')
            after = after.replace(check, 'Check(source.Contains("Product") && source.Contains("public"));')

        key = (fixture.lower(), "--phase-fixture", "C")
        snapshots = []
        witness_signatures = []
        for content in (before, after):
            validation.write_text(content, encoding="utf-8")
            rows = inventory(root)
            snapshots.append((
                _ratchet_key_signature(_ratchet_change_tokens(rows)[key], _ratchet_assertion_semantics(rows)[key]),
                _ratchet_harness_signature(rows, key[:2]),
            ))
            witness = next(row for row in rows if row["assertion_literal"] == "Product")
            fingerprint = {field: value for field, value in witness.items() if field not in {"line", "xunit_coverage"}}
            payload = json.dumps(fingerprint, sort_keys=True, ensure_ascii=False, separators=(",", ":"))
            witness_signatures.append(hashlib.sha256(payload.encode("utf-8")).hexdigest())

        validation.write_text(before, encoding="utf-8")
        subprocess.run(["git", "-C", str(root), "add", str(validation)], check=True)
        subprocess.run(["git", "-C", str(root), "commit", "-qm", "establish duplicate assertions"], check=True)
        (base_assertion, base_harness), (head_assertion, head_harness) = snapshots
        common = {"file": fixture, "validation_flag": key[1], "replacement": "FixtureValidation.Validate"}
        approval = {
            **common, "class": "C", "base_signature": base_assertion, "head_signature": head_assertion,
            "reason": "The existing Product predicate implies the duct predicate.",
            "retained_assertions": [{"base_signature": witness_signatures[0], "head_signature": witness_signatures[1]}],
        }
        harness = {
            **common, "class": "HARNESS", "base_signature": base_harness, "head_signature": head_harness,
            "reason": "The approved predicate removal changes the exact validation harness.",
        }
        return root, validation, after, approval, harness

    def test_deduplication_requires_trusted_exact_approval_and_retained_assertion(self):
        """Allow the pinned decrease only after the catalog enters the trusted base."""
        from Scripts.validation.source_text_inventory_ratchet_helpers import RATCHET_REPLACEMENTS_PATH

        with tempfile.TemporaryDirectory() as directory:
            root, validation, after, approval, harness = self._source_deduplication_fixture(directory)
            catalog = root / RATCHET_REPLACEMENTS_PATH
            catalog.write_text(json.dumps({"replacements": [approval, harness]}), encoding="utf-8")
            validation.write_text(after, encoding="utf-8")
            code, output = self._run_fixture_gate(root)
            self.assertEqual(1, code, output)
            self.assertIn("CLASS_C_DECREASE", output)

            subprocess.run(["git", "-C", str(root), "add", str(catalog)], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "approve reviewed deduplication"], check=True)
            code, output = self._run_fixture_gate(root)
            self.assertEqual(0, code, output)
            self.assertIn("SOURCE_TEXT_RATCHET_DEDUPLICATION_APPROVED", output)

            validation.write_text(after.replace('"Product"', '"public"'), encoding="utf-8")
            code, output = self._run_fixture_gate(root)
            self.assertEqual(1, code, output)
            self.assertIn("CLASS_C_DECREASE", output)

    def test_deduplication_rejects_missing_retained_evidence_or_added_predicates(self):
        """Reject an absent retained witness or an added source predicate."""
        from Scripts.validation.source_text_inventory_ratchet_helpers import RATCHET_REPLACEMENTS_PATH

        for introduce_predicate in (False, True):
            with self.subTest(introduce_predicate=introduce_predicate), tempfile.TemporaryDirectory() as directory:
                root, validation, after, approval, harness = self._source_deduplication_fixture(
                    directory, introduce_predicate=introduce_predicate,
                )
                if not introduce_predicate:
                    approval["retained_assertions"][0]["head_signature"] = "0" * 64

                catalog = root / RATCHET_REPLACEMENTS_PATH
                catalog.write_text(json.dumps({"replacements": [approval, harness]}), encoding="utf-8")
                subprocess.run(["git", "-C", str(root), "add", str(catalog)], check=True)
                subprocess.run(["git", "-C", str(root), "commit", "-qm", "approve transition"], check=True)
                validation.write_text(after, encoding="utf-8")
                code, output = self._run_fixture_gate(root)
                self.assertEqual(1, code, output)
                self.assertIn("CLASS_C_DECREASE", output)
                self.assertNotIn("DEDUPLICATION_APPROVED", output)

    def test_deduplication_preserves_a_reviewed_stored_predicate_and_its_consumer(self):
        """Preserve the pinned consumer of a stored source predicate."""
        from Scripts.validation.source_text_inventory_ratchet_helpers import RATCHET_REPLACEMENTS_PATH

        with tempfile.TemporaryDirectory() as directory:
            root, validation, after, approval, harness = self._source_deduplication_fixture(
                directory, stored_predicate=True,
            )
            catalog = root / RATCHET_REPLACEMENTS_PATH
            catalog.write_text(json.dumps({"replacements": [approval, harness]}), encoding="utf-8")
            subprocess.run(["git", "-C", str(root), "add", str(catalog)], check=True)
            subprocess.run(["git", "-C", str(root), "commit", "-qm", "approve retained index check"], check=True)
            validation.write_text(after, encoding="utf-8")
            code, output = self._run_fixture_gate(root)
            self.assertEqual(0, code, output)
            self.assertIn("DEDUPLICATION_APPROVED", output)

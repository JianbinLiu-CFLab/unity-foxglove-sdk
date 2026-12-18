"""Guard trusted source-text ratchet catalogs against duplicate keys."""

from __future__ import annotations

import json
import unittest
from collections import Counter
from pathlib import Path


ROOT = Path(__file__).resolve().parents[3]


def _catalog_keys(path: Path, collection: str) -> list[tuple[str, str, str]]:
    """Return normalized identity keys from one ratchet catalog."""
    payload = json.loads(path.read_text(encoding="utf-8"))
    entries = payload[collection]
    return [
        (
            str(entry["file"]).strip().replace("\\", "/").removeprefix("./").casefold(),
            str(entry["validation_flag"]).strip(),
            str(entry["class"]).strip(),
        )
        for entry in entries
    ]


class SourceTextRatchetCatalogDeduplicationTests(unittest.TestCase):
    """Keep trusted ratchet catalog identities unique before merge."""

    def test_replacements_catalog_has_unique_keys(self):
        path = ROOT / "Scripts/validation/source_text_ratchet_replacements.json"
        keys = _catalog_keys(path, "replacements")
        duplicates = sorted(key for key, count in Counter(keys).items() if count > 1)
        self.assertEqual([], duplicates, f"duplicate replacement keys: {duplicates}")

    def test_approvals_catalog_has_unique_keys(self):
        path = ROOT / "Scripts/validation/source_text_ratchet_approvals.json"
        keys = _catalog_keys(path, "approvals")
        duplicates = sorted(key for key, count in Counter(keys).items() if count > 1)
        self.assertEqual([], duplicates, f"duplicate approval keys: {duplicates}")

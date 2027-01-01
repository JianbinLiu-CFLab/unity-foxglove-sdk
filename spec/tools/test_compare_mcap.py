"""Unit tests for the official mcap==1.3.1 container comparator."""

from __future__ import annotations

import copy
import json
import tempfile
import unittest
from pathlib import Path

from spec.tools.compare_mcap import (
    DEFAULT_VECTOR_FILE,
    compare_mcap_file,
    write_official_mcap,
)


def _load_vector() -> dict:
    """Load the checked-in foxglove.mcap container vector."""
    doc = json.loads(DEFAULT_VECTOR_FILE.read_text(encoding="utf-8"))
    return doc["vectors"][0]


class CompareMcapTests(unittest.TestCase):
    """Exercise chunking invariance and strict detection of value, topic, metadata, and time changes."""

    def test_official_sample_matches_expected(self) -> None:
        """The checked-in official_sample.mcap must match the vector expected output."""
        vector = _load_vector()
        official = DEFAULT_VECTOR_FILE.parent / vector["input"]["officialFile"]
        self.assertEqual([], compare_mcap_file(official, vector))

    def test_chunking_and_library_changes_pass(self) -> None:
        """Chunked vs unchunked layouts and different library strings must compare equal."""
        vector = _load_vector()
        with tempfile.TemporaryDirectory() as tmp:
            chunked = Path(tmp) / "chunked.mcap"
            unchunked = Path(tmp) / "unchunked.mcap"
            write_official_mcap(vector, chunked, use_chunking=True, library="lib-a")
            write_official_mcap(vector, unchunked, use_chunking=False, library="lib-b")
            self.assertEqual([], compare_mcap_file(chunked, vector))
            self.assertEqual([], compare_mcap_file(unchunked, vector))

    def test_numeric_delta_1e_9_fails(self) -> None:
        """A 1e-9 numeric delta in a JSON message payload must fail comparison."""
        vector = copy.deepcopy(_load_vector())
        vector["input"]["messages"][0]["dataHex"] = json.dumps({"value": 1.25 + 1e-9}).encode("utf-8").hex()
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "delta.mcap"
            write_official_mcap(vector, path, use_chunking=True)
            errors = compare_mcap_file(path, _load_vector())
            self.assertTrue(any("json mismatch" in err for err in errors), errors)

    def test_changed_topic_fails(self) -> None:
        """Changing a channel topic name must fail comparison."""
        vector = copy.deepcopy(_load_vector())
        vector["input"]["channels"][0]["topic"] = "/telemetry/renamed"
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "topic.mcap"
            write_official_mcap(vector, path, use_chunking=True)
            errors = compare_mcap_file(path, _load_vector())
            self.assertTrue(any("channels mismatch" in err for err in errors), errors)

    def test_changed_log_time_fails(self) -> None:
        """Shifting a message logTimeNs by 1 ns must fail comparison."""
        vector = copy.deepcopy(_load_vector())
        vector["input"]["messages"][0]["logTimeNs"] = "1700000000000000009"
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "time.mcap"
            write_official_mcap(vector, path, use_chunking=True)
            errors = compare_mcap_file(path, _load_vector())
            self.assertTrue(any("logTimeNs mismatch" in err for err in errors), errors)

    def test_changed_metadata_and_attachment_fail(self) -> None:
        """Modifying metadata values or attachment bytes must fail comparison."""
        vector = copy.deepcopy(_load_vector())
        vector["input"]["metadata"][0]["metadata"]["unit"] = "feet"
        vector["input"]["attachments"][0]["dataHex"] = b"tampered".hex()
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "meta.mcap"
            write_official_mcap(vector, path, use_chunking=True)
            errors = compare_mcap_file(path, _load_vector())
            self.assertTrue(any("metadata mismatch" in err for err in errors), errors)
            self.assertTrue(any("attachments mismatch" in err for err in errors), errors)


if __name__ == "__main__":
    unittest.main()

"""Regression tests for the Phase197 lifecycle audit evidence boundaries."""

from __future__ import annotations

import json
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path
from unittest import mock

from Scripts.validation.plan_audit import lifecycle_ownership


class LifecycleOwnershipAuditTests(unittest.TestCase):
    """Cover lifecycle audit parsing and evidence decisions."""

    def test_plan_bases_require_current_named_fields(self) -> None:
        """Only explicit Audit base and Entry base fields are accepted."""
        text = (
            "Entry base: `origin/main == " + "a" * 40 + "`\n"
            "Historical entry: `origin/main == " + "b" * 40 + "`\n"
            "Audit base: `origin/main == " + "a" * 40 + "`\n"
        )
        self.assertEqual(
            {"Audit base": ["a" * 40], "Entry base": ["a" * 40]},
            lifecycle_ownership._plan_bases(text),
        )
        self.assertEqual({}, lifecycle_ownership._plan_bases("Entry base: old\n"))

        duplicate = (
            "Audit base: `origin/main == " + "a" * 40 + "`\n"
            "Audit base: `origin/main == " + "b" * 40 + "`\n"
            "Entry base: `origin/main == " + "a" * 40 + "`\n"
        )
        self.assertEqual(
            {"Audit base": ["a" * 40, "b" * 40], "Entry base": ["a" * 40]},
            lifecycle_ownership._plan_bases(duplicate),
        )

    def test_owner_evidence_requires_fields_writers_locks_and_lifetime(self) -> None:
        """Owner evidence rejects file-only and field-only payloads."""
        incomplete = {"files": ["Owner.cs"], "fields": {}}
        self.assertFalse(lifecycle_ownership._owner_evidence_valid(incomplete))
        missing_locks = {
            "files": ["Packages/pkg/Runtime/Owner.cs"],
            "fields": {
                "_state": {
                    "assignments": 1,
                    "files": ["Packages/pkg/Runtime/Owner.cs"],
                    "writers": ["Packages/pkg/Runtime/Owner.cs:10"],
                }
            },
            "lifetime": ["Packages/pkg/Runtime/Owner.cs:20"],
        }
        self.assertFalse(lifecycle_ownership._owner_evidence_valid(missing_locks))
        missing_writers = {
            "files": ["Packages/pkg/Runtime/Owner.cs"],
            "fields": {
                "_state": {
                    "assignments": 1,
                    "files": ["Packages/pkg/Runtime/Owner.cs"],
                    "writers": [],
                }
            },
            "locks": ["Packages/pkg/Runtime/Owner.cs:10"],
            "lifetime": ["Packages/pkg/Runtime/Owner.cs:20"],
        }
        self.assertFalse(lifecycle_ownership._owner_evidence_valid(missing_writers))
        malformed_reference = {
            "files": ["Packages/pkg/Runtime/Owner.cs"],
            "fields": {
                "_state": {
                    "assignments": 1,
                    "files": ["Packages/pkg/Runtime/Owner.cs"],
                    "writers": ["Packages/pkg/Runtime/Owner.cs"],
                }
            },
            "locks": ["Packages/pkg/Runtime/Owner.cs:10"],
            "lifetime": ["Packages/pkg/Runtime/Owner.cs:20"],
        }
        self.assertFalse(lifecycle_ownership._owner_evidence_valid(malformed_reference))
        test_only = {
            "files": ["Packages/pkg/Tests/OwnerTests.cs"],
            "fields": {
                "_state": {
                    "assignments": 1,
                    "files": ["Packages/pkg/Tests/OwnerTests.cs"],
                    "writers": ["Packages/pkg/Tests/OwnerTests.cs:10"],
                }
            },
            "locks": ["Packages/pkg/Tests/OwnerTests.cs:10"],
            "lifetime": ["Packages/pkg/Tests/OwnerTests.cs:20"],
        }
        self.assertFalse(lifecycle_ownership._owner_evidence_valid(test_only))
        complete = {
            "files": ["Packages/pkg/Runtime/Owner.cs"],
            "fields": {
                "_state": {
                    "assignments": 1,
                    "files": ["Packages/pkg/Runtime/Owner.cs"],
                    "declarations": ["Packages/pkg/Runtime/Owner.cs:5"],
                    "writers": ["Packages/pkg/Runtime/Owner.cs:10"],
                    "classification": "mutable",
                }
            },
            "missing_writers": [],
            "owner": "FoxgloveSession",
            "locks": ["Packages/pkg/Runtime/Owner.cs:10"],
            "lifetime": ["Packages/pkg/Runtime/Owner.cs:20"],
            "synchronization": {
                "mode": lifecycle_ownership.OWNER_SYNC_MODES["FoxgloveSession"],
                "refs": ["Packages/pkg/Runtime/Owner.cs:10"],
            },
        }
        self.assertTrue(lifecycle_ownership._owner_evidence_valid(complete))
        complete["untrusted_files"] = ["Packages/pkg/Runtime/FoxgloveManagerEvidence.cs"]
        self.assertFalse(lifecycle_ownership._owner_evidence_valid(complete))

    def test_test_name_normalisation_preserves_method_with_dotted_arguments(self) -> None:
        """Theory arguments cannot change the extracted method name."""
        self.assertEqual(
            "StopServerRunsForActiveOrPendingRuntimeOwnership",
            lifecycle_ownership._normalise_test_name(
                "Tests.FoxgloveManager.StopServerRunsForActiveOrPendingRuntimeOwnership(System.Double.NaN)"
            ),
        )

    def test_production_source_scope_excludes_editor_and_tests(self) -> None:
        """Only Runtime source paths can provide owner evidence."""
        self.assertTrue(lifecycle_ownership._is_production_source("Packages/pkg/Runtime/Owner.cs"))
        self.assertFalse(lifecycle_ownership._is_production_source("Packages/pkg/Editor/OwnerEditor.cs"))
        self.assertFalse(lifecycle_ownership._is_production_source("Packages/pkg/Tests/OwnerTests.cs"))

    def test_owner_source_requires_canonical_namespace_and_path(self) -> None:
        """A same-named type from another namespace or Runtime tree is rejected."""
        fake = Path("Packages/backends/dev.terun.foxglove/Runtime/FoxgloveManagerEvidence.cs")
        fake_text = "namespace Evil { class FoxgloveManager { } }"
        self.assertFalse(lifecycle_ownership._owner_source_is_canonical(fake, "FoxgloveManager", fake_text))
        canonical = Path("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Evidence.cs")
        canonical_text = "namespace Unity.FoxgloveSDK.Components { public partial class FoxgloveManager { } }"
        self.assertTrue(lifecycle_ownership._owner_source_is_canonical(canonical, "FoxgloveManager", canonical_text))
        self.assertTrue(lifecycle_ownership.csharp_source.source_declares_type(canonical_text, {"FoxgloveManager"}))
        mixed_text = (
            "namespace Unity.FoxgloveSDK.Components { }\n"
            "namespace Evil { public class FoxgloveManager { } }"
        )
        self.assertFalse(lifecycle_ownership._owner_source_is_canonical(canonical, "FoxgloveManager", mixed_text))
        nested_evil_text = (
            "namespace Unity.FoxgloveSDK.Components {\n"
            "    namespace Evil { public class FoxgloveManager { } }\n"
            "}"
        )
        self.assertFalse(lifecycle_ownership._owner_source_is_canonical(canonical, "FoxgloveManager", nested_evil_text))

    def test_plan_check_rejects_duplicate_base_fields(self) -> None:
        """Duplicate current Plan base fields cannot satisfy the audit gate."""
        with tempfile.TemporaryDirectory() as temp:
            plan = Path(temp) / "Plan197.md"
            sha = "a" * 40
            plan.write_text(
                "Status: W1 pending manual review\n"
                f"Audit base: `origin/main == {sha}`\n"
                f"Audit base: `origin/main == {'b' * 40}`\n"
                f"Entry base: `origin/main == {sha}`\n"
                "| #731 | fix lifecycle | Packages | local | tooling |\n",
                encoding="utf-8",
            )
            with mock.patch.object(lifecycle_ownership, "PLAN", plan), mock.patch.object(
                lifecycle_ownership, "_origin_main_sha", return_value=sha
            ):
                check = lifecycle_ownership._plan_check(sha)
        self.assertEqual("FAIL", check.status)

    def test_plan_check_rejects_stale_entry_base(self) -> None:
        """Entry base must match the audited origin/main revision."""
        with tempfile.TemporaryDirectory() as temp:
            plan = Path(temp) / "Plan197.md"
            audit_sha = "a" * 40
            entry_sha = "b" * 40
            plan.write_text(
                "Status: W1 pending manual review\n"
                f"Audit base: `origin/main == {audit_sha}`\n"
                f"Entry base: `origin/main == {entry_sha}`\n"
                "| #731 | fix lifecycle | Packages | local | tooling |\n",
                encoding="utf-8",
            )
            with mock.patch.object(lifecycle_ownership, "PLAN", plan), mock.patch.object(
                lifecycle_ownership, "_origin_main_sha", return_value=audit_sha
            ):
                check = lifecycle_ownership._plan_check(audit_sha)
        self.assertEqual("FAIL", check.status)

    def test_trx_coverage_requires_every_expected_test(self) -> None:
        """A single passing test cannot satisfy the lifecycle coverage gate."""
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "results.trx"
            root = ET.Element("TestRun")
            results = ET.SubElement(root, "Results")
            for name in lifecycle_ownership.EXPECTED_TEST_NAMES:
                for case_index in range(lifecycle_ownership.EXPECTED_TEST_COUNTS[name]):
                    test_name = name if case_index == 0 else f"{name}(case-{case_index})"
                    ET.SubElement(results, "UnitTestResult", testName=test_name, outcome="Passed")
            ET.ElementTree(root).write(path, encoding="utf-8", xml_declaration=True)
            self.assertEqual([], lifecycle_ownership._missing_expected_tests(path))
            ET.SubElement(
                results,
                "UnitTestResult",
                testName=lifecycle_ownership.EXPECTED_TEST_NAMES[-1] + "(false, false)",
                outcome="Failed",
            )
            ET.ElementTree(root).write(path, encoding="utf-8", xml_declaration=True)
            self.assertIn(lifecycle_ownership.EXPECTED_TEST_NAMES[-1], lifecycle_ownership._missing_expected_tests(path))
            results.remove(results[-1])
            for _ in range(lifecycle_ownership.EXPECTED_TEST_COUNTS[lifecycle_ownership.EXPECTED_TEST_NAMES[-1]] - 1):
                results.remove(results[-1])
            ET.ElementTree(root).write(path, encoding="utf-8", xml_declaration=True)
            self.assertTrue(lifecycle_ownership._missing_expected_tests(path))

    def test_trx_coverage_requires_the_canonical_test_class(self) -> None:
        """Matching method names from another class cannot satisfy coverage."""
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "results.trx"
            root = ET.Element("TestRun")
            results = ET.SubElement(root, "Results")
            ET.SubElement(
                results,
                "UnitTestResult",
                testName=f"Other.Namespace.{lifecycle_ownership.CANONICAL_TEST_CLASS}.{lifecycle_ownership.EXPECTED_TEST_NAMES[0]}",
                outcome="Passed",
            )
            ET.ElementTree(root).write(path, encoding="utf-8", xml_declaration=True)
            self.assertTrue(lifecycle_ownership._trx_canonical_test_issues(path))

    def test_canonical_test_source_is_bound_to_audited_base(self) -> None:
        """The canonical source and unit project must match the audited base."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source_path = root / lifecycle_ownership.TEST_REL
            project_path = root / lifecycle_ownership.TEST_PROJECT_REL
            source_path.parent.mkdir(parents=True)
            project_path.parent.mkdir(parents=True, exist_ok=True)
            source = (
                f"namespace {lifecycle_ownership.CANONICAL_TEST_NAMESPACE} {{\n"
                f"public sealed class {lifecycle_ownership.CANONICAL_TEST_CLASS} {{\n"
                + "\n".join(f"public void {name}() {{}}" for name in lifecycle_ownership.EXPECTED_TEST_NAMES)
                + "\n}}\n"
            )
            project = '<Compile Include="**/*.cs" />\n'
            source_path.write_text(source, encoding="utf-8")
            project_path.write_text(project, encoding="utf-8")
            with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", root), mock.patch.object(
                lifecycle_ownership, "_git_output", side_effect=[source, project]
            ):
                self.assertEqual([], lifecycle_ownership._canonical_test_source_issues("a" * 40))
            source_path.write_text(source + "// changed\n", encoding="utf-8")
            with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", root), mock.patch.object(
                lifecycle_ownership, "_git_output", side_effect=[source, project]
            ):
                self.assertTrue(lifecycle_ownership._canonical_test_source_issues("a" * 40))

    def test_writer_evidence_excludes_comparisons(self) -> None:
        """Comparison operators do not create writer evidence."""
        text = (
            "if (_state == expected) return;\n"
            "if (_state != expected) return;\n"
            "if (_count <= limit || _count >= minimum) return;\n"
            "_state = next;\n"
        )
        refs = lifecycle_ownership._writer_refs(text, Path("Packages/pkg/Runtime/Owner.cs"), "_state")
        self.assertEqual(["Packages/pkg/Runtime/Owner.cs:4"], refs)

    def test_writer_evidence_excludes_other_object_fields(self) -> None:
        """A qualified field on another object cannot satisfy an owner field."""
        text = (
            "class Owner {\n"
            "    private int _state;\n"
            "    void Set(Other other) { other._state = 1; other?._state = 2; }\n"
            "}\n"
        )
        refs = lifecycle_ownership._writer_refs(text, Path("Packages/pkg/Runtime/Owner.cs"), "_state")
        self.assertEqual([], refs)

    def test_writer_evidence_excludes_field_initializers(self) -> None:
        """A declaration initializer is not a lifecycle writer."""
        text = "private int _state = 1;\n"
        refs = lifecycle_ownership._writer_refs(text, Path("Packages/pkg/Runtime/Owner.cs"), "_state")
        self.assertEqual([], refs)
        for shadowed in (
            "class Owner {\n    private int _state;\n    void Set(int _state) {\n        if (ready) {\n            _state = 1;\n        }\n    }\n}\n",
            "class Owner {\n    private int _state;\n    void Set() {\n        int _state = 0;\n        if (ready) {\n            _state = 1;\n        }\n    }\n}\n",
        ):
            self.assertEqual(
                [],
                lifecycle_ownership._writer_refs(
                    shadowed,
                    Path("Packages/pkg/Runtime/Owner.cs"),
                    "_state",
                ),
            )

    def test_writer_evidence_accepts_increment_writes(self) -> None:
        """Increment and decrement operations are field writes."""
        text = "++_state;\n_state++;\n--_state;\n_state--;\n"
        refs = lifecycle_ownership._writer_refs(text, Path("Packages/pkg/Runtime/Owner.cs"), "_state")
        self.assertEqual(
            [
                "Packages/pkg/Runtime/Owner.cs:1",
                "Packages/pkg/Runtime/Owner.cs:2",
                "Packages/pkg/Runtime/Owner.cs:3",
                "Packages/pkg/Runtime/Owner.cs:4",
            ],
            refs,
        )

    def test_writer_evidence_requires_known_ref_mutators(self) -> None:
        """Unknown ref helpers do not count as field writes."""
        text = (
            "ReadOnlyOrUnknown(ref _state);\n"
            "TryCleanup(\n"
            "    ref _state,\n"
            "    ref failure);\n"
            "static void TryCleanup(ref int value, ref int failure) { value = 1; }\nTryCleanup(ref failure, ref _state);\nWarningDebouncer.TryUpdateCooldown(\n"
            "    ref _state,\n"
            "    now,\n"
            "    interval);\n"
            "AddHandler(ref _state, 1, 2);\n"
            "static void AddHandler(ref int value, int first, int second) { }\ninternal static class WarningDebouncer\n{\n    internal static bool TryUpdateCooldown(ref int value, int now, int interval) { value = 1; }\n}\n"
        )
        refs = lifecycle_ownership._writer_refs(text, Path("Packages/pkg/Runtime/Owner.cs"), "_state")
        self.assertEqual(
            [
                "Packages/pkg/Runtime/Owner.cs:3",
                "Packages/pkg/Runtime/Owner.cs:8",
            ],
            refs,
        )

    def test_writer_evidence_excludes_atomic_reads(self) -> None:
        """Atomic reads do not create writer evidence."""
        text = (
            "Volatile.Read(ref _state);\n"
            "Interlocked.Read(ref _state);\n"
            "Volatile.Write(ref _state, next);\n"
            "Interlocked.Exchange(ref _state, next);\n"
        )
        refs = lifecycle_ownership._writer_refs(text, Path("Packages/pkg/Runtime/Owner.cs"), "_state")
        self.assertEqual(
            [
                "Packages/pkg/Runtime/Owner.cs:3",
                "Packages/pkg/Runtime/Owner.cs:4",
            ],
            refs,
        )

    def test_line_refs_ignore_csharp_comments_and_strings(self) -> None:
        """Lifecycle words in comments and strings do not create evidence."""
        text = (
            "// Dispose StopServer\n"
            'var message = "Dispose StopServer";\n'
            "/* StartServer */\n"
            "Dispose();\n"
            "StopServer();\n"
        )
        refs = lifecycle_ownership._line_refs(
            text,
            Path("Packages/pkg/Runtime/Owner.cs"),
            lifecycle_ownership.LIFETIME_WORDS,
        )
        self.assertEqual(
            [
                "Packages/pkg/Runtime/Owner.cs:4",
                "Packages/pkg/Runtime/Owner.cs:5",
            ],
            refs,
        )

    def test_line_refs_stay_inside_audited_owner_type(self) -> None:
        """Lifecycle evidence from an unrelated type is excluded."""
        text = (
            "class Owner {\n"
            "    void Dispose() { lock (_gate) { } }\n"
            "    class Nested { void Dispose() { lock (_nested) { } } }\n"
            "}\n"
            "class Unrelated {\n"
            "    void Dispose() { lock (_other) { } }\n"
            "}\n"
        )
        masked = lifecycle_ownership._mask_csharp_source(text)
        scopes = lifecycle_ownership._owner_type_scopes(text, masked, "Owner")
        refs = lifecycle_ownership._line_refs(
            text,
            Path("Packages/pkg/Runtime/FoxgloveManager.cs"),
            lifecycle_ownership.LIFETIME_WORDS,
            masked,
            scopes,
        )
        self.assertEqual(["Packages/pkg/Runtime/FoxgloveManager.cs:2"], refs)

    def test_lifecycle_evidence_binds_to_fields_and_methods(self) -> None:
        """Locks and lifecycle references require declared owner evidence."""
        text = (
            "class Owner {\n"
            "    private object _gate;\n"
            "    void Dispose() { lock (_gate) { _gate = null; } }\n"
            "    void Unrelated() { lock (local) { } }\n"
            "    void EmptyDispose() { Dispose(); }\n"
            "}\n"
        )
        masked = lifecycle_ownership._mask_csharp_source(text)
        scopes = lifecycle_ownership._owner_type_scopes(text, masked, "Owner")
        locks, lifetime = lifecycle_ownership._bound_lifecycle_refs(
            text,
            Path("Packages/pkg/Runtime/Owner.cs"),
            masked,
            scopes,
            {"_gate"},
        )
        self.assertEqual(["Packages/pkg/Runtime/Owner.cs:3"], locks)
        self.assertEqual(["Packages/pkg/Runtime/Owner.cs:3"], lifetime)

    def test_lifecycle_lock_requires_a_field_transition(self) -> None:
        """An unrelated lock cannot satisfy lifecycle synchronization evidence."""
        text = (
            "class Owner {\n"
            "    private object _gate;\n"
            "    private int _state;\n"
            "    void Diagnostic() { lock (_gate) { _state = 1; } }\n"
            "    void Dispose() { _state = 0; }\n"
            "}\n"
        )
        masked = lifecycle_ownership._mask_csharp_source(text)
        scopes = lifecycle_ownership._owner_type_scopes(text, masked, "Owner")
        locks, lifetime = lifecycle_ownership._bound_lifecycle_refs(
            text,
            Path("Packages/pkg/Runtime/Owner.cs"),
            masked,
            scopes,
            {"_gate", "_state"},
        )
        self.assertEqual([], locks)
        self.assertEqual(["Packages/pkg/Runtime/Owner.cs:5"], lifetime)

    def test_lifecycle_lock_must_cover_transition_inside_the_lock(self) -> None:
        """An empty lifecycle lock cannot protect a later state transition."""
        text = (
            "class Owner {\n"
            "    private object _gate;\n"
            "    private int _state;\n"
            "    void Dispose() { lock (_gate) { } _state = 0; }\n"
            "}\n"
        )
        masked = lifecycle_ownership._mask_csharp_source(text)
        scopes = lifecycle_ownership._owner_type_scopes(text, masked, "Owner")
        locks, _ = lifecycle_ownership._bound_lifecycle_refs(
            text,
            Path("Packages/pkg/Runtime/Owner.cs"),
            masked,
            scopes,
            {"_gate", "_state"},
        )
        self.assertEqual([], locks)

        shadowed = (
            "class Owner {\n"
            "    private object _gate;\n"
            "    private int _state;\n"
            "    void Dispose() { lock (_gate) { Action later = () => { _other._state = 1; }; } }\n"
            "}\n"
        )
        shadowed_masked = lifecycle_ownership._mask_csharp_source(shadowed)
        shadowed_scopes = lifecycle_ownership._owner_type_scopes(shadowed, shadowed_masked, "Owner")
        shadowed_locks, _ = lifecycle_ownership._bound_lifecycle_refs(
            shadowed,
            Path("Packages/pkg/Runtime/Owner.cs"),
            shadowed_masked,
            shadowed_scopes,
            {"_gate", "_state"},
        )
        self.assertEqual([], shadowed_locks)
        self.assertFalse(
            lifecycle_ownership.csharp_source.method_body_contains_field(
                shadowed_masked,
                shadowed_masked.index("void Dispose"),
                {"_state"},
            )
        )

        support = (
            "class ClientEventAdmissionState {\n"
            "    private object _gate;\n"
            "    private int _state;\n"
            "    void Dispose() { lock (_gate) { ReadOnly(ref _state); Action later = () => { _state = 1; }; } }\n    void Worker() { lock (_gate) { _state = 1; } }\n"
            "}\n"
        )
        support_masked = lifecycle_ownership._mask_csharp_source(support)
        support_scopes = lifecycle_ownership._owner_type_scopes(
            support,
            support_masked,
            "FoxgloveManager",
        )
        support_locks, _ = lifecycle_ownership._bound_lifecycle_refs(
            support,
            Path("Packages/pkg/Runtime/ClientEventAdmissionState.cs"),
            support_masked,
            support_scopes,
            {"_gate", "_state"},
        )
        self.assertEqual([], support_locks)

    def test_lifecycle_lock_helper_signature_must_match_callsite(self) -> None:
        """An overload not called by lifecycle code cannot provide lock evidence."""
        text = (
            "class Owner {\n"
            "    private object _gate;\n"
            "    private int _state;\n"
            "    private List<int> _items;\n"
            "    void Dispose() { Cleanup(Get(a, b), reason); }\n"
            "    void Stop() { _items.Add(1); }\n"
            "    void Cleanup(int first, int second) { lock (_gate) { _state = 1; } }\n"
            "    void Cleanup(int unused) { }\n"
            "    void Add(int value) { lock (_gate) { _state = 1; } }\n"
            "}\n"
        )
        masked = lifecycle_ownership._mask_csharp_source(text)
        scopes = lifecycle_ownership._owner_type_scopes(text, masked, "Owner")
        locks, _ = lifecycle_ownership._bound_lifecycle_refs(
            text,
            Path("Packages/pkg/Runtime/Owner.cs"),
            masked,
            scopes,
            {"_gate", "_state"},
            lifecycle_ownership._lifecycle_called_method_signatures(masked) | lifecycle_ownership.csharp_source.receiver_called_method_signatures(masked, masked),
        )
        self.assertIn(("Owner", "Cleanup", 2), lifecycle_ownership._lifecycle_called_method_signatures(masked))
        self.assertEqual(["Packages/pkg/Runtime/Owner.cs:7"], locks)

    def test_lifecycle_method_name_matching_is_anchored(self) -> None:
        """A method such as Stopwatch is not treated as lifecycle code."""
        text = (
            "class Owner {\n"
            "    private object _gate;\n"
            "    private int _state;\n"
            "    void Stopwatch() { lock (_gate) { _state = 1; } }\n"
            "}\n"
        )
        masked = lifecycle_ownership._mask_csharp_source(text)
        scopes = lifecycle_ownership._owner_type_scopes(text, masked, "Owner")
        locks, _ = lifecycle_ownership._bound_lifecycle_refs(
            text,
            Path("Packages/pkg/Runtime/Owner.cs"),
            masked,
            scopes,
            {"_gate", "_state"},
        )
        self.assertEqual([], locks)

    def test_inactive_conditional_regions_do_not_create_evidence(self) -> None:
        """Explicitly inactive C# branches cannot provide owner evidence."""
        text = (
            "class Owner {\n"
            "#if false\n"
            "    private int _state;\n"
            "    void Set() { _state = 1; }\n"
            "    void Dispose() { lock (_gate) { } }\n"
            "#endif\n"
            "}\n"
        )
        masked = lifecycle_ownership._mask_csharp_source(text)
        self.assertNotIn("_state", masked)
        self.assertEqual([], lifecycle_ownership._field_declarations(masked, Path("Packages/pkg/Runtime/Owner.cs"), masked))
        self.assertEqual(
            [],
            lifecycle_ownership._line_refs(
                text,
                Path("Packages/pkg/Runtime/Owner.cs"),
                lifecycle_ownership.LIFETIME_WORDS,
                masked,
            ),
        )

    def test_unsupported_conditional_regions_fail_closed(self) -> None:
        """Unsupported conditional expressions cannot provide owner evidence."""
        text = (
            "#if PHASE197_NEVER_DEFINED\n"
            "private int _state;\n"
            "void Set() { _state = 1; Dispose(); lock (_gate) { } }\n"
            "#else\n"
            "private int _state;\n"
            "void Set() { _state = 2; Dispose(); lock (_gate) { } }\n"
            "#endif\n"
        )
        masked = lifecycle_ownership._mask_csharp_source(text)
        self.assertNotIn("_state", masked)

    def test_writer_evidence_excludes_shadowed_names(self) -> None:
        """Parameters and locals cannot satisfy an unqualified field writer check."""
        text = (
            "private int _state;\n"
            "void Set(int _state) { _state = 1; }\n"
            "void Reset() { using var _state = GetState(); _state = 3; }\n"
        )
        refs = lifecycle_ownership._writer_refs(text, Path("Packages/pkg/Runtime/Owner.cs"), "_state")
        self.assertEqual([], refs)

    def test_writer_shadowing_is_scoped_to_the_affected_method(self) -> None:
        """A shadowed parameter cannot suppress a writer in another method."""
        text = (
            "class Owner {\n"
            "    private int _state;\n"
            "    void Read(int _state) { _ = _state; }\n"
            "    void Set() { _state = 1; }\n"
            "}\n"
        )
        refs = lifecycle_ownership._writer_refs(
            text,
            Path("Packages/pkg/Runtime/Owner.cs"),
            "_state",
            lifecycle_ownership._type_spans(text)["Owner"],
        )
        self.assertEqual(["Packages/pkg/Runtime/Owner.cs:4"], refs)

    def test_writer_shadowing_covers_for_and_lambda_parameters(self) -> None:
        """For locals and lambda parameters cannot masquerade as owner writes."""
        text = (
            "class Owner {\n"
            "    private object _gate;\n"
            "    private int _state;\n"
            "    void Dispose() {\n"
            "        lock (_gate) {\n"
            "            for (int _state = 0; _state < 2; _state++) { }\n"
            "            System.Action<int> action = (_state) => _state = 1; using var _state = GetState(); _state = 1;\n"
            "        }\n"
            "    }\n"
            "}\n"
        )
        refs = lifecycle_ownership._writer_refs(
            text,
            Path("Packages/pkg/Runtime/Owner.cs"),
            "_state",
            lifecycle_ownership._type_spans(text)["Owner"],
        )
        self.assertEqual([], refs)

    def test_real_owner_map_uses_declared_production_synchronization(self) -> None:
        """The tracked production owner map must close without test-only evidence."""
        check = lifecycle_ownership._owner_map()
        self.assertEqual("PASS", check.status)
        payload = json.loads((lifecycle_ownership.OUTPUT / "owner-map.json").read_text(encoding="utf-8"))
        manager = payload["FoxgloveManager"]
        self.assertIn("FoxgloveManager::_clientConnectedForwarder", manager["fields"])
        self.assertEqual([], manager["missing_writers"])

    def test_owner_map_reports_missing_audit_base(self) -> None:
        """A checkout without the audit base returns a controlled NOT_RUN result."""
        with mock.patch.object(lifecycle_ownership, "_origin_main_sha", return_value=None):
            check = lifecycle_ownership._owner_map()
        self.assertEqual("NOT_RUN", check.status)
        self.assertIn("origin/main", check.detail)

    def test_owner_fields_key_same_names_by_declaring_type(self) -> None:
        """Same-named fields in nested owner types retain separate evidence."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = Path("Packages/pkg/Runtime/Owner.cs")
            source_path = root / source
            source_path.parent.mkdir(parents=True)
            source_path.write_text(
                "class Owner {\n"
                "    private sealed class First {\n"
                "        private int _state;\n"
                "        internal void Set() { _state = 1; }\n"
                "    }\n"
                "    private sealed class Second {\n"
                "        private int _state;\n"
                "        internal void Set() { _state = 2; }\n"
                "    }\n"
                "}\n",
                encoding="utf-8",
            )
            with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", root):
                fields, _ = lifecycle_ownership._collect_owner_fields([source])
        self.assertEqual({"Owner::First::_state", "Owner::Second::_state"}, set(fields))
        self.assertEqual(["Packages/pkg/Runtime/Owner.cs:4"], fields["Owner::First::_state"]["writers"])
        self.assertEqual(["Packages/pkg/Runtime/Owner.cs:8"], fields["Owner::Second::_state"]["writers"])

    def test_nested_field_does_not_inherit_parent_writer(self) -> None:
        """A parent field write cannot satisfy an unwritten nested field."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = Path("Packages/pkg/Runtime/Owner.cs")
            source_path = root / source
            source_path.parent.mkdir(parents=True)
            source_path.write_text(
                "class Owner {\n"
                "    private int _state;\n"
                "    internal void Set() { _state = 1; }\n"
                "    private sealed class Child {\n"
                "        private int _state;\n"
                "    }\n"
                "}\n",
                encoding="utf-8",
            )
            with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", root):
                fields, missing = lifecycle_ownership._collect_owner_fields([source])
        self.assertEqual(["Owner::Child::_state"], missing)
        self.assertEqual([], fields["Owner::Child::_state"]["writers"])

    def test_sibling_nested_field_does_not_inherit_qualified_writer(self) -> None:
        """A qualified writer is attributed only to its receiver type."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = Path("Packages/pkg/Runtime/Owner.cs")
            source_path = root / source
            source_path.parent.mkdir(parents=True)
            source_path.write_text(
                "class Owner {\n"
                "    private sealed class First { private int _state; }\n"
                "    private sealed class Second { private int _state; }\n"
                "    internal void Set(First first) { first._state = 1; }\n"
                "}\n",
                encoding="utf-8",
            )
            with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", root):
                fields, missing = lifecycle_ownership._collect_owner_fields([source])
        self.assertIn("Owner::Second::_state", missing)
        self.assertEqual([], fields["Owner::Second::_state"]["writers"])
        self.assertEqual(["Packages/pkg/Runtime/Owner.cs:4"], fields["Owner::First::_state"]["writers"])

    def test_qualified_receiver_requires_identifier_boundary(self) -> None:
        """A longer identifier cannot impersonate an inferred receiver."""
        text = "mychild._state = 1;\nchild._state = 2;\n"
        refs = lifecycle_ownership._writer_refs(
            text,
            Path("Packages/pkg/Runtime/Owner.cs"),
            "_state",
            qualified_receivers=("child",),
        )
        self.assertEqual(["Packages/pkg/Runtime/Owner.cs:2"], refs)

    def test_owner_fields_aggregate_writers_across_partial_files(self) -> None:
        """A writer in another partial file satisfies the declared field."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            declaration = Path("Packages/pkg/Runtime/Owner.cs")
            writer = Path("Packages/pkg/Runtime/Owner.Lifecycle.cs")
            (root / declaration).parent.mkdir(parents=True)
            (root / declaration).write_text("private int _state;\n", encoding="utf-8")
            (root / writer).write_text("_state = 1;\n", encoding="utf-8")
            with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", root):
                fields, missing = lifecycle_ownership._collect_owner_fields([declaration, writer])
        self.assertEqual([], missing)
        self.assertEqual(["Packages/pkg/Runtime/Owner.Lifecycle.cs:1"], fields["Owner::_state"]["writers"])

    def test_nested_receiver_inference_is_file_scoped(self) -> None:
        """Unrelated files and same-named dictionaries cannot provide nested writer evidence."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            owner = Path("Packages/pkg/Runtime/Owner.cs")
            unrelated = Path("Packages/pkg/Runtime/Other.cs")
            (root / owner).parent.mkdir(parents=True)
            (root / owner).write_text(
                "class Owner {\n"
                "    private sealed class Child { private int _state; }\n"
                "    private sealed class Other { private int _state; }\n"
                "    void Good(Dictionary<int, Child> map) { map.TryGetValue(0, out var child); child._state = 1; }\n"
                "    void Bad(Dictionary<int, Other> map) { map.TryGetValue(0, out var child); child._state = 2; }\n"
                "}\n",
                encoding="utf-8",
            )
            (root / unrelated).write_text(
                "partial class Owner { void OtherSet() { Get(out var child); child._state = 2; } }\n",
                encoding="utf-8",
            )
            with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", root):
                fields, missing = lifecycle_ownership._collect_owner_fields([owner, unrelated])
        self.assertNotIn("Owner::Child::_state", missing)
        self.assertEqual(["Packages/pkg/Runtime/Owner.cs:4"], fields["Owner::Child::_state"]["writers"])

    def test_nested_receiver_constructor_rejects_same_name_other_type(self) -> None:
        """A constructor receiver with another static type cannot satisfy nested field evidence."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = Path("Packages/pkg/Runtime/Owner.cs")
            (root / source).parent.mkdir(parents=True)
            (root / source).write_text(
                "class Owner {\n"
                "    private sealed class Child { private int _state; }\n"
                "    private sealed class Other { private int _state; }\n"
                "    Owner(Child child) { child._state = 1; }\n"
                "    Owner(Other child) { child._state = 2; }\n"
                "}\n",
                encoding="utf-8",
            )
            with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", root):
                fields, missing = lifecycle_ownership._collect_owner_fields([source])
        self.assertNotIn("Owner::Child::_state", missing)
        self.assertEqual(["Packages/pkg/Runtime/Owner.cs:4"], fields["Owner::Child::_state"]["writers"])

    def test_nested_receiver_rejects_expression_member_reusing_prior_receiver(self) -> None:
        """An expression-bodied property cannot reuse a receiver from a prior method."""
        text = (
            "class Owner {\n"
            "    private sealed class Child { private int _state; }\n"
            "    void Good(Child child) { }\n"
            "    private int Spoof => child._state = 2;\n"
            "}\n"
        )
        refs = lifecycle_ownership._writer_refs(
            text,
            Path("Packages/pkg/Runtime/Owner.cs"),
            "_state",
            lifecycle_ownership._type_spans(text)["Owner"],
            lifecycle_ownership._mask_csharp_source(text),
            qualified_receivers=("child",),
            receiver_type="Child",
        )
        self.assertEqual([], refs)

    def test_owner_fields_keep_missing_writer_evidence(self) -> None:
        """A mutable declaration without a writer remains a blocking finding."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            declaration = Path("Packages/pkg/Runtime/Owner.cs")
            (root / declaration).parent.mkdir(parents=True)
            (root / declaration).write_text("class Owner {\nprivate int _state;\nint\n[] _array;\n}\n", encoding="utf-8")
            with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", root):
                fields, missing = lifecycle_ownership._collect_owner_fields([declaration])
        self.assertEqual(["Owner::_array", "Owner::_state"], missing)
        self.assertEqual([], fields["Owner::_state"]["writers"])
        self.assertEqual([], fields["Owner::_array"]["writers"])

    def test_owner_fields_include_default_private_and_multiple_declarators(self) -> None:
        """Default-private and multi-declarator fields cannot disappear from the map."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            declaration = Path("Packages/pkg/Runtime/Owner.cs")
            (root / declaration).parent.mkdir(parents=True)
            (root / declaration).write_text(
                "class Owner {\n"
                "    int _unsafe;\n"
                "    private int _missing, _tracked;\n"
                "    void Set() { _tracked = 1; }\n"
                "}\n",
                encoding="utf-8",
            )
            with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", root):
                fields, missing = lifecycle_ownership._collect_owner_fields([declaration])
        self.assertEqual({"Owner::_unsafe", "Owner::_missing", "Owner::_tracked"}, set(fields))
        self.assertIn("Owner::_unsafe", missing)
        self.assertIn("Owner::_missing", missing)
        self.assertNotIn("Owner::_tracked", missing)

    def test_owner_fields_classify_serialized_configuration_without_writer(self) -> None:
        """Serialized configuration fields are retained with an explicit classification."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            declaration = Path("Packages/pkg/Runtime/Owner.cs")
            (root / declaration).parent.mkdir(parents=True)
            (root / declaration).write_text("[SerializeField] private bool _enabled;\n", encoding="utf-8")
            with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", root):
                fields, missing = lifecycle_ownership._collect_owner_fields([declaration])
        self.assertEqual(["Owner::_enabled"], missing)
        self.assertEqual("mutable", fields["Owner::_enabled"]["classification"])
        self.assertEqual([], fields["Owner::_enabled"]["writers"])

    def test_editor_only_writer_is_explicitly_classified(self) -> None:
        """Editor-only writes cannot masquerade as production writer evidence."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            declaration = Path("Packages/pkg/Runtime/Owner.cs")
            (root / declaration).parent.mkdir(parents=True)
            (root / declaration).write_text(
                "private double _editorRefresh;\n"
                "#if UNITY_EDITOR\n"
                "void Refresh() { _editorRefresh = 1d; }\n"
                "#endif\n",
                encoding="utf-8",
            )
            with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", root):
                fields, missing = lifecycle_ownership._collect_owner_fields([declaration])
        value = fields["Owner::_editorRefresh"]
        self.assertEqual([], missing)
        self.assertEqual("editor-only", value["classification"])
        self.assertEqual([], value["writers"])
        self.assertEqual(["Packages/pkg/Runtime/Owner.cs:3"], value["editor_writers"])

    def test_readonly_fields_do_not_require_writer_evidence(self) -> None:
        """Readonly fields are retained without mutable writer evidence."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            declaration = Path("Packages/pkg/Runtime/Owner.cs")
            (root / declaration).parent.mkdir(parents=True)
            (root / declaration).write_text("private readonly int _state = 1;\n", encoding="utf-8")
            with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", root):
                fields, missing = lifecycle_ownership._collect_owner_fields([declaration])
        self.assertEqual([], missing)
        self.assertEqual("readonly", fields["Owner::_state"]["classification"])

    def test_serialize_field_attribute_requires_standalone_previous_line(self) -> None:
        """A neighboring field declaration cannot leak SerializeField classification."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            declaration = Path("Packages/pkg/Runtime/Owner.cs")
            (root / declaration).parent.mkdir(parents=True)
            (root / declaration).write_text(
                "[SerializeField] private bool _enabled;\n"
                "private bool _other;\n",
                encoding="utf-8",
            )
            with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", root):
                fields, missing = lifecycle_ownership._collect_owner_fields([declaration])
        self.assertEqual("mutable", fields["Owner::_enabled"]["classification"])
        self.assertEqual("mutable", fields["Owner::_other"]["classification"])
        self.assertIn("Owner::_other", missing)

    def test_field_classification_does_not_leak_attributes_or_static_state(self) -> None:
        """Only an adjacent SerializeField marks a non-static configuration field."""
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            declaration = Path("Packages/pkg/Runtime/Owner.cs")
            (root / declaration).parent.mkdir(parents=True)
            (root / declaration).write_text(
                "[SerializeField] private bool _enabled;\n"
                "private static double s_lastRefresh;\n"
                "s_lastRefresh = 1d;\n",
                encoding="utf-8",
            )
            with mock.patch.object(lifecycle_ownership.audit_lib, "ROOT", root):
                fields, missing = lifecycle_ownership._collect_owner_fields([declaration])
        self.assertEqual("mutable", fields["Owner::_enabled"]["classification"])
        self.assertEqual("mutable", fields["Owner::s_lastRefresh"]["classification"])
        self.assertEqual(["Owner::_enabled"], missing)

    def test_mutation_evidence_requires_expected_test_failure(self) -> None:
        """Mutation evidence rejects compile-only or unrelated failures."""
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "mutation.trx"
            root = ET.Element("TestRun")
            results = ET.SubElement(root, "Results")
            ET.SubElement(results, "UnitTestResult", testName="Unrelated", outcome="Failed")
            ET.ElementTree(root).write(path, encoding="utf-8", xml_declaration=True)
            self.assertFalse(lifecycle_ownership._expected_test_failure(path))
            results.clear()
            ET.SubElement(
                results,
                "UnitTestResult",
                testName="Evil.FoxgloveManagerTeardownTests.StopServerTailRunsEveryCleanupStepAfterMultipleFailures",
                outcome="Failed",
            )
            ET.ElementTree(root).write(path, encoding="utf-8", xml_declaration=True)
            self.assertFalse(
                lifecycle_ownership._expected_test_failure(
                    path,
                    lifecycle_ownership.MUTATION_EXPECTED_TESTS["197-W1-mutation-order"],
                )
            )
            results.clear()
            ET.SubElement(
                results,
                "UnitTestResult",
                testName=lifecycle_ownership.CANONICAL_TEST_PREFIX + lifecycle_ownership.EXPECTED_TEST_NAMES[0],
                outcome="Failed",
            )
            ET.ElementTree(root).write(path, encoding="utf-8", xml_declaration=True)
            self.assertTrue(lifecycle_ownership._expected_test_failure(path))

    def test_candidate_identity_requires_reviewable_metadata(self) -> None:
        """Candidate scope rejects unknown or metadata-free rows."""
        candidates = [{"pr": "unknown", "title": "", "merge_sha": "", "surface": "unknown"}]
        self.assertTrue(lifecycle_ownership._candidate_metadata_issues(candidates))
        candidates = [{"pr": "731", "title": "fix lifecycle", "merge_sha": "a" * 40, "surface": "Packages"}]
        self.assertEqual([], lifecycle_ownership._candidate_metadata_issues(candidates))

    def test_gate_uses_reviewed_appendix_labels_for_threshold(self) -> None:
        """Machine suggestions cannot override the reviewed Appendix labels."""
        with tempfile.TemporaryDirectory() as temp:
            plan = Path(temp) / "Plan197.md"
            plan.write_text(
                "Status: W1 audit complete\n"
                "| #731 | fix lifecycle | Packages | local | cross-lifecycle |\n",
                encoding="utf-8",
            )
            candidates = [
                {
                    "pr": "731",
                    "title": "fix lifecycle",
                    "merge_sha": "a" * 40,
                    "surface": "Packages",
                    "suggested_label": "local",
                },
            ]
            with mock.patch.object(lifecycle_ownership, "PLAN", plan):
                check = lifecycle_ownership._gate_check(candidates)
        self.assertEqual("FAIL", check.status)
        self.assertIn("threshold_reached=True", check.detail)


if __name__ == "__main__":
    unittest.main()

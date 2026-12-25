"""Unit tests for fail-closed Windows ROS2 Native scoping on SDK unit tests."""

from __future__ import annotations

from pathlib import Path
import subprocess
import tempfile
import unittest

from Scripts.release import ci_scope
from Scripts.release.regression_checks import test_ci_scope as ci_scope_tests


def _catalog_with_native(native_runs: list[str] | None = None) -> str:
    return ci_scope_tests._catalog_json(
        windows_native=native_runs
        or [
            "Unity.FoxgloveSDK.Tests.FoxRun.FoxRunRos2CustomDtoShapeTests.Sample",
            "A.B.RegisteredTests.T",
        ]
    )


def _commit(repo: Path, files: dict[str, str | bytes], message: str) -> str:
    for rel, content in files.items():
        target = repo / rel
        target.parent.mkdir(parents=True, exist_ok=True)
        if isinstance(content, bytes):
            target.write_bytes(content)
        else:
            target.write_text(content, encoding="utf-8", newline="\n")
    subprocess.run(["git", "-c", "core.autocrlf=false", "add", "-A"], cwd=repo, check=True)
    subprocess.run(
        [
            "git",
            "-c",
            "user.name=Test",
            "-c",
            "user.email=test@example.com",
            "commit",
            "-q",
            "-m",
            message,
        ],
        cwd=repo,
        check=True,
    )
    return subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=repo, text=True).strip()


class CiScopeUnitNativeTests(unittest.TestCase):
    """Verify non-native SDK unit .cs/.cs.meta changes skip windows-ros2-native safely."""

    def _make_base(self, repo: Path) -> str:
        subprocess.run(["git", "init", "-q", str(repo)], check=True)
        sdk_unit = "Packages/dev.unity2foxglove.sdk/Tests/Unit"
        return _commit(
            repo,
            {
                ci_scope.CATALOG_PATH: _catalog_with_native(),
                f"{sdk_unit}/FoxgloveSdk.UnitTests.csproj": (
                    "<Project>\n"
                    "  <ItemGroup>\n"
                    '    <Compile Remove="Ros2ForUnity/**/*.cs;FoxRun/FoxRunRos2*.cs" '
                    'Condition="\'$(IncludeRos2ForUnityAdapter)\' != \'true\' '
                    'and \'$(IncludeRos2ForUnityNative)\' != \'true\'" />\n'
                    "  </ItemGroup>\n"
                    "</Project>\n"
                ),
                f"{sdk_unit}/Harness/TestSources.cs": "namespace H { static class TestSources {} }\n",
                f"{sdk_unit}/Harness/RuntimeHarnessTests.cs": (
                    "[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]\n"
                    "namespace H { public sealed class RuntimeHarnessTests {} }\n"
                ),
                f"{sdk_unit}/Harness/OpenH264SafePairPublisherTests.cs": (
                    "namespace H { public class OpenH264SafePairPublisherTests "
                    "{ void F() { _ = typeof(WrapperHelper); } } }\n"
                ),
                f"{sdk_unit}/Harness/WrapperHelper.cs": (
                    "namespace H { public static class WrapperHelper "
                    "{ public static void Call() { _ = typeof(SharedHelper); } } }\n"
                ),
                f"{sdk_unit}/Harness/SharedHelper.cs": "namespace H { public static class SharedHelper {} }\n",
                f"{sdk_unit}/Harness/RenamedNativeContainer.cs": (
                    "namespace Unity.FoxgloveSDK.Tests.Unit.Ros2ForUnity "
                    "{ public sealed class OtherTests { void Run() { _ = typeof(IndirectLeaf); } } }\n"
                ),
                f"{sdk_unit}/Harness/IndirectLeaf.cs": "namespace H { public static class IndirectLeaf {} }\n",
                f"{sdk_unit}/Harness/InterpHelper.cs": "namespace H { public static class InterpHelper { public static string V() => \"x\"; } }\n",
                f"{sdk_unit}/Harness/NestedInterpHelper.cs": "namespace H { public static class NestedInterpHelper { public static string V() => \"y\"; } }\n",
                f"{sdk_unit}/Harness/NativeInterpUserTests.cs": (
                    "namespace Unity.FoxgloveSDK.Tests.Unit.Ros2ForUnity "
                    "{ public sealed class NativeInterpUserTests "
                    "{ string S(bool c) => $\"a={InterpHelper.V()}:b={$@\"inner={NestedInterpHelper.V()}\"}\"; "
                    "string F(int x) => $\"{(c_ok ? x : 0):N2}\"; bool c_ok; } }\n"
                ),
                f"{sdk_unit}/Harness/PathHelpers.cs": (
                    "namespace H { public static class PathHelpers "
                    "{ public static bool CheckPath(this string value) => value.Length > 0; } }\n"
                ),
                f"{sdk_unit}/Harness/CustomTagAttribute.cs": (
                    "namespace H { public sealed class CustomTagAttribute : System.Attribute {} }\n"
                ),
                f"{sdk_unit}/Harness/NestedRegistered.cs": (
                    "namespace A { namespace B { public sealed class RegisteredTests { public void T() {} } } }\n"
                ),
                f"{sdk_unit}/Harness/中文NativeTests.cs": (
                    "namespace Unity.FoxgloveSDK.Tests.Unit.Ros2ForUnity "
                    "{ public sealed class UnicodeNativeTests { void Run() { _ = typeof(UnicodeHelper); } } }\n"
                ),
                f"{sdk_unit}/Harness/UnicodeHelper.cs": "namespace H { public static class UnicodeHelper {} }\n",
                f"{sdk_unit}/Harness/PureHarnessContractTests.cs": (
                    "namespace H { public sealed class PureHarnessContractTests {} }\n"
                ),
                f"{sdk_unit}/Harness/PureHarnessContractTests.cs.meta": "guid: 00000000000000000000000000000001\n",
                f"{sdk_unit}/Sensors/PointCloudHotPathAllocationTests.cs": (
                    "namespace S { public sealed partial class PointCloudHotPathAllocationTests {} }\n"
                ),
            },
            "base",
        )

    def _eval(self, repo: Path, base: str, head: str) -> bool:
        decision, _ = ci_scope.evaluate_scope(
            repo,
            event="pull_request",
            base=base,
            head=head,
        )
        return decision.windows_ros2_native

    def test_pure_non_native_unit_changes_skip_windows_ros2_native(self) -> None:
        sdk_unit = "Packages/dev.unity2foxglove.sdk/Tests/Unit"
        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp) / "repo"
            base = self._make_base(repo)
            h_mod = _commit(
                repo,
                {f"{sdk_unit}/Sensors/PointCloudHotPathAllocationTests.cs": "namespace S { public sealed partial class PointCloudHotPathAllocationTests { int X; } }\n"},
                "mod pure",
            )
            self.assertFalse(self._eval(repo, base, h_mod))

            h_add = _commit(
                repo,
                {
                    f"{sdk_unit}/Harness/NewAstContractTests.cs": "namespace H { public sealed class NewAstContractTests {} }\n",
                    f"{sdk_unit}/Harness/NewAstContractTests.cs.meta": "guid: 00000000000000000000000000000002\n",
                },
                "add pure",
            )
            self.assertFalse(self._eval(repo, h_mod, h_add))

            h_meta = _commit(
                repo,
                {f"{sdk_unit}/Harness/PureHarnessContractTests.cs.meta": "guid: 00000000000000000000000000000003\n"},
                "meta pure",
            )
            self.assertFalse(self._eval(repo, h_add, h_meta))

            h_str = _commit(
                repo,
                {
                    f"{sdk_unit}/Harness/StringOnlyContractTests.cs": (
                        "namespace H {\n"
                        "#region Don't treat apostrophe as char literal\n"
                        "public sealed class StringOnlyContractTests {\n"
                        '  const string A = "DllImport UNITY_EDITOR_WIN UNITY2FOXGLOVE_ROS2_FOR_UNITY class SharedHelper";\n'
                        '  string B(int x) => $"pure={x:N2} {(x > 0 ? "a" : "b")}";\n'
                        "}\n"
                        "#endregion\n"
                        "}\n"
                    ),
                },
                "string literals and pure interp",
            )
            self.assertFalse(self._eval(repo, h_meta, h_str))

    def test_native_transitive_namespace_substring_preproc_and_unreadable_fail_closed(self) -> None:
        sdk_unit = "Packages/dev.unity2foxglove.sdk/Tests/Unit"
        cases: list[tuple[str, dict[str, str | bytes]]] = [
            ("r2fu_path", {f"{sdk_unit}/Ros2ForUnity/FooTests.cs": "namespace R { class FooTests {} }\n"}),
            ("openh264_path", {f"{sdk_unit}/Harness/OpenH264SafePairPublisherTests.cs": "namespace H { public class OpenH264SafePairPublisherTests { int Y; } }\n"}),
            ("transitive_helper", {f"{sdk_unit}/Harness/SharedHelper.cs": "namespace H { public static class SharedHelper { public static int V; } }\n"}),
            ("native_namespace_unrelated_path", {f"{sdk_unit}/Harness/OtherTests.cs": "namespace Unity.FoxgloveSDK.Tests.Unit.Ros2ForUnity { public sealed class OtherTests {} }\n"}),
            ("native_filter_substring", {f"{sdk_unit}/Harness/PrefixTests.cs": "namespace X { public sealed class MyOpenH264WindowsSafeFileHelperTests {} }\n"}),
            ("dep_of_mismatched_filename_native_class", {f"{sdk_unit}/Harness/IndirectLeaf.cs": "namespace H { public static class IndirectLeaf { public static int Z; } }\n"}),
            ("extension_method_helper", {f"{sdk_unit}/Harness/PathHelpers.cs": "namespace H { public static class PathHelpers { public static bool CheckPath(this string value) => value.Length >= 0; } }\n"}),
            ("interpolated_string_helper", {f"{sdk_unit}/Harness/InterpHelper.cs": "namespace H { public static class InterpHelper { public static string V() => \"z\"; } }\n"}),
            ("nested_interpolated_string_helper", {f"{sdk_unit}/Harness/NestedInterpHelper.cs": "namespace H { public static class NestedInterpHelper { public static string V() => \"w\"; } }\n"}),
            ("attribute_shorthand_decl", {f"{sdk_unit}/Harness/CustomTagAttribute.cs": "namespace H { public sealed class CustomTagAttribute : System.Attribute { int X; } }\n"}),
            ("nested_namespace_registered", {f"{sdk_unit}/Harness/NestedRegistered.cs": "namespace A { namespace B { public sealed class RegisteredTests { public void T() { int Y = 1; } } } }\n"}),
            ("unicode_path_native_test", {f"{sdk_unit}/Harness/中文NativeTests.cs": "namespace Unity.FoxgloveSDK.Tests.Unit.Ros2ForUnity { public sealed class UnicodeNativeTests { int Q; void Run() { _ = typeof(UnicodeHelper); } } }\n"}),
            ("unicode_path_shared_helper", {f"{sdk_unit}/Harness/UnicodeHelper.cs": "namespace H { public static class UnicodeHelper { public static int V; } }\n"}),
            ("delegate_decl", {f"{sdk_unit}/Harness/DelTests.cs": "namespace H { public delegate void MyCb(); public class DelTests {} }\n"}),
            ("operator_decl", {f"{sdk_unit}/Harness/OpTests.cs": "namespace H { public class OpTests { public static int operator +(OpTests a, OpTests b) => 0; } }\n"}),
            ("assembly_attribute", {f"{sdk_unit}/Harness/RuntimeHarnessTests.cs": "namespace H { public sealed class RuntimeHarnessTests {} }\n"}),
            ("csproj_native_only_glob", {f"{sdk_unit}/FoxRun/FoxRunRos2NewTests.cs": "namespace Unity.FoxgloveSDK.Tests.FoxRun { public sealed class FoxRunRos2NewTests {} }\n"}),
            ("interpolated_windows_marker", {f"{sdk_unit}/Harness/InterpMarkerTests.cs": "namespace H { public sealed class InterpMarkerTests { string S() => $\"{OperatingSystem.IsWindows()}\"; } }\n"}),
            ("windows_symlink_fact_usage", {f"{sdk_unit}/Harness/SymlinkUserTests.cs": "namespace H { public sealed class SymlinkUserTests { [WindowsSymlinkFact] public void T() {} } }\n"}),
            ("windows_safe_file_fact_usage", {f"{sdk_unit}/Harness/SafeFileUserTests.cs": "namespace H { public sealed class SafeFileUserTests { [WindowsSafeFileFact] public void T() {} } }\n"}),
            ("unbalanced_brace", {f"{sdk_unit}/Harness/BrokenTests.cs": "namespace H { public class BrokenTests { \n"}),
            ("r2fu_conditional_compile", {f"{sdk_unit}/Harness/PathContractTests.cs": "namespace P { public sealed class PathContractTests {\n#if UNITY2FOXGLOVE_ROS2_FOR_UNITY\nvoid T(){}\n#endif\n} }\n"}),
            ("any_if_directive", {f"{sdk_unit}/Harness/CustomCondTests.cs": "namespace P { public sealed class CustomCondTests {\n#if SOME_FUTURE_SYMBOL\nvoid T(){}\n#endif\n} }\n"}),
            ("raw_string_literal", {f"{sdk_unit}/Harness/RawStrTests.cs": 'namespace P { public sealed class RawStrTests { const string S = """hi"""; } }\n'}),
            ("test_sources", {f"{sdk_unit}/Harness/TestSources.cs": "namespace H { static class TestSources { int Z; } }\n"}),
            ("windows_marker", {f"{sdk_unit}/Harness/WinOnlyTests.cs": "namespace H { class WinOnlyTests { bool B => OperatingSystem.IsWindows(); } }\n"}),
            ("csproj", {f"{sdk_unit}/FoxgloveSdk.UnitTests.csproj": "<Project />\n"}),
            ("non_utf8", {f"{sdk_unit}/Harness/BadEncodingTests.cs": b"\xff\xfe\x00\x00"}),
            ("no_type_decl", {f"{sdk_unit}/Harness/EmptyTests.cs": "// just comment\n"}),
            ("meta_without_cs", {f"{sdk_unit}/Harness/Orphan.cs.meta": "guid: 00000000000000000000000000000004\n"}),
        ]
        for label, files in cases:
            with self.subTest(label=label), tempfile.TemporaryDirectory() as temp:
                repo = Path(temp) / "repo"
                base = self._make_base(repo)
                head = _commit(repo, files, label)
                self.assertTrue(self._eval(repo, base, head), label)

    def test_type_matching_native_catalog_entry_triggers_native(self) -> None:
        sdk_unit = "Packages/dev.unity2foxglove.sdk/Tests/Unit"
        with tempfile.TemporaryDirectory() as temp:
            repo = Path(temp) / "repo"
            base = self._make_base(repo)
            head = _commit(
                repo,
                {f"{sdk_unit}/Harness/MovedCustomDto.cs": "namespace X { public class FoxRunRos2CustomDtoShapeTests {} }\n"},
                "declared native class",
            )
            self.assertTrue(self._eval(repo, base, head))


if __name__ == "__main__":
    unittest.main()

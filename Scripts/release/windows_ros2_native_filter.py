"""Select Windows ROS2 Native tests and verify coverage of omitted cases."""

from __future__ import annotations

import argparse
from collections import Counter, defaultdict
import importlib.util
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET


_NATIVE_TEST_GROUPS = (
    ".Ros2ForUnity.",
    ".FoxRunRos2CustomDtoShapeTests.",
    ".FoxRunRos2CustomMapperGenerationTests.",
    ".FoxRunRos2CustomTypesupportInspectorPresentationTests.",
    ".FoxRunRos2InterfaceDigestTests.",
    ".FoxRunRos2InterfacePackagePreflightTests.",
    ".FoxRunRos2InterfacePackageWriterTests.",
    ".FoxRunRos2NativeBoundaryTests.",
    ".FoxgloveLogHubProviderSessionTests.",
    ".FoxgloveLogHubSchedulingTests.",
    ".FoxgloveLogHubTimeSourceTests.",
    ".ImuInboundTests.",
    ".PointCloud2InboundTests.",
    ".R2fuGuardHelperOptimizationTests.",
    ".OpenH264SafePairPublisherTests.",
    ".OpenH264WindowsSafeFile",
)
_NATIVE_TEST_METHODS = (
    "Unity.FoxgloveSDK.Tests.Unit.FoxRun.FoxRunAggregationEmitterTests."
    "GeneratedAggregatePublisherObserverSideChannelCompilesWithoutCaptureSequenceState",
    "Unity.FoxgloveSDK.Tests.Unit.FoxRun.FoxRunDeclarationModelTests."
    "GeneratedBarePublisherObserverSideChannelCompilesWithoutCaptureSequenceState",
    "Unity.FoxgloveSDK.Tests.Unit.FoxRun.FoxRunInboundTests."
    "FullDuplexRemoteApplyBlocksScheduledHeartbeatUntilLocalMutationButExplicitTriggerBypassesIt",
    "Unity.FoxgloveSDK.Tests.Unit.FoxRun.FoxRunMessagePackDuplexTests."
    "RemoteMessagePackApplyDoesNotMirrorButLaterLocalMutationPublishesOnce",
    "Unity.FoxgloveSDK.UnitTests.FoxRun.FoxRunProviderDiagnosticTests.LogHubWarnOnceUsesStableFailureIdentity",
)
_QUALIFIED_NAME = re.compile(r"[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)+", re.ASCII)
_DISCOVERY_MESSAGE = "TestRequestSender.OnDiscoveryMessageReceived: Received message: "
TestIdentity = tuple[str, str]


def build_filter(root: Path) -> str:
    """Combine the maintained Native groups with the current registered methods."""
    path = Path(__file__).resolve().parents[1] / "validation" / "source_text_inventory_behavior.py"
    spec = importlib.util.spec_from_file_location("_u2f_source_text_inventory_behavior", path)
    if spec is None or spec.loader is None:
        raise RuntimeError(f"Unable to load behavior catalog validator from {path}")
    validator = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(validator)
    registered = {
        name for lane, name in validator.registered_runs(validator.approval_document(root))
        if lane == "windows-ros2-native"
    }
    if not registered or any(not _QUALIFIED_NAME.fullmatch(name) for name in registered):
        raise ValueError("Missing or invalid Windows ROS2 Native behavior registrations")
    clauses = [f"FullyQualifiedName~{group}" for group in _NATIVE_TEST_GROUPS]
    clauses.extend(f"FullyQualifiedName={name}" for name in sorted(registered.union(_NATIVE_TEST_METHODS)))
    return "|".join(clauses)


def _discovered_tests(trace: Path) -> set[TestIdentity]:
    """Read VSTest case IDs from a complete, unfiltered discovery trace."""
    cases = []
    completed = None
    with trace.open(encoding="utf-8-sig") as stream:
        for line in stream:
            _, marker, payload = line.partition(_DISCOVERY_MESSAGE)
            if not marker:
                continue
            message = json.loads(payload)
            if message["MessageType"] == "TestDiscovery.TestFound":
                cases.extend(message["Payload"])
            if message["MessageType"] == "TestDiscovery.Completed":
                if completed is not None:
                    raise ValueError("VSTest reported multiple discovery completions")
                completed = message["Payload"]
                cases.extend(completed["LastDiscoveredTests"] or [])

    if (completed is None or completed["IsAborted"] is not False
            or len(completed["FullyDiscoveredSources"]) != 1
            or completed["PartiallyDiscoveredSources"] or completed["NotDiscoveredSources"]
            or completed["SkippedDiscoverySources"] or not cases or len(cases) != completed["TotalTests"]):
        raise ValueError("VSTest did not report complete Windows Native discovery")
    identities = {(case["Id"], case["FullyQualifiedName"]) for case in cases}
    if len({case_id for case_id, _ in identities}) != len(cases):
        raise ValueError("VSTest reported ambiguous Windows Native case IDs")
    return identities


def _passing_tests(report: Path) -> dict[TestIdentity, Counter[str]]:
    """Read passing TRX identities and preserve repeated theory result rows."""
    root = ET.parse(report).getroot()
    methods = {}
    for case in root.findall("./{*}TestDefinitions/{*}UnitTest"):
        method = case.find("{*}TestMethod")
        if method is None:
            raise ValueError(f"Missing test method in {report.name}")
        name = f"{method.attrib['className']}.{method.attrib['name']}"
        if methods.setdefault(case.attrib["id"], name) != name:
            raise ValueError(f"Ambiguous test method in {report.name}")

    results = root.findall("./{*}Results/{*}UnitTestResult")
    counters = root.find("./{*}ResultSummary/{*}Counters")
    if not results or counters is None or len(results) != int(counters.attrib["total"]):
        raise ValueError(f"Incomplete TRX results in {report.name}")
    passed = defaultdict(Counter)
    unsuccessful = set()
    for row in results:
        case_id = row.attrib["testId"]
        identity = (case_id, methods[case_id])
        if row.attrib["outcome"] == "Passed":
            passed[identity][row.attrib["testName"]] += 1
        else:
            unsuccessful.add(identity)
    return {identity: names for identity, names in passed.items() if identity not in unsuccessful}


def verify_coverage(trace: Path, windows: Path, linux_native: Path, linux_default: Path) -> None:
    """Require Windows results or matching passing results in both hosted configurations."""
    discovered = _discovered_tests(trace)
    omitted = discovered - _passing_tests(windows).keys()
    native = _passing_tests(linux_native)
    missing = omitted - native.keys()
    if missing:
        names = sorted({method for _, method in missing})
        raise ValueError(f"{len(missing)} uncovered Windows Native test IDs: {', '.join(names[:5])}")

    required = Counter()
    for identity in omitted:
        _, method = identity
        required.update({(method, display): count for display, count in native[identity].items()})
    default = Counter()
    for (_, method), cases in _passing_tests(linux_default).items():
        default.update({(method, display): count for display, count in cases.items()})
    difference = required - default
    if difference:
        names = sorted({method for method, _ in difference})
        raise ValueError(f"{difference.total()} result rows lack hosted default coverage: {', '.join(names[:5])}")
    print(f"Verified coverage for {len(discovered)} discovered Windows Native tests "
          f"({len(discovered) - len(omitted)} Windows, {len(omitted)} hosted).")


def main() -> int:
    """Emit the filter or validate a filtered run before accepting its report."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--verify-coverage", nargs=4, type=Path,
                        metavar=("DISCOVERY", "WINDOWS_TRX", "LINUX_NATIVE_TRX", "LINUX_DEFAULT_TRX"))
    options = parser.parse_args()
    if options.verify_coverage is None:
        print(build_filter(Path.cwd()))
        return 0
    try:
        verify_coverage(*options.verify_coverage)
    except (OSError, ValueError, KeyError, TypeError, ET.ParseError) as error:
        print(f"::warning title=Windows Native runs the full suite::Windows Native coverage is unproven: {error}")
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

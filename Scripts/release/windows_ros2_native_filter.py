"""Print the VSTest filter for Windows ROS2 Native xUnit."""

from __future__ import annotations

import importlib.util
from pathlib import Path
import re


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


if __name__ == "__main__":
    print(build_filter(Path.cwd()))

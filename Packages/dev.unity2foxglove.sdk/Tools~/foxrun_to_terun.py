# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Move a Unity project from FoxRun (version 1.9) to Terun (version 1.10).

Close Unity, commit or copy your project, and run:

    python foxrun_to_terun.py <project folder>            shows what would change
    python foxrun_to_terun.py <project folder> --apply    changes it

The tool replaces only names that the packages declare. Your own classes,
namespaces and topic names stay as they are. Every file it changes or deletes
is first copied to TerunMigrationBackup in the project folder. A second run
changes nothing. It needs Python 3.8 or later and no other packages.
"""

import argparse
import os
import re
import shutil
import sys
import time
from pathlib import Path

A = re.ASCII
OLD_INTERFACES = "dev.unity2foxglove.foxrun.ros2.interfaces"
NEW_INTERFACES = "dev.terun.ros2.interfaces"
BACKUP = "TerunMigrationBackup"

# Names of the packages in version 1.9 that code can use, without the four attributes.
NAMES = set("""
ActiveFoxRunDefaultPublishRateHz ActiveFoxRunPublishEncoding ActiveFoxRunSubscriptionSessionPolicy
ActiveFoxRunTransportSession ActualFoxRunManifestHash CaptureFoxRunTransportStatuses
CaptureFoxRunTransportWorkerFinalExits CaptureRetiredFoxRunTransportWorkers ConfigureFoxRunTransports
ConfiguredFoxRunPublishTransportIds ConfiguredFoxRunSubscribeTransportId DefaultFoxRunPublishEncoding
DefaultFoxRunSubscriptionRateHz DrawFoxRunEncoding DrawFoxRunNativeSubscriptionDiagnostics EnableFoxRunInbound
ExpectedFoxRunManifestHash FoxRunAndServiceScanResult FoxRunAttribute FoxRunAttributeSnapshot
FoxRunBridgeCustomDtoBudgetPolicy FoxRunBridgeGeneratedSubscribeBinding FoxRunCanonicalManifest
FoxRunCanonicalTypeNormalizer FoxRunChangeHelper FoxRunCollectionInfoKind FoxRunCollectionKind
FoxRunCompatibilityAnalyzer FoxRunCompatibilityClass FoxRunCompatibilityDecision FoxRunCompatibilityPresence
FoxRunCompatibilityResult FoxRunCompatibilityTopicFinding FoxRunConditionContract FoxRunConditionMemberKind
FoxRunDeliveryDurability FoxRunDeliveryHistory FoxRunDeliveryPolicy FoxRunDeliveryReliability
FoxRunEmissionTypeNameFormatter FoxRunEncoding FoxRunEncodingContract FoxRunEncodingResolver
FoxRunEncodingVariantAvailability FoxRunEnumValue FoxRunEnumValueInfo FoxRunExceptionPolicy FoxRunFieldAttribute
FoxRunFlow FoxRunGeneratedMemberAccess FoxRunGeneratedMemberIdentity FoxRunGeneratedSourceReconciler
FoxRunGeneratedTransportFanoutResult FoxRunGeneratedTransportPublishRequest FoxRunGeneratedTransportTargetResult
FoxRunGenerationDescriptorComparer FoxRunGenerationDescriptorComparison FoxRunGenerationDescriptorConstants
FoxRunGenerationDescriptorJsonWriter FoxRunGenerationDiagnostic FoxRunGenerationMember
FoxRunGenerationMemberDecomposition FoxRunGenerationModel FoxRunGenerationModelValidator FoxRunGenerationType
FoxRunInboundAuthorization FoxRunInboundAuthorizationDiagnostic FoxRunInboundJson FoxRunInboundProtobuf
FoxRunInputDispatchResult FoxRunInputDispatchStatus FoxRunInputRouter FoxRunLoadedSceneContractDescriptor
FoxRunLoadedSceneContractProbe FoxRunLoadedSceneContractSnapshot FoxRunManagerSetupDrawerRegistry
FoxRunManifestBuilder FoxRunManifestContract FoxRunManifestField FoxRunManifestFoxRunSection FoxRunManifestGenerator
FoxRunManifestHash FoxRunManifestHasher FoxRunManifestJsonWriter FoxRunManifestMember FoxRunManifestPolicy
FoxRunManifestRefreshResult FoxRunManifestSections FoxRunManifestSubscriptionBinding FoxRunManifestSubscriptionSection
FoxRunManifestType FoxRunMessageAttribute FoxRunMessageAttributeSnapshot FoxRunMessagePackArtifactBatchCommand
FoxRunNamedArgumentPresence FoxRunNormalizedScheduleInfo FoxRunNormalizedScheduleTuple
FoxRunOrdinaryPayloadContribution FoxRunOrdinaryPayloadRequest FoxRunOrdinaryTransportFanoutResult
FoxRunOriginSnapshot FoxRunPolicy FoxRunProtobufContract FoxRunProtobufContractBuilder FoxRunProtobufContractInput
FoxRunProtobufField FoxRunProtobufFieldInput FoxRunProtobufFieldMetadata FoxRunProtobufFieldNumber
FoxRunProtobufMetadata FoxRunProtobufTypeMetadata FoxRunProtobufWire FoxRunProviderDiagnostics
FoxRunProviderFailureDiagnostic FoxRunPublishSessionChanged FoxRunPublishSessionPolicy FoxRunQosContract
FoxRunQosDiagnosticCode FoxRunQosDurability FoxRunQosHistory FoxRunQosProfile FoxRunQosReliability FoxRunQosResolution
FoxRunRawRecordingChannelDescriptor FoxRunReflectionGenerationMember FoxRunReflectionGenerationModelLowerer
FoxRunReflectionRos2CustomDtoShapeBuilder FoxRunReflectionRos2MessageShapeBuilder FoxRunReflectionTypeShapeBuilder
FoxRunReplaySchemaGuardResult FoxRunReplaySchemaGuardState FoxRunResolvedQos FoxRunResolvedTransportTopology
FoxRunRos2AcceptanceArmStatus FoxRunRos2AcceptanceAttemptSnapshot FoxRunRos2ContractCapability FoxRunRos2ContractKind
FoxRunRos2CopyBudget FoxRunRos2CopyContext FoxRunRos2CustomDtoDiagnostic FoxRunRos2CustomDtoMemberKind
FoxRunRos2CustomDtoMemberShape FoxRunRos2CustomDtoSequenceRepresentation FoxRunRos2CustomDtoShape
FoxRunRos2CustomEnvelopeTimestamp FoxRunRos2CustomIdentity FoxRunRos2CustomNamingPolicy
FoxRunRos2CustomOutboundBudgetExceededException FoxRunRos2CustomOutboundBudgetPolicy
FoxRunRos2CustomOutboundMappingContext FoxRunRos2CustomOutboundMappingPolicy FoxRunRos2CustomPublisherContract
FoxRunRos2CustomTypesupportCatalogRegistry FoxRunRos2CustomTypesupportInspector
FoxRunRos2CustomTypesupportNativePluginBootstrap FoxRunRos2CustomTypesupportReadiness
FoxRunRos2CustomTypesupportTypeMapEntry FoxRunRos2CustomUnixTimestamp FoxRunRos2GeneratedContract
FoxRunRos2GeneratedContractKind FoxRunRos2InterfaceContractLock FoxRunRos2InterfaceDigest
FoxRunRos2InterfaceDigestInput FoxRunRos2InterfaceIdentity FoxRunRos2InterfaceInvalidLockException
FoxRunRos2InterfaceJsonWriter FoxRunRos2InterfaceLock FoxRunRos2InterfacePackageCommand
FoxRunRos2InterfacePackagePreflight FoxRunRos2InterfacePackageRenderer FoxRunRos2InterfacePackageWriteResult
FoxRunRos2InterfacePackageWriter FoxRunRos2InterfaceRenderException FoxRunRos2InterfaceRenderedFile
FoxRunRos2InterfaceRenderedPackage FoxRunRos2InterfaceRevisionRequiredException
FoxRunRos2InterfaceSourcePreflightContract FoxRunRos2InterfaceSourcePreflightDiagnosticCode
FoxRunRos2InterfaceSourcePreflightResult FoxRunRos2InterfaceSourcePreflightState FoxRunRos2MessageMemberKind
FoxRunRos2MessageMemberShape FoxRunRos2MessageShape FoxRunRos2NativeCopyBudgetPolicy FoxRunRos2OwnedLatestSlot
FoxRunRos2QosProfileResolver FoxRunRos2RegistrationError FoxRunRos2RegistrationResult FoxRunRos2ResolvedRoute
FoxRunRos2RouteDiagnosticCode FoxRunRos2RouteEndpoint FoxRunRos2RouteResolution FoxRunRos2RouteResolver
FoxRunRos2SequenceRepresentation FoxRunRos2ShapeDiagnostic FoxRunRos2SubscriptionAcceptanceDiagnostics
FoxRunRos2SubscriptionAcceptanceSnapshot FoxRunRos2SubscriptionBinding FoxRunRos2SubscriptionBindingSnapshot
FoxRunRos2SubscriptionBindingState FoxRunRos2SubscriptionDiagnosticSnapshot FoxRunRos2SubscriptionDiagnosticsInspector
FoxRunRos2SubscriptionRuntimeDiagnostics FoxRunRos2TransportProvider FoxRunScanResult FoxRunScheduleContract
FoxRunSchemaContractInfo FoxRunSchemaFieldInfo FoxRunSchemaInfoRegistry FoxRunSchemaInfoVerification
FoxRunSchemaInfoWriteResult FoxRunSchemaInfoWriter FoxRunSchemaManifestInfo FoxRunSchemaMcapContractMetadata
FoxRunSchemaMcapFieldMetadata FoxRunSchemaMcapMetadata FoxRunSchemaMcapMetadataRecord
FoxRunSchemaSubscriptionBindingInfo FoxRunSchemaTypeInfo FoxRunStream FoxRunStreamInputReservation FoxRunStreamOptions
FoxRunStreamOverflowPolicy FoxRunStreamSample FoxRunStreamStats FoxRunSubscriptionCatalog
FoxRunSubscriptionMaxMessagesPerSecondPerTopic FoxRunSubscriptionMaxPayloadBytes FoxRunSubscriptionSessionChanged
FoxRunSubscriptionSessionPolicy FoxRunTopicSummary FoxRunTransportCapabilities FoxRunTransportContract
FoxRunTransportContributionSource FoxRunTransportDeclaration FoxRunTransportDiagnostic FoxRunTransportDirection
FoxRunTransportDirectionStatus FoxRunTransportEmitterContext FoxRunTransportEmitterContributionRegistry
FoxRunTransportId FoxRunTransportLifecycleState FoxRunTransportObservedState FoxRunTransportProviderDrawerRegistry
FoxRunTransportProviderRegistry FoxRunTransportProviderResolution FoxRunTransportProviderResolutionState
FoxRunTransportPublishResult FoxRunTransportPublishRoute FoxRunTransportRegistrationResult
FoxRunTransportRetirementExitInfo FoxRunTransportRetirementInfo FoxRunTransportRetirementOwner
FoxRunTransportRetirementReservation FoxRunTransportRouteResultState FoxRunTransportSchemaContribution
FoxRunTransportSchemaRequest FoxRunTransportSelection FoxRunTransportSessionCaptureError
FoxRunTransportSessionCaptureFailure FoxRunTransportSessionSnapshot FoxRunTransportStatusSnapshot
FoxRunTransportSubscribeResult FoxRunTransportSubscribeRoute FoxRunTypeContract FoxRunTypeField FoxRunTypeFieldInfo
FoxRunTypeShape FoxRunTypeShapeInfo FoxRunTypeShapeInfoKind FoxRunTypeShapeKind FoxRunUpdatePolicy FoxRun_ApplyAll
FoxRun_PublishAll FoxServiceAttribute FoxServiceDtoDiagnostic FoxServiceDtoReflectionMembers
FoxServiceDtoReflectionValidator FoxServiceDtoRules FoxServiceDtoSide FoxServiceDtoSideExtensions
FoxServiceDtoTypeNames FoxServiceScanEntry FoxServiceScanResult FoxServiceSchemaEmitter FoxServiceSchemaModel
FoxServiceSchemaProperty FoxServiceSchemaReflectionBuilder FoxServiceSourceEmitter FoxrunBuildPreprocess
FoxrunCodeGenerator FoxrunManifestWriter IFoxRunBridgeGeneratedPublishSource IFoxRunBridgeGeneratedSubscribeSource
IFoxRunDetachedRetirementLease IFoxRunGeneratedMemberAccess IFoxRunGeneratedTransportOwnership
IFoxRunGeneratedTransportSession IFoxRunGeneratedTransportSource IFoxRunManagerSetupDrawer
IFoxRunMcapDecoderContribution IFoxRunOrdinaryPayloadMapper IFoxRunRemoteOwnershipSource
IFoxRunRos2CustomPublisherRegistrar IFoxRunRos2CustomPublisherSource IFoxRunRos2CustomSubscriptionSource
IFoxRunRos2CustomTypesupportCatalog IFoxRunRos2SubscriptionRegistrar IFoxRunRos2SubscriptionSource
IFoxRunStreamInputIngress IFoxRunTransportEmitterContribution IFoxRunTransportProvider IFoxRunTransportProviderDrawer
IFoxRunTransportSchemaContributor IFoxRunTransportSession IFoxRunTransportStatusSource
IFoxRunTransportSubscriptionLease IFoxRunWebSocketCaptureSource IsFoxRunInboundAuthorized
LastFoxRunTransportSessionCaptureError PublishFoxRunJsonBytes PublishFoxRunMessagePackBytes
RegisterFoxRunTransportProvider ResolveFoxRunEncoding ResolveFoxRunOutputDirectory
TryPrepareFoxRunMessagePackRecording TryPublishFoxRunMessagePackRecording Unity2FoxgloveFoxRunSummarySection
UnregisterFoxRunTransportProvider WriteFoxRunSectionHashInput
""".split())

ATTRIBUTES = "FoxRunMessage|FoxRunField|FoxRun|FoxService"
USER_TYPES = (
    r"(?:Terun(?:Message|Field|Service)?Attribute"
    r"|Terun(?:Encoding|Flow|Policy|Delivery(?:Reliability|Durability|History)|Stream(?:Sample|Options|OverflowPolicy|Stats)?))\b"
)
COMPONENTS = r"Unity\s*\.\s*FoxgloveSDK\s*\.\s*Components\s*\.\s*"

# A comment, a text or a character. The code between them is what this tool changes.
NOT_CODE = re.compile(
    r"//[^\r\n]*|/\*.*?\*/"
    r"|(?P<holes>(?:\$@|@\$)\"(?:[^\"]|\"\")*\"|\$\"(?:\\.|[^\"\\\r\n])*\")"
    r"|@\"(?:[^\"]|\"\")*\"|\"(?:\\.|[^\"\\\r\n])*\"|'(?:\\.|[^'\\\r\n])+'",
    re.DOTALL,
)
HOLE = re.compile(r"\{\{|\}\}|\{[^{}]*\}")
IDENTIFIER = re.compile(r"(?<![\w@])\w*(?:FoxRun|Foxrun|FoxService)\w*", A)
ATTRIBUTE = re.compile(r"((?:\[|,|\[\s*\w+\s*:)\s*)(" + ATTRIBUTES + r")(?=\s*[\](,])", A)
QUALIFIED_ATTRIBUTE = re.compile(r"(?:global\s*::\s*)?" + COMPONENTS + r"(" + ATTRIBUTES + r")(?=\s*[\](,])", A)
SYMBOLS = (
    (re.compile(r"\bUNITY2FOXGLOVE_FOXRUN_", A), "TERUN_"),
    (re.compile(r"\bFOXRUN(?=[A-Z0-9]*\d)", A), "TERUN"),
    (re.compile(r"\bFOXSERVICE(?=[A-Z0-9]*\d)", A), "TERUNSERVICE"),
)
ROS2_NAMES = (
    (re.compile(r"\bunity2foxglove_foxrun_", A), "terun_"),
    (re.compile(r"\bUnity2Foxglove\.FoxRun\.CustomRos2Typesupport\b", A), "Terun.CustomRos2Typesupport"),
)
ENVELOPE = re.compile(r"(?<=\.)(F|f)oxrun_(?=origin_id|sequence|stamp|has_)", A)
PANEL = (("foxrun-publish-panel", "terun-publish-panel"), ("FoxRun Publish", "Terun Publish"), ("FoxRunPublish", "TerunPublish"))


def renamed(name):
    """Return the new form of one old name."""

    return name.replace("FoxRun", "Terun").replace("Foxrun", "Terun").replace("FoxService", "TerunService")


def rename_code(code):
    """Rename the names of the packages in a piece of C# without comments and texts."""

    code = QUALIFIED_ATTRIBUTE.sub(lambda match: "global::Terun." + renamed(match[1]), code)
    code = ATTRIBUTE.sub(lambda match: match[1] + renamed(match[2]), code)
    code = IDENTIFIER.sub(
        lambda match: renamed(match[0]) if match[0] in NAMES or match[0].startswith(("FoxRun_Publish_", "FoxRun_Apply_")) else match[0],
        code,
    )
    for pattern, new in SYMBOLS + ROS2_NAMES:
        code = pattern.sub(new, code)
    code = ENVELOPE.sub(lambda match: ("T" if match[1] == "F" else "t") + "erun_", code)
    code = re.sub(r"(using\s+static\s+|using\s+\w+\s*=\s*)(?:global\s*::\s*)?" + COMPONENTS + "(?=" + USER_TYPES + ")", r"\1Terun.", code, flags=A)
    return re.sub(r"(?<![\w.])(?:global\s*::\s*)?" + COMPONENTS + "(?=" + USER_TYPES + ")", "global::Terun.", code, flags=A)


def split(text):
    """Return the pieces of a C# file as (is code, text, is an interpolated text)."""

    at, pieces = 0, []
    for match in NOT_CODE.finditer(text):
        pieces.append((True, text[at:match.start()], False))
        pieces.append((False, match[0], bool(match["holes"])))
        at = match.end()
    pieces.append((True, text[at:], False))
    return pieces


def only_code(text):
    """Return a C# file with every comment and text blanked out at the same length."""

    return "".join(piece if code else re.sub(r"[^\r\n]", " ", piece) for code, piece, _ in split(text))


def add_import(text):
    """Add ``using Terun;`` to a file that uses one of the types in that namespace."""

    code = only_code(text)
    uses = re.search(r"(?<![\w.])" + USER_TYPES + r"|(?:\[|,|\[\s*\w+\s*:)\s*Terun(?:Message|Field|Service)?(?=\s*[\](,])", code, A)
    if not uses or re.search(r"(?m)^[ \t]*using\s+Terun\s*;", code):
        return text
    end = "\r\n" if "\r\n" in text else "\n"
    places = [match.start() for match in re.finditer(r"(?m)^(?:\xef\xbb\xbf)?[ \t]*using\s+Unity\s*\.\s*FoxgloveSDK\s*\.\s*Components\s*;", code)]
    places = [place + 3 if code.startswith("\xef\xbb\xbf", place) else place for place in places]
    if not places:
        skip = re.compile(r"[ \t]*(?:#(?:define|undef|pragma|nullable)\b[^\r\n]*|extern\s+alias\b[^\r\n]*)?(?:\r?\n|$)")
        at = 3 if code.startswith("\xef\xbb\xbf") else 0
        while at < len(code) and skip.match(code, at) and skip.match(code, at).end() > at:
            at = skip.match(code, at).end()
        places = [at]
    for place in reversed(places):
        indent = re.match(r"[ \t]*", code[place:])[0]
        text = text[:place] + indent + "using Terun;" + end + text[place:]
    return text


def migrate_csharp(text):
    """Return a C# file with the new names."""

    result = []
    for code, piece, holes in split(text):
        if code:
            piece = rename_code(piece)
        elif holes:
            piece = HOLE.sub(lambda match: rename_code(match[0]), piece)
        elif piece.startswith("/"):
            piece = IDENTIFIER.sub(lambda match: renamed(match[0]) if match[0] in NAMES else match[0], piece)
        result.append(piece)
    # A text can stand between two parts of one attribute or import, so look at the whole file once more.
    changed = "".join(result)
    return add_import(changed) if changed != text else text


def old_text_lines(text):
    """Return the lines with a text that has the old name. The text can name something of the packages."""

    line, lines = 1, []
    for code, piece, _ in split(text):
        if not code and not piece.startswith("/"):
            lines += [line + piece.count("\n", 0, match.start()) for match in re.finditer(r"fox_?run|foxservice", piece, re.IGNORECASE)]
        line += piece.count("\n")
    return sorted(set(lines))


def migrate_symbols(text):
    """Return a settings file with the new defines, diagnostic codes and assembly names."""

    for pattern, new in SYMBOLS + ROS2_NAMES:
        text = pattern.sub(new, text)
    return text


def migrate_settings(text):
    """Return the settings of the ROS 2 interfaces with the new names."""

    return migrate_symbols(IDENTIFIER.sub(lambda match: renamed(match[0]), text))


def migrate_layout(text):
    """Return a Foxglove layout with the new name of the publish panel."""

    def panel(match):
        """Rename one panel id."""

        name = match[0]
        for old, new in PANEL:
            name = name.replace(old, new)
        return name

    return re.sub(r"\"[^\"\\]*FoxRunPublish![^\"\\]*\"", panel, text)


def own_package(folder):
    """Tell whether a folder in Packages belongs to Unity2Foxglove."""

    return re.match(r"dev\.(unity2foxglove|terun)(\.|$)", folder.name, re.IGNORECASE) is not None


def project_files(project):
    """Yield the files of the user in Assets and in the packages of the project."""

    roots = [project / "Assets"]
    packages = project / "Packages"
    roots += sorted(path for path in packages.iterdir() if path.is_dir() and not path.is_symlink() and not own_package(path))
    for root in roots:
        for folder, folders, names in os.walk(root):
            folders[:] = sorted(name for name in folders if name != ".git" and not os.path.islink(os.path.join(folder, name)))
            for name in sorted(names):
                yield Path(folder) / name


def read(path):
    """Read a file so that writing it back keeps every byte that did not change."""

    return path.read_bytes().decode("latin-1")


def plan(project, layouts):
    """Return the new texts, the files to delete, the files to move and the hints."""

    texts, deleted, moved, hints = {}, [], {}, []

    def change(path, migrate):
        """Remember the new text of a file."""

        text = read(path)
        new = migrate(text)
        if new != text:
            texts[path] = new
        return new

    evidence = project / "ProjectSettings" / "Unity2FoxgloveSchemaEvidenceSettings.asset"
    root = re.search(r"(?m)^\s*_currentEvidenceRoot: *(\S.*?)\s*$", read(evidence)) if evidence.is_file() else None
    manifests = (root[1].strip("'\"/") if root else "Assets/Generated") + "/FoxRun"
    generated = re.compile(r"_FoxRun\.g\.cs(\.meta)?$")
    for path in project_files(project):
        inside = path.relative_to(project).as_posix()
        if generated.search(path.name) or inside in ("Assets/FoxRun_link.xml", "Assets/FoxRun_link.xml.meta"):
            deleted.append(path)
        elif inside == manifests + ".meta" or inside.startswith(manifests + "/"):
            deleted.append(path)
        elif path.suffix == ".cs":
            text = change(path, migrate_csharp)
            lines = old_text_lines(text)
            if lines:
                hints.append(f"{inside}: a text still has the old name, line {', '.join(map(str, lines))}")
        elif path.suffix in (".asmdef", ".asmref", ".rsp", ".ruleset"):
            change(path, migrate_symbols)

    for name in (".editorconfig", "Directory.Build.props", "ProjectSettings/ProjectSettings.asset"):
        if (project / name).is_file():
            change(project / name, migrate_symbols)
    settings = project / "ProjectSettings" / "FoxRunRos2InterfacePackageSettings.asset"
    if settings.is_file():
        change(settings, migrate_settings)
        moved[settings] = settings.with_name("TerunRos2InterfacePackageSettings.asset")

    def migrate_manifest(text):
        """Rename the interface packages, except an entry for a folder that does not exist under the new name."""

        def entry(match):
            """Rename one entry."""

            new = match[0].replace(OLD_INTERFACES, NEW_INTERFACES)
            local = re.search(r":\s*\"file:([^\"]+)\"", new)
            if local and not (project / "Packages" / local[1]).exists():
                hints.append("Packages/manifest.json: install the new package and replace this entry: " + match[0].strip().rstrip(","))
                return match[0]
            return new

        return re.sub(r"[^\r\n]*" + re.escape(OLD_INTERFACES) + r"[^\r\n]*", entry, text)

    for line in change(project / "Packages" / "manifest.json", migrate_manifest).splitlines():
        if re.search(r"dev\.(unity2foxglove|terun)\.[^#]*#v?(0|1\.[0-9])\.", line):
            hints.append("Packages/manifest.json: this entry still points to an old version: " + line.strip().rstrip(","))
    for folder in sorted((project / "Packages").iterdir()):
        if folder.is_dir() and folder.name.lower().startswith("dev.unity2foxglove.foxrun"):
            hints.append(f"Packages/{folder.name}: delete this folder, generate your ROS 2 interfaces again and build the type support and the other ROS 2 nodes with them")

    for layout in layouts:
        change(layout, migrate_layout)
    return texts, deleted, moved, hints


def apply(project, texts, deleted, moved):
    """Copy the old files to the backup folder and write the new state."""

    backup = project / BACKUP / time.strftime("%Y%m%d-%H%M%S")
    for path in sorted({*texts, *deleted, *moved}):
        inside = path.relative_to(project) if project in path.parents else Path("layouts") / path.name
        (backup / inside).parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(path, backup / inside)
    for path, text in texts.items():
        path.write_bytes(text.encode("latin-1"))
    for path, target in moved.items():
        os.replace(path, target)
    for path in deleted:
        path.unlink()
    for folder in sorted({path.parent for path in deleted}, key=lambda path: len(path.parts), reverse=True):
        if folder.is_dir() and not any(folder.iterdir()):
            folder.rmdir()
    return backup


def main(arguments=None):
    """Run the command line."""

    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("project", type=Path, help="the folder that contains Assets, Packages and ProjectSettings")
    parser.add_argument("--apply", action="store_true", help="change the project")
    parser.add_argument("--layout", type=Path, action="append", default=[], help="a Foxglove layout file, can be given more than once")
    options = parser.parse_args(arguments)
    project = options.project.resolve()
    if not (project / "Assets").is_dir() or not (project / "Packages" / "manifest.json").is_file():
        parser.error(f"{project} is not a Unity project")
    for layout in options.layout:
        if not layout.is_file():
            parser.error(f"{layout} does not exist")
    if options.apply and (project / "Temp" / "UnityLockfile").exists():
        parser.error("close Unity first (after a crash, delete Temp/UnityLockfile)")

    texts, deleted, moved, hints = plan(project, [layout.resolve() for layout in options.layout])
    word = "" if options.apply else "would "
    for path in sorted(texts):
        print(f"{word}change  {path.relative_to(project).as_posix() if project in path.parents else path}")
    for path in deleted:
        print(f"{word}delete  {path.relative_to(project).as_posix()}  (generated, Unity writes it again)")
    for path, target in moved.items():
        print(f"{word}move    {path.relative_to(project).as_posix()} -> {target.name}")
    for hint in hints:
        print("check:  " + hint)
    if not (texts or deleted or moved):
        print("Nothing to change.")
    elif options.apply:
        print(f"Done. The old files are in {apply(project, texts, deleted, moved)}")
    else:
        print("Nothing was written. Run it again with --apply to change these files.")
    return 0


if __name__ == "__main__":
    sys.exit(main())

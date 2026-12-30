; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
TERUN200 | Terun | Error | Terun inbound arrays and aggregate members are not supported.
TERUN202 | Terun | Warning | Subscribe member names should communicate input-port authority.
TERUN203 | Terun | Error | Terun inbound targets must be writable.
TERUN215 | Terun | Error | TerunStream<T> must be one initialized Subscribe field with stream-safe arguments.
TERUN216 | Terun | Error | TerunStream<T> fields must have a non-null initializer.
TERUN600 | Terun | Error | Terun mode must be Publish, Subscribe, or PublishAndSubscribe.
TERUN602 | Terun | Error | Terun Encoding must be inherit, json, or protobuf.
TERUN603 | Terun | Error | Terun ProtobufFieldNumber must be a legal non-reserved tag or zero for automatic assignment.
TERUN604 | Terun | Error | Same-topic Terun members cannot mix Encoding declarations.
TERUN605 | Terun | Error | Terun ProtobufFieldNumber values must be unique per topic.
TERUN609 | Terun | Error | Terun Trigger cannot be combined with an explicit Hz.
TERUN610 | Terun | Error | Generated Terun method conflicts with an existing member.
TERUN616 | Terun | Error | Typed MessagePack requires a supported bounded recursive value shape and signed Int32 enum values.
TERUN617 | Terun | Error | Explicit MessagePack cannot use Protobuf-only field-number metadata.
TERUN618 | Terun | Error | Explicit MessagePack subscribe topics cannot mix ordinary and stream members or contain multiple streams.
TERUN619 | Terun | Error | Explicit multi-member MessagePack directions require one normalized schedule tuple.
TERUN620 | Terun | Error | Terun transport Provider selection invalid.
TERUN621 | Terun | Error | Terun directional transport selection invalid.
TERUN622 | Terun | Error | Terun delivery policy contains an invalid axis or depth.
TERUN623 | Terun | Error | Terun declaring host identity cannot be represented by the generated partial-class contract.
TERUNSERVICE010 | TerunService | Error | TerunService declaring host identity cannot be represented by the generated partial-class contract.

### Removed Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
TERUN023 | Terun | Error | Retired; renumbered as TERUN600 and permanently reserved.
TERUN024 | Terun | Error | Retired; renumbered as TERUN200 and permanently reserved.
TERUN025 | Terun | Warning | Retired; renumbered as TERUN201 and permanently reserved.
TERUN026 | Terun | Warning | Retired; renumbered as TERUN400 and permanently reserved.
TERUN027 | Terun | Warning | Retired; renumbered as TERUN202 and permanently reserved.
TERUN028 | Terun | Error | Retired; renumbered as TERUN203 and permanently reserved.
TERUN029 | Terun | Error | Retired; renumbered as TERUN601 and permanently reserved.
TERUN030 | Terun | Error | Retired; renumbered as TERUN602 and permanently reserved.
TERUN031 | Terun | Error | Retired; renumbered as TERUN603 and permanently reserved.
TERUN032 | Terun | Error | Retired; renumbered as TERUN604 and permanently reserved.
TERUN033 | Terun | Error | Retired; renumbered as TERUN605 and permanently reserved.
TERUN034 | Terun | Error | Retired; renumbered as TERUN401 and permanently reserved.
TERUN035 | Terun | Error | Retired; renumbered as TERUN204 and permanently reserved.
TERUN036 | Terun | Error | Retired; renumbered as TERUN205 and permanently reserved.
TERUN037 | Terun | Error | Retired; renumbered as TERUN206 and permanently reserved.
TERUN038 | Terun | Error | Retired; renumbered as TERUN207 and permanently reserved.
TERUN039 | Terun | Error | Retired; renumbered as TERUN208 and permanently reserved.
TERUN040 | Terun | Error | Retired; renumbered as TERUN209 and permanently reserved.
TERUN041 | Terun | Error | Retired; renumbered as TERUN210 and permanently reserved.
TERUN042 | Terun | Error | Retired; renumbered as TERUN211 and permanently reserved.
TERUN043 | Terun | Error | Retired; renumbered as TERUN212 and permanently reserved.
TERUN044 | Terun | Warning | Retired; renumbered as TERUN213 and permanently reserved.

; Reserved before release. These are comments instead of Removed Rules rows
; because Roslyn release tracking permits removal rows only for shipped rules.
; TERUN201 | Terun | Warning | Retired before release; subscription policy now applies symmetrically and this ID is permanently reserved.
; TERUN205 | Terun | Error | Retired before release; Ros2Native is now a legal Subscribe or PublishAndSubscribe Source and this ID remains permanently reserved.
; TERUN206 | Terun | Error | Retired before release; directional Encoding legality now uses TERUN612 and this ID remains permanently reserved.
; TERUN214 | Terun | Error | Retired before release; directional Source legality now uses TERUN612 and this ID remains permanently reserved.
; TERUN213 | Terun | Warning | Retired before release; explicit QoS without a ROS 2 direction now fails with TERUN614 and this ID remains permanently reserved.
; TERUN400 | Terun | Warning | Retired before release; valid PublishAndSubscribe is an explicit flow and ownership guidance belongs in documentation, so this ID remains permanently reserved.
; TERUN401 | Terun | Error | Retired before release; directional profiles resolve full-duplex encodings independently and this ID remains permanently reserved.
; TERUN601 | Terun | Error | Retired before release with the removed Unless declaration and remains permanently reserved.
; TERUN204, TERUN207-TERUN212, TERUN402, TERUN606-TERUN608, and TERUN611-TERUN615 are retired before release with the removed closed transport model and remain permanently reserved.


### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
FOXCOMP001 | ComponentMessagePack | Warning | Duplicate effective wire member name; type is unavailable.
FOXCOMP002 | ComponentMessagePack | Info | Unsupported typed MessagePack member or shape; type is unavailable.
FOXCOMP003 | ComponentMessagePack | Warning | Invalid or conflicting FoxgloveSchema declaration; type is unavailable.
FOXCOMP004 | ComponentMessagePack | Info | Open polymorphic, converter, or extension-data shape cannot be inferred.
FOXCOMP005 | ComponentMessagePack | Error | Component MessagePack generator invariant failure; output fails closed.


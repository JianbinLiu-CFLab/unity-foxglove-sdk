; Shipped analyzer releases
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

## Release 1.4.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
TERUN001 | Terun | Error | Class must be declared partial to use [Terun].
TERUN002 | Terun | Error | Same Terun topic has conflicting SchemaName values.
TERUN003 | Terun | Warning | Terun field names collide after stripping leading underscores.
TERUN004 | Terun | Error | [Terun] on a multi-variable field declaration is unsupported.
TERUN005 | Terun | Warning | Same-topic Terun members mix PublishMode, ChangeEpsilon, or ForceIntervalSeconds.
TERUN006 | Terun | Error | Unsupported or non-canonical Terun member type.
TERUN007 | Terun | Warning | Generic Terun declaring type or member type may be unsafe for IL2CPP contract governance.
TERUN008 | Terun | Error | Terun topic must be absolute and start with '/'.
TERUN009 | Terun | Warning | RateHz <= 0 disables scheduled publishing unless trigger-only.
TERUN010 | Terun | Warning | Binary/blob values are unsupported in the Terun contract path.
TERUN011 | Terun | Error | Terun declaring class name is required.
TERUN012 | Terun | Error | Terun member name is required.
TERUN013 | Terun | Error | Terun publish mode must be between 0 and 3.
TERUN014 | Terun | Error | Terun member kind must be field or property.
TERUN015 | Terun | Error | Terun conditional gate member is missing or invalid.
TERUN016 | Terun | Error | Terun conditional gate member must be bool.
TERUN017 | Terun | Error | Same-topic Terun members mix When or Unless conditional gates.
TERUN018 | Terun | Error | [TerunField] requires an enclosing [TerunMessage] type.
TERUN019 | Terun | Error | Aggregate and field-level Terun members cannot share one topic.
TERUN020 | Terun | Error | Aggregate array fields are not supported yet.
TERUN021 | Terun | Error | [TerunField] cannot be applied to static members.
TERUN022 | Terun | Error | Aggregate JSON field names must be unique per topic.
TERUN023 | Terun | Error | Terun mode must be PublishOnly, SubscribeOnly, or PublishAndSubscribe.
TERUN024 | Terun | Error | Terun inbound arrays and aggregate members are not supported.
TERUN025 | Terun | Warning | SubscribeOnly ignores publish timing options.
TERUN026 | Terun | Warning | PublishAndSubscribe requires explicit authority ownership.
TERUN027 | Terun | Warning | SubscribeOnly member names should communicate input-port authority.
TERUN028 | Terun | Error | Terun inbound targets must be writable.
TERUN029 | Terun | Error | Terun Unless conditional gate member is missing or invalid.
TERUN030 | Terun | Error | Terun Encoding must be inherit, json, or protobuf.
TERUN031 | Terun | Error | Terun ProtobufFieldNumber must be a legal non-reserved tag or zero for automatic assignment.
TERUN032 | Terun | Error | Same-topic Terun members cannot mix Encoding declarations.
TERUN033 | Terun | Error | Terun ProtobufFieldNumber values must be unique per topic.
TERUN034 | Terun | Error | PublishAndSubscribe requires an explicit Protobuf or Json Encoding.
TERUN035 | Terun | Error | Terun SubscriptionProvider must be a known provider value.
TERUN036 | Terun | Error | Ros2Native is supported only for SubscribeOnly members.
TERUN037 | Terun | Error | Ros2Native cannot declare JSON or Protobuf Encoding.
TERUN038 | Terun | Error | Native message type must implement ROS2.Message from ros2cs_common.
TERUN039 | Terun | Error | Native message type requires a public parameterless constructor.
TERUN040 | Terun | Error | Native message type must be declared directly in a package msg namespace.
TERUN041 | Terun | Error | Explicit SchemaName must match the validated canonical ROS type.
TERUN042 | Terun | Error | Native message graph cannot be deep-copied safely.
TERUN043 | Terun | Error | Native generation requires the optional Native assembly reference.
TERUN044 | Terun | Warning | Ros2Qos is ignored for explicit WebSocket-only subscriptions.
TERUNSERVICE001 | TerunService | Error | TerunService name must be non-empty and absolute.
TERUNSERVICE002 | TerunService | Error | TerunService method signature is unsupported.
TERUNSERVICE003 | TerunService | Error | TerunService request type is unsupported.
TERUNSERVICE004 | TerunService | Error | TerunService response type is unsupported.
TERUNSERVICE005 | TerunService | Error | TerunService name is duplicated.
TERUNSERVICE006 | TerunService | Warning | TerunService schema metadata is omitted and generated defaults are used.
TERUNSERVICE007 | TerunService | Warning | TerunService DTO member is ignored or only partially serializable.
TERUNSERVICE008 | TerunService | Error | TerunService DTO graph is recursive.
TERUNSERVICE009 | TerunService | Warning | TerunService DTO graph exceeds the conservative validation depth limit.

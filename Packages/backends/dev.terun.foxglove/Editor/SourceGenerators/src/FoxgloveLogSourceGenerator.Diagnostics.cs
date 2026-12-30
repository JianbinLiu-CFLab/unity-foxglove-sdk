// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/SourceGenerators
// Purpose: Terun and TerunService Roslyn diagnostic descriptors.

using Microsoft.CodeAnalysis;

namespace Unity.FoxgloveSDK.SourceGenerators
{
    /// <summary>
    /// Container for all Terun-specific Roslyn diagnostic descriptors.
    /// </summary>
    internal static class Diags
    {
        // Legacy Terun diagnostic IDs 023 through 044 and unshipped IDs 201, 205, 206, 214, 400, 401, and 601 are permanently retired and must never be reused.

        #region Terun publish diagnostics (TERUN001-199)

        /// <summary>TERUN001: class must be <c>partial</c> to host <c>[Terun]</c> members.</summary>
        public static readonly DiagnosticDescriptor NotPartial = new DiagnosticDescriptor(
            "TERUN001", "Class not partial",
            "Class '{0}' must be declared partial to use [Terun]",
            "Terun", DiagnosticSeverity.Error, true);

        /// <summary>TERUN002: same topic has conflicting <c>SchemaName</c> across different fields.</summary>
        public static readonly DiagnosticDescriptor TopicConflict = new DiagnosticDescriptor(
            "TERUN002", "Topic schema conflict",
            "Topic '{0}' has conflicting SchemaName values across fields",
            "Terun", DiagnosticSeverity.Error, true);

        /// <summary>TERUN003: field names collide after stripping leading underscores.</summary>
        public static readonly DiagnosticDescriptor NameConflict = new DiagnosticDescriptor(
            "TERUN003", "Field name collision",
            "{0}: field names collide after stripping underscores",
            "Terun", DiagnosticSeverity.Warning, true);

        /// <summary>TERUN004: multi-variable field declaration with <c>[Terun]</c> is unsupported.</summary>
        public static readonly DiagnosticDescriptor MultiVariableDeclaration = new DiagnosticDescriptor(
            "TERUN004", "Multi-variable field declaration",
            "[Terun] on a field declaration with multiple variables is not supported. Split into separate declarations.",
            "Terun", DiagnosticSeverity.Error, true);

        /// <summary>TERUN005: same-topic members have mixed publish policy settings.</summary>
        public static readonly DiagnosticDescriptor MixedTopicPolicy = new DiagnosticDescriptor(
            "TERUN005", "Mixed same-topic Policy policy",
            "Topic '{0}' has mixed Policy, Hz, or Tolerance values",
            "Terun", DiagnosticSeverity.Warning, true);

        public static readonly DiagnosticDescriptor UnsupportedCanonicalType = new DiagnosticDescriptor(
            "TERUN006", "Unsupported Terun type",
            "{0}: member type is not a canonical built-in Terun contract type",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor GenericType = new DiagnosticDescriptor(
            "TERUN007", "Generic Terun type",
            "{0}: generic Terun types may be unsafe for IL2CPP contract governance",
            "Terun", DiagnosticSeverity.Warning, true);

        public static readonly DiagnosticDescriptor NonAbsoluteTopic = new DiagnosticDescriptor(
            "TERUN008", "Terun topic must be absolute",
            "{0}: Terun topic must start with '/'",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor DisabledRate = new DiagnosticDescriptor(
            "TERUN009", "Terun scheduled publishing disabled",
            "{0}: Hz must be finite and positive when an explicit cadence is required",
            "Terun", DiagnosticSeverity.Warning, true);

        public static readonly DiagnosticDescriptor BinaryType = new DiagnosticDescriptor(
            "TERUN010", "Binary Terun values unsupported",
            "{0}: binary/blob values are not supported in the Terun contract path",
            "Terun", DiagnosticSeverity.Warning, true);

        public static readonly DiagnosticDescriptor MissingClassName = new DiagnosticDescriptor(
            "TERUN011", "Terun declaring class name required",
            "{0}: Terun declaring class name is required",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor MissingMemberName = new DiagnosticDescriptor(
            "TERUN012", "Terun member name required",
            "{0}: Terun member name is required",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor InvalidPolicy = new DiagnosticDescriptor(
            "TERUN013", "Terun policy out of range",
            "{0}: Terun Policy must be FixedRate, Change, or Trigger",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor InvalidMemberKind = new DiagnosticDescriptor(
            "TERUN014", "Terun member kind invalid",
            "{0}: Terun member kind must be field or property",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor ConditionMissing = new DiagnosticDescriptor(
            "TERUN015", "Terun condition member missing",
            "{0}: Terun OnlyIf condition member could not be resolved",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor ConditionNotBool = new DiagnosticDescriptor(
            "TERUN016", "Terun condition member must be bool",
            "{0}: Terun condition member must be bool",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor MixedTopicConditions = new DiagnosticDescriptor(
            "TERUN017", "Mixed same-topic conditional gates",
            "Topic '{0}' has mixed OnlyIf values across Terun members",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor AggregateFieldWithoutMessage = new DiagnosticDescriptor(
            "TERUN018", "TerunField requires TerunMessage",
            "[TerunField] member must be declared inside a type annotated with [TerunMessage]",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor MixedAggregateTopic = new DiagnosticDescriptor(
            "TERUN019", "Mixed aggregate and field-level topic",
            "{0}: topic cannot mix TerunMessage aggregate fields with field-level Terun members",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor AggregateArrayUnsupported = new DiagnosticDescriptor(
            "TERUN020", "Aggregate array fields unsupported",
            "{0}: Terun aggregate array fields are not supported yet",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor StaticAggregateMember = new DiagnosticDescriptor(
            "TERUN021", "Static aggregate member unsupported",
            "[TerunField] cannot be applied to static members",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor DuplicateAggregateJsonName = new DiagnosticDescriptor(
            "TERUN022", "Duplicate aggregate JSON field",
            "{0}: aggregate topic has duplicate JSON field names",
            "Terun", DiagnosticSeverity.Error, true);

        #endregion

        #region Terun Subscribe diagnostics (TERUN200-399)

        public static readonly DiagnosticDescriptor UnsupportedInboundShape = new DiagnosticDescriptor(
            "TERUN200", "Unsupported Terun inbound shape",
            "{0}: Terun inbound arrays and aggregate members are not supported",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor InboundNaming = new DiagnosticDescriptor(
            "TERUN202", "Terun inbound naming",
            "{0}: Subscribe member name should communicate input-port authority",
            "Terun", DiagnosticSeverity.Warning, true);

        public static readonly DiagnosticDescriptor InboundTargetNotWritable = new DiagnosticDescriptor(
            "TERUN203", "Terun inbound target is not writable",
            "Terun inbound fields must not be readonly and properties must have a setter",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor SharedInboundTargetNotWritable = new DiagnosticDescriptor(
            "TERUN203", "Terun inbound target is not writable",
            "{0}",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor InvalidStreamDeclaration = new DiagnosticDescriptor(
            "TERUN215", "Terun stream declaration invalid",
            "{0}: TerunStream<T> must be one non-static field with exactly one Subscribe declaration and no Targets, Policy, Hz, Tolerance, or OnlyIf",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor StreamInitializerMissing = new DiagnosticDescriptor(
            "TERUN216", "Terun stream initializer missing",
            "{0}: TerunStream<T> fields must have a non-null initializer",
            "Terun", DiagnosticSeverity.Error, true);

        #endregion

        #region Terun cross-direction diagnostics (TERUN600+)

        public static readonly DiagnosticDescriptor InvalidTerunFlow = new DiagnosticDescriptor(
            "TERUN600", "Terun mode out of range",
            "{0}: Terun mode must be Publish, Subscribe, or PublishAndSubscribe",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor InvalidEncoding = new DiagnosticDescriptor(
            "TERUN602", "Terun Encoding invalid",
            "{0}: Terun Encoding must be omitted, Protobuf, JSON, or MessagePack",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor InvalidProtobufFieldNumber = new DiagnosticDescriptor(
            "TERUN603", "Terun Protobuf field number invalid",
            "{0}: Terun ProtobufFieldNumber must be 0 or a legal non-reserved Protobuf field number",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor MixedTopicEncoding = new DiagnosticDescriptor(
            "TERUN604", "Mixed same-topic Encoding",
            "Topic '{0}' has mixed Terun Encoding declarations",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor DuplicateProtobufFieldNumber = new DiagnosticDescriptor(
            "TERUN605", "Duplicate Terun Protobuf field number",
            "{0}: Terun topic contains a duplicate ProtobufFieldNumber",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor TriggerRateConflict = new DiagnosticDescriptor(
            "TERUN609", "Terun Trigger rate conflict",
            "{0}: Terun Trigger cannot be combined with an explicit Hz",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor GeneratedMethodConflict = new DiagnosticDescriptor(
            "TERUN610", "Generated Terun method conflicts with an existing member",
            "{0}: generated Terun method '{1}' conflicts with an existing member",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor UnsupportedMessagePackShape = new DiagnosticDescriptor(
            "TERUN616", "Terun typed MessagePack shape unsupported",
            "{0}",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor MessagePackProtobufFieldNumber = new DiagnosticDescriptor(
            "TERUN617", "MessagePack cannot use Protobuf field metadata",
            "{0}",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor MessagePackInboundTopology = new DiagnosticDescriptor(
            "TERUN618", "MessagePack inbound topic topology incompatible",
            "{0}",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor MessagePackSchedule = new DiagnosticDescriptor(
            "TERUN619", "MessagePack topic schedule incompatible",
            "{0}",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor InvalidTransportSelection = new DiagnosticDescriptor(
            "TERUN620", "Terun transport Provider selection invalid",
            "{0}",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor InvalidDirectionalTransport = new DiagnosticDescriptor(
            "TERUN621", "Terun directional transport selection invalid",
            "{0}",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor InvalidDeliveryPolicy = new DiagnosticDescriptor(
            "TERUN622", "Terun delivery policy invalid",
            "{0}",
            "Terun", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor UnsupportedHostIdentity = new DiagnosticDescriptor(
            "TERUN623", "Terun declaring host identity unsupported",
            "Terun declaring host identity cannot be represented by the generated partial-class contract: {0}",
            "Terun", DiagnosticSeverity.Error, true);

        #endregion

        public static DiagnosticDescriptor UnknownTerunDiagnostic(string id)
        {
            return new DiagnosticDescriptor(
                "TERUN000",
                "Unmapped Terun generator diagnostic",
                "{0}: internal Terun generator diagnostic '" + (id ?? string.Empty) + "' is not mapped to a public descriptor",
                "Terun",
                DiagnosticSeverity.Error,
                true);
        }

        public static DiagnosticDescriptor UnknownTerunServiceDiagnostic(string id)
        {
            return new DiagnosticDescriptor(
                "TERUNSERVICE000",
                "Unmapped TerunService generator diagnostic",
                "{0}: internal TerunService generator diagnostic '" + (id ?? string.Empty) + "' is not mapped to a public descriptor",
                "TerunService",
                DiagnosticSeverity.Error,
                true);
        }

        public static readonly DiagnosticDescriptor InvalidServiceName = new DiagnosticDescriptor(
            "TERUNSERVICE001", "TerunService name must be absolute",
            "TerunService '{0}' must be non-empty and start with '/'",
            "TerunService", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor InvalidServiceSignature = new DiagnosticDescriptor(
            "TERUNSERVICE002", "Unsupported TerunService method signature",
            "{0}: TerunService methods must be non-static, non-generic, synchronous, partial-class instance methods with zero or one by-value parameter",
            "TerunService", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor UnsupportedServiceRequestType = new DiagnosticDescriptor(
            "TERUNSERVICE003", "Unsupported TerunService request type",
            "{0}: TerunService request type is not supported by the declarative RPC generator",
            "TerunService", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor UnsupportedServiceResponseType = new DiagnosticDescriptor(
            "TERUNSERVICE004", "Unsupported TerunService response type",
            "{0}: TerunService response type is not supported by the declarative RPC generator",
            "TerunService", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor DuplicateServiceName = new DiagnosticDescriptor(
            "TERUNSERVICE005", "Duplicate TerunService name",
            "TerunService name '{0}' is declared more than once in the generated service graph",
            "TerunService", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor MissingExplicitServiceSchemaMetadata = new DiagnosticDescriptor(
            "TERUNSERVICE006", "TerunService schema metadata omitted",
            "TerunService '{0}' omits Type, RequestSchemaName, or ResponseSchemaName; generated stable defaults will be used",
            "TerunService", DiagnosticSeverity.Warning, true);

        public static readonly DiagnosticDescriptor ServiceDtoWarning = new DiagnosticDescriptor(
            "TERUNSERVICE007", "TerunService DTO member may not serialize",
            "{0}",
            "TerunService", DiagnosticSeverity.Warning, true);

        public static readonly DiagnosticDescriptor RecursiveServiceDto = new DiagnosticDescriptor(
            "TERUNSERVICE008", "TerunService DTO graph is recursive",
            "{0}",
            "TerunService", DiagnosticSeverity.Error, true);

        public static readonly DiagnosticDescriptor DeepServiceDto = new DiagnosticDescriptor(
            "TERUNSERVICE009", "TerunService DTO graph is too deep",
            "{0}",
            "TerunService", DiagnosticSeverity.Warning, true);

        public static readonly DiagnosticDescriptor UnsupportedServiceHostIdentity = new DiagnosticDescriptor(
            "TERUNSERVICE010", "TerunService declaring host identity unsupported",
            "TerunService declaring host identity cannot be represented by the generated partial-class contract: {0}",
            "TerunService", DiagnosticSeverity.Error, true);

        public static DiagnosticDescriptor Shared(string id)
        {
            switch (id)
            {
                case "TERUN002": return TopicConflict;
                case "TERUN003": return NameConflict;
                case "TERUN005": return MixedTopicPolicy;
                case "TERUN006": return UnsupportedCanonicalType;
                case "TERUN007": return GenericType;
                case "TERUN008": return NonAbsoluteTopic;
                case "TERUN009": return DisabledRate;
                case "TERUN010": return BinaryType;
                case "TERUN011": return MissingClassName;
                case "TERUN012": return MissingMemberName;
                case "TERUN013": return InvalidPolicy;
                case "TERUN014": return InvalidMemberKind;
                case "TERUN015": return ConditionMissing;
                case "TERUN016": return ConditionNotBool;
                case "TERUN017": return MixedTopicConditions;
                case "TERUN602": return InvalidEncoding;
                case "TERUN603": return InvalidProtobufFieldNumber;
                case "TERUN604": return MixedTopicEncoding;
                case "TERUN605": return DuplicateProtobufFieldNumber;
                case "TERUN609": return TriggerRateConflict;
                case "TERUN616": return UnsupportedMessagePackShape;
                case "TERUN617": return MessagePackProtobufFieldNumber;
                case "TERUN618": return MessagePackInboundTopology;
                case "TERUN619": return MessagePackSchedule;
                case "TERUN620": return InvalidTransportSelection;
                case "TERUN621": return InvalidDirectionalTransport;
                case "TERUN622": return InvalidDeliveryPolicy;
                case "TERUN623": return UnsupportedHostIdentity;
                case "TERUN215": return InvalidStreamDeclaration;
                case "TERUN216": return StreamInitializerMissing;
                case "TERUN019": return MixedAggregateTopic;
                case "TERUN020": return AggregateArrayUnsupported;
                case "TERUN022": return DuplicateAggregateJsonName;
                case "TERUN600": return InvalidTerunFlow;
                case "TERUN200": return UnsupportedInboundShape;
                case "TERUN202": return InboundNaming;
                case "TERUN203": return SharedInboundTargetNotWritable;
                default:
                    return UnknownTerunDiagnostic(id);
            }
        }

        public static bool SharedUsesDetailedMessage(string id)
            => id == "TERUN203"
               || id == "TERUN616"
               || id == "TERUN617"
               || id == "TERUN618"
               || id == "TERUN619"
               || id == "TERUN620"
               || id == "TERUN621"
               || id == "TERUN622";

        public static DiagnosticDescriptor Member(string id)
        {
            switch (id)
            {
                case "TERUN004": return MultiVariableDeclaration;
                case "TERUN015": return ConditionMissing;
                case "TERUN016": return ConditionNotBool;
                case "TERUN018": return AggregateFieldWithoutMessage;
                case "TERUN021": return StaticAggregateMember;
                case "TERUN203": return InboundTargetNotWritable;
                case "TERUN215": return InvalidStreamDeclaration;
                case "TERUN216": return StreamInitializerMissing;
                case "TERUN623": return UnsupportedHostIdentity;
                default:
                    return UnknownTerunDiagnostic(id);
            }
        }

        public static DiagnosticDescriptor Service(string id)
        {
            switch (id)
            {
                case "TERUNSERVICE001": return InvalidServiceName;
                case "TERUNSERVICE002": return InvalidServiceSignature;
                case "TERUNSERVICE003": return UnsupportedServiceRequestType;
                case "TERUNSERVICE004": return UnsupportedServiceResponseType;
                case "TERUNSERVICE005": return DuplicateServiceName;
                case "TERUNSERVICE006": return MissingExplicitServiceSchemaMetadata;
                case "TERUNSERVICE007": return ServiceDtoWarning;
                case "TERUNSERVICE008": return RecursiveServiceDto;
                case "TERUNSERVICE009": return DeepServiceDto;
                case "TERUNSERVICE010": return UnsupportedServiceHostIdentity;
                default:
                    return UnknownTerunServiceDiagnostic(id);
            }
        }
    }
}

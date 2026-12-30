// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/TerunDescriptor
// Purpose: Additive grouped views over the canonical member descriptor.

namespace Unity.FoxgloveSDK.Editor
{
    public readonly struct TerunTypeContract
    {
        public TerunTypeContract(string rawTypeName, string emissionTypeName, string canonicalType, string provenanceTypeName, int rawMemberOrder, bool isValueType, bool isArray, string elementTypeName)
        {
            RawTypeName = rawTypeName ?? string.Empty;
            EmissionTypeName = emissionTypeName ?? string.Empty;
            CanonicalType = canonicalType ?? string.Empty;
            ProvenanceTypeName = provenanceTypeName ?? string.Empty;
            RawMemberOrder = rawMemberOrder;
            IsValueType = isValueType;
            IsArray = isArray;
            ElementTypeName = elementTypeName ?? string.Empty;
        }
        public string RawTypeName { get; }
        public string EmissionTypeName { get; }
        public string CanonicalType { get; }
        public string ProvenanceTypeName { get; }
        public int RawMemberOrder { get; }
        public bool IsValueType { get; }
        public bool IsArray { get; }
        public string ElementTypeName { get; }
    }

    public readonly struct TerunScheduleContract
    {
        public TerunScheduleContract(int policy, float hz, float tolerance)
        { Policy = policy; Hz = hz; Tolerance = tolerance; }
        public int Policy { get; }
        public float Hz { get; }
        public float Tolerance { get; }
    }

    public readonly struct TerunEncodingContract
    {
        public TerunEncodingContract(string encoding, bool generatesWebSocketCodec)
        { Encoding = encoding ?? string.Empty; GeneratesWebSocketCodec = generatesWebSocketCodec; }
        public string Encoding { get; }
        public bool GeneratesWebSocketCodec { get; }
    }

    public readonly struct TerunTransportContract
    {
        public TerunTransportContract(string[] publishTransportIds, string subscribeTransportId)
        { PublishTransportIds = publishTransportIds; SubscribeTransportId = subscribeTransportId; }
        public string[] PublishTransportIds { get; }
        public string SubscribeTransportId { get; }
    }

    public readonly struct TerunQosContract
    {
        public TerunQosContract(string reliability, string durability, string history, int depth)
        { Reliability = reliability ?? string.Empty; Durability = durability ?? string.Empty; History = history ?? string.Empty; Depth = depth; }
        public string Reliability { get; }
        public string Durability { get; }
        public string History { get; }
        public int Depth { get; }
    }

    public readonly struct TerunConditionContract
    {
        public TerunConditionContract(string onlyIf, TerunConditionMemberKind memberKind)
        { OnlyIf = onlyIf ?? string.Empty; MemberKind = memberKind; }
        public string OnlyIf { get; }
        public TerunConditionMemberKind MemberKind { get; }
    }

    public sealed class TerunGenerationMemberDecomposition
    {
        private TerunGenerationMemberDecomposition(TerunGenerationMember member)
        {
            Type = new TerunTypeContract(member.RawTypeName, member.EmissionTypeName, member.CanonicalType, member.RawObservedTypeName, member.RawMemberOrder, member.IsValueType, member.IsArray, member.ElementTypeName);
            Schedule = new TerunScheduleContract(member.Policy, member.Hz, member.Tolerance);
            Encoding = new TerunEncodingContract(member.Encoding, member.GeneratesWebSocketCodec);
            Transport = new TerunTransportContract(member.PublishTransportIds == null ? null : new System.Collections.Generic.List<string>(member.PublishTransportIds).ToArray(), member.SubscribeTransportId);
            Qos = new TerunQosContract(member.Reliability, member.Durability, member.History, member.Depth);
            Condition = new TerunConditionContract(member.OnlyIf, member.ConditionMemberKind);
        }

        public TerunTypeContract Type { get; }
        public TerunScheduleContract Schedule { get; }
        public TerunEncodingContract Encoding { get; }
        public TerunTransportContract Transport { get; }
        public TerunQosContract Qos { get; }
        public TerunConditionContract Condition { get; }

        public static TerunGenerationMemberDecomposition From(TerunGenerationMember member)
            => member == null ? throw new System.ArgumentNullException(nameof(member)) : new TerunGenerationMemberDecomposition(member);
    }
}

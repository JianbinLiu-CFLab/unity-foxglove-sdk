// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: R2FU Terun source generator
// Purpose: Scan neutral declarations and emit only the R2FU-owned partial.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Unity.FoxgloveSDK.Editor;

namespace Unity.FoxgloveSDK.SourceGenerators
{
    internal static class TerunR2fuAnalyzerEmitter
    {
        private const string ProviderId = "unity2foxglove.r2fu";
        private const string Inherit = "inherit";

        internal static string Emit(
            TerunGenerationType type,
            IReadOnlyDictionary<
                string,
                TerunProviderAnalyzer.RoslynShapeData>
                shapesByMember)
        {
            if (type == null)
                throw new ArgumentNullException(nameof(type));

            var members = type.Members
                .Select(member =>
                    TerunR2fuRoslynTopicMember.Create(
                        member,
                        ShapeFor(member, shapesByMember)))
                .ToList();
            var inputMembers = members
                .Where(member =>
                    member.SelectedForSubscribe
                    && (member.Mode == 2
                        || member.Mode == 3))
                .OrderBy(
                    member => member.Topic,
                    StringComparer.Ordinal)
                .ThenBy(
                    member => member.MemberName,
                    StringComparer.Ordinal)
                .ToList();
            var packagedInputMembers = inputMembers
                .Where(member =>
                    member.GeneratesRos2NativeRegistration
                    && member.Ros2ContractKind
                    == TerunRos2ContractKind
                        .PackagedRos2Message)
                .Cast<ITerunR2fuEmitterMember>()
                .ToList();
            var customInputMembers = inputMembers
                .Where(IsCustomMember)
                .ToList();
            var publishing = members
                .Where(member =>
                    member.SelectedForPublish
                    && member.Mode != 2)
                .GroupBy(
                    member => member.Topic,
                    StringComparer.Ordinal)
                .ToDictionary(
                    group => group.Key,
                    group => group.ToList(),
                    StringComparer.Ordinal);
            var publishTopics = type.Members
                .Where(member => member.Mode != 2)
                .Select(member => member.Topic)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(
                    topic => topic,
                    StringComparer.Ordinal)
                .ToList();
            var customPublishMembers = publishing
                .Where(pair =>
                    pair.Value.Count == 1
                    && IsCustomMember(pair.Value[0]))
                .OrderBy(
                    pair => pair.Key,
                    StringComparer.Ordinal)
                .Select(pair => pair.Value[0])
                .ToList();
            var mapperMembers = customInputMembers
                .Concat(customPublishMembers)
                .Distinct()
                .OrderBy(
                    member => member.Topic,
                    StringComparer.Ordinal)
                .ThenBy(
                    member => member.MemberName,
                    StringComparer.Ordinal)
                .ToList();

            var output = new StringBuilder();
            Ros2InputDispatchEmitter.EmitConditionalPartial(
                output,
                type.Namespace,
                type.ClassName,
                packagedInputMembers,
                publishTopics);
            Ros2CustomDtoMapperEmitter.EmitConditionalPartial(
                output,
                type.Namespace,
                type.ClassName,
                mapperMembers,
                customInputMembers,
                publishTopics);
            Ros2CustomPublishEmitter.EmitConditionalPartial(
                output,
                type.Namespace,
                type.ClassName,
                customPublishMembers,
                mapperMembers);
            return output.ToString();
        }

        internal static string GeneratedSourceName(
            string ns,
            string className)
        {
            var identity = string.IsNullOrEmpty(ns)
                ? className
                : ns + "." + className;
            return IdentifierUtils.SanitizeFileStem(identity)
                   + "_unity2foxglove_r2fu_typed_ros2_Terun.g.cs";
        }

        private static TerunProviderAnalyzer.RoslynShapeData
            ShapeFor(
                TerunGenerationMember member,
                IReadOnlyDictionary<
                    string,
                    TerunProviderAnalyzer.RoslynShapeData>
                    shapesByMember)
        {
            var key = member.DeclaringType
                      + "\n"
                      + member.MemberName;
            return shapesByMember != null
                   && shapesByMember.TryGetValue(
                       key,
                       out var shape)
                ? shape
                : default;
        }

        private static bool IsCustomMember(
            TerunR2fuRoslynTopicMember member)
            => member != null
               && member.GeneratesRos2NativeRegistration
               && member.Ros2ContractKind
               == TerunRos2ContractKind.CustomDto
               && member.Ros2CustomDtoShape != null
               && member.Ros2CustomDtoShape.IsSupported
               && member.Ros2CustomDtoShape
                   .HasPublicParameterlessConstructor
               && member.Ros2CustomDtoShape.Diagnostics.Count == 0
               && !string.IsNullOrWhiteSpace(
                   member.Ros2CustomDtoShape.PayloadIdentity);

        private sealed class TerunR2fuRoslynTopicMember :
            ITerunR2fuEmitterMember
        {
            private readonly TerunGenerationMember _member;

            private TerunR2fuRoslynTopicMember(
                TerunGenerationMember member,
                TerunProviderAnalyzer.RoslynShapeData shape)
            {
                _member = member;
                Ros2MessageShape = shape.MessageShape;
                Ros2CustomDtoShape = shape.CustomDtoShape;
                Ros2ContractKind = shape.ContractKind;
                SelectedForPublish =
                    (member.Mode == 1 || member.Mode == 3)
                    && (member.PublishTransportIds == null
                        || member.PublishTransportIds.Contains(
                            ProviderId,
                            StringComparer.Ordinal));
                SelectedForSubscribe =
                    (member.Mode == 2 || member.Mode == 3)
                    && (string.IsNullOrWhiteSpace(
                            member.SubscribeTransportId)
                        || string.Equals(
                            member.SubscribeTransportId,
                            ProviderId,
                            StringComparison.Ordinal));
                GeneratesRos2NativeRegistration =
                    (SelectedForPublish
                     || SelectedForSubscribe)
                    && IsUsableShape(
                        Ros2ContractKind,
                        Ros2MessageShape,
                        Ros2CustomDtoShape);
            }

            internal static TerunR2fuRoslynTopicMember Create(
                TerunGenerationMember member,
                TerunProviderAnalyzer.RoslynShapeData shape)
                => new TerunR2fuRoslynTopicMember(
                    member
                    ?? throw new ArgumentNullException(
                        nameof(member)),
                    shape);

            internal bool SelectedForPublish { get; }
            internal bool SelectedForSubscribe { get; }
            public string MemberName => _member.MemberName;
            public string TypeName => _member.EmissionTypeName;
            public string Topic => _member.Topic;
            public float Hz => _member.Hz;
            public bool HasExplicitHz => _member.HasExplicitHz;
            public string SchemaName => _member.SchemaName;
            public int Policy => _member.Policy;
            public int Mode => _member.Mode;
            public string OnlyIf => _member.OnlyIf;
            public TerunConditionMemberKind ConditionMemberKind =>
                _member.ConditionMemberKind;
            public string Encoding => _member.Encoding;
            public TerunNamedArgumentPresence NamedArgumentPresence =>
                _member.NamedArgumentPresence;
            public bool IsStream => _member.IsStream;
            public string Source =>
                string.IsNullOrWhiteSpace(
                    _member.SubscribeTransportId)
                    ? Inherit
                    : _member.SubscribeTransportId;
            public string Targets =>
                _member.PublishTransportIds == null
                    ? Inherit
                    : string.Join(
                        ",",
                        _member.PublishTransportIds);
            public string QosProfile => Inherit;
            public string QosReliability => _member.Reliability;
            public string QosDurability => _member.Durability;
            public string QosHistory => _member.History;
            public int QosDepth => _member.Depth;
            public bool GeneratesRos2NativeRegistration { get; }
            public TerunRos2MessageShape Ros2MessageShape { get; }
            public TerunRos2CustomDtoShape Ros2CustomDtoShape { get; }
            public TerunRos2ContractKind Ros2ContractKind { get; }

            private static bool IsUsableShape(
                TerunRos2ContractKind kind,
                TerunRos2MessageShape messageShape,
                TerunRos2CustomDtoShape customDtoShape)
            {
                switch (kind)
                {
                    case TerunRos2ContractKind
                        .PackagedRos2Message:
                        return messageShape != null
                               && messageShape
                                   .ImplementsRos2Message
                               && messageShape
                                   .HasPublicParameterlessConstructor
                               && messageShape.Diagnostics.Count == 0;
                    case TerunRos2ContractKind.CustomDto:
                        return customDtoShape != null
                               && customDtoShape.IsSupported
                               && customDtoShape
                                   .HasPublicParameterlessConstructor
                               && customDtoShape.Diagnostics.Count == 0
                               && !string.IsNullOrWhiteSpace(
                                   customDtoShape
                                       .PayloadIdentity);
                    default:
                        return false;
                }
            }
        }
    }
}

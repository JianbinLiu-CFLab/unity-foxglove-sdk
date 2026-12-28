// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native.Editor/Terun
// Purpose: R2FU-owned projection of the neutral Terun generation model.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;

namespace Unity.FoxgloveSDK.Editor
{
    /// <summary>
    /// Provider-local view over one neutral declaration. ROS shapes never
    /// enter the SDK descriptor; the installed R2FU Editor package builds
    /// them independently from the declaration's payload type.
    /// </summary>
    internal sealed class TerunR2fuTopicMember :
        ITerunR2fuEmitterMember
    {
        private readonly TerunGenerationMember _generation;
        private readonly FoxgloveSourceEmitter.TopicMember _core;

        private TerunR2fuTopicMember(
            TerunGenerationMember generation,
            FoxgloveSourceEmitter.TopicMember core,
            bool selectedForPublish,
            bool selectedForSubscribe,
            TerunRos2MessageShape messageShape,
            TerunRos2CustomDtoShape customDtoShape)
        {
            _generation = generation
                ?? throw new ArgumentNullException(nameof(generation));
            _core = core ?? throw new ArgumentNullException(nameof(core));
            SelectedForPublish = selectedForPublish;
            SelectedForSubscribe = selectedForSubscribe;
            Ros2MessageShape = messageShape;
            Ros2CustomDtoShape = customDtoShape;
            Ros2ContractKind =
                messageShape != null && messageShape.ImplementsRos2Message
                    ? TerunRos2ContractKind.PackagedRos2Message
                    : customDtoShape != null
                        ? TerunRos2ContractKind.CustomDto
                        : TerunRos2ContractKind.Unsupported;
            GeneratesRos2NativeRegistration =
                (selectedForPublish || selectedForSubscribe)
                && IsUsableShape(
                    Ros2ContractKind,
                    messageShape,
                    customDtoShape);
        }

        internal static TerunR2fuTopicMember Create(
            TerunGenerationMember member)
        {
            if (member == null)
                throw new ArgumentNullException(nameof(member));

            var publishes =
                member.Mode == 1 || member.Mode == 3;
            var subscribes =
                member.Mode == 2 || member.Mode == 3;
            var selectedForPublish =
                publishes
                && (member.PublishTransportIds == null
                    || member.PublishTransportIds.Any(
                        IsR2fuProvider));
            var selectedForSubscribe =
                subscribes
                && (string.IsNullOrWhiteSpace(
                        member.SubscribeTransportId)
                    || IsR2fuProvider(
                        member.SubscribeTransportId));

            var payloadType = ResolvePayloadType(member);
            TerunRos2MessageShape messageShape = null;
            TerunRos2CustomDtoShape customDtoShape = null;
            if (payloadType != null)
            {
                var candidate =
                    TerunReflectionRos2MessageShapeBuilder.Build(
                        payloadType);
                if (candidate.ImplementsRos2Message)
                {
                    messageShape = candidate;
                }
                else
                {
                    customDtoShape =
                        TerunReflectionRos2CustomDtoShapeBuilder.Build(
                            payloadType);
                }
            }

            return new TerunR2fuTopicMember(
                member,
                member.ToTopicMember(),
                selectedForPublish,
                selectedForSubscribe,
                messageShape,
                customDtoShape);
        }

        internal bool SelectedForPublish { get; }
        internal bool SelectedForSubscribe { get; }
        internal string DeclaringType => _generation.DeclaringType;
        public string MemberName => _core.MemberName;
        public string TypeName => _core.TypeName;
        public string Topic => _core.Topic;
        public float Hz => _core.Hz;
        public bool HasExplicitHz => _core.HasExplicitHz;
        public string SchemaName => _core.SchemaName;
        public int Policy => _core.Policy;
        public int Mode => _core.Mode;
        public string OnlyIf => _core.OnlyIf;
        public TerunConditionMemberKind ConditionMemberKind =>
            _core.ConditionMemberKind;
        public string Encoding => _core.Encoding;
        public TerunNamedArgumentPresence NamedArgumentPresence =>
            _core.NamedArgumentPresence;
        public bool IsStream => _core.IsStream;
        public string Source =>
            string.IsNullOrWhiteSpace(_core.SubscribeTransportId)
                ? TerunR2fuGenerationConstants.Inherit
                : _core.SubscribeTransportId;
        public string Targets =>
            _core.PublishTransportIds == null
                ? TerunR2fuGenerationConstants.Inherit
                : string.Join(",", _core.PublishTransportIds);
        public string QosProfile =>
            TerunR2fuGenerationConstants.Inherit;
        public string QosReliability => _core.Reliability;
        public string QosDurability => _core.Durability;
        public string QosHistory => _core.History;
        public int QosDepth => _core.Depth;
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
                case TerunRos2ContractKind.PackagedRos2Message:
                    return messageShape != null
                           && messageShape.ImplementsRos2Message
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
                               customDtoShape.PayloadIdentity);
                default:
                    return false;
            }
        }

        private static bool IsR2fuProvider(string value)
            => string.Equals(
                value,
                TerunR2fuGenerationConstants.ProviderId,
                StringComparison.Ordinal);

        private static Type ResolvePayloadType(
            TerunGenerationMember member)
        {
            foreach (var candidate in new[]
                     {
                         member.RawObservedTypeName,
                         member.EmissionTypeName,
                         member.CanonicalType
                     })
            {
                var normalized = NormalizeTypeName(candidate);
                if (string.IsNullOrEmpty(normalized))
                    continue;

                var assemblyMatches = new List<Type>();
                var direct = Type.GetType(normalized, throwOnError: false);
                if (direct != null)
                    assemblyMatches.Add(direct);

                foreach (var assembly in
                         AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type resolved;
                    try
                    {
                        resolved = assembly.GetType(
                            normalized,
                            throwOnError: false);
                    }
                    catch (ReflectionTypeLoadException)
                    {
                        resolved = null;
                    }

                    if (resolved != null
                        && !assemblyMatches.Any(
                            candidate => candidate.AssemblyQualifiedName
                                == resolved.AssemblyQualifiedName))
                        assemblyMatches.Add(resolved);
                }

                if (assemblyMatches.Count == 1)
                    return assemblyMatches[0];
                if (assemblyMatches.Count > 1)
                    return null;
            }

            return null;
        }

        private static string NormalizeTypeName(string value)
        {
            var normalized = (value ?? string.Empty).Trim();
            const string globalPrefix = "global::";
            return normalized.StartsWith(
                globalPrefix,
                StringComparison.Ordinal)
                ? normalized.Substring(globalPrefix.Length)
                : normalized;
        }
    }

    internal static class TerunR2fuSourceEmitter
    {
        internal static string Emit(TerunGenerationType type)
        {
            if (type == null)
                throw new ArgumentNullException(nameof(type));

            var unsupported = Ros2CustomPublishEmitter.UnsupportedPublishGroup(type);
            if (unsupported != null)
                throw new InvalidOperationException("FOXR2F012: " + Ros2CustomPublishEmitter.UnsupportedPublishMessage(unsupported));

            var members = type.Members
                .Select(TerunR2fuTopicMember.Create)
                .ToList();
            var inputMembers = members
                .Where(
                    member =>
                        member.SelectedForSubscribe
                        && (member.Mode == 2
                            || member.Mode == 3))
                .OrderBy(member => member.Topic, StringComparer.Ordinal)
                .ThenBy(
                    member => member.MemberName,
                    StringComparer.Ordinal)
                .ToList();
            var packagedInputMembers = inputMembers
                .Where(
                    member =>
                        member.GeneratesRos2NativeRegistration
                        && member.Ros2ContractKind
                        == TerunRos2ContractKind
                            .PackagedRos2Message)
                .ToList();
            var customInputMembers = inputMembers
                .Where(IsCustomMember)
                .ToList();
            var publishing = members
                .Where(
                    member =>
                        member.SelectedForPublish
                        && member.Mode != 2)
                .GroupBy(member => member.Topic, StringComparer.Ordinal)
                .ToDictionary(
                    group => group.Key,
                    group => group.ToList(),
                    StringComparer.Ordinal);
            var publishTopics = type.Members
                .Where(member => member.Mode != 2)
                .Select(member => member.Topic)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(topic => topic, StringComparer.Ordinal)
                .ToList();
            var customPublishMembers = publishing
                .Where(
                    pair =>
                        pair.Value.Count == 1
                        && IsCustomMember(pair.Value[0]))
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => pair.Value[0])
                .ToList();
            var mapperMembers = customInputMembers
                .Concat(customPublishMembers)
                .Distinct()
                .OrderBy(member => member.Topic, StringComparer.Ordinal)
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

        private static bool IsCustomMember(
            TerunR2fuTopicMember member)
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
    }
}

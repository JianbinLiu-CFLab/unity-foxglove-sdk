// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native.Editor/Terun
// Purpose: Shared physical/Roslyn input contract for R2FU-only emitters.

namespace Unity.FoxgloveSDK.Editor
{
    internal static class TerunR2fuGenerationConstants
    {
        internal const string ProviderId = "unity2foxglove.r2fu";
        internal const string WebSocketProviderId = "foxglove.websocket";
        internal const string Inherit = "inherit";
    }

    internal interface ITerunR2fuEmitterMember
    {
        string MemberName { get; }
        string TypeName { get; }
        string Topic { get; }
        float Hz { get; }
        bool HasExplicitHz { get; }
        string SchemaName { get; }
        int Policy { get; }
        int Mode { get; }
        string OnlyIf { get; }
        TerunConditionMemberKind ConditionMemberKind { get; }
        string Encoding { get; }
        TerunNamedArgumentPresence NamedArgumentPresence { get; }
        bool IsStream { get; }
        string Source { get; }
        string Targets { get; }
        string QosProfile { get; }
        string QosReliability { get; }
        string QosDurability { get; }
        string QosHistory { get; }
        int QosDepth { get; }
        bool GeneratesRos2NativeRegistration { get; }
        TerunRos2MessageShape Ros2MessageShape { get; }
        TerunRos2CustomDtoShape Ros2CustomDtoShape { get; }
        TerunRos2ContractKind Ros2ContractKind { get; }
    }
}

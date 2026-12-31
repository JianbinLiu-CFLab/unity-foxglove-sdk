// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Schemas/Ros2Msg/Generated
// Purpose: Registers generated protobuf CDR encoding and MCAP decoders with the main Bridge assembly.

using System;
using System.Collections.Generic;
using Google.Protobuf;
using Unity.FoxgloveSDK.IO;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
#if UNITY_5_3_OR_NEWER
using UnityEngine;
using UnityEngine.Scripting;
#endif
#if UNITY_EDITOR
using UnityEditor;
#endif

#if UNITY_5_3_OR_NEWER
[assembly: AlwaysLinkAssembly]
#endif

namespace Unity2Foxglove.Ros2Bridge
{
    internal static class Ros2BridgeOrdinaryLogicalSchema
    {
        internal static bool Matches(
            string logicalSchemaName,
            IMessage message)
        {
            if (message == null)
                return false;

            var clrTypeName = message.GetType().FullName ?? string.Empty;
            var descriptorName = message.Descriptor?.FullName ?? string.Empty;
            return string.Equals(
                       logicalSchemaName,
                       clrTypeName,
                       StringComparison.Ordinal)
                   || string.Equals(
                       logicalSchemaName,
                       descriptorName,
                       StringComparison.Ordinal);
        }
    }

    internal sealed class Ros2BridgeGeneratedMessageCodec : IRos2BridgeMessageCodec
    {
        private static readonly Ros2BridgeGeneratedMessageCodec Instance =
            new Ros2BridgeGeneratedMessageCodec();

#if UNITY_5_3_OR_NEWER
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
#endif
#if UNITY_EDITOR
        [InitializeOnLoadMethod]
#endif
        internal static void Register()
            => Ros2BridgeMessageCodec.Register(Instance);

        public bool SupportsProtobufType(Type valueType)
            => Ros2CdrSerializerRegistry.TryGetByClrType(valueType, out _);

        public bool TryEncodeProtobuf(
            string logicalSchemaName,
            IMessage message,
            out string schemaName,
            out byte[] payload,
            out string reason)
        {
            var descriptorName = message?.Descriptor?.FullName ?? string.Empty;
            if (message == null
                || !Ros2CdrSerializerRegistry.TryGetByClrType(
                    message.GetType(),
                    out var serializer))
            {
                schemaName = null;
                payload = null;
                reason = "ROS2 Bridge has no ordinary mapping for protobuf schema '"
                         + descriptorName
                         + "'.";
                return false;
            }

            if (!Ros2BridgeOrdinaryLogicalSchema.Matches(
                    logicalSchemaName,
                    message))
            {
                schemaName = null;
                payload = null;
                reason = "Logical schema '"
                         + logicalSchemaName
                         + "' does not match protobuf CLR type '"
                         + serializer.ClrType.FullName
                         + "' or descriptor '"
                         + descriptorName
                         + "'.";
                return false;
            }

            schemaName = serializer.SchemaName;
            payload = serializer.Serialize(message);
            reason = string.Empty;
            return true;
        }

        public IReadOnlyList<IMcapMessageDecoderFactory> CreateMcapDecoderFactories()
            => Ros2BridgeMcapCodecs.CreateFactories();
    }
}

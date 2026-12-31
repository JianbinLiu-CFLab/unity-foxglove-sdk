// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Internal seam decoupling the main Bridge assembly from Generated codecs.

using System;
using System.Collections.Generic;
using System.Threading;
using Google.Protobuf;
using Unity.FoxgloveSDK.IO;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
#if UNITY_5_3_OR_NEWER
using UnityEngine;
#endif

namespace Unity2Foxglove.Ros2Bridge
{
    /// <summary>
    /// Implemented by <c>Unity2Foxglove.Ros2Bridge.Generated</c> so the main Bridge assembly
    /// can encode Foxglove protobuf messages and create MCAP decoders without referencing Generated.
    /// </summary>
    internal interface IRos2BridgeMessageCodec
    {
        bool SupportsProtobufType(Type valueType);

        bool TryEncodeProtobuf(
            string logicalSchemaName,
            IMessage message,
            out string schemaName,
            out byte[] payload,
            out string reason);

        IReadOnlyList<IMcapMessageDecoderFactory> CreateMcapDecoderFactories();
    }

    internal static class Ros2BridgeMessageCodec
    {
        internal const string MessageEncoding = Ros2BridgeFrame.CdrEncoding;
        internal const string SchemaEncoding = FoxgloveRos2MsgSchemaCatalog.SchemaEncoding;

        private static IRos2BridgeMessageCodec _current;
        private static int _missingCodecWarningLogged;

        internal static IRos2BridgeMessageCodec Current
        {
            get => Volatile.Read(ref _current);
            set => Volatile.Write(ref _current, value);
        }

        internal static void Register(IRos2BridgeMessageCodec codec)
        {
            if (codec == null)
                throw new ArgumentNullException(nameof(codec));
            Volatile.Write(ref _current, codec);
        }

        internal static bool SupportsProtobufType(Type valueType)
        {
            var codec = Volatile.Read(ref _current);
            if (codec == null)
            {
                LogMissingCodecOnce();
                return false;
            }
            return codec.SupportsProtobufType(valueType);
        }

        internal static bool TryEncodeProtobuf(
            string logicalSchemaName,
            IMessage message,
            out string schemaName,
            out byte[] payload,
            out string reason)
        {
            var codec = Volatile.Read(ref _current);
            if (codec == null)
            {
                LogMissingCodecOnce();
                schemaName = null;
                payload = null;
                reason = "ROS2 Bridge generated message codec is not registered.";
                return false;
            }
            return codec.TryEncodeProtobuf(
                logicalSchemaName,
                message,
                out schemaName,
                out payload,
                out reason);
        }

        internal static IReadOnlyList<IMcapMessageDecoderFactory> CreateMcapDecoderFactories()
        {
            var codec = Volatile.Read(ref _current);
            if (codec == null)
            {
                LogMissingCodecOnce();
                return Array.Empty<IMcapMessageDecoderFactory>();
            }
            return codec.CreateMcapDecoderFactories();
        }

        private static void LogMissingCodecOnce()
        {
            if (Interlocked.Exchange(ref _missingCodecWarningLogged, 1) != 0)
                return;
#if UNITY_5_3_OR_NEWER
            Debug.LogWarning("[Terun] ROS2 Bridge generated message codec is not registered.");
#endif
        }
    }
}

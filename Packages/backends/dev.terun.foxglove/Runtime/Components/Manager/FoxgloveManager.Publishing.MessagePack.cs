// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Generated Terun MessagePack live and recording-only publication.

using System;
using System.Security.Cryptography;
using System.Text;
using Unity.FoxgloveSDK.Components.Publishing.Session;

namespace Unity.FoxgloveSDK.Components
{
    public partial class FoxgloveManager
    {
        /// <summary>Publish one generated immutable MessagePack payload live.</summary>
        public void PublishTerunMessagePackBytes(
            string topic,
            byte[] payload,
            ulong logTimeNs)
            => PublishMsgPackCore(
                topic, payload, logTimeNs, string.Empty, string.Empty, "Terun");

        /// <summary>
        /// Prepare a schemaless hidden MCAP channel for typed Terun
        /// MessagePack output.
        /// </summary>
        public bool TryPrepareTerunMessagePackRecording(
            string topic,
            out uint channelId,
            out string reason)
            => TryPrepareTerunRawRecording(
                topic,
                MsgPackEncoding,
                string.Empty,
                string.Empty,
                string.Empty,
                out channelId,
                out reason);

        /// <summary>
        /// Prepare or reassert a hidden raw MCAP channel using its complete
        /// immutable wire descriptor.
        /// </summary>
        internal bool TryPrepareTerunRawRecording(
            string topic,
            string messageEncoding,
            string schemaName,
            string schemaEncoding,
            string schema,
            out uint channelId,
            out string reason)
        {
            channelId = 0;
            reason = string.Empty;
            if (SuppressLivePublishersForReplay)
            {
                reason = "Replay is suppressing live publishers.";
                return false;
            }
            if (_runtime == null || !_runtime.IsRunning || !_runtime.RecordingEnabled)
                return false;
            if (!IsValidPublishTopic(topic))
            {
                reason = "Terun recording topic is invalid.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(messageEncoding))
            {
                reason = "Terun recording message encoding is invalid.";
                return false;
            }

            schemaName ??= string.Empty;
            schemaEncoding ??= string.Empty;
            schema ??= string.Empty;

            var descriptor = new TerunRawRecordingChannelDescriptor(
                topic,
                messageEncoding,
                schemaName,
                schemaEncoding,
                schema);
            if (!_terunRawRecordingChannelCache.TryGet(descriptor, out channelId))
            {
                channelId = _terunRawRecordingChannelCache.GetOrAdd(
                    descriptor,
                    () => (uint)_connectionState.NextChannelId++);
                RecordTopicContract(
                    topic,
                    schemaName,
                    messageEncoding,
                    "Terun",
                    string.Empty,
                    schemaEncoding,
                    ComputeSchemaFingerprint(schema),
                    TopicContractScope.Recording);
            }

            _runtime.RegisterRecordingOnlyChannel(
                descriptor.ToChannel(channelId));

            if (_runtime.HasRecordingDemand(channelId))
                return true;
            reason = "MCAP recorder or recording filter rejected the Terun channel.";
            return false;
        }

        private static string ComputeSchemaFingerprint(string schema)
        {
            if (string.IsNullOrEmpty(schema))
                return string.Empty;

            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(
                        sha.ComputeHash(Encoding.UTF8.GetBytes(schema)))
                    .Replace("-", string.Empty)
                    .ToLowerInvariant();
            }
        }

        /// <summary>Publish one generated immutable MessagePack payload to MCAP.</summary>
        public bool TryPublishTerunMessagePackRecording(
            string topic,
            byte[] payload,
            ulong logTimeNs,
            out string reason)
        {
            if (payload == null)
            {
                reason = "Terun MessagePack payload is unavailable.";
                return false;
            }
            if (!TryPrepareTerunMessagePackRecording(
                    topic,
                    out var channelId,
                    out reason))
            {
                return false;
            }
            if (_runtime.PublishRecordingOnly(channelId, payload, logTimeNs))
                return true;
            reason = "MCAP recorder stopped accepting the Terun channel.";
            return false;
        }
    }
}

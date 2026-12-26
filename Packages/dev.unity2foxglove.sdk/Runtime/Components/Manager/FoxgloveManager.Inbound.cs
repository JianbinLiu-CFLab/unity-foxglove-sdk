// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Security and resource policy for Terun subscription topics.

using System;
using Terun;
using UnityEngine;
using UnityEngine.Serialization;

namespace Unity.FoxgloveSDK.Components
{
    public partial class FoxgloveManager
    {
        [FormerlySerializedAs("_defaultTerunWireEncoding")]
        [SerializeField, HideInInspector,
         Obsolete("Use directional Terun encoding defaults.")]
        private TerunEncoding _defaultTerunEncoding =
            TerunEncoding.Protobuf;

        [SerializeField]
        private TerunEncoding
            _defaultTerunSubscriptionEncoding =
                TerunEncoding.Protobuf;

        [Tooltip(
            "Allow generated Subscribe and PublishAndSubscribe Terun members to receive Provider input.")]
        [SerializeField]
        private bool _enableTerunInbound = true;

        [Tooltip(
            "Permit non-loopback WebSocket input only when a configured shared token is required at connect time.")]
        [SerializeField]
        private bool
            _allowRemoteTerunInboundWithSharedToken;

        [SerializeField, Min(256)]
        private int _terunInboundMaxPayloadBytes =
            64 * 1024;

        [Tooltip(
            "Hard per-topic transport-admission ceiling. Excess input is dropped before avoidable decode or copying.")]
        [SerializeField, Min(1)]
        private int
            _terunInboundMaxMessagesPerSecondPerTopic =
                60;

        [Tooltip(
            "Default subscription rate inherited by declarations that do not specify a positive Hz.")]
        [FormerlySerializedAs(
            "_terunDefaultApplyRateHz")]
        [SerializeField, Min(1)]
        private int _terunDefaultSubscribeRateHz = 10;

        public bool EnableTerunInbound
        {
            get => _enableTerunInbound;
            set => _enableTerunInbound = value;
        }

        public int TerunSubscriptionMaxPayloadBytes =>
            Math.Max(
                256,
                _terunInboundMaxPayloadBytes);

        private int
            ConfiguredTerunSubscriptionMaxMessagesPerSecondPerTopic =>
                Math.Max(
                    1,
                    _terunInboundMaxMessagesPerSecondPerTopic);

        private int ConfiguredTerunDefaultSubscribeRateHz =>
            Math.Max(
                1,
                _terunDefaultSubscribeRateHz);

        public int
            TerunSubscriptionMaxMessagesPerSecondPerTopic =>
                ActiveTerunSubscriptionSessionPolicy
                    .SubscriptionsEnabled
                    ? ActiveTerunSubscriptionSessionPolicy
                        .TransportAdmissionRateLimitHz
                    : ConfiguredTerunSubscriptionMaxMessagesPerSecondPerTopic;

        public int DefaultTerunSubscriptionRateHz =>
            ConfiguredTerunDefaultSubscribeRateHz;

        public TerunEncoding
            DefaultTerunSubscriptionEncoding
        {
            get => _defaultTerunSubscriptionEncoding
                   == (TerunEncoding)0
                ? TerunEncoding.Protobuf
                : TerunEncodingResolver
                    .ValidateProfileDefault(
                        _defaultTerunSubscriptionEncoding);
            set => _defaultTerunSubscriptionEncoding =
                TerunEncodingResolver
                    .ValidateProfileDefault(value);
        }

        public TerunTransportId
            DefaultTerunSubscribeTransportId =>
                ConfiguredTerunSubscribeTransportId;

        public TerunEncoding
            ActiveTerunSubscriptionEncoding =>
                ActiveTerunSubscriptionSessionPolicy
                    .SubscriptionsEnabled
                    ? ActiveTerunSubscriptionSessionPolicy
                        .WebSocketEncoding
                    : DefaultTerunSubscriptionEncoding;

        public TerunTransportId
            ActiveTerunSubscribeTransportId =>
                ActiveTerunSubscriptionSessionPolicy
                    .SubscriptionsEnabled
                    ? ActiveTerunSubscriptionSessionPolicy
                        .DefaultProvider
                    : DefaultTerunSubscribeTransportId;

        public TerunEncoding ResolveTerunEncoding(
            TerunEncoding declaredEncoding,
            TerunFlow mode)
            => TerunEncodingResolver.Resolve(
                declaredEncoding,
                mode,
                ActiveTerunPublishEncoding,
                ActiveTerunSubscriptionEncoding);

        public bool IsTerunInboundAuthorized =>
            TerunInboundAuthorization
                .IsRemoteInboundPolicyMet(
                    _enableTerunInbound,
                    _host,
                    _allowRemoteTerunInboundWithSharedToken,
                    ResolveSharedToken(),
                    out _);

        public string
            TerunInboundAuthorizationDiagnostic
        {
            get
            {
                TerunInboundAuthorization
                    .IsRemoteInboundPolicyMet(
                        _enableTerunInbound,
                        _host,
                        _allowRemoteTerunInboundWithSharedToken,
                        ResolveSharedToken(),
                        out var diagnostic);
                return diagnostic;
            }
        }

        public static bool IsLoopbackHost(string host)
            => TerunInboundAuthorization
                .IsLoopbackHost(host);
    }
}

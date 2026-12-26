// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Directional Provider-neutral Terun publish policy.

using System;
using Terun;
using UnityEngine;
using UnityEngine.Serialization;

namespace Unity.FoxgloveSDK.Components
{
    public partial class FoxgloveManager
    {
        [FormerlySerializedAs("_defaultFoxRunPublishEncoding")]
        [SerializeField]
        private TerunEncoding _defaultTerunPublishEncoding =
            TerunEncoding.Protobuf;

        private readonly TerunPublishSessionState
            _terunPublishSessionState =
                new TerunPublishSessionState();

        public TerunPublishSessionPolicy
            ActiveTerunPublishSessionPolicy =>
                _terunPublishSessionState.Current;

        public event Action<TerunPublishSessionPolicy>
            TerunPublishSessionChanged;

        public TerunEncoding DefaultTerunPublishEncoding
        {
            get => _defaultTerunPublishEncoding
                   == (TerunEncoding)0
                ? TerunEncoding.Protobuf
                : TerunEncodingResolver
                    .ValidateProfileDefault(
                        _defaultTerunPublishEncoding);
            set => _defaultTerunPublishEncoding =
                TerunEncodingResolver
                    .ValidateProfileDefault(value);
        }

        public TerunEncoding ActiveTerunPublishEncoding =>
            ActiveTerunPublishSessionPolicy.SessionActive
                ? ActiveTerunPublishSessionPolicy
                    .WebSocketEncoding
                : DefaultTerunPublishEncoding;

        public float ActiveTerunDefaultPublishRateHz =>
            ActiveTerunPublishSessionPolicy.SessionActive
                ? ActiveTerunPublishSessionPolicy
                    .DefaultPublishRateHz
                : DefaultPublishRateHz;

        internal void BeginTerunPublishSessionIfNeeded()
        {
            if (_terunPublishSessionState.Current
                .SessionActive)
            {
                return;
            }

            var policy =
                _terunPublishSessionState.BeginIfNeeded(
                    ConfiguredTerunPublishTransportIds,
                    DefaultTerunPublishEncoding,
                    DefaultPublishRateHz,
                    TerunDeliveryPolicy
                        .ProviderDefault);
            NotifyTerunPublishSessionChanged(policy);
        }

        internal void EndTerunPublishSession()
        {
            try
            {
                if (_terunPublishSessionState.Current
                    .SessionActive)
                {
                    NotifyTerunPublishSessionChanged(
                        _terunPublishSessionState.End());
                }
            }
            finally
            {
                EndTerunTransportSession();
            }
        }

        private void NotifyTerunPublishSessionChanged(
            TerunPublishSessionPolicy policy)
        {
            var handlers =
                TerunPublishSessionChanged;
            if (handlers == null)
                return;
            foreach (var subscriber in
                     handlers.GetInvocationList())
            {
                try
                {
                    ((Action<TerunPublishSessionPolicy>)
                        subscriber)(policy);
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                }
            }
        }
    }
}

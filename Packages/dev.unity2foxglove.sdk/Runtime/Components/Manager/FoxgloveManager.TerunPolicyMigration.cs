// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Player-safe migration from the legacy single Terun wire policy.

using UnityEngine;
using UnityEngine.Serialization;

namespace Unity.FoxgloveSDK.Components
{
    public partial class FoxgloveManager : ISerializationCallbackReceiver
    {
        [FormerlySerializedAs("_foxRunPolicySerializationVersion")]
        [SerializeField, HideInInspector] private int _terunPolicySerializationVersion;
        [SerializeField, HideInInspector] private int _coordinateTransportPolicySerializationVersion;

        void ISerializationCallbackReceiver.OnBeforeSerialize()
        {
            _coordinateTransportPolicySerializationVersion =
                CoordinateTransportPolicy.CurrentSerializationVersion;
            _terunPolicySerializationVersion =
                TerunEncodingPolicyMigration.CurrentSerializationVersion;
        }

        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            CoordinateTransportPolicy.Migrate(
                ref _coordinateTransportPolicySerializationVersion,
                _coordinateMode,
                ref _outputCoordinateMode,
                ref _inputCoordinateMode);

            // This hidden field is obsolete for normal callers but remains the
            // serialized source of truth for upgrading pre-directional assets.
#pragma warning disable CS0618
            var legacyTerunEncoding = _defaultTerunEncoding;
#pragma warning restore CS0618
            TerunEncodingPolicyMigration.Migrate(
                ref _terunPolicySerializationVersion,
                legacyTerunEncoding,
                ref _defaultTerunPublishEncoding,
                ref _defaultTerunSubscriptionEncoding);
        }
    }
}

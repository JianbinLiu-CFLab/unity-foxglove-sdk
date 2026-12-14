// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Runtime/Provider
// Purpose: Registers the optional Rerun FoxRun transport Provider.

using System;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity.FoxgloveSDK.Rerun
{
    [AddComponentMenu("Foxglove/Rerun Transport Provider")]
    [DisallowMultipleComponent]
    public sealed class RerunTransportProvider : MonoBehaviour, IFoxRunTransportProvider
    {
        public const string ProviderId = "unity2foxglove.rerun";

        [SerializeField]
        private string _applicationId = "unity-foxglove";
        [SerializeField]
        private string _rrdPath = "Recordings/rerun.rrd";
        [SerializeField, Min(1)]
        private int _maximumQueueMessages = 256;
        [SerializeField, Min(1)]
        private int _maximumQueueMegabytes = 16;
        [SerializeField, Min(1)]
        private int _shutdownTimeoutMilliseconds = 1000;

        public FoxRunTransportId Id => new FoxRunTransportId(ProviderId);

        public FoxRunTransportCapabilities Capabilities =>
            FoxRunTransportCapabilities.Publish;

        public FoxRunTransportLifecycleState LifecycleState =>
            isActiveAndEnabled
                ? FoxRunTransportLifecycleState.Available
                : FoxRunTransportLifecycleState.Unavailable;

        public bool TryCaptureSession(
            ulong generation,
            out IFoxRunTransportSession session,
            out string reason)
        {
            session = null;
            if (string.IsNullOrWhiteSpace(_rrdPath))
            {
                reason = "Rerun RRD path cannot be empty.";
                return false;
            }

            RerunTransportSession candidate = null;
            try
            {
                candidate = new RerunTransportSession(
                    generation,
                    _applicationId,
                    _rrdPath,
                    _maximumQueueMessages,
                    _maximumQueueMegabytes,
                    _shutdownTimeoutMilliseconds);
                if (!candidate.IsRunning || candidate.Diagnostics.IsFaulted)
                {
                    reason = string.IsNullOrWhiteSpace(candidate.Diagnostics.LastError)
                        ? "Rerun output session failed during initialization."
                        : candidate.Diagnostics.LastError;
                    candidate.Dispose();
                    return false;
                }

                session = candidate;
                reason = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                candidate?.Dispose();
                reason = exception.Message;
                return false;
            }
        }
    }
}

// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Runtime/Provider
// Purpose: Registers the optional Rerun FoxRun transport Provider.

using System;
using Unity.FoxgloveSDK.Components;
using UnityEngine;
using Unity.RerunSDK.Core;

namespace Unity.FoxgloveSDK.Rerun
{
    [AddComponentMenu("Foxglove/Rerun Transport Provider")]
    [DisallowMultipleComponent]
    public sealed class RerunTransportProvider : MonoBehaviour, IFoxRunDeferredSessionProvider
    {
        public const string ProviderId = "unity2foxglove.rerun";

        public RerunMappingRegistry Mappings { get; } = new RerunMappingRegistry();

        private FoxgloveManager _manager;
        [SerializeField]
        private RerunOutputMode _outputMode;
        [SerializeField]
        private RerunRecordingCompression _recordingCompression;

        public RerunRecordingCompression RecordingCompression
        {
            get => _recordingCompression;
            set => _recordingCompression = value;
        }

        [SerializeField]
        private string _grpcEndpoint = "rerun+http://127.0.0.1:9876/proxy";
        [SerializeField]
        private bool _reconnect = true;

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
        [SerializeField, Min(1)]
        private int _maximumIngressPointsPerFrame = RerunIngressPointBudget.DefaultFrameLimit;
        [SerializeField, Min(1)]
        private int _maximumIngressPointsPerSecond = RerunIngressPointBudget.DefaultRate;

        public FoxRunTransportId Id => new FoxRunTransportId(ProviderId);

        public FoxRunTransportCapabilities Capabilities =>
            FoxRunTransportCapabilities.Publish;

        public FoxRunTransportLifecycleState LifecycleState =>
            isActiveAndEnabled
                ? FoxRunTransportLifecycleState.Available
                : FoxRunTransportLifecycleState.Unavailable;

        /// <summary>
        /// Configures FileOnly Rerun output settings for the next captured session.
        /// </summary>
        public void ConfigureFileOnly(
            string applicationId,
            string rrdPath,
            int maximumQueueMessages = 256,
            int maximumQueueMegabytes = 16,
            int shutdownTimeoutMilliseconds = 1000)
            => ConfigureOutput(RerunOutputMode.FileOnly, applicationId, rrdPath, string.Empty,
                true, maximumQueueMessages, maximumQueueMegabytes, shutdownTimeoutMilliseconds);

        public void ConfigureOutput(
            RerunOutputMode mode, string applicationId, string rrdPath, string grpcEndpoint,
            bool reconnect = true, int maximumQueueMessages = 256, int maximumQueueMegabytes = 16,
            int shutdownTimeoutMilliseconds = 1000)
        {
            _outputMode = mode;
            _grpcEndpoint = grpcEndpoint;
            _reconnect = reconnect;
            _applicationId = applicationId;
            _rrdPath = rrdPath;
            _maximumQueueMessages = maximumQueueMessages;
            _maximumQueueMegabytes = maximumQueueMegabytes;
            _shutdownTimeoutMilliseconds = shutdownTimeoutMilliseconds;
        }

        private void Reset()
        {
            _manager = GetComponent<FoxgloveManager>();
        }

        private void OnEnable()
        {
            ResolveManager();
            _manager?.RegisterFoxRunTransportProvider(this);
        }

        private void OnDisable()
        {
            ResolveManager();
            _manager?.UnregisterFoxRunTransportProvider(this);
        }

        private void OnDestroy()
        {
            ResolveManager();
            _manager?.UnregisterFoxRunTransportProvider(this);
        }

        private void OnValidate()
        {
            _maximumQueueMessages = Math.Max(1, _maximumQueueMessages);
            _maximumQueueMegabytes = Math.Max(1, _maximumQueueMegabytes);
            _shutdownTimeoutMilliseconds = Math.Max(1, _shutdownTimeoutMilliseconds);
            _maximumIngressPointsPerFrame = Math.Max(1, _maximumIngressPointsPerFrame);
            _maximumIngressPointsPerSecond = Math.Max(1, _maximumIngressPointsPerSecond);
        }

        public bool TryCaptureSession(
            ulong generation,
            out IFoxRunTransportSession session,
            out string reason)
        {
            if (!TryFreezeSession(generation, out session, out reason))
                return false;
            var candidate = (RerunTransportSession)session;
            try
            {
                candidate.StartOutput();
                if (candidate.IsRunning)
                    return true;
                reason = candidate.OutputDiagnostics.LastError;
                if (string.IsNullOrWhiteSpace(reason))
                    reason = "Rerun output session failed during initialization.";
            }
            catch (Exception exception)
            {
                reason = string.IsNullOrWhiteSpace(exception.Message)
                    ? "Rerun output session failed during initialization."
                    : exception.Message;
            }

            try
            {
                candidate.Dispose();
            }
            catch (Exception cleanupException)
            {
                if (string.IsNullOrWhiteSpace(reason))
                    reason = cleanupException.Message;
            }
            session = null;
            return false;
        }

        bool IFoxRunDeferredSessionProvider.TryFreezeSession(
            ulong generation, out IFoxRunTransportSession session, out string reason)
            => TryFreezeSession(generation, out session, out reason);

        private bool TryFreezeSession(
            ulong generation, out IFoxRunTransportSession session, out string reason)
        {
            session = null;
            if (!isActiveAndEnabled)
            {
                reason = "Rerun Transport Provider is unavailable.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(_applicationId))
            {
                reason = "Rerun application ID cannot be empty.";
                return false;
            }
            if (_outputMode != RerunOutputMode.LiveOnly && string.IsNullOrWhiteSpace(_rrdPath))
            {
                reason = "Rerun RRD path cannot be empty.";
                return false;
            }
            if (_maximumQueueMessages <= 0
                || _maximumQueueMegabytes <= 0
                || _shutdownTimeoutMilliseconds <= 0)
            {
                reason = "Rerun queue and shutdown limits must be positive.";
                return false;
            }

            try
            {
                session = new RerunTransportSession(
                    generation,
                    _applicationId,
                    _rrdPath,
                    _maximumQueueMessages,
                    (long)_maximumQueueMegabytes * 1024L * 1024L,
                    _shutdownTimeoutMilliseconds,
                    deferStart: true,
                    ingressEnabled: () => this != null && isActiveAndEnabled,
                    ingressPointBudget: new RerunIngressPointBudget(
                        _maximumIngressPointsPerFrame, _maximumIngressPointsPerSecond),
                    mappings: Mappings, mode: _outputMode, endpoint: _grpcEndpoint, reconnect: _reconnect,
                    compression: _recordingCompression);
                reason = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                reason = exception.Message;
                return false;
            }
        }

        private void ResolveManager()
        {
            if (_manager == null)
                _manager = GetComponent<FoxgloveManager>();
        }
    }
}

// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Stats and observation snapshot helpers for Ros2BridgeRuntime.

namespace Unity2Foxglove.Ros2Bridge
{
    public sealed partial class Ros2BridgeRuntime
    {
        internal Ros2BridgeInboundStatsSnapshot
            GetInboundStatsSnapshot()
        {
            Ros2BridgeWorkerLease run;
            lock (_lifecycleGate)
                run = _run;
            return run?.GetInboundStatsSnapshot();
        }

        public Ros2BridgeStatsSnapshot GetStatsSnapshot()
        {
            lock (_lifecycleGate)
                return _run?.GetStatsSnapshot() ?? _lastSnapshot;
        }

        internal Ros2BridgePublisherObservationSnapshot
            GetPublisherObservationSnapshot()
        {
            lock (_lifecycleGate)
                return _run?.GetPublisherObservationSnapshot()
                       ?? Ros2BridgePublisherObservationSnapshot.Empty;
        }

        private static Ros2BridgeStatsSnapshot CreateIdleSnapshot(
            Ros2BridgeStatsSnapshot source,
            bool enabled)
        {
            return new Ros2BridgeStatsSnapshot(
                enabled,
                connected: false,
                connecting: false,
                queuedFrames: 0,
                source.SentFrames,
                source.DroppedFrames,
                source.FailedFrames,
                source.LastError,
                source.LastConnectedUnixMs,
                source.LastDisconnectedUnixMs,
                source.AcceptedFrames,
                source.ReplacedFrames,
                source.OversizeFrames,
                source.BackpressureRejectedFrames,
                source.RejectedAfterStopFrames,
                source.FaultedFrames,
                source.DisposalFailures,
                queuedBytes: 0,
                transientBytes: 0,
                inFlightBytes: 0);
        }

        private void RecordRejectedAfterStop()
        {
            if (!_hasStarted)
                return;
            _lastSnapshot = new Ros2BridgeStatsSnapshot(
                _lastSnapshot.Enabled,
                _lastSnapshot.Connected,
                _lastSnapshot.Connecting,
                _lastSnapshot.QueuedFrames,
                _lastSnapshot.SentFrames,
                _lastSnapshot.DroppedFrames,
                _lastSnapshot.FailedFrames,
                _lastSnapshot.LastError,
                _lastSnapshot.LastConnectedUnixMs,
                _lastSnapshot.LastDisconnectedUnixMs,
                _lastSnapshot.AcceptedFrames,
                _lastSnapshot.ReplacedFrames,
                _lastSnapshot.OversizeFrames,
                _lastSnapshot.BackpressureRejectedFrames,
                _lastSnapshot.RejectedAfterStopFrames == long.MaxValue
                    ? long.MaxValue
                    : _lastSnapshot.RejectedAfterStopFrames + 1,
                _lastSnapshot.FaultedFrames,
                _lastSnapshot.DisposalFailures,
                _lastSnapshot.QueuedBytes,
                _lastSnapshot.TransientBytes,
                _lastSnapshot.InFlightBytes);
        }
    }
}

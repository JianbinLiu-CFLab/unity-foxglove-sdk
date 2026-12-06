// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core/Replay
// Purpose: Tracks pending replay panel and scene snapshot requests for
// FoxgloveRuntime without owning replay publication.

using System.Collections.Generic;

namespace Unity.FoxgloveSDK.Core
{
    /// <summary>
    /// Tracks pending replay snapshot requests and exposes atomic consume operations
    /// for the runtime tick loop.
    /// </summary>
    internal sealed class ReplaySnapshotStateMachine
    {
        private readonly object _panelSnapshotLock = new();
        private readonly object _sceneSnapshotLock = new();

        private const int DefaultMaxPendingTargetedPanelSnapshots = 64;
        private int _maxPendingTargetedPanelSnapshots;
        private readonly Dictionary<uint, PendingPanelSnapshot> _targetedPanelSnapshots = new();
        private bool _globalPanelSnapshotPending;
        private ulong _globalPanelSnapshotTimeNs;
        private ulong _globalPanelSnapshotReadyWallNs;
        private long _nextTargetedPanelSnapshotSequence;
        private bool _sceneSnapshotPending;
        private ulong _sceneSnapshotTimeNs;
        private ExternalReplayCursorReceipt _sceneSnapshotReceipt;

        internal ReplaySnapshotStateMachine(
            int maxPendingTargetedPanelSnapshots = DefaultMaxPendingTargetedPanelSnapshots)
        {
            _maxPendingTargetedPanelSnapshots = maxPendingTargetedPanelSnapshots > 0
                ? maxPendingTargetedPanelSnapshots
                : DefaultMaxPendingTargetedPanelSnapshots;
        }

        internal void UpdateCapacity(int capacity)
        {
            var normalized = capacity > 0 ? capacity : DefaultMaxPendingTargetedPanelSnapshots;
            lock (_panelSnapshotLock)
            {
                _maxPendingTargetedPanelSnapshots = normalized;
            }
        }

        public void RequestPanelSnapshot(ulong timeNs, ulong readyWallNs, uint? clientId = null)
        {
            lock (_panelSnapshotLock)
            {
                if (!clientId.HasValue)
                {
                    _targetedPanelSnapshots.Clear();
                    _globalPanelSnapshotTimeNs = timeNs;
                    _globalPanelSnapshotReadyWallNs = readyWallNs;
                    _globalPanelSnapshotPending = true;
                    return;
                }

                // A global seek is authoritative for the current timeline. A
                // targeted request arriving during its debounce must not replace it.
                if (_globalPanelSnapshotPending)
                    return;

                if (!_targetedPanelSnapshots.ContainsKey(clientId.Value)
                    && _targetedPanelSnapshots.Count >= _maxPendingTargetedPanelSnapshots)
                {
                    RemoveOldestTargetedSnapshot();
                }

                _targetedPanelSnapshots[clientId.Value] = new PendingPanelSnapshot(
                    timeNs,
                    readyWallNs,
                    ++_nextTargetedPanelSnapshotSequence);
            }
        }

        public bool TryConsumePanelSnapshot(
            ulong wallNowNs,
            out ulong timeNs,
            out uint? clientId)
        {
            lock (_panelSnapshotLock)
            {
                timeNs = 0;
                clientId = null;
                if (_globalPanelSnapshotPending)
                {
                    timeNs = _globalPanelSnapshotTimeNs;
                    if (wallNowNs < _globalPanelSnapshotReadyWallNs)
                        return false;

                    _globalPanelSnapshotPending = false;
                    return true;
                }

                var selectedClientId = 0u;
                PendingPanelSnapshot selected = default;
                var hasSelected = false;
                foreach (var pair in _targetedPanelSnapshots)
                {
                    if (wallNowNs < pair.Value.ReadyWallNs)
                        continue;
                    if (!hasSelected || pair.Value.Sequence < selected.Sequence)
                    {
                        selectedClientId = pair.Key;
                        selected = pair.Value;
                        hasSelected = true;
                    }
                }

                if (!hasSelected)
                    return false;

                _targetedPanelSnapshots.Remove(selectedClientId);
                timeNs = selected.TimeNs;
                clientId = selectedClientId;
                return true;
            }
        }

        public void RequestSceneSnapshot(ulong timeNs)
            => RequestSceneSnapshot(timeNs, null);

        internal ExternalReplayCursorReceipt RequestSceneSnapshot(ulong timeNs, ExternalReplayCursorReceipt receipt)
        {
            lock (_sceneSnapshotLock)
            {
                var replaced = _sceneSnapshotReceipt;
                _sceneSnapshotTimeNs = timeNs;
                _sceneSnapshotReceipt = receipt;
                _sceneSnapshotPending = true;
                return replaced;
            }
        }

        public bool TryConsumeSceneSnapshot(out ulong timeNs)
            => TryConsumeSceneSnapshot(out timeNs, out _);

        internal bool TryConsumeSceneSnapshot(out ulong timeNs, out ExternalReplayCursorReceipt receipt)
        {
            lock (_sceneSnapshotLock)
            {
                timeNs = _sceneSnapshotTimeNs;
                receipt = _sceneSnapshotReceipt;
                if (!_sceneSnapshotPending)
                    return false;
                _sceneSnapshotPending = false;
                _sceneSnapshotReceipt = null;
                return true;
            }
        }

        public void ClearPanelSnapshot()
        {
            lock (_panelSnapshotLock)
            {
                _globalPanelSnapshotPending = false;
                _globalPanelSnapshotTimeNs = 0;
                _globalPanelSnapshotReadyWallNs = 0;
                _targetedPanelSnapshots.Clear();
            }
        }

        public void ClearPanelSnapshot(uint clientId)
        {
            lock (_panelSnapshotLock)
            {
                _targetedPanelSnapshots.Remove(clientId);
            }
        }

        public void ClearSceneSnapshot()
            => ClearSceneSnapshotAndTakeReceipt();

        internal ExternalReplayCursorReceipt ClearSceneSnapshotAndTakeReceipt(bool onlyTagged = false)
        {
            lock (_sceneSnapshotLock)
            {
                var receipt = _sceneSnapshotReceipt;
                if (onlyTagged && receipt == null)
                    return null;
                _sceneSnapshotPending = false;
                _sceneSnapshotTimeNs = 0;
                _sceneSnapshotReceipt = null;
                return receipt;
            }
        }

        public void Clear()
        {
            ClearPanelSnapshot();
            ClearSceneSnapshot();
        }

        private void RemoveOldestTargetedSnapshot()
        {
            var oldestClientId = 0u;
            var oldestSequence = long.MaxValue;
            foreach (var pair in _targetedPanelSnapshots)
            {
                if (pair.Value.Sequence >= oldestSequence)
                    continue;
                oldestClientId = pair.Key;
                oldestSequence = pair.Value.Sequence;
            }

            if (oldestSequence != long.MaxValue)
                _targetedPanelSnapshots.Remove(oldestClientId);
        }

        private readonly struct PendingPanelSnapshot
        {
            internal PendingPanelSnapshot(ulong timeNs, ulong readyWallNs, long sequence)
            {
                TimeNs = timeNs;
                ReadyWallNs = readyWallNs;
                Sequence = sequence;
            }

            internal ulong TimeNs { get; }
            internal ulong ReadyWallNs { get; }
            internal long Sequence { get; }
        }
    }
}
